using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using CloudCatalog.Core.Models;
using CloudCatalog.Core.Services;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace CloudCatalog.Host;

internal sealed class DocumentSyncScheduler : IDisposable
{
    private readonly Dictionary<string, PendingSyncRequest> _pending =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private bool _idleSubscribed;
    private bool _eventsSubscribed;
    private int _remainingBaselineEnforcementTicks;

    // -----------------------------------------------------------------------
    // Subscribe / unsubscribe
    // -----------------------------------------------------------------------

    public void Subscribe()
    {
        if (_eventsSubscribed)
        {
            return;
        }

        try
        {
            var docs = AcApp.DocumentManager;
            docs.DocumentCreated += OnDocumentCreated;
            docs.DocumentActivated += OnDocumentActivated;
            docs.DocumentToBeDestroyed += OnDocumentToBeDestroyed;
            AcApp.BeginQuit += OnBeginQuit;
            _eventsSubscribed = true;
        }
        catch (Exception ex)
        {
            ServiceBootstrapper.Logger.Error("Failed to subscribe to document events.", ex);
        }

        // Do NOT call ScheduleActiveDocumentIfEligible here.
        // Initialize() (and therefore Subscribe) runs from the first Idle pulse, so any
        // drawing that was already open will immediately fire DocumentActivated afterward.
        // Calling ScheduleActiveDocumentIfEligible introduced an extra pending request
        // before event subscriptions fully settled, which contributed to the crash.
    }

    public void Unsubscribe()
    {
        if (!_eventsSubscribed)
        {
            return;
        }

        try
        {
            var docs = AcApp.DocumentManager;
            docs.DocumentCreated -= OnDocumentCreated;
            docs.DocumentActivated -= OnDocumentActivated;
            docs.DocumentToBeDestroyed -= OnDocumentToBeDestroyed;
            AcApp.BeginQuit -= OnBeginQuit;
        }
        catch
        {
            // Host may already be in teardown.
        }
        finally
        {
            _eventsSubscribed = false;
            UnsubscribeIdle();
            lock (_gate)
            {
                _pending.Clear();
            }
        }
    }

    // -----------------------------------------------------------------------
    // Application-level events
    // -----------------------------------------------------------------------

    private void OnBeginQuit(object sender, EventArgs e)
    {
        lock (_gate)
        {
            _pending.Clear();
        }

        UnsubscribeIdle();

        // Revert on quit so Forma paths do not persist in the registry after Civil 3D closes.
        // If the plugin is later unloaded, original settings remain intact.
        try
        {
            if (ServiceBootstrapper.RevertManager.RevertNow())
            {
                ServiceBootstrapper.Logger.Info(
                    "[Revert] Registry restored to original pipe catalog state on application exit.");
            }
        }
        catch
        {
            // Shutdown path — never propagate.
        }
    }

    // -----------------------------------------------------------------------
    // Document lifecycle events
    // NOTE: e.Document CAN be null in Civil 3D 2026+ during Start tab transitions.
    //       Every handler must guard before touching the document reference.
    // -----------------------------------------------------------------------

    private void OnDocumentCreated(object sender, DocumentCollectionEventArgs e)
    {
        if (e?.Document == null)
        {
            return;
        }

        // RequestSync returns early for non-cloud drawings. Revert is handled on
        // DocumentActivated so a new drawing does not trigger duplicate messages.
        try { RequestSync(e.Document, "document-created"); }
        catch (Exception ex)
        {
            ServiceBootstrapper.Logger.Error("RequestSync threw unexpectedly.", ex);
        }
    }

    private void OnDocumentActivated(object sender, DocumentCollectionEventArgs e)
    {
        // DocumentActivated fires with e.Document == null when the Start tab
        // becomes active and no drawing is open.  Treat this as a non-cloud context
        // so that any Forma registry settings are reverted.
        if (e?.Document == null)
        {
            if (ServiceBootstrapper.RevertManager.OnNonCloudDocumentActivated()
                && !ServiceBootstrapper.RevertManager.HasActiveCloudDrawings())
            {
                ScheduleBaselineEnforcement();
            }

            return;
        }

        try { RequestSync(e.Document, "document-event"); }
        catch (Exception ex)
        {
            ServiceBootstrapper.Logger.Error("RequestSync threw unexpectedly.", ex);
        }

        // Determine whether the document that just fired the event is in a Forma workspace.
        // This covers ALL cases that should revert the registry:
        //   • User switches to a local / non-cloud drawing (DocumentActivated)
        //   • User creates a new drawing from template (DocumentCreated — unsaved, no rooted path)
        //   • User opens any non-Forma drawing from disk (DocumentCreated / DocumentActivated)
        var path = DocumentPathHelper.GetSavedDrawingPath(e.Document);
        bool isForma = path != null
            && (DesktopConnectorPathResolver.IsFormaDesktopConnectorPath(path)
                || DesktopConnectorPathResolver.IsUnderWorkspace(path));

        if (!isForma)
        {
            bool reverted = ServiceBootstrapper.RevertManager.OnNonCloudDocumentActivated();
            if (reverted)
            {
                try
                {
                    e.Document.Editor.WriteMessage(
                        "\nPipe and Pressure Catalog settings restored.\n");
                }
                catch
                {
                    // Editor may be unavailable during document creation / transitions.
                }

                if (!ServiceBootstrapper.RevertManager.HasActiveCloudDrawings())
                {
                    ScheduleBaselineEnforcement();
                }
            }
        }
    }

    private void OnDocumentToBeDestroyed(object sender, DocumentCollectionEventArgs e)
    {
        if (e?.Document == null)
        {
            return;
        }

        var key = GetRequestKey(e.Document);
        if (key != null)
        {
            lock (_gate)
            {
                _pending.Remove(key);
                if (_pending.Count == 0)
                {
                    UnsubscribeIdle();
                }
            }
        }

        // Notify the revert manager.  If this was the last tracked cloud drawing,
        // the registry will be reverted immediately — before DocumentActivated fires
        // for whatever comes next (covers cases where no subsequent activation occurs).
        var drawingPath = DocumentPathHelper.GetSavedDrawingPath(e.Document);
        if (drawingPath != null)
        {
            bool reverted = ServiceBootstrapper.RevertManager.OnDrawingClosing(drawingPath);
            if (reverted)
            {
                ServiceBootstrapper.Logger.Info(
                    $"[Revert] Registry restored after cloud drawing closed: '{drawingPath}'.");

                if (!ServiceBootstrapper.RevertManager.HasActiveCloudDrawings())
                {
                    ScheduleBaselineEnforcement();
                }
            }
        }
    }

    // -----------------------------------------------------------------------
    // Public sync request entry point
    // -----------------------------------------------------------------------

    public void RequestSync(Document? document, string reason)
    {
        // IsManagedDocument accepts null safely.
        if (!DocumentPathHelper.IsManagedDocument(document))
        {
            return;
        }

        var drawingPath = DocumentPathHelper.GetSavedDrawingPath(document);
        if (drawingPath == null)
        {
            return;
        }

        if (!DesktopConnectorPathResolver.IsFormaDesktopConnectorPath(drawingPath)
            && !DesktopConnectorPathResolver.IsUnderWorkspace(drawingPath))
        {
            return;
        }

        var key = GetRequestKey(document!) ?? drawingPath;
        lock (_gate)
        {
            _pending[key] = new PendingSyncRequest
            {
                Document = document!,
                DrawingPath = drawingPath,
                Attempt = 0,
                NextAttemptUtc = DateTimeOffset.UtcNow,
                Reason = reason
            };
        }

        ServiceBootstrapper.Logger.Info(
            $"Queued automatic pipe catalog sync for '{drawingPath}' ({reason}).");

        EnsureIdleHandler();
    }

    // -----------------------------------------------------------------------
    // Idle queue
    // -----------------------------------------------------------------------

    private void EnsureIdleHandler()
    {
        if (_idleSubscribed)
        {
            return;
        }

        AcApp.Idle += OnApplicationIdle;
        _idleSubscribed = true;
    }

    private void UnsubscribeIdle()
    {
        if (!_idleSubscribed)
        {
            return;
        }

        AcApp.Idle -= OnApplicationIdle;
        _idleSubscribed = false;
    }

    private void OnApplicationIdle(object? sender, EventArgs e)
    {
        if (_remainingBaselineEnforcementTicks > 0 && DocumentPathHelper.IsCommandIdle())
        {
            _remainingBaselineEnforcementTicks--;
            ServiceBootstrapper.RevertManager.EnforceImmutableBaselines();
        }

        List<PendingSyncRequest> dueRequests;
        lock (_gate)
        {
            if (_pending.Count == 0)
            {
                if (_remainingBaselineEnforcementTicks == 0)
                {
                    UnsubscribeIdle();
                }

                return;
            }

            var now = DateTimeOffset.UtcNow;
            dueRequests = _pending.Values
                .Where(request => request.NextAttemptUtc <= now)
                .ToList();
        }

        if (dueRequests.Count == 0)
        {
            return;
        }

        // Skip when a command is active. Also safe on the Start tab
        // (no active document = no command = IsCommandIdle returns true),
        // but ProcessRequest will skip non-active documents anyway.
        if (!DocumentPathHelper.IsCommandIdle())
        {
            return;
        }

        foreach (var request in dueRequests)
        {
            ProcessRequest(request);
        }

        lock (_gate)
        {
            if (_pending.Count == 0 && _remainingBaselineEnforcementTicks == 0)
            {
                UnsubscribeIdle();
            }
        }
    }

    private void ScheduleBaselineEnforcement()
    {
        _remainingBaselineEnforcementTicks = 5;
        EnsureIdleHandler();
        ServiceBootstrapper.Logger.Info(
            "[Revert] Scheduled deferred session baseline enforcement "
            + "(UtilitiesContent, AeccPressurePipes*, AeccUiNetwork*) "
            + "to counter Civil 3D post-activation registry writes.");
    }

    // -----------------------------------------------------------------------
    // Per-request processing
    // -----------------------------------------------------------------------

    private void ProcessRequest(PendingSyncRequest request)
    {
        var key = GetRequestKey(request.Document) ?? request.DrawingPath;

        if (!DocumentPathHelper.IsManagedDocument(request.Document))
        {
            RemoveRequest(key);
            return;
        }

        // Only run when this drawing is the currently active MDI document.
        // Prevents touching a non-active document (e.g. while on Start tab).
        if (!DocumentPathHelper.IsActiveDocument(request.Document))
        {
            return;
        }

        var drawingPath = DocumentPathHelper.GetSavedDrawingPath(request.Document)
            ?? request.DrawingPath;

        if (!DocumentPathHelper.IsSavedDrawingPath(drawingPath))
        {
            ScheduleRetry(key, request, drawingPath,
                shouldRetry: true, "Drawing path not ready yet.");
            return;
        }

        try
        {
            var result = SyncDocument(request.Document, drawingPath);
            if (result != null)
            {
                RemoveRequest(key);
                return;
            }

            short projectAware = Convert.ToInt16(AcApp.GetSystemVariable("PROJECTAWARE"));
            var analysis = ServiceBootstrapper.SyncService.Analyze(
                drawingPath,
                projectAware == 1,
                HostApplicationServices.Current.UserRegistryProductRootKey,
                Convert.ToString(AcApp.GetSystemVariable("CPROFILE")) ?? string.Empty);

            ScheduleRetry(
                key,
                request with { DrawingPath = drawingPath, Attempt = request.Attempt + 1 },
                drawingPath,
                analysis.ShouldRetry,
                analysis.Reason);
        }
        catch (Exception ex)
        {
            ServiceBootstrapper.Logger.Error(
                $"Automatic sync failed for '{drawingPath}' on attempt {request.Attempt + 1}.", ex);
            ScheduleRetry(key, request, drawingPath, shouldRetry: true, ex.Message);
        }
    }

    private void ScheduleRetry(
        string key,
        PendingSyncRequest request,
        string drawingPath,
        bool shouldRetry,
        string reason)
    {
        if (!shouldRetry || request.Attempt + 1 >= SyncRetryPolicy.RetryDelays.Length)
        {
            ServiceBootstrapper.Logger.Info(
                $"Automatic sync stopped for '{drawingPath}' after {request.Attempt + 1} attempt(s): {reason}");
            RemoveRequest(key);
            return;
        }

        var nextAttempt = request.Attempt + 1;
        var delay = SyncRetryPolicy.GetDelayForAttempt(nextAttempt);

        lock (_gate)
        {
            _pending[key] = request with
            {
                Attempt = nextAttempt,
                DrawingPath = drawingPath,
                NextAttemptUtc = DateTimeOffset.UtcNow.Add(delay)
            };
        }

        ServiceBootstrapper.Logger.Info(
            $"Automatic sync retry {nextAttempt} for '{drawingPath}' in {delay.TotalSeconds:0}s: {reason}");
        EnsureIdleHandler();
    }

    private void RemoveRequest(string key)
    {
        lock (_gate)
        {
            _pending.Remove(key);
        }
    }

    // -----------------------------------------------------------------------
    // Core sync — safe to call directly from commands
    // -----------------------------------------------------------------------

    internal static PipeCatalogSyncResult? SyncDocument(Document? document, string? drawingPath = null)
    {
        if (!DocumentPathHelper.IsManagedDocument(document)
            || !DocumentPathHelper.IsActiveDocument(document))
        {
            return null;
        }

        drawingPath ??= DocumentPathHelper.GetSavedDrawingPath(document);
        // Null check placed first so the compiler narrows drawingPath to non-null.
        if (drawingPath is null || !DocumentPathHelper.IsSavedDrawingPath(drawingPath))
        {
            return null;
        }

        short projectAware;
        string profile;
        string registryRoot;

        try
        {
            projectAware = Convert.ToInt16(AcApp.GetSystemVariable("PROJECTAWARE"));
            profile = Convert.ToString(AcApp.GetSystemVariable("CPROFILE")) ?? string.Empty;
            registryRoot = HostApplicationServices.Current.UserRegistryProductRootKey;
        }
        catch (Exception ex)
        {
            ServiceBootstrapper.Logger.Error("Unable to read AutoCAD system variables.", ex);
            return null;
        }

        // Step 1 — Analyze without writing so we can capture the registry key path
        //          before any modification takes place.
        var analysis = ServiceBootstrapper.SyncService.Analyze(
            drawingPath, projectAware == 1, registryRoot, profile);

        if (!analysis.CanSync || analysis.SyncResult == null)
        {
            if (!analysis.ShouldRetry)
            {
                ServiceBootstrapper.Logger.Info(analysis.Reason);
            }

            return null;
        }

        // Step 2 — Capture the current registry state before the first write.
        ServiceBootstrapper.RevertManager.EnsureSnapshotsTaken(
        [
            analysis.SyncResult.GravityRegistryKeyPath,
            analysis.SyncResult.PressureRegistryKeyPath,
            Civil3DProfileRegistryWriter.UtilitiesContentRegistryKeyPath
        ]);

        // Step 3 — Reset any previously applied Forma paths back to the captured
        //          originals before writing the active drawing's catalogs.
        ServiceBootstrapper.RevertManager.ResetTrackedKeysToSnapshot();

        // Step 4 — Write the Forma catalog values to the registry.
        var result = ServiceBootstrapper.SyncService.Apply(analysis.SyncResult, writeRegistry: true);

        // Step 5 — Register this drawing so the revert manager knows a cloud drawing is active.
        ServiceBootstrapper.RevertManager.RecordCloudDrawing(drawingPath);

        // Show a clean, concise status line on the command line only when the registry was
        // actually updated. Detailed change information goes to the log file only.
        if (result.RegistryChanged)
        {
            try
            {
                document!.Editor.WriteMessage(
                    $"\nCloud Catalog set from Autodesk Project: {result.ProjectName}\n");
            }
            catch
            {
                // Editor may be unavailable during document transitions.
            }
        }

        if (result.PressureCatalogGuidRepathed)
        {
            try
            {
                document!.Editor.WriteMessage(
                    $"\n{Civil3DProfileRegistryWriter.PressureCatalogGuidRepathedCommandLineMessage}\n");
            }
            catch
            {
                // Editor may be unavailable during document transitions.
            }
        }

        return result;
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static string? GetRequestKey(Document? document)
    {
        if (document == null)
        {
            return null;
        }

        try
        {
            return document.IsDisposed ? null : document.GetHashCode().ToString();
        }
        catch
        {
            return null;
        }
    }

    public void Dispose() => Unsubscribe();

    // -----------------------------------------------------------------------
    // Request model
    // -----------------------------------------------------------------------

    private sealed record PendingSyncRequest
    {
        public required Document Document { get; init; }
        public required string DrawingPath { get; init; }
        public required int Attempt { get; init; }
        public required DateTimeOffset NextAttemptUtc { get; init; }
        public required string Reason { get; init; }
    }
}
