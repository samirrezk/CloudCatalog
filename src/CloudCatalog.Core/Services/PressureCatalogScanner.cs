using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Models;

namespace CloudCatalog.Core.Services;

/// <summary>
/// Locates the pressure catalog folder from Connected Support Files and resolves
/// <c>*.sqlite</c> catalog GUIDs from each database.
/// </summary>
public sealed class PressureCatalogScanner
{
    private readonly PressureSqliteGuidResolver _guidResolver;
    private readonly ISyncLogger _logger;

    public PressureCatalogScanner(PressureSqliteGuidResolver guidResolver, ISyncLogger logger)
    {
        _guidResolver = guidResolver;
        _logger = logger;
    }

    public PressureCatalogRoot? Scan(
        string projectRootPath,
        IReadOnlyList<string> supportFileFolders,
        string? pressureRegistryKeyPath)
    {
        var catalogRoot = FindCatalogRoot(supportFileFolders);
        if (catalogRoot == null)
        {
            _logger.Warn(
                $"None of the {supportFileFolders.Count} supportFileFolders "
                + $"under project '{projectRootPath}' contains *.sqlite pressure pipe catalogs.");
            return null;
        }

        var sqlitePaths = Directory
            .EnumerateFiles(catalogRoot, "*.sqlite", SearchOption.AllDirectories)
            .ToList();

        if (sqlitePaths.Count == 0)
        {
            _logger.Warn($"No SQLite catalog files found under '{catalogRoot}'.");
            return null;
        }

        var sqliteEntries = _guidResolver.ResolveFromSqliteFiles(sqlitePaths, pressureRegistryKeyPath);
        if (sqliteEntries.Count == 0)
        {
            _logger.Warn(
                "SQLite catalog files were found but no GUID mappings could be resolved. "
                + "ContentPath will still be updated from the catalog folder.");
        }

        return new PressureCatalogRoot
        {
            ProjectRootPath = projectRootPath,
            CatalogRootPath = catalogRoot,
            SqliteFiles = sqliteEntries
        };
    }

    public static bool ContainsCatalogFolder(IReadOnlyList<string> supportFileFolders)
        => FindCatalogRoot(supportFileFolders) != null;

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

        return Directory.EnumerateFiles(folderPath, "*.sqlite", SearchOption.AllDirectories).Any();
    }
}
