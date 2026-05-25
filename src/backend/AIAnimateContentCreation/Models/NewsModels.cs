using System.Text.Json.Serialization;

namespace AIAnimateContentCreation.Models;

public class NewsItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("source_icon")]
    public string SourceIcon { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("points")]
    public int Points { get; set; }

    [JsonPropertyName("trending_score")]
    public int TrendingScore { get; set; }

    [JsonPropertyName("is_trending")]
    public bool IsTrending { get; set; }
}

public class FetchUrlRequest
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}

public class FetchNewsResponse
{
    [JsonPropertyName("articles")]
    public List<NewsItem> Articles { get; set; } = [];

    [JsonPropertyName("topic")]
    public string Topic { get; set; } = string.Empty;

    [JsonPropertyName("fetched_at")]
    public string FetchedAt { get; set; } = string.Empty;
}

public class AddFeedRequest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string? Category { get; set; }
}

public class NewsFact
{
    [JsonPropertyName("headline")]
    public string Headline { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty;

    [JsonPropertyName("key_facts")]
    public List<string> KeyFacts { get; set; } = [];

    [JsonPropertyName("impact")]
    public string Impact { get; set; } = string.Empty;
}

public class CategorizedNewsItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;
}

public class ValidatedNewsFact
{
    [JsonPropertyName("headline")]
    public string Headline { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("date")]
    public string Date { get; set; } = string.Empty;

    [JsonPropertyName("key_facts")]
    public List<string> KeyFacts { get; set; } = [];

    [JsonPropertyName("impact")]
    public string Impact { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = [];

    [JsonPropertyName("news_score")]
    public NewsScore NewsScore { get; set; } = new();
}

public class NewsScore
{
    [JsonPropertyName("source_reliability")]
    public int SourceReliability { get; set; }

    [JsonPropertyName("fact_count")]
    public int FactCount { get; set; }

    [JsonPropertyName("duplicate_count")]
    public int DuplicateCount { get; set; }

    [JsonPropertyName("freshness")]
    public int Freshness { get; set; }

    [JsonPropertyName("final_score")]
    public int FinalScore { get; set; }
}
