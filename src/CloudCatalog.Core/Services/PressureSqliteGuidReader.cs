using System.Text;
using System.Text.RegularExpressions;
using CloudCatalog.Core.Abstractions;

namespace CloudCatalog.Core.Services;

/// <summary>
/// Reads pressure catalog metadata from a Civil 3D <c>.sqlite</c> catalog database
/// without a third-party SQLite dependency.
/// </summary>
public sealed partial class PressureSqliteGuidReader
{
    private static readonly byte[] SqliteMagic = "SQLite format 3\0"u8.ToArray();
    private static readonly byte[] CatalogIdMarker = "CATALOG_ID"u8.ToArray();
    private static readonly byte[] CatalogUnitMarker = "CATALOG_UNIT"u8.ToArray();
    private static readonly byte[] ImperialMarker = "IMPERIAL"u8.ToArray();
    private static readonly byte[] MetricMarker = "METRIC"u8.ToArray();

    private readonly ISyncLogger _logger;

    public PressureSqliteGuidReader(ISyncLogger logger)
    {
        _logger = logger;
    }

    public bool TryReadCatalogMetadata(
        string sqlitePath,
        out string? catalogGuid,
        out string? catalogUnit)
    {
        catalogGuid = null;
        catalogUnit = null;

        if (string.IsNullOrWhiteSpace(sqlitePath) || !File.Exists(sqlitePath))
        {
            return false;
        }

        try
        {
            var content = ReadFileBytes(sqlitePath);
            if (!HasSqliteHeader(content))
            {
                _logger.Warn($"File is not a valid SQLite database: {sqlitePath}");
                return false;
            }

            catalogGuid = TryReadCatalogId(content);
            catalogUnit = TryReadCatalogUnit(content);

            if (string.IsNullOrWhiteSpace(catalogGuid))
            {
                _logger.Warn($"SQLite catalog missing CATALOG_ID in TB_INFO: {sqlitePath}");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to read pressure catalog metadata from '{sqlitePath}': {ex.Message}");
            return false;
        }
    }

    private static byte[] ReadFileBytes(string sqlitePath)
    {
        // Civil 3D keeps catalog databases open while a drawing is active.
        // Shared read access still allows metadata extraction without closing the drawing.
        using var stream = new FileStream(
            sqlitePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);

        var content = new byte[stream.Length];
        var offset = 0;
        while (offset < content.Length)
        {
            var read = stream.Read(content, offset, content.Length - offset);
            if (read == 0)
            {
                break;
            }

            offset += read;
        }

        return content;
    }

    private static bool HasSqliteHeader(ReadOnlySpan<byte> content)
    {
        return content.Length >= SqliteMagic.Length
            && content[..SqliteMagic.Length].SequenceEqual(SqliteMagic);
    }

    private static string? TryReadCatalogId(ReadOnlySpan<byte> content)
    {
        var markerIndex = content.IndexOf(CatalogIdMarker);
        if (markerIndex < 0)
        {
            return null;
        }

        var valueStart = markerIndex + CatalogIdMarker.Length;
        var valueSlice = content[valueStart..];
        var match = CatalogGuidPattern().Match(Encoding.ASCII.GetString(valueSlice[..Math.Min(64, valueSlice.Length)]));
        return match.Success ? match.Value : null;
    }

    private static string? TryReadCatalogUnit(ReadOnlySpan<byte> content)
    {
        var markerIndex = content.IndexOf(CatalogUnitMarker);
        if (markerIndex < 0)
        {
            return null;
        }

        var valueStart = markerIndex + CatalogUnitMarker.Length;
        var valueSlice = content[valueStart..];

        if (valueSlice.Length >= ImperialMarker.Length
            && valueSlice[..ImperialMarker.Length].SequenceEqual(ImperialMarker))
        {
            return "IMPERIAL";
        }

        if (valueSlice.Length >= MetricMarker.Length
            && valueSlice[..MetricMarker.Length].SequenceEqual(MetricMarker))
        {
            return "METRIC";
        }

        return null;
    }

    [GeneratedRegex(
        @"[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}",
        RegexOptions.CultureInvariant)]
    private static partial Regex CatalogGuidPattern();
}
