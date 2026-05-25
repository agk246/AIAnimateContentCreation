using System.Text.RegularExpressions;

namespace AIAnimateContentCreation.Services.Narration;

/// <summary>
/// Splits a narration script into short sentence-group chunks.
/// Each chunk gets its own TTS call → better prosody, fewer glitches, cleaner pauses.
/// </summary>
public class NarrationChunkerService
{
    // Splits at sentence endings followed by whitespace + capital/quote
    private static readonly Regex SentenceEnd =
        new(@"(?<=[.!?])\s+(?=[A-Z""'''])", RegexOptions.Compiled);

    /// <param name="sentencesPerChunk">How many sentences per TTS call. 2 is optimal for most neural voices.</param>
    public List<string> Chunk(string narration, int sentencesPerChunk = 2)
    {
        var sentences = SentenceEnd
            .Split(narration.Trim())
            .Select(s => s.Trim())
            .Where(s => s.Length > 3)
            .ToList();

        if (sentences.Count == 0)
            return [narration.Trim()];

        var chunks = new List<string>();
        for (int i = 0; i < sentences.Count; i += sentencesPerChunk)
            chunks.Add(string.Join(" ", sentences.Skip(i).Take(sentencesPerChunk)));

        return chunks;
    }
}
