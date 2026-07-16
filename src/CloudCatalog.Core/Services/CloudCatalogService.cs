using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Models;

namespace CloudCatalog.Core.Services;

public sealed class CloudCatalogService
{
    private readonly ProjectAwareConfigReader _configReader;
    private readonly PipeCatalogScanner _gravityCatalogScanner;
    private readonly PressureCatalogScanner _pressureCatalogScanner;
    private readonly Civil3DProfileRegistryWriter _registryWriter;
    private readonly ISyncLogger _logger;

    public CloudCatalogService(
        ProjectAwareConfigReader configReader,
        PipeCatalogScanner gravityCatalogScanner,
        PressureCatalogScanner pressureCatalogScanner,
        Civil3DProfileRegistryWriter registryWriter,
        ISyncLogger logger)
    {
        _configReader = configReader;
        _gravityCatalogScanner = gravityCatalogScanner;
        _pressureCatalogScanner = pressureCatalogScanner;
        _registryWriter = registryWriter;
        _logger = logger;
    }

    public SyncAnalysisResult Analyze(
        string drawingPath,
        bool projectAware,
        string productRegistryRoot,
        string activeProfileName)
    {
        if (!DesktopConnectorPathResolver.IsFormaDesktopConnectorPath(drawingPath)
            && !DesktopConnectorPathResolver.IsUnderWorkspace(drawingPath))
        {
            return new SyncAnalysisResult
            {
                CanSync = false,
                ShouldRetry = false,
                Reason = "The current drawing is not saved in an Autodesk Forma project folder."
            };
        }

        if (!projectAware)
        {
            return new SyncAnalysisResult
            {
                CanSync = false,
                ShouldRetry = true,
                Reason = "Please Set up the Autodesk Forma project with Connected Support Files (Project Aware) settings."
            };
        }

        var projectRoot = ProjectAwareDetector.FindProjectRoot(drawingPath);
        if (projectRoot == null)
        {
            return new SyncAnalysisResult
            {
                CanSync = false,
                ShouldRetry = true,
                Reason = "The Project settings are not synchronized to this computer."
            };
        }

        var supportFolder = Path.Combine(projectRoot, ProjectAwareDetector.SupportFolderName);

        var configFilePath = ProjectAwareConfigReader.GetConfigFilePath(supportFolder);
        if (configFilePath == null)
        {
            return new SyncAnalysisResult
            {
                CanSync = false,
                ShouldRetry = true,
                Reason = "The Project settings are not synchronized to this computer."
            };
        }

        var gravityRegistryKeyPath = _registryWriter.GetNetworkRegistryKeyPath(
            productRegistryRoot,
            activeProfileName);

        var pressureRegistryKeyPath = _registryWriter.GetPressurePipesRegistryKeyPath(
            productRegistryRoot,
            activeProfileName);

        var supportFileFolders = _configReader.ReadSupportFileFolders(supportFolder, projectRoot);
        if (supportFileFolders.Count == 0)
        {
            return new SyncAnalysisResult
            {
                CanSync = false,
                ShouldRetry = true,
                Reason = "Please add Pipe or Pressure Network Catalog folder to your project Connected Support Files (Project Aware) settings."
            };
        }

        var gravityCatalog = gravityRegistryKeyPath == null
            ? null
            : _gravityCatalogScanner.Scan(projectRoot, supportFileFolders, gravityRegistryKeyPath);

        var pressureCatalog = pressureRegistryKeyPath == null
            ? null
            : _pressureCatalogScanner.Scan(projectRoot, supportFileFolders, pressureRegistryKeyPath);

        if (gravityCatalog == null && pressureCatalog == null)
        {
            if (PressureCatalogScanner.ContainsCatalogFolder(supportFileFolders)
                && pressureRegistryKeyPath == null)
            {
                return new SyncAnalysisResult
                {
                    CanSync = false,
                    ShouldRetry = false,
                    Reason = "Unable to locate AeccPressurePipes* registry keys for the active Civil 3D profile."
                };
            }

            if (gravityRegistryKeyPath == null && pressureRegistryKeyPath == null)
            {
                return new SyncAnalysisResult
                {
                    CanSync = false,
                    ShouldRetry = false,
                    Reason = "Unable to locate AeccUiNetwork* or AeccPressurePipes* registry keys for the active Civil 3D profile."
                };
            }

            return new SyncAnalysisResult
            {
                CanSync = false,
                ShouldRetry = true,
                Reason = "Please add Pipe or Pressure Network Catalog folder to your project Connected Support Files (Project Aware) settings."
            };
        }

        return new SyncAnalysisResult
        {
            CanSync = true,
            ShouldRetry = false,
            SyncResult = new PipeCatalogSyncResult
            {
                DrawingPath = drawingPath,
                ProjectRootPath = projectRoot,
                SupportFolderPath = supportFolder,
                ConfigFilePath = configFilePath,
                GravityCatalog = gravityCatalog,
                GravityRegistryKeyPath = gravityRegistryKeyPath,
                PressureCatalog = pressureCatalog,
                PressureRegistryKeyPath = pressureRegistryKeyPath
            }
        };
    }

    public PipeCatalogSyncResult Apply(
        PipeCatalogSyncResult analysis,
        bool writeRegistry)
    {
        if (!writeRegistry)
        {
            return analysis with
            {
                Message = "Analysis only. Registry was not modified."
            };
        }

        var messages = new List<string>();
        var changed = false;
        var pressureCatalogGuidRepathed = false;

        if (analysis.GravityCatalog != null && analysis.GravityRegistryKeyPath != null)
        {
            changed |= _registryWriter.ApplyGravityCatalogIfChanged(
                analysis.GravityRegistryKeyPath,
                analysis.GravityCatalog,
                out var gravityMessage);
            messages.Add(gravityMessage);
        }

        if (analysis.PressureCatalog != null && analysis.PressureRegistryKeyPath != null)
        {
            changed |= _registryWriter.ApplyPressureCatalogIfChanged(
                analysis.PressureRegistryKeyPath,
                analysis.PressureCatalog,
                out var pressureMessage,
                out var existingGuidRepathed);
            pressureCatalogGuidRepathed = existingGuidRepathed;
            messages.Add(pressureMessage);
        }

        if (analysis.GravityCatalog == null && analysis.PressureCatalog == null)
        {
            return analysis with
            {
                Message = "No catalog data available to apply."
            };
        }

        return analysis with
        {
            RegistryChanged = changed,
            PressureCatalogGuidRepathed = pressureCatalogGuidRepathed,
            Message = string.Join(" ", messages.Where(message => !string.IsNullOrWhiteSpace(message)))
        };
    }

    public (PipeCatalogSyncResult? Result, SyncAnalysisResult Analysis) TrySyncDocumentDetailed(
        string drawingPath,
        bool projectAware,
        string productRegistryRoot,
        string activeProfileName,
        bool writeRegistry = true)
    {
        var analysis = Analyze(drawingPath, projectAware, productRegistryRoot, activeProfileName);
        if (!analysis.CanSync || analysis.SyncResult == null)
        {
            _logger.Info(analysis.Reason);
            return (null, analysis);
        }

        _logger.Info(
            $"Syncing cloud catalogs for '{drawingPath}' from project '{analysis.SyncResult.ProjectRootPath}'.");

        return (Apply(analysis.SyncResult, writeRegistry), analysis);
    }

    public PipeCatalogSyncResult? TrySyncDocument(
        string drawingPath,
        bool projectAware,
        string productRegistryRoot,
        string activeProfileName,
        bool writeRegistry = true)
    {
        var (result, _) = TrySyncDocumentDetailed(
            drawingPath,
            projectAware,
            productRegistryRoot,
            activeProfileName,
            writeRegistry);

        return result;
    }
}
