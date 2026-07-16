namespace CloudCatalog.Core.Services;

public static class ProjectAwareDetector
{
    public const string SupportFolderName = ".autodesk.support";

    public static string? FindProjectRoot(string drawingPath)
    {
        if (string.IsNullOrWhiteSpace(drawingPath))
        {
            return null;
        }

        var directory = new DirectoryInfo(Path.GetDirectoryName(drawingPath)!);
        while (directory != null)
        {
            var supportPath = Path.Combine(directory.FullName, SupportFolderName);
            if (Directory.Exists(supportPath))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }

    public static string? FindSupportFolder(string drawingPath)
    {
        var projectRoot = FindProjectRoot(drawingPath);
        return projectRoot == null
            ? null
            : Path.Combine(projectRoot, SupportFolderName);
    }
}
