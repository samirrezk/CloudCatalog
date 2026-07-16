using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Models;
using System.Collections.ObjectModel;

namespace CloudCatalog.Core.Services;

public sealed class Civil3DProfileRegistryWriter
{
    /// <summary>
    /// HKCU-relative path for Civil 3D pressure utilities content folder setting.
    /// </summary>
    public const string UtilitiesContentRegistryKeyPath = @"Software\Autodesk\UtilitiesContent\1.0";

    public const string UtilitiesContentPathValueName = "ContentPath";

    public const string PressurePipesRegistryKeyPrefix = "AeccPressurePipes";

    /// <summary>
    /// Shown on the AutoCAD command line when an existing pressure catalog GUID path is repointed.
    /// </summary>
    public const string PressureCatalogGuidRepathedCommandLineMessage =
        "Pressure Catalog does not have unique SQLite GUID, please select database file "
        + "in Set Pressure Network Catalog dialog before working in the drawing";

    private readonly IRegistryAccessor _registry;
    private readonly ISyncLogger _logger;

    public Civil3DProfileRegistryWriter(IRegistryAccessor registry, ISyncLogger logger)
    {
        _registry = registry;
        _logger = logger;
    }

    public string? GetNetworkRegistryKeyPath(string productRegistryRoot, string activeProfileName)
    {
        return GetPreferencesSubKeyPath(productRegistryRoot, activeProfileName, "AeccUiNetwork");
    }

    public string? GetPressurePipesRegistryKeyPath(string productRegistryRoot, string activeProfileName)
    {
        return GetPreferencesSubKeyPath(
            productRegistryRoot,
            activeProfileName,
            PressurePipesRegistryKeyPrefix);
    }

    private string? GetPreferencesSubKeyPath(
        string productRegistryRoot,
        string activeProfileName,
        string keyPrefix)
    {
        if (string.IsNullOrWhiteSpace(productRegistryRoot)
            || string.IsNullOrWhiteSpace(activeProfileName))
        {
            return null;
        }

        var preferencesPath = $@"{productRegistryRoot}\Profiles\{activeProfileName}\Preferences";
        var keyName = _registry.FindSubKeyByPrefix(preferencesPath, keyPrefix);
        return keyName == null ? null : $@"{preferencesPath}\{keyName}";
    }

    public bool ApplyGravityCatalogIfChanged(
        string networkKeyPath,
        PipeCatalogRoot catalog,
        out string message)
    {
        var changes = new List<string>();
        var changed = false;

        var currentShared = _registry.GetStringValue(networkKeyPath, "SharedContentPath");
        if (!PathsEqual(currentShared, catalog.SharedContentPath))
        {
            if (_registry.SetStringValue(networkKeyPath, "SharedContentPath", catalog.SharedContentPath))
            {
                changes.Add($"SharedContentPath -> {catalog.SharedContentPath}");
                changed = true;
            }
        }

        changed |= ApplyGuidPathMappings(
            networkKeyPath,
            catalog.ApcFiles.Select(apc => (apc.RegistryGuid, apc.FullPath)),
            changes);

        if (!changed)
        {
            message = "Gravity pipe catalog registry already up to date.";
            _logger.Info(message);
            return false;
        }

        message = "Updated Civil 3D gravity pipe catalog registry: "
            + string.Join("; ", changes)
            + ". Restart Civil 3D or run SETPIPENETWORKCATALOG for changes to take full effect.";
        _logger.Info(message);
        return true;
    }

    public bool ApplyPressureCatalogIfChanged(
        string pressureRegistryKeyPath,
        PressureCatalogRoot catalog,
        out string message,
        out bool existingGuidRepathed)
    {
        var changes = new List<string>();
        var changed = false;

        changed |= ApplyGuidPathMappings(
            pressureRegistryKeyPath,
            catalog.SqliteFiles.Select(entry => (entry.CatalogGuid, entry.FullPath)),
            changes,
            out existingGuidRepathed);

        changed |= ApplyPressureUtilitiesContentPathIfChanged(catalog.CatalogRootPath, changes);

        if (!changed)
        {
            message = "Pressure pipe catalog registry already up to date.";
            _logger.Info(message);
            return false;
        }

        message = "Updated Civil 3D pressure pipe catalog registry: "
            + string.Join("; ", changes)
            + ". Restart Civil 3D or run SETPIPENETWORKCATALOG for changes to take full effect.";
        _logger.Info(message);
        return true;
    }

    public bool ApplyPressureUtilitiesContentPathIfChanged(string pressureFolderPath, out string message)
    {
        var changes = new List<string>();
        var current = _registry.GetStringValue(
            UtilitiesContentRegistryKeyPath,
            UtilitiesContentPathValueName);
        var changed = ApplyPressureUtilitiesContentPathIfChanged(pressureFolderPath, changes);

        if (!changed)
        {
            message = "Pressure utilities content path already up to date.";
            _logger.Info(
                $"{message} Current: '{current ?? "(null)"}', requested: '{pressureFolderPath}'.");
            return false;
        }

        message = "Updated pressure utilities content path: " + string.Join("; ", changes) + ".";
        _logger.Info(message);
        return true;
    }

    private bool ApplyPressureUtilitiesContentPathIfChanged(string pressureFolderPath, List<string> changes)
    {
        if (string.IsNullOrWhiteSpace(pressureFolderPath))
        {
            return false;
        }

        var current = _registry.GetStringValue(
            UtilitiesContentRegistryKeyPath,
            UtilitiesContentPathValueName);

        var normalizedPath = NormalizeContentPathWithTrailingSeparator(pressureFolderPath);

        if (PathsEqual(current, normalizedPath))
        {
            return false;
        }

        if (!_registry.SetStringValue(
                UtilitiesContentRegistryKeyPath,
                UtilitiesContentPathValueName,
                normalizedPath))
        {
            return false;
        }

        changes.Add(
            $"{UtilitiesContentPathValueName} -> {normalizedPath} "
            + $"({UtilitiesContentRegistryKeyPath})");
        return true;
    }

    internal static string NormalizeContentPathWithTrailingSeparator(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return folderPath;
        }

        return folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
    }

    public bool ApplyIfChanged(string networkKeyPath, PipeCatalogRoot catalog, out string message)
        => ApplyGravityCatalogIfChanged(networkKeyPath, catalog, out message);

    private bool ApplyGuidPathMappings(
        string keyPath,
        IEnumerable<(string? RegistryGuid, string FullPath)> entries,
        List<string> changes)
        => ApplyGuidPathMappings(keyPath, entries, changes, out _);

    private bool ApplyGuidPathMappings(
        string keyPath,
        IEnumerable<(string? RegistryGuid, string FullPath)> entries,
        List<string> changes,
        out bool existingGuidRepathed)
    {
        var changed = false;
        existingGuidRepathed = false;

        foreach (var (registryGuid, fullPath) in entries)
        {
            if (string.IsNullOrWhiteSpace(registryGuid))
            {
                continue;
            }

            var current = _registry.GetStringValue(keyPath, registryGuid);
            if (!PathsEqual(current, fullPath))
            {
                if (!string.IsNullOrWhiteSpace(current))
                {
                    existingGuidRepathed = true;
                }

                if (_registry.SetStringValue(keyPath, registryGuid, fullPath))
                {
                    changes.Add($"{registryGuid} -> {fullPath}");
                    changed = true;
                }
            }
        }

        return changed;
    }

    // -----------------------------------------------------------------------
    // Snapshot / revert
    // -----------------------------------------------------------------------

    /// <summary>
    /// Captures all current REG_SZ values from <paramref name="networkKeyPath"/> and
    /// returns them as an immutable snapshot.  Called once before the first write so
    /// the original state can be fully restored later.
    /// </summary>
    public RegistrySnapshot TakeSnapshot(string networkKeyPath)
    {
        var values = _registry.GetAllStringValues(networkKeyPath);
        return new RegistrySnapshot
        {
            KeyPath = networkKeyPath,
            OriginalValues = new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase))
        };
    }

    /// <summary>
    /// Returns <c>true</c> when the live registry key no longer matches
    /// <paramref name="snapshot"/>.
    /// </summary>
    public bool RegistryDiffersFromSnapshot(RegistrySnapshot snapshot)
    {
        var current = _registry.GetAllStringValues(snapshot.KeyPath);

        foreach (var name in current.Keys)
        {
            if (!snapshot.OriginalValues.ContainsKey(name))
            {
                return true;
            }
        }

        foreach (var (name, originalValue) in snapshot.OriginalValues)
        {
            if (!current.TryGetValue(name, out var currentValue)
                || !PathsEqual(currentValue, originalValue))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Restores the registry key to the state captured in <paramref name="snapshot"/>:
    /// <list type="bullet">
    ///   <item>Values not present in the snapshot (added by the plugin) are deleted.</item>
    ///   <item>Values present in the snapshot are written back to their original content.</item>
    /// </list>
    /// Returns <c>true</c> on success, <c>false</c> if any step fails.
    /// </summary>
    public bool RestoreSnapshot(RegistrySnapshot snapshot)
    {
        try
        {
            var current = _registry.GetAllStringValues(snapshot.KeyPath);
            var changes = new List<string>();

            // Delete values added by the plugin (present now but not in original snapshot).
            foreach (var name in current.Keys)
            {
                if (!snapshot.OriginalValues.ContainsKey(name))
                {
                    _registry.DeleteValue(snapshot.KeyPath, name);
                    changes.Add($"deleted '{name}'");
                }
            }

            // Restore values that existed originally (restores both unchanged and modified ones).
            foreach (var (name, originalValue) in snapshot.OriginalValues)
            {
                _registry.SetStringValue(snapshot.KeyPath, name, originalValue);
                changes.Add($"restored '{name}'");
            }

            if (changes.Count > 0)
                _logger.Info($"Registry restored ({changes.Count} change(s)): {string.Join("; ", changes)}.");
            else
                _logger.Info("Registry revert: key was already at original state, no changes needed.");

            return true;
        }
        catch (System.Exception ex)
        {
            _logger.Error($"Failed to restore registry snapshot for '{snapshot.KeyPath}'.", ex);
            return false;
        }
    }

    private static bool PathsEqual(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) && string.IsNullOrWhiteSpace(right))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(left.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                Path.GetFullPath(right.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}
