namespace CloudCatalog.Core.Abstractions;

public interface IRegistryAccessor
{
    string? GetStringValue(string keyPath, string valueName);

    IReadOnlyDictionary<string, string> GetAllStringValues(string keyPath);

    bool SetStringValue(string keyPath, string valueName, string value);

    bool KeyExists(string keyPath);

    string? FindSubKeyByPrefix(string parentKeyPath, string prefix);

    /// <summary>Deletes a single named value from a registry key.  Returns false if the key or
    /// value does not exist (not treated as an error).</summary>
    bool DeleteValue(string keyPath, string valueName);
}

public interface ISyncLogger
{
    void Info(string message);

    void Warn(string message);

    void Error(string message, Exception? exception = null);
}
