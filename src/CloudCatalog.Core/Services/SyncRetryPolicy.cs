namespace CloudCatalog.Core.Services;

public static class SyncRetryPolicy
{
    public static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.Zero,
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(30)
    ];

    public static bool ShouldRetryAnalysis(
        string drawingPath,
        bool projectAware,
        string reason)
    {
        if (!DesktopConnectorPathResolver.IsFormaDesktopConnectorPath(drawingPath)
            && !DesktopConnectorPathResolver.IsUnderWorkspace(drawingPath))
        {
            return false;
        }

        if (!projectAware)
        {
            return true;
        }

        if (reason.Contains("No .autodesk.support folder", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("No project-aware JSON", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("Unable to resolve a project pipe catalog", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static TimeSpan GetDelayForAttempt(int attempt)
    {
        if (attempt < 0)
        {
            return TimeSpan.Zero;
        }

        return attempt < RetryDelays.Length
            ? RetryDelays[attempt]
            : RetryDelays[^1];
    }
}
