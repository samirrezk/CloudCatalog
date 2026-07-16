namespace CloudCatalog.Core.Services;

public static class DesktopConnectorPathResolver
{
    private static readonly string[] FormaPathMarkers =
    [
        $"{Path.DirectorySeparatorChar}DC{Path.DirectorySeparatorChar}ACCDocs{Path.DirectorySeparatorChar}",
        $"{Path.DirectorySeparatorChar}ACCDocs{Path.DirectorySeparatorChar}"
    ];

    public static bool IsFormaDesktopConnectorPath(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        var normalized = Path.GetFullPath(fullPath);
        return FormaPathMarkers.Any(marker =>
            normalized.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> GetWorkspaceRoots()
    {
        var roots = new List<string>();

        try
        {
            using var workspacesKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Autodesk\Autodesk Drive\Workspaces");

            if (workspacesKey == null)
            {
                return roots;
            }

            foreach (var valueName in workspacesKey.GetValueNames())
            {
                var value = workspacesKey.GetValue(valueName);
                AddWorkspaceValue(roots, value);
            }
        }
        catch
        {
            // Registry may be unavailable in restricted environments.
        }

        return roots;
    }

    public static bool IsUnderWorkspace(string fullPath, IReadOnlyList<string>? workspaceRoots = null)
    {
        workspaceRoots ??= GetWorkspaceRoots();
        if (workspaceRoots.Count == 0)
        {
            return IsFormaDesktopConnectorPath(fullPath);
        }

        var normalized = Path.GetFullPath(fullPath);
        return workspaceRoots.Any(root =>
        {
            try
            {
                var normalizedRoot = Path.GetFullPath(root.TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar);
                return normalized.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        });
    }

    private static void AddWorkspaceValue(List<string> roots, object? value)
    {
        switch (value)
        {
            case string single when !string.IsNullOrWhiteSpace(single):
                roots.Add(single);
                break;
            case string[] many:
                roots.AddRange(many.Where(static s => !string.IsNullOrWhiteSpace(s)));
                break;
        }
    }
}
