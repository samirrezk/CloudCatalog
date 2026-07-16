using CloudCatalog.Core.Abstractions;
using CloudCatalog.Core.Logging;
using CloudCatalog.Core.Registry;
using CloudCatalog.Core.Services;

namespace CloudCatalog.Host;

internal static class ServiceBootstrapper
{
    private static readonly object Gate = new();
    private static bool _initialized;
    private static ISyncLogger? _logger;
    private static CloudCatalogService? _syncService;
    private static RegistryRevertManager? _revertManager;

    public static ISyncLogger Logger
    {
        get
        {
            EnsureInitialized();
            return _logger!;
        }
    }

    public static CloudCatalogService SyncService
    {
        get
        {
            EnsureInitialized();
            return _syncService!;
        }
    }

    /// <summary>
    /// Manages the pre-write registry snapshot and reverts the pipe catalog registry
    /// values when the user leaves all Forma cloud drawings.
    /// </summary>
    public static RegistryRevertManager RevertManager
    {
        get
        {
            EnsureInitialized();
            return _revertManager!;
        }
    }

    public static void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            // Create logger first with a fallback so construction failures
            // are absorbed rather than surfaced as unhandled exceptions.
            try
            {
                _logger = new FileSyncLogger();
            }
            catch
            {
                _logger = new NullSyncLogger();
            }

            var registry = new WindowsRegistryAccessor();
            var apcParser = new ApcFileParser(_logger);
            var apcGuidResolver = new ApcGuidResolver(apcParser, registry, _logger);
            var configReader = new ProjectAwareConfigReader(_logger);
            var gravityCatalogScanner = new PipeCatalogScanner(apcGuidResolver, _logger);
            var sqliteGuidReader = new PressureSqliteGuidReader(_logger);
            var sqliteGuidResolver = new PressureSqliteGuidResolver(sqliteGuidReader, registry, _logger);
            var pressureCatalogScanner = new PressureCatalogScanner(sqliteGuidResolver, _logger);
            var registryWriter = new Civil3DProfileRegistryWriter(registry, _logger);

            _syncService = new CloudCatalogService(
                configReader,
                gravityCatalogScanner,
                pressureCatalogScanner,
                registryWriter,
                _logger);

            _revertManager = new RegistryRevertManager(registryWriter, _logger);
            // Global pressure utilities folder — profile keys are registered from Plugin.cs
            // once AutoCAD system variables (CPROFILE, registry root) are available.
            _revertManager.RegisterImmutableBaseline(
                Civil3DProfileRegistryWriter.UtilitiesContentRegistryKeyPath);

            _initialized = true;
            _logger.Info("CloudCatalog services initialized.");
        }
    }
}
