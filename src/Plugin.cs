using BepInEx;
using HarmonyLib;
using BirdLock.Config;
using BirdLock.Integration;
using BirdLock.Patches;
using BirdLock.Tracking;
using ValheimModShared;

namespace BirdLock
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency(TargetLockOnGuid, BepInDependency.DependencyFlags.HardDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "myrkforge.targetlockon.BirdLock";
        public const string PluginName = "BirdLock";
        public const string PluginVersion = "0.1.0";
        public const string TargetLockOnGuid = "vktr.targetlockon";

        private Harmony? _harmony;
        private BirdLockConfig? _config;
        private DiagnosticLogger? _logger;
        private ConfigFileReloader? _configReloader;
        private TargetLockOnBridge? _bridge;
        private BirdLockState? _birdLockState;

        private void Awake()
        {
            _config = new BirdLockConfig(Config);

            _logger = new DiagnosticLogger(
                Logger,
                modFolderName: PluginName,
                logFileName: "BirdLock-debug.log",
                debugEnabled: _config.DebugLogging,
                fileLoggingEnabled: _config.WriteDebugLogFile);

            _configReloader = new ConfigFileReloader(Config, _logger);

            _bridge = new TargetLockOnBridge(_logger);
            if (!_bridge.Initialize())
            {
                _logger.Error($"{PluginName} could not initialize TargetLockOn bridge; patches will not be applied.");
                return;
            }

            _birdLockState = new BirdLockState(_config, _bridge, _logger);

            _harmony = new Harmony(PluginGuid);
            TargetLockOnBirdPatches.Apply(_harmony, _config, _bridge, _birdLockState, _logger);

            _logger.Info($"{PluginName} v{PluginVersion} ({PluginGuid}) initialized. Enabled={_config.Enabled.Value}");
        }

        private void Update()
        {
            _configReloader?.Tick();
        }

        private void OnDestroy()
        {
            TargetLockOnBirdPatches.Unbind();

            _harmony?.UnpatchSelf();
            _harmony = null;

            _birdLockState = null;
            _bridge = null;
            _configReloader = null;

            _logger?.Info($"{PluginName} shutting down.");
            _logger?.Dispose();
            _logger = null;
        }
    }
}
