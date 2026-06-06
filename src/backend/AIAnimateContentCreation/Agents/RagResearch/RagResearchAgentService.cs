using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AIAnimateContentCreation.Agents.RagResearch.Contracts;
using AIAnimateContentCreation.Agents.Research.Contracts;
using AIAnimateContentCreation.Data;
using AIAnimateContentCreation.Models;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;

namespace AIAnimateContentCreation.Agents.RagResearch;

/// <summary>
/// Phase-1 RAG agent:
/// - fetches URL/news content
/// - chunks text
/// - retrieves relevant chunks via lexical relevance (embedding DB can replace this later)
/// - extracts grounded facts and entities
/// </summary>
public sealed class RagResearchAgentService(IResearchAgent researchAgent, NewsDbContext db) : IRagResearchAgent
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public async Task<RagResearchResponse> RunUrlRagAsync(RagUrlRequest request, CancellationToken ct = default)
    {
        // Manual-refresh default: reuse cached chunks unless refresh is explicitly requested.
        List<string> chunks;
        string sourceTitle;
        if (!request.Refresh)
        {
            var cached = await db.RagChunks
                .Where(r => r.Url == request.Url)
                .OrderBy(r => r.ChunkIndex)
                .ToListAsync(ct);
            if (cached.Count > 0)
            {
                chunks = cached.Select(c => c.ChunkText).ToList();
                sourceTitle = cached.First().SourceTitle;
            }
            else
            {
                var fetched = await researchAgent.FetchUrlContentAsync(request.Url, ct);
                if (fetched is null)
                    return new RagResearchResponse(request.Topic, [], [], "Unable to fetch URL content.");
                chunks = ChunkText(fetched.Content);
                sourceTitle = fetched.Title;
            }
        }
        else
        {
            var fetched = await researchAgent.FetchUrlContentAsync(request.Url, ct);
            if (fetched is null)
                return new RagResearchResponse(request.Topic, [], [], "Unable to fetch URL content.");
            chunks = ChunkText(fetched.Content);
            sourceTitle = fetched.Title;
        }

        var selected = await RetrieveRelevantChunksSemanticAsync(request.Topic, request.Url, sourceTitle, chunks, topK: 8, ct);
        var facts = ExtractFacts(selected, request.Url, sourceTitle);
        var entities = ExtractEntities(selected);
        var summary = BuildSummary(request.Topic, selected, facts);
        return new RagResearchResponse(request.Topic, facts, entities, summary);
    }

    public async Task<RagResearchResponse> RunTopicRagAsync(RagTopicRequest request, CancellationToken ct = default)
    {
        List<NewsItem> items;
        if (request.Refresh)
        {
            items = await researchAgent.FetchNewsItemsAsync(request.Topic, ct);
        }
        else
        {
            items = await db.FetchedNews
                .OrderByDescending(n => n.FetchedAt)
                .Take(Math.Clamp(request.MaxUrls * 2, 6, 24))
                .Select(n => new NewsItem
                {
                    Id = n.Id,
                    Title = n.Title,
                    Description = n.Description,
                    Source = n.Source,
                    SourceIcon = n.SourceIcon,
                    Date = n.Date,
                    Url = n.Url,
                    Points = n.Points,
                    TrendingScore = n.Points
                })
                .ToListAsync(ct);

            if (items.Count == 0)
                items = await researchAgent.FetchNewsItemsAsync(request.Topic, ct);
        }

        var top = items
            .Where(n => !string.IsNullOrWhiteSpace(n.Url))
            .OrderByDescending(n => n.TrendingScore)
            .ThenByDescending(n => n.Points)
            .Take(Math.Clamp(request.MaxUrls, 3, 12))
            .ToList();

        var allChunks = new List<(string Chunk, string Url, string Title)>();
        foreach (var item in top)
        {
            var fetched = await researchAgent.FetchUrlContentAsync(item.Url, ct);
            if (fetched is null) continue;
            allChunks.AddRange(ChunkText(fetched.Content).Select(c => (c, fetched.Url, fetched.Title)));
        }

        var selected = await RetrieveRelevantChunksSemanticMultiSourceAsync(request.Topic, allChunks, topK: 14, ct);

        var facts = new List<ResearchFactDto>();
        foreach (var item in allChunks.Take(200))
        {
            if (!selected.Contains(item.Chunk, StringComparer.Ordinal)) continue;
            facts.AddRange(ExtractFacts([item.Chunk], item.Url, item.Title));
        }
        facts = facts
            .OrderByDescending(f => f.Confidence)
            .GroupBy(f => f.Fact, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(16)
            .ToList();

        var entities = ExtractEntities(selected);
        var summary = BuildSummary(request.Topic, selected, facts);
        return new RagResearchResponse(request.Topic, facts, entities, summary);
    }

    private static List<string> ChunkText(string text, int maxChars = 1000)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var clean = text.Replace("\r", " ").Replace("\n", " ").Trim();
        var chunks = new List<string>();
        for (var i = 0; i < clean.Length; i += maxChars)
        {
            var len = Math.Min(maxChars, clean.Length - i);
            chunks.Add(clean.Substring(i, len));
        }
        return chunks;
    }

    private static List<string> RetrieveRelevantChunks(string topic, List<string> chunks, int topK)
    {
        var topicTerms = topic
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.ToLowerInvariant())
            .Where(t => t.Length > 2)
            .Distinct()
            .ToList();

        return chunks
            .Select(c => new
            {
                Chunk = c,
                Score = topicTerms.Sum(t => Regex.Matches(c, $@"\b{Regex.Escape(t)}\b", RegexOptions.IgnoreCase).Count)
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Chunk.Length)
            .Take(topK)
            .Select(x => x.Chunk)
            .ToList();
    }

    /// <summary>
    /// Semantic retrieval using embeddings + cosine similarity.
    /// Falls back to lexical retrieval if embedding provider fails.
    /// </summary>
    private async Task<List<string>> RetrieveRelevantChunksSemanticAsync(string topic, string url, string sourceTitle, List<string> chunks, int topK, CancellationToken ct)
    {
        try
        {
            // Lightweight embedding client through OpenAI REST API.
            // Uses text-embedding-3-small for cost-effective retrieval.
            var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            if (string.IsNullOrWhiteSpace(apiKey))
                return RetrieveRelevantChunks(topic, chunks, topK);

            using var http = new HttpClient();
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            var topicEmbedding = await EmbedAsync(http, topic, ct);
            var stored = await EnsureChunkEmbeddingsAsync(http, url, sourceTitle, chunks, ct);
            var scored = new List<(string Chunk, double Score)>(stored.Count);
            foreach (var row in stored)
            {
                var emb = JsonSerializer.Deserialize<float[]>(row.EmbeddingJson, JsonOpts) ?? [];
                var score = CosineSimilarity(topicEmbedding, emb);
                scored.Add((row.ChunkText, score));
            }

            return scored
                .OrderByDescending(x => x.Score)
                .Take(topK)
                .Select(x => x.Chunk)
                .ToList();
        }
        catch
        {
            return RetrieveRelevantChunks(topic, chunks, topK);
        }
    }

    private async Task<List<string>> RetrieveRelevantChunksSemanticMultiSourceAsync(
        string topic,
        List<(string Chunk, string Url, string Title)> allChunks,
        int topK,
        CancellationToken ct)
    {
        try
        {
            var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            if (string.IsNullOrWhiteSpace(apiKey))
                return RetrieveRelevantChunks(topic, allChunks.Select(c => c.Chunk).ToList(), topK);

            using var http = new HttpClient();
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            var topicEmbedding = await EmbedAsync(http, topic, ct);

            // Ensure cache per URL.
            foreach (var group in allChunks.GroupBy(c => new { c.Url, c.Title }))
                await EnsureChunkEmbeddingsAsync(http, group.Key.Url, group.Key.Title, group.Select(x => x.Chunk).ToList(), ct);

            var urls = allChunks.Select(c => c.Url).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var candidateRows = await db.RagChunks
                .Where(r => urls.Contains(r.Url))
                .Take(2000)
                .ToListAsync(ct);

            var scored = candidateRows
                .Select(r =>
                {
                    var emb = JsonSerializer.Deserialize<float[]>(r.EmbeddingJson, JsonOpts) ?? [];
                    return new { r.ChunkText, Score = CosineSimilarity(topicEmbedding, emb) };
                })
                .OrderByDescending(x => x.Score)
                .Take(topK)
                .Select(x => x.ChunkText)
                .ToList();

            return scored;
        }
        catch
        {
            return RetrieveRelevantChunks(topic, allChunks.Select(c => c.Chunk).ToList(), topK);
        }
    }

    private async Task<List<RagChunkItem>> EnsureChunkEmbeddingsAsync(
        HttpClient http,
        string url,
        string sourceTitle,
        List<string> chunks,
        CancellationToken ct)
    {
        var existing = await db.RagChunks
            .Where(r => r.Url == url)
            .OrderBy(r => r.ChunkIndex)
            .ToListAsync(ct);

        if (existing.Count >= chunks.Count && existing.All(e => !string.IsNullOrWhiteSpace(e.EmbeddingJson)))
            return existing;

        // Upsert chunk rows by Url + ChunkIndex.
        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            var hash = HashChunk(url, i, chunk);
            var row = existing.FirstOrDefault(e => e.ChunkIndex == i);
            if (row is not null && row.ChunkHash == hash && !string.IsNullOrWhiteSpace(row.EmbeddingJson))
                continue;

            var emb = await EmbedAsync(http, chunk, ct);
            var embJson = JsonSerializer.Serialize(emb, JsonOpts);
            if (row is null)
            {
                db.RagChunks.Add(new RagChunkItem
                {
                    Url = url,
                    SourceTitle = sourceTitle,
                    ChunkIndex = i,
                    ChunkText = chunk,
                    ChunkHash = hash,
                    EmbeddingJson = embJson,
                    CreatedAt = DateTime.UtcNow
                });
            }
            else
            {
                row.SourceTitle = sourceTitle;
                row.ChunkText = chunk;
                row.ChunkHash = hash;
                row.EmbeddingJson = embJson;
            }
        }
        await db.SaveChangesAsync(ct);
        return await db.RagChunks.Where(r => r.Url == url).OrderBy(r => r.ChunkIndex).ToListAsync(ct);
    }

    private static string HashChunk(string url, int index, string chunk)
    {
        var input = $"{url}|{index}|{chunk}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes);
    }

    private static async Task<float[]> EmbedAsync(HttpClient http, string text, CancellationToken ct)
    {
        var body = new
        {
            model = "text-embedding-3-small",
            input = text
        };
        using var res = await http.PostAsJsonAsync("https://api.openai.com/v1/embeddings", body, JsonOpts, ct);
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        var arr = doc.RootElement.GetProperty("data")[0].GetProperty("embedding");
        var v = new float[arr.GetArrayLength()];
        var i = 0;
        foreach (var e in arr.EnumerateArray()) v[i++] = e.GetSingle();
        return v;
    }

    private static double CosineSimilarity(float[] a, float[] b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) return 0d;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na <= 0 || nb <= 0) return 0d;
        return dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }

    private static List<ResearchFactDto> ExtractFacts(List<string> selectedChunks, string sourceUrl, string sourceTitle)
    {
        var facts = new List<ResearchFactDto>();
        foreach (var chunk in selectedChunks)
        {
            var sentences = chunk
                .Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 40 && s.Length < 260)
                .ToList();

            foreach (var sentence in sentences)
            {
                var hasSignal =
                    sentence.Contains("released", StringComparison.OrdinalIgnoreCase) ||
                    sentence.Contains("announced", StringComparison.OrdinalIgnoreCase) ||
                    sentence.Contains("launched", StringComparison.OrdinalIgnoreCase) ||
                    sentence.Contains("available", StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(sentence, @"\b\d+(\.\d+)?\s?(b|m|million|billion|%)\b", RegexOptions.IgnoreCase);
                if (!hasSignal) continue;

                var confidence = Math.Min(0.99, 0.45 + (sentence.Length / 350.0));
                facts.Add(new ResearchFactDto
                {
                    Fact = sentence,
                    SourceUrl = sourceUrl,
                    SourceTitle = sourceTitle,
                    Confidence = Math.Round(confidence, 2)
                });
            }
        }
        return facts
            .GroupBy(f => f.Fact, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(20)
            .ToList();
    }

    private static List<string> ExtractEntities(List<string> chunks)
    {
        var text = string.Join(" ", chunks);
        var entityRegex = new Regex(@"\b([A-Z][a-zA-Z0-9]+(?:[- ][A-Z0-9][a-zA-Z0-9]+)*)\b", RegexOptions.Compiled);
        return entityRegex.Matches(text)
            .Select(m => m.Value.Trim())
            .Where(v => v.Length > 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .ToList();
    }

    private static string BuildSummary(string topic, List<string> selectedChunks, List<ResearchFactDto> facts)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Topic: {topic}");
        sb.AppendLine("Grounded facts:");
        foreach (var fact in facts.Take(8))
            sb.AppendLine($"- {fact.Fact} (source: {fact.SourceTitle})");
        sb.AppendLine("Retrieved context snippets:");
        foreach (var chunk in selectedChunks.Take(5))
            sb.AppendLine($"- {chunk[..Math.Min(chunk.Length, 200)]}...");
        return sb.ToString();
    }
}
