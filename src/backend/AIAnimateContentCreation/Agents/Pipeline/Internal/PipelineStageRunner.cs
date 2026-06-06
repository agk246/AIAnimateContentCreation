using System.Diagnostics;

namespace AIAnimateContentCreation.Agents.Pipeline.Internal;

/// <summary>
/// Shared timing and error-handling wrapper for pipeline stages.
/// Critical stages propagate exceptions; optional stages log a warning and continue.
/// </summary>
internal static class PipelineStageRunner
{
    /// <summary>Runs an async stage with timing log. Throws on failure if <paramref name="critical"/> is true.</summary>
    public static async Task RunAsync(string name, Func<Task> stage, ILogger logger, bool critical = true)
    {
        var sw = Stopwatch.StartNew();
        logger.LogInformation("[Pipeline:{Stage}] starting", name);
        try
        {
            await stage();
            logger.LogInformation("[Pipeline:{Stage}] completed in {Ms}ms", name, sw.ElapsedMilliseconds);
        }
        catch (Exception ex) when (!critical)
        {
            logger.LogWarning(ex, "[Pipeline:{Stage}] failed (non-critical) in {Ms}ms — continuing", name, sw.ElapsedMilliseconds);
        }
        // critical exceptions propagate to caller
    }

    /// <summary>Runs a synchronous stage with timing log. Throws on failure if <paramref name="critical"/> is true.</summary>
    public static void RunSync(string name, Action stage, ILogger logger, bool critical = true)
    {
        var sw = Stopwatch.StartNew();
        logger.LogInformation("[Pipeline:{Stage}] starting", name);
        try
        {
            stage();
            logger.LogInformation("[Pipeline:{Stage}] completed in {Ms}ms", name, sw.ElapsedMilliseconds);
        }
        catch (Exception ex) when (!critical)
        {
            logger.LogWarning(ex, "[Pipeline:{Stage}] failed (non-critical) in {Ms}ms — continuing", name, sw.ElapsedMilliseconds);
        }
    }
}
