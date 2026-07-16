using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Models;

namespace CloudCatalog.Core.Services;

public sealed class PipeCatalogScanner
{
    public const string SharedContentFolderName = "Aecc Shared Content";

    private readonly ApcGuidResolver _guidResolver;
    private readonly ISyncLogger _logger;

    public PipeCatalogScanner(ApcGuidResolver guidResolver, ISyncLogger logger)
    {
        _guidResolver = guidResolver;
        _logger = logger;
    }

    /// <summary>
    /// Scans <paramref name="supportFileFolders"/> — the folders listed explicitly in
    /// <c>.autodesk.support.config.json</c> — for the first one that qualifies as a
    /// pipe catalog root: it must contain an <c>Aecc Shared Content</c> subdirectory
    /// and at least one <c>*.apc</c> file anywhere beneath it.
    ///
    /// No fallback search of the broader project tree is performed.
    /// </summary>
    public PipeCatalogRoot? Scan(
        string projectRootPath,
        IReadOnlyList<string> supportFileFolders,
        string? networkRegistryKeyPath)
    {
        var catalogRoot = FindCatalogRoot(supportFileFolders);
        if (catalogRoot == null)
        {
            _logger.Warn(
                $"None of the {supportFileFolders.Count} supportFileFolders " +
                $"under project '{projectRootPath}' contains an " +
                $"'{SharedContentFolderName}' directory with *.apc files.");
            return null;
        }

        var sharedContentPath = Path.Combine(catalogRoot, SharedContentFolderName);

        var apcPaths = Directory
            .EnumerateFiles(catalogRoot, "*.apc", SearchOption.AllDirectories)
            .ToList();

        if (apcPaths.Count == 0)
        {
            _logger.Warn($"No APC files found under '{catalogRoot}'.");
            return null;
        }

        var apcEntries = _guidResolver.ResolveFromApcFiles(apcPaths, networkRegistryKeyPath);
        if (apcEntries.Count == 0)
        {
            _logger.Warn("APC files were found but no GUID mappings could be resolved.");
            return null;
        }

        return new PipeCatalogRoot
        {
            ProjectRootPath = projectRootPath,
            CatalogRootPath = catalogRoot,
            SharedContentPath = sharedContentPath,
            ApcFiles = apcEntries
        };
    }

    /// <summary>
    /// Returns the first folder in <paramref name="supportFileFolders"/> that:
    /// <list type="bullet">
    ///   <item>exists on disk,</item>
    ///   <item>contains a direct <c>Aecc Shared Content</c> subdirectory, and</item>
    ///   <item>contains at least one <c>*.apc</c> file (in any subfolder).</item>
    /// </list>
    /// Returns <c>null</c> if no matching folder is found.
    /// </summary>
    private static string? FindCatalogRoot(IReadOnlyList<string> supportFileFolders)
    {
        foreach (var folder in supportFileFolders)
        {
            if (IsCatalogRoot(folder))
            {
                return folder;
            }
        }

        return null;
    }

    private static bool IsCatalogRoot(string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            return false;
        }

        var sharedContent = Path.Combine(folderPath, SharedContentFolderName);
        if (!Directory.Exists(sharedContent))
        {
            return false;
        }

        return Directory.EnumerateFiles(folderPath, "*.apc", SearchOption.AllDirectories).Any();
    }
}
