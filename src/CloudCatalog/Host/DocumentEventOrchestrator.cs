using Autodesk.AutoCAD.ApplicationServices;
using CloudCatalog.Core.Models;

namespace CloudCatalog.Host;

/// <summary>
/// Thin façade kept for backward-compatible SyncCommands call-sites.
/// Delegates all scheduling work to DocumentSyncScheduler.
/// </summary>
internal sealed class DocumentEventOrchestrator : IDisposable
{
    private readonly DocumentSyncScheduler _scheduler = new();

    public void Subscribe() => _scheduler.Subscribe();

    public void Unsubscribe() => _scheduler.Unsubscribe();

    /// <summary>Force-syncs <paramref name="document"/> immediately from a command.</summary>
    internal static PipeCatalogSyncResult? SyncDocument(Document? document)
        => DocumentSyncScheduler.SyncDocument(document);

    public void Dispose() => _scheduler.Dispose();
}
