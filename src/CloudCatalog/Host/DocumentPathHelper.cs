using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace CloudCatalog.Host;

internal static class DocumentPathHelper
{
    public static string? GetSavedDrawingPath(Document? document)
    {
        if (document == null || document.IsDisposed)
        {
            return null;
        }

        try
        {
            if (IsSavedDrawingPath(document.Name))
            {
                return document.Name;
            }

            var databasePath = document.Database?.Filename;
            if (IsSavedDrawingPath(databasePath))
            {
                return databasePath;
            }
        }
        catch
        {
            // Database or name may be unavailable during open/close transitions.
        }

        return null;
    }

    public static bool IsSavedDrawingPath(string? path)
    {
        return !string.IsNullOrWhiteSpace(path)
            && path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)
            && Path.IsPathRooted(path);
    }

    /// <summary>
    /// Returns true only when <paramref name="document"/> is a non-null, non-disposed
    /// document currently tracked by the DocumentManager.
    /// Safe to call with a null argument (returns false).
    /// </summary>
    public static bool IsManagedDocument(Document? document)
    {
        if (document == null || document.IsDisposed)
        {
            return false;
        }

        try
        {
            foreach (Document openDocument in AcApp.DocumentManager)
            {
                if (ReferenceEquals(openDocument, document))
                {
                    return true;
                }
            }
        }
        catch
        {
            // DocumentManager enumeration can throw during shutdown.
        }

        return false;
    }

    /// <summary>
    /// Returns true when <paramref name="document"/> is the current MDI active document.
    /// Safe to call with a null argument (returns false).
    /// </summary>
    public static bool IsActiveDocument(Document? document)
    {
        if (document == null || document.IsDisposed)
        {
            return false;
        }

        try
        {
            var active = AcApp.DocumentManager.MdiActiveDocument;
            return active != null && ReferenceEquals(active, document);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Returns true when no document command is currently executing.
    /// Returns true when the Start tab is visible (no active document).
    /// </summary>
    public static bool IsCommandIdle()
    {
        try
        {
            var active = AcApp.DocumentManager.MdiActiveDocument;
            return active == null || string.IsNullOrWhiteSpace(active.CommandInProgress);
        }
        catch
        {
            return false;
        }
    }
}
