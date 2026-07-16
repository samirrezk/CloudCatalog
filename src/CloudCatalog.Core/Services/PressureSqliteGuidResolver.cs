using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Models;

namespace CloudCatalog.Core.Services;

public sealed class PressureSqliteGuidResolver
{
    private static readonly Dictionary<string, string> KnownCatalogFileGuids =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Imperial_AWWA_PushOn.sqlite"] = "611746E2-B19E-4F8E-ACF7-F12491879819",
            ["Imperial_AWWA_Flanged.sqlite"] = "07D0A142-F28D-42E7-838D-51A24EDCD41B",
            ["Imperial_AWWA_Mechanical.sqlite"] = "07D0A142-F28D-42E7-838D-51A24EDCD41C",
            ["Imperial_AWWA_HDPE.sqlite"] = "389840e9-2378-4345-8127-82c86f5193fa",
            ["Imperial_AWWA_PVC.sqlite"] = "78639472-8cfe-4c40-9109-030f5fab7711",
            ["Imperial_AWWA_Steel.sqlite"] = "3E01425A-9E3C-4044-A251-60C5F90469C8",
            ["Metric_AWWA_PushOn.sqlite"] = "ADD6EA33-AED3-4EBF-B382-D99688E5BC72"
        };

    private readonly PressureSqliteGuidReader _reader;
    private readonly IRegistryAccessor _registry;
    private readonly ISyncLogger _logger;

    public PressureSqliteGuidResolver(
        PressureSqliteGuidReader reader,
        IRegistryAccessor registry,
        ISyncLogger logger)
    {
        _reader = reader;
        _registry = registry;
        _logger = logger;
    }

    public IReadOnlyList<PressureCatalogEntry> ResolveFromSqliteFiles(
        IEnumerable<string> sqliteFilePaths,
        string? pressureRegistryKeyPath)
    {
        var reverseLookup = BuildReverseLookup(pressureRegistryKeyPath);
        var filenameGuidLookup = BuildFilenameGuidLookup(pressureRegistryKeyPath);
        var entries = new List<PressureCatalogEntry>();

        foreach (var sqlitePath in sqliteFilePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var entry = new PressureCatalogEntry { FullPath = sqlitePath };

            if (_reader.TryReadCatalogMetadata(sqlitePath, out var catalogGuid, out var catalogUnit))
            {
                entry.CatalogGuid = catalogGuid;
                entry.CatalogUnit = catalogUnit;
            }
            else if (KnownCatalogFileGuids.TryGetValue(entry.FileName, out var knownGuid))
            {
                entry.CatalogGuid = knownGuid;
            }
            else if (reverseLookup.TryGetValue(sqlitePath, out var existingGuid))
            {
                entry.CatalogGuid = existingGuid;
            }
            else if (filenameGuidLookup.TryGetValue(entry.FileName, out var guidByFilename))
            {
                entry.CatalogGuid = guidByFilename;
            }
            else
            {
                _logger.Warn($"Unable to resolve GUID for pressure catalog SQLite file: {sqlitePath}");
                continue;
            }

            entries.Add(entry);
        }

        return entries;
    }

    private Dictionary<string, string> BuildReverseLookup(string? pressureRegistryKeyPath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(pressureRegistryKeyPath))
        {
            return map;
        }

        foreach (var pair in _registry.GetAllStringValues(pressureRegistryKeyPath))
        {
            if (pair.Value.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase))
            {
                map[pair.Value] = pair.Key;
            }
        }

        return map;
    }

    private Dictionary<string, string> BuildFilenameGuidLookup(string? pressureRegistryKeyPath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(pressureRegistryKeyPath))
        {
            return map;
        }

        foreach (var pair in _registry.GetAllStringValues(pressureRegistryKeyPath))
        {
            if (!pair.Value.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileName = Path.GetFileName(pair.Value);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                map[fileName] = pair.Key;
            }
        }

        return map;
    }
}
