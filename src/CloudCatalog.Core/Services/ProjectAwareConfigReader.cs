using System.Text.Json;
using CloudCatalog.Core.Abstractions;

namespace CloudCatalog.Core.Services;

/// <summary>
/// Reads the AutoCAD Connected Support Files configuration from
/// <c>.autodesk.support\.autodesk.support.config.json</c> and returns the list of
/// explicitly configured support file folders resolved to absolute local paths.
///
/// Forma schema — <c>supportFileFolders</c> is an array of hub objects.  Each object
/// carries a <c>projectName</c> and an <c>items</c> array with <c>pathInProject</c>
/// entries (project-relative paths):
///
/// <code>
/// {
///   "supportFileFolders": [
///     {
///       "projectName": "Civil Sample",
///       "items": [ { "pathInProject": "Project Files/Civil 3D/AeccCatalog" } ]
///     },
///     {
///       "projectName": "Oside",
///       "items": [ { "pathInProject": "Project Files/Support/AeccCatalog" } ]
///     }
///   ]
/// }
/// </code>
///
/// Local path resolution
/// ─────────────────────
/// <c>pathInProject</c> is relative to the project's local root in the Desktop Connector
/// workspace.  The workspace hierarchy is:
///
/// <code>
///   &lt;DC Root&gt;\ACCDocs\&lt;hubName&gt;\&lt;projectName&gt;\&lt;pathInProject&gt;
/// </code>
///
/// From the plugin, <c>projectRootPath</c> is the directory that directly contains
/// <c>.autodesk.support</c> (typically <c>…\Civil Sample\Project Files</c>).
/// Going two levels up gives the hub root (<c>…\sand dollar ventures</c>), which is
/// the common ancestor for all projects in that hub.
///
/// <code>
///   projectRootPath        = …\Civil Sample\Project Files
///   parent                 = …\Civil Sample
///   parent.parent          = …\sand dollar ventures  ← hubRoot
///
///   hubRoot + projectName + pathInProject
///     = …\sand dollar ventures\Civil Sample\Project Files\Civil 3D\AeccCatalog  ✓
///     = …\sand dollar ventures\Oside\Project Files\Support\AeccCatalog           ✓
/// </code>
/// </summary>
public sealed class ProjectAwareConfigReader
{
    /// <summary>
    /// File name of the AutoCAD Connected Support Files configuration, located inside
    /// the <c>.autodesk.support</c> folder.
    /// </summary>
    public const string ConfigFileName = ".autodesk.support.config.json";

    private readonly ISyncLogger _logger;

    public ProjectAwareConfigReader(ISyncLogger logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Returns the absolute path to the config file, or <c>null</c> if it does not exist.
    /// </summary>
    public static string? GetConfigFilePath(string supportFolderPath)
    {
        var path = Path.Combine(supportFolderPath, ConfigFileName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Reads the <c>supportFileFolders</c> array from
    /// <c>&lt;supportFolderPath&gt;\.autodesk.support.config.json</c> and returns each
    /// configured folder resolved to an absolute local path.
    ///
    /// The <paramref name="projectRootPath"/> (the directory that contains
    /// <c>.autodesk.support</c>) is used to derive the Desktop Connector hub root by
    /// walking two levels up, then each <c>pathInProject</c> is joined as
    /// <c>hubRoot\projectName\pathInProject</c>.
    ///
    /// Only folders that exist on disk are returned.
    /// Returns an empty list when the config file is missing or cannot be parsed.
    /// </summary>
    public IReadOnlyList<string> ReadSupportFileFolders(string supportFolderPath, string projectRootPath)
    {
        var configPath = Path.Combine(supportFolderPath, ConfigFileName);
        if (!File.Exists(configPath))
        {
            _logger.Info($"[Config] '{ConfigFileName}' not found in '{supportFolderPath}'.");
            return Array.Empty<string>();
        }

        // Derive the hub root: two levels above the directory that contains .autodesk.support.
        //   projectRootPath  = …\Civil Sample\Project Files
        //   parent           = …\Civil Sample
        //   parent.parent    = …\sand dollar ventures  ← hubRoot
        var projectLocalRoot = Directory.GetParent(projectRootPath)?.FullName;
        var hubRoot = projectLocalRoot != null
            ? Directory.GetParent(projectLocalRoot)?.FullName
            : null;

        if (hubRoot == null)
        {
            _logger.Warn($"[Config] Unable to derive hub root from '{projectRootPath}'.");
            return Array.Empty<string>();
        }

        try
        {
            using var stream = File.OpenRead(configPath);
            using var document = JsonDocument.Parse(stream);

            if (!document.RootElement.TryGetProperty("supportFileFolders", out var foldersElement)
                || foldersElement.ValueKind != JsonValueKind.Array)
            {
                _logger.Info($"[Config] No 'supportFileFolders' array in '{configPath}'.");
                return Array.Empty<string>();
            }

            var results = new List<string>();

            foreach (var entry in foldersElement.EnumerateArray())
            {
                // Forma schema: hub object with projectName + items[].pathInProject
                if (entry.ValueKind == JsonValueKind.Object)
                {
                    CollectFromHubObject(entry, hubRoot, results, _logger);
                }
                // Fallback: plain string entry (simpler / future configs)
                else if (entry.ValueKind == JsonValueKind.String)
                {
                    var raw = entry.GetString();
                    TryAddPath(raw, projectRootPath, results);
                }
            }

            _logger.Info(
                $"[Config] Resolved {results.Count} support file folder(s) from '{configPath}'.");
            return results;
        }
        catch (Exception ex)
        {
            _logger.Warn($"[Config] Unable to parse '{configPath}': {ex.Message}");
            return Array.Empty<string>();
        }
    }

    // -----------------------------------------------------------------------
    // Private helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Processes one hub object and adds resolved paths to <paramref name="results"/>.
    ///
    /// Resolution: <c>hubRoot\projectName\pathInProject</c>
    /// </summary>
    private static void CollectFromHubObject(
        JsonElement hubEntry,
        string hubRoot,
        List<string> results,
        ISyncLogger logger)
    {
        if (!hubEntry.TryGetProperty("projectName", out var projectNameProp)
            || projectNameProp.ValueKind != JsonValueKind.String)
        {
            return;
        }

        var projectName = projectNameProp.GetString();
        if (string.IsNullOrWhiteSpace(projectName))
        {
            return;
        }

        if (!hubEntry.TryGetProperty("items", out var itemsElement)
            || itemsElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in itemsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!item.TryGetProperty("pathInProject", out var pathProp)
                || pathProp.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var raw = pathProp.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            // Normalise separators — pathInProject may use / or \ or a mix.
            var normalizedPath = raw.Trim()
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

            // hubRoot\projectName\pathInProject
            var resolved = SafeFullPath(Path.Combine(hubRoot, projectName, normalizedPath));
            if (resolved == null)
            {
                continue;
            }

            if (Directory.Exists(resolved)
                && !results.Contains(resolved, StringComparer.OrdinalIgnoreCase))
            {
                results.Add(resolved);
                logger.Info($"[Config]   + {resolved}  (project: {projectName})");
            }
        }
    }

    /// <summary>Adds a plain-string path entry, resolved relative to <paramref name="basePath"/>.</summary>
    private static void TryAddPath(string? raw, string basePath, List<string> results)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var normalized = raw.Trim()
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

        var resolved = Path.IsPathRooted(normalized)
            ? SafeFullPath(normalized)
            : SafeFullPath(Path.Combine(basePath, normalized));

        if (resolved != null
            && Directory.Exists(resolved)
            && !results.Contains(resolved, StringComparer.OrdinalIgnoreCase))
        {
            results.Add(resolved);
        }
    }

    private static string? SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return null; }
    }
}
