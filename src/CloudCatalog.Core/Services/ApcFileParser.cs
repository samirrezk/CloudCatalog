using System.Xml.Linq;
using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Models;

namespace CloudCatalog.Core.Services;

public sealed class ApcFileParser
{
    private readonly ISyncLogger _logger;

    public ApcFileParser(ISyncLogger logger)
    {
        _logger = logger;
    }

    public bool TryParse(string apcFilePath, out ApcCatalogEntry entry)
    {
        entry = new ApcCatalogEntry { FullPath = apcFilePath };

        try
        {
            var document = XDocument.Load(apcFilePath);
            var root = document.Root;
            if (root == null)
            {
                _logger.Warn($"APC file has no root element: {apcFilePath}");
                return false;
            }

            var pxmlId = root.Attribute("id")?.Value;
            if (string.IsNullOrWhiteSpace(pxmlId))
            {
                _logger.Warn($"APC file missing pXML id attribute: {apcFilePath}");
                return false;
            }

            entry.PxmlId = pxmlId.Trim();
            entry.CatalogName = root.Attribute("name")?.Value?.Trim();
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to parse APC XML '{apcFilePath}': {ex.Message}");
            return false;
        }
    }
}
