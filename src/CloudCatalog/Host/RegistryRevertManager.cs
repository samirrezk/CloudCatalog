using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Models;
using CloudCatalog.Core.Services;

namespace CloudCatalog.Host;

/// <summary>
/// Tracks which Forma cloud drawings are currently open and manages registry snapshots
/// so that Civil 3D's gravity and pressure pipe catalog settings can be restored to their
/// original values whenever the user closes all cloud drawings or activates a
/// non-cloud drawing.
/// </summary>
internal sealed class RegistryRevertManager
{
    private readonly Civil3DProfileRegistryWriter _writer;
    private readonly ISyncLogger _logger;

    private readonly object _gate = new();

    /// <summary>Paths of cloud drawings that have been successfully synced this session.</summary>
    private readonly HashSet<string> _activeCloudDrawings =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Registry states captured before the plugin's first write, keyed by registry path.
    /// Immutable baselines are re-seeded after each revert so the next cloud drawing
    /// resets to the true pre-session values rather than a Civil 3D-polluted capture.
    /// </summary>
    private readonly Dictionary<string, RegistrySnapshot> _snapshots =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Baselines captured once at plugin init (before any drawing events) for global keys
    /// such as <c>UtilitiesContent\1.0</c> that Civil 3D may rewrite before first sync.
    /// </summary>
    private readonly Dictionary<string, RegistrySnapshot> _immutableBaselines =
        new(StringComparer.OrdinalIgnoreCase);

    public RegistryRevertManager(Civil3DProfileRegistryWriter writer, ISyncLogger logger)
    {
        _writer = writer;
        _logger = logger;
    }

    // -----------------------------------------------------------------------
    // Pre-write snapshot
    // -----------------------------------------------------------------------

    /// <summary>
    /// Captures the current registry state for a global key at plugin initialization,
    /// before Civil 3D can rewrite it when pressure drawings open. Idempotent per key.
    /// </summary>
    public void RegisterImmutableBaseline(string registryKeyPath)
    {
        if (string.IsNullOrWhiteSpace(registryKeyPath))
        {
            return;
        }

        lock (_gate)
        {
            if (_immutableBaselines.ContainsKey(registryKeyPath))
            {
                return;
            }

            var snapshot = _writer.TakeSnapshot(registryKeyPath);
            _immutableBaselines[registryKeyPath] = snapshot;
            _snapshots[registryKeyPath] = snapshot;

            _logger.Info(
                $"[Revert] Immutable baseline captured at plugin init: "
                + $"{snapshot.OriginalValues.Count} value(s) from '{snapshot.KeyPath}'.");
        }
    }

    /// <summary>
    /// Captures profile-scoped gravity and pressure pipe registry keys at plugin init,
    /// before Civil 3D can rewrite them when cloud drawings open.
    /// </summary>
    public void RegisterProfileBaselines(string productRegistryRoot, string activeProfileName)
    {
        if (string.IsNullOrWhiteSpace(productRegistryRoot)
            || string.IsNullOrWhiteSpace(activeProfileName))
        {
            _logger.Warn(
                "[Revert] Skipped profile baseline capture: product registry root or profile name unavailable.");
            return;
        }

        var gravityKeyPath = _writer.GetNetworkRegistryKeyPath(productRegistryRoot, activeProfileName);
        var pressureKeyPath = _writer.GetPressurePipesRegistryKeyPath(productRegistryRoot, activeProfileName);

        RegisterImmutableBaseline(gravityKeyPath ?? string.Empty);
        RegisterImmutableBaseline(pressureKeyPath ?? string.Empty);
    }

    /// <summary>
    /// Captures the current registry state for <paramref name="registryKeyPath"/> before
    /// any write. Idempotent per key within the same cloud session. Keys with an
    /// immutable baseline always use the init-time capture instead of re-reading.
    /// </summary>
    public void EnsureSnapshotTaken(string registryKeyPath)
    {
        if (string.IsNullOrWhiteSpace(registryKeyPath))
        {
            return;
        }

        lock (_gate)
        {
            if (_snapshots.ContainsKey(registryKeyPath))
            {
                return;
            }

            if (_immutableBaselines.TryGetValue(registryKeyPath, out var baseline))
            {
                _snapshots[registryKeyPath] = baseline;
                _logger.Info(
                    $"[Revert] Using immutable baseline for '{registryKeyPath}' "
                    + $"(captured at plugin init, not re-read from registry).");
                return;
            }

            var snapshot = _writer.TakeSnapshot(registryKeyPath);
            _snapshots[registryKeyPath] = snapshot;

            _logger.Info(
                $"[Revert] Snapshot captured: {snapshot.OriginalValues.Count} value(s) "
                + $"from '{snapshot.KeyPath}' — will be restored when no Forma drawings remain active.");
        }
    }

    /// <summary>
    /// Restores every snapshotted registry key back to its captured original values
    /// without ending the cloud session.  Used before each apply so stale catalog paths
    /// from a prior Forma drawing do not persist when switching projects.
    /// </summary>
    public void ResetTrackedKeysToSnapshot()
    {
        lock (_gate)
        {
            foreach (var snapshot in _snapshots.Values)
            {
                _writer.RestoreSnapshot(snapshot);
            }
        }
    }

    /// <summary>
    /// Captures snapshots for every registry key that will be modified.
    /// </summary>
    public void EnsureSnapshotsTaken(IEnumerable<string?> registryKeyPaths)
    {
        foreach (var keyPath in registryKeyPaths)
        {
            EnsureSnapshotTaken(keyPath ?? string.Empty);
        }
    }

    // -----------------------------------------------------------------------
    // Cloud drawing tracking
    // -----------------------------------------------------------------------

    /// <summary>
    /// Registers <paramref name="drawingPath"/> as an active Forma cloud drawing after a
    /// successful sync.
    /// </summary>
    public void RecordCloudDrawing(string drawingPath)
    {
        lock (_gate)
        {
            _activeCloudDrawings.Add(drawingPath);
        }
    }

    // -----------------------------------------------------------------------
    // Revert triggers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Called from <c>DocumentToBeDestroyed</c>.
    /// Reverts the registry if the destroyed drawing was the last tracked cloud drawing.
    /// </summary>
    /// <returns><c>true</c> if a revert was performed.</returns>
    public bool OnDrawingClosing(string drawingPath)
    {
        lock (_gate)
        {
            bool wasCloud = _activeCloudDrawings.Remove(drawingPath);

            if (wasCloud && _activeCloudDrawings.Count == 0 && _snapshots.Count > 0)
            {
                return PerformRevert("last cloud drawing closed");
            }
        }

        return false;
    }

    /// <summary>
    /// Called from <c>DocumentActivated</c> when the newly active document is not in a
    /// Forma Desktop Connector workspace (including the Start tab / no document).
    /// </summary>
    /// <returns><c>true</c> if a revert was performed.</returns>
    public bool OnNonCloudDocumentActivated()
    {
        lock (_gate)
        {
            if (_snapshots.Count > 0)
            {
                return PerformRevert("non-Forma drawing activated");
            }
        }

        return false;
    }

    /// <summary>
    /// Forces an immediate revert unconditionally.
    /// Intended for use during application shutdown (BeginQuit).
    /// </summary>
    /// <returns><c>true</c> if a revert was performed.</returns>
    public bool RevertNow()
    {
        lock (_gate)
        {
            _activeCloudDrawings.Clear();

            if (_snapshots.Count > 0)
            {
                return PerformRevert("application shutdown");
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> when at least one Forma drawing is still tracked as active.
    /// </summary>
    public bool HasActiveCloudDrawings()
    {
        lock (_gate)
        {
            return _activeCloudDrawings.Count > 0;
        }
    }

    /// <summary>
    /// Re-applies immutable baselines when Civil 3D rewrites registry keys after a revert.
    /// Covers global keys (UtilitiesContent) and profile keys (AeccPressurePipes*, AeccUiNetwork*).
    /// Only runs while no Forma drawings are tracked as active.
    /// </summary>
    /// <returns><c>true</c> if at least one baseline was enforced.</returns>
    public bool EnforceImmutableBaselines()
    {
        lock (_gate)
        {
            if (_activeCloudDrawings.Count > 0 || _immutableBaselines.Count == 0)
            {
                return false;
            }

            var enforced = false;
            foreach (var baseline in _immutableBaselines.Values)
            {
                if (!_writer.RegistryDiffersFromSnapshot(baseline))
                {
                    continue;
                }

                if (_writer.RestoreSnapshot(baseline))
                {
                    enforced = true;
                    _logger.Info(
                        $"[Revert] Re-enforced immutable baseline on '{baseline.KeyPath}' "
                        + "after Civil 3D overwrote registry values.");
                }
            }

            return enforced;
        }
    }

    /// <summary>
    /// Clears all in-memory state without touching the registry.
    /// </summary>
    public void Discard()
    {
        lock (_gate)
        {
            _snapshots.Clear();
            _immutableBaselines.Clear();
            _activeCloudDrawings.Clear();
        }
    }

    // -----------------------------------------------------------------------
    // Core revert — must be called while _gate is held
    // -----------------------------------------------------------------------

    private bool PerformRevert(string trigger)
    {
        if (_snapshots.Count == 0)
        {
            return false;
        }

        var snapshots = _snapshots.Values.ToList();

        var allSucceeded = true;
        foreach (var snapshot in snapshots)
        {
            var success = _writer.RestoreSnapshot(snapshot);
            allSucceeded &= success;

            if (success)
            {
                _logger.Info(
                    $"[Revert] Registry restored to original state on '{snapshot.KeyPath}'. "
                    + $"Trigger: {trigger}.");
            }
            else
            {
                _logger.Warn(
                    $"[Revert] Failed to fully restore registry for '{snapshot.KeyPath}'. "
                    + $"Trigger: {trigger}. Check log for details.");
            }
        }

        _snapshots.Clear();
        ReseedImmutableBaselines();

        return allSucceeded;
    }

    private void ReseedImmutableBaselines()
    {
        foreach (var baseline in _immutableBaselines.Values)
        {
            _snapshots[baseline.KeyPath] = baseline;
        }
    }
}
