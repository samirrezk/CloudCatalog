using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using CloudCatalog.Host;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(CloudCatalog.Plugin))]

namespace CloudCatalog;

public sealed class Plugin : IExtensionApplication
{
    private DocumentEventOrchestrator? _orchestrator;

    public void Initialize()
    {
        // Do NOT access DocumentManager, subscribe to events, or perform I/O here.
        // Civil 3D's MDI host is not fully constructed during autoload Initialize().
        // Defer all setup to the first Application.Idle pulse, which fires on the
        // main thread once the product UI is ready.
        AcApp.Idle += OnFirstIdle;
    }

    private void OnFirstIdle(object? sender, EventArgs e)
    {
        // Unsubscribe immediately; we only want this to run once.
        AcApp.Idle -= OnFirstIdle;

        try
        {
            ServiceBootstrapper.EnsureInitialized();
            RegisterSessionBaselines();
            _orchestrator = new DocumentEventOrchestrator();
            _orchestrator.Subscribe();
            ServiceBootstrapper.Logger.Info("CloudCatalog initialized and event handlers attached.");
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"[CloudCatalog] Deferred initialization failed: {ex}");
        }
    }

    private static void RegisterSessionBaselines()
    {
        try
        {
            var registryRoot = HostApplicationServices.Current.UserRegistryProductRootKey;
            var profile = Convert.ToString(AcApp.GetSystemVariable("CPROFILE")) ?? string.Empty;
            ServiceBootstrapper.RevertManager.RegisterProfileBaselines(registryRoot, profile);
        }
        catch (System.Exception ex)
        {
            ServiceBootstrapper.Logger.Error(
                "Unable to capture profile registry baselines at plugin init.", ex);
        }
    }

    public void Terminate()
    {
        // Cancel any deferred init that hasn't fired yet.
        AcApp.Idle -= OnFirstIdle;

        try
        {
            _orchestrator?.Dispose();
            _orchestrator = null;
            ServiceBootstrapper.Logger.Info("CloudCatalog terminated.");
        }
        catch
        {
            // Swallow termination errors; host is shutting down.
        }
    }
}
