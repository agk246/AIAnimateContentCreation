namespace AIAnimateContentCreation.Agents.Audio.Contracts;

/// <summary>
/// Request to enhance a single audio file.
/// </summary>
public sealed record AudioEnhanceRequest(string AudioPath);

/// <summary>
/// Request to merge chunked narration files into one output file.
/// </summary>
public sealed record AudioMergeChunksRequest(List<string> ChunkPaths, string OutputPath);

/// <summary>
/// Request to merge subtitle sidecars after chunk merge.
/// </summary>
public sealed record AudioMergeSubtitlesRequest(List<string> ChunkAudioPaths, string OutputAudioPath, List<double> Offsets);
