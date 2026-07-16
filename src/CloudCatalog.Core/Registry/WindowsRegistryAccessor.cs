using Microsoft.Win32;
using CloudCatalog.Core.Abstractions;

namespace CloudCatalog.Core.Registry;

public sealed class WindowsRegistryAccessor : IRegistryAccessor
{
    public string? GetStringValue(string keyPath, string valueName)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(valueName) as string;
    }

    public IReadOnlyDictionary<string, string> GetAllStringValues(string keyPath)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath);
        if (key == null)
        {
            return values;
        }

        foreach (var valueName in key.GetValueNames())
        {
            if (key.GetValue(valueName) is string stringValue)
            {
                values[valueName] = stringValue;
            }
        }

        return values;
    }

    public bool SetStringValue(string keyPath, string valueName, string value)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keyPath);
        if (key == null)
        {
            return false;
        }

        key.SetValue(valueName, value, RegistryValueKind.String);
        return true;
    }

    public bool KeyExists(string keyPath)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath);
        return key != null;
    }

    public string? FindSubKeyByPrefix(string parentKeyPath, string prefix)
    {
        using var parent = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(parentKeyPath);
        if (parent == null)
        {
            return null;
        }

        return parent.GetSubKeyNames()
            .FirstOrDefault(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    public bool DeleteValue(string keyPath, string valueName)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        if (key == null)
        {
            return false;
        }

        try
        {
            key.DeleteValue(valueName, throwOnMissingValue: false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
