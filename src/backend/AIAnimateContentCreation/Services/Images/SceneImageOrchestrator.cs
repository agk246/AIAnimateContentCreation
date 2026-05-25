using System.Collections.Concurrent;
using AIAnimateContentCreation.Services.Images.Providers;
using Microsoft.Extensions.Logging;

namespace AIAnimateContentCreation.Services.Images;

/// <summary>
/// Distributes scene image generation across 5 providers running in parallel.
///
/// Strategy:
///   1. Smart routing  — each scene is initially queued at its preferred provider
///      (stock scenes → Pexels/Unsplash/Pixabay, AI scenes → Pollinations, premium → OpenAI)
///   2. Work-stealing  — when a provider empties its own queue it drains other providers' queues
///      so fast providers (Pexels) automatically pick up leftover scenes from slow ones (Pollinations)
///   3. Retry          — scenes that fail are retried once on a different provider
///
/// All 5 providers run concurrently; total wall time ≈ slowest single provider, not sum of all.
/// </summary>
public class SceneImageOrchestrator(
    PexelsImageProvider       pexels,
    UnsplashImageProvider     unsplash,
    PixabayImageProvider      pixabay,
    OpenverseImageProvider    openverse,
    PollinationsImageProvider pollinations,
    OpenAiImageProvider       openAi,
    ImageValidationService    validator,
    ImagePromptBuilderService promptBuilder,
    ILogger<SceneImageOrchestrator> logger)
{
    // ── Provider registry (index = slot) ─────────────────────────────────────

    private readonly IImageProvider[] _providers  = [pexels, unsplash, pixabay, openverse, pollinations, openAi];
    private readonly string[]         _names      = ["Pexels", "Unsplash", "Pixabay", "Openverse", "Pollinations", "OpenAI"];

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Generates images for all scenes in parallel and saves each to its OutputPath.
    /// Returns the set of SceneIndex values that failed after all retries.
    /// </summary>
    public async Task<IReadOnlySet<int>> GenerateAllAsync(IReadOnlyList<SceneImageWork> scenes)
    {
        if (scenes.Count == 0) return new HashSet<int>();

        // ── Step 1: Smart routing ─────────────────────────────────────────────
        // Each scene enters its preferred provider's queue.
        var queues = new ConcurrentQueue<SceneImageWork>[6];
        for (int i = 0; i < 6; i++) queues[i] = new();

        foreach (var scene in scenes)
            queues[PreferredSlot(scene.Model)].Enqueue(scene);

        LogDistribution(scenes.Count, queues);

        // ── Step 2: Track which scenes succeeded ──────────────────────────────
        var succeeded = new ConcurrentDictionary<int, bool>();
        // Failures carry (work, slotThatFailed) for smarter retry routing
        var failures  = new ConcurrentQueue<(SceneImageWork Work, int FailedSlot)>();

        // ── Step 3: Launch 5 workers in parallel ──────────────────────────────
        var workers = Enumerable.Range(0, 6).Select(slot => Task.Run(async () =>
        {
            // a) Drain own queue
            while (queues[slot].TryDequeue(out var work))
                await RunAsync(work, slot, succeeded, failures);

            // b) Work-steal: sweep other queues round-robin until all are empty
            bool stole;
            do
            {
                stole = false;
                for (int other = 0; other < 6; other++)
                {
                    if (other == slot) continue;
                    while (queues[other].TryDequeue(out var stolen))
                    {
                        stole = true;
                        await RunAsync(stolen, slot, succeeded, failures);
                    }
                }
            } while (stole);

        })).ToArray();

        await Task.WhenAll(workers);

        // ── Step 4: Retry failures on a different provider ────────────────────
        int retrySlot = 0;
        while (failures.TryDequeue(out var entry))
        {
            var (work, failedSlot) = entry;

            // Already succeeded by another worker (can happen with work-stealing duplicates)
            if (succeeded.TryGetValue(work.SceneIndex, out var ok) && ok) continue;

            // Try up to 4 remaining providers in round-robin, skipping the one that failed
            for (int attempt = 0; attempt < 6; attempt++)
            {
                var trySlot = (retrySlot + attempt) % 6;
                if (trySlot == failedSlot) continue;

                if (await TryFetchAsync(work, trySlot))
                {
                    succeeded[work.SceneIndex] = true;
                    retrySlot = (trySlot + 1) % 6;
                    break;
                }
            }
        }

        // Return the set of indices that never succeeded
        var failed = scenes
            .Select(s => s.SceneIndex)
            .Where(idx => !succeeded.TryGetValue(idx, out var s) || !s)
            .ToHashSet();

        logger.LogInformation(
            "[Orchestrator] Done: {Total} scenes, {Ok} succeeded, {Failed} failed.",
            scenes.Count, scenes.Count - failed.Count, failed.Count);

        return failed;
    }

    // ── Internals ─────────────────────────────────────────────────────────────

    private async Task RunAsync(
        SceneImageWork work, int slot,
        ConcurrentDictionary<int, bool> succeeded,
        ConcurrentQueue<(SceneImageWork, int)> failures)
    {
        // Guard: another worker may have already handled this scene via work-stealing
        if (succeeded.TryGetValue(work.SceneIndex, out var done) && done) return;

        var ok = await TryFetchAsync(work, slot);
        succeeded[work.SceneIndex] = ok;
        if (!ok) failures.Enqueue((work, slot));
    }

    private async Task<bool> TryFetchAsync(SceneImageWork work, int slot)
    {
        try
        {
            var request = new ImageGenerationRequest(
                Prompt:    promptBuilder.Build(work.Prompt, work.Model),
                OutputPath: work.OutputPath,
                Model:     work.Model,
                SceneIndex: work.SceneIndex);

            var bytes = await _providers[slot].FetchAsync(request);

            if (!validator.IsValid(bytes, "9:16"))
            {
                logger.LogWarning("[Orchestrator] Scene {N} — {P} returned invalid image.",
                    work.SceneIndex + 1, _names[slot]);
                return false;
            }

            await File.WriteAllBytesAsync(work.OutputPath, bytes);
            logger.LogInformation("[Orchestrator] Scene {N} ✓ {P}", work.SceneIndex + 1, _names[slot]);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning("[Orchestrator] Scene {N} ✗ {P}: {Msg}",
                work.SceneIndex + 1, _names[slot],
                ex.Message.Length > 80 ? ex.Message[..80] : ex.Message);
            return false;
        }
    }

    // ── Routing ───────────────────────────────────────────────────────────────

    // Maps a model name to its preferred provider slot index.
    private static int PreferredSlot(string model) => model.ToLowerInvariant() switch
    {
        "pexels" or "pexels-video"                                    => 0,
        "unsplash"                                                     => 1,
        "pixabay" or "pixabay-illustration" or "pixabay-3d"           => 2,
        "openverse"                                                    => 3,
        "studio-3d" or "pixar-3d" or "cinematic" or "cinematic-fast"  => 4,
        var m when m.StartsWith("pollinations")                        => 4,
        "gpt-image-1" or "gpt-image-1-mini" or "dall-e-3"            => 5,
        _                                                              => 0   // default Pexels
    };

    private void LogDistribution(int total, ConcurrentQueue<SceneImageWork>[] queues)
    {
        logger.LogInformation("[Orchestrator] {Total} scenes → 5 providers:", total);
        for (int i = 0; i < 6; i++)
            logger.LogInformation("  {Provider,-12}: {Count} scenes", _names[i], queues[i].Count);
    }
}
