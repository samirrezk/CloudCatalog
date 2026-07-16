namespace CloudCatalog.Core.Models;

public sealed class ApcCatalogEntry
{
    public required string FullPath { get; init; }

    public string FileName => Path.GetFileName(FullPath);

    public string? PxmlId { get; set; }

    public string? CatalogName { get; set; }

    public string? RegistryGuid => PxmlId;
}

public sealed class PipeCatalogRoot
{
    public required string CatalogRootPath { get; init; }

    public required string SharedContentPath { get; init; }

    public required string ProjectRootPath { get; init; }

    public required IReadOnlyList<ApcCatalogEntry> ApcFiles { get; init; }
}

public sealed class PressureCatalogEntry
{
    public required string FullPath { get; init; }

    public string FileName => Path.GetFileName(FullPath);

    public string? CatalogGuid { get; set; }

    public string? CatalogUnit { get; set; }
}

public sealed class PressureCatalogRoot
{
    public required string CatalogRootPath { get; init; }

    public required string ProjectRootPath { get; init; }

    public required IReadOnlyList<PressureCatalogEntry> SqliteFiles { get; init; }
}

public sealed record PipeCatalogSyncResult
{
    public required string DrawingPath { get; init; }

    public required string ProjectRootPath { get; init; }

    public required string SupportFolderPath { get; init; }

    public required string ConfigFilePath { get; init; }

    public PipeCatalogRoot? GravityCatalog { get; init; }

    public string? GravityRegistryKeyPath { get; init; }

    public PressureCatalogRoot? PressureCatalog { get; init; }

    public string? PressureRegistryKeyPath { get; init; }

    public bool RegistryChanged { get; init; }

    /// <summary>
    /// <c>true</c> when an existing pressure catalog GUID registry path was repointed during apply.
    /// </summary>
    public bool PressureCatalogGuidRepathed { get; init; }

    /// <summary>Detailed log message recorded to file (not shown on the command line).</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// Human-readable Autodesk Forma project name.
    ///
    /// Desktop Connector path anatomy:
    ///   …\&lt;Hub&gt;\&lt;Project&gt;\Project Files\.autodesk.support
    ///
    /// <see cref="ProjectRootPath"/> is the folder that *contains* <c>.autodesk.support</c>
    /// (i.e. <c>Project Files</c>).  The Forma project name is therefore its parent:
    ///   <c>C:\DC\ACCDocs\sand dollar ventures\Civil Sample\Project Files</c>
    ///   → <c>"Civil Sample"</c>
    /// </summary>
    public string ProjectName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ProjectRootPath))
            {
                return "Unknown Project";
            }

            // Trim trailing separators so GetDirectoryName / GetFileName work correctly
            // on paths that end with a backslash.
            var trimmed = ProjectRootPath.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // ProjectRootPath  = "…\Civil Sample\Project Files"
            // parent           = "…\Civil Sample"
            // GetFileName      = "Civil Sample"   ← the Forma project name
            var parent = Path.GetDirectoryName(trimmed);

            if (string.IsNullOrWhiteSpace(parent))
            {
                // Fallback: use the folder itself if there is no parent.
                return Path.GetFileName(trimmed) ?? "Unknown Project";
            }

            return Path.GetFileName(parent) ?? "Unknown Project";
        }
    }
}

/// <summary>
/// Immutable snapshot of an AeccUiNetwork*, AeccPressurePipes*, or UtilitiesContent registry key captured
/// before the plugin writes to it for the first time.
/// </summary>
public sealed record RegistrySnapshot
{
    /// <summary>Full HKCU-relative path of the registry key that was snapshotted.</summary>
    public required string KeyPath { get; init; }

    /// <summary>
    /// Every REG_SZ value that existed in the key before the first plugin write.
    /// Values not present here were added by the plugin and will be deleted on revert.
    /// </summary>
    public required IReadOnlyDictionary<string, string> OriginalValues { get; init; }
}

public sealed class SyncAnalysisResult
{
    public bool CanSync { get; init; }

    public bool ShouldRetry { get; init; }

    public string Reason { get; init; } = string.Empty;

    public PipeCatalogSyncResult? SyncResult { get; init; }
}
