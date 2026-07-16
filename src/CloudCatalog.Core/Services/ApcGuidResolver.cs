using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Models;

namespace CloudCatalog.Core.Services;

public sealed class ApcGuidResolver
{
    private static readonly Dictionary<string, string> KnownCatalogFileGuids =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Metric Pipes.apc"] = "F670B5B9-DA12-476d-B461-4FB5C5650A82",
            ["Metric Structures.apc"] = "F1FEBE2D-D589-4f85-BF8E-650ED06A5EA5",
            ["US Imperial Pipes.apc"] = "16C49365-B844-484b-92CE-9A8ACE681B57",
            ["US Imperial Structures.apc"] = "DCE203A2-D381-466f-A23E-08A9D9F8FDBD",
            ["Generic Drainage Catalog - Imperial.apc"] = "EBB33ACE-062C-467F-80A4-51E1F7903201",
            ["Generic Drainage Catalog - Metric.apc"] = "9DF473BA-07C4-41FE-937B-6090FBF03736",
            ["Generic Drainage with Pipe Connections - Imperial.apc"] =
                "425ef8b2-dc55-40ad-bbd8-16028441b375",
            ["Generic Drainage with Pipe Connections - Metric.apc"] =
                "21ce3e89-6a38-41a9-bc2b-3bebd88a5e63"
        };

    private readonly ApcFileParser _apcParser;
    private readonly IRegistryAccessor _registry;
    private readonly ISyncLogger _logger;

    public ApcGuidResolver(ApcFileParser apcParser, IRegistryAccessor registry, ISyncLogger logger)
    {
        _apcParser = apcParser;
        _registry = registry;
        _logger = logger;
    }

    public IReadOnlyList<ApcCatalogEntry> ResolveFromApcFiles(
        IEnumerable<string> apcFilePaths,
        string? networkRegistryKeyPath)
    {
        var reverseLookup = BuildReverseLookup(networkRegistryKeyPath);
        var entries = new List<ApcCatalogEntry>();

        foreach (var apcPath in apcFilePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!_apcParser.TryParse(apcPath, out var entry))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.PxmlId))
            {
                if (KnownCatalogFileGuids.TryGetValue(entry.FileName, out var knownGuid))
                {
                    entry.PxmlId = knownGuid;
                }
                else if (reverseLookup.TryGetValue(apcPath, out var existingGuid))
                {
                    entry.PxmlId = existingGuid;
                }
                else
                {
                    _logger.Warn($"Unable to resolve GUID for APC file: {apcPath}");
                    continue;
                }
            }

            entries.Add(entry);
        }

        return entries;
    }

    private Dictionary<string, string> BuildReverseLookup(string? networkRegistryKeyPath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(networkRegistryKeyPath))
        {
            return map;
        }

        foreach (var pair in _registry.GetAllStringValues(networkRegistryKeyPath))
        {
            if (pair.Key.Equals("SharedContentPath", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (pair.Value.EndsWith(".apc", StringComparison.OrdinalIgnoreCase))
            {
                map[pair.Value] = pair.Key;
            }
        }

        return map;
    }
}
