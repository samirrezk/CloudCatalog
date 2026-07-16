using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using CloudCatalog.Core.Services;
using CloudCatalog.Host;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace CloudCatalog;

public sealed class SyncCommands
{
    /// <summary>
    /// Manually syncs the active drawing's Forma pipe catalog to the current Civil 3D
    /// profile, then regenerates the model.
    /// </summary>
    [CommandMethod("SETCLOUDCATALOG", CommandFlags.Session)]
    public static void ForceSync()
    {
        ServiceBootstrapper.EnsureInitialized();

        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            Write("\nNo active document.");
            return;
        }

        // Check 1 — drawing must be saved inside a Desktop Connector Forma workspace.
        var drawingPath = doc.Name;
        if (!DesktopConnectorPathResolver.IsFormaDesktopConnectorPath(drawingPath)
            && !DesktopConnectorPathResolver.IsUnderWorkspace(drawingPath))
        {
            Write("\nThe current drawing is not saved in an Autodesk Forma project folder.");
            return;
        }

        // Check 2 — Connected Support Files must be active (PROJECTAWARE == 1).
        short projectAware = 0;
        try { projectAware = Convert.ToInt16(AcApp.GetSystemVariable("PROJECTAWARE")); }
        catch { }

        if (projectAware != 1)
        {
            Write("\nPlease Set up the Autodesk Forma project with Connected Support Files (Project Aware) settings.");
            return;
        }

        var result = DocumentEventOrchestrator.SyncDocument(doc);
        if (result == null)
        {
            Write("\nPlease add Pipe or Pressure Network Catalog folder to your project Connected Support Files (Project Aware) settings.");
            return;
        }

        if (!result.RegistryChanged && !result.PressureCatalogGuidRepathed)
        {
            Write($"\nCloud Catalog is already up to date for Autodesk Project: {result.ProjectName}\n");
        }

        // Regenerate the model so Civil 3D reflects the updated catalog immediately.
        try
        {
            doc.SendStringToExecute("_.REGEN\n", true, false, false);
        }
        catch
        {
            // Regenerate is best-effort.
        }
    }

    /// <summary>
    /// Shows the Forma pipe catalog sync status for the active drawing.
    /// </summary>
    [CommandMethod("CHECKCLOUDCATALOG", CommandFlags.Session)]
    public static void ShowStatus()
    {
        ServiceBootstrapper.EnsureInitialized();

        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null)
        {
            Write("\nNo active document.");
            return;
        }

        // Check 1 — drawing must be saved inside a Desktop Connector Forma workspace.
        var statusDrawingPath = doc.Name;
        if (!DesktopConnectorPathResolver.IsFormaDesktopConnectorPath(statusDrawingPath)
            && !DesktopConnectorPathResolver.IsUnderWorkspace(statusDrawingPath))
        {
            Write("\nThe current drawing is not saved in an Autodesk Forma project folder.");
            return;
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
        catch (System.Exception ex)
        {
            Write($"\nUnable to read AutoCAD system variables: {ex.Message}");
            return;
        }

        var analysis = ServiceBootstrapper.SyncService.Analyze(
            doc.Name,
            projectAware == 1,
            registryRoot,
            profile);

        if (!analysis.CanSync || analysis.SyncResult == null)
        {
            Write($"\nStatus: {analysis.Reason}");
            return;
        }

        var s = analysis.SyncResult;
        Write($"\nProject: {s.ProjectName}");

        if (s.GravityCatalog != null)
        {
            Write($"\nPipes Catalog Path:       {s.GravityCatalog.CatalogRootPath}");
            Write($"\nAecc Shared Content Path: {s.GravityCatalog.SharedContentPath}");
            Write($"\nPipe Catalog:         {s.GravityCatalog.ApcFiles.Count}");

            foreach (var apc in s.GravityCatalog.ApcFiles)
            {
                var label = string.IsNullOrWhiteSpace(apc.CatalogName)
                    ? apc.FileName
                    : apc.CatalogName;
                Write($"\n  {label}  {apc.RegistryGuid}");
            }
        }
        else
        {
            Write("\nGravity catalog:      not found");
        }

        if (s.PressureCatalog != null)
        {
            Write($"\nPressure Catalog Path:  {s.PressureCatalog.CatalogRootPath}");
            Write($"\nUtilitiesContent Path:  {s.PressureCatalog.CatalogRootPath}");
            Write($"\nPressure Catalog:       {s.PressureCatalog.SqliteFiles.Count}");

            foreach (var sqlite in s.PressureCatalog.SqliteFiles)
            {
                Write($"\n  {sqlite.FileName}  {sqlite.CatalogGuid}");
            }
        }
        else
        {
            Write("\nPressure catalog:        not found");
        }
    }

    private static void Write(string message)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        doc?.Editor.WriteMessage(message);
    }
}
