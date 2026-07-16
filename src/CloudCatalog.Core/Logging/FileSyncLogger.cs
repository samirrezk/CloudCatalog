using CloudCatalog.Core.Abstractions;

namespace CloudCatalog.Core.Logging;

public sealed class FileSyncLogger : ISyncLogger, IDisposable
{
    private readonly object _gate = new();
    private readonly StreamWriter _writer;

    public FileSyncLogger(string? logDirectory = null)
    {
        var directory = logDirectory
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CloudCatalog");

        Directory.CreateDirectory(directory);
        var logPath = Path.Combine(directory, "sync.log");
        _writer = new StreamWriter(new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            AutoFlush = true
        };
    }

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        Write("ERROR", message);
        if (exception != null)
        {
            Write("ERROR", exception.ToString());
        }
    }

    private void Write(string level, string message)
    {
        lock (_gate)
        {
            _writer.WriteLine($"{DateTimeOffset.Now:O} [{level}] {message}");
        }
    }

    public void Dispose() => _writer.Dispose();
}

public sealed class NullSyncLogger : ISyncLogger
{
    public void Info(string message)
    {
    }

    public void Warn(string message)
    {
    }

    public void Error(string message, Exception? exception = null)
    {
    }
}
