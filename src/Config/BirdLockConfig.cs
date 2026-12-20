using BepInEx.Configuration;

namespace BirdLock.Config
{
    public sealed class BirdLockConfig
    {
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<bool> LockLandedBirds { get; }
        public ConfigEntry<bool> LockFlyingBirds { get; }
        public ConfigEntry<bool> LockCrows { get; }
        public ConfigEntry<bool> LockSeagulls { get; }
        public ConfigEntry<float> MaxLockDistance { get; }
        public ConfigEntry<bool> IncludeInTargetCycle { get; }
        public ConfigEntry<bool> RespectWeatherAndMist { get; }
        public ConfigEntry<bool> DebugLogging { get; }
        public ConfigEntry<bool> WriteDebugLogFile { get; }

        public BirdLockConfig(ConfigFile config)
        {
            Enabled = config.Bind(
                "General",
                "Enabled",
                true,
                "Enable or disable BirdLock bird lock-on support.");

            LockLandedBirds = config.Bind(
                "Birds",
                "LockLandedBirds",
                true,
                "Allow locking onto ambient birds that are currently landed on the ground.");

            LockFlyingBirds = config.Bind(
                "Birds",
                "LockFlyingBirds",
                true,
                "Allow locking onto ambient birds that are currently flying in the air.");

            LockCrows = config.Bind(
                "Birds",
                "LockCrows",
                true,
                "Allow locking onto Crows (Crow prefab).");

            LockSeagulls = config.Bind(
                "Birds",
                "LockSeagulls",
                true,
                "Allow locking onto Seagulls (Seagull prefab).");

            MaxLockDistance = config.Bind(
                "Birds",
                "MaxLockDistance",
                0f,
                new ConfigDescription(
                    "Maximum lock distance in meters for birds. Set to 0 to inherit TargetLockOn's LockRange setting.",
                    new AcceptableValueRange<float>(0f, 150f)));

            IncludeInTargetCycle = config.Bind(
                "Targeting",
                "IncludeInTargetCycle",
                true,
                "Include valid ambient birds alongside creatures when cycling targets left/right.");

            RespectWeatherAndMist = config.Bind(
                "Targeting",
                "RespectWeatherAndMist",
                true,
                "Apply TargetLockOn's fog, darkness, and Mistlands visibility limits to bird lock range.");

            DebugLogging = config.Bind(
                "Diagnostics",
                "DebugLogging",
                false,
                "Log detailed bird lock-on acquisition, drop, and ballistic solve events.");

            WriteDebugLogFile = config.Bind(
                "Diagnostics",
                "WriteDebugLogFile",
                false,
                "Also write diagnostic logs to BepInEx/config/BirdLock/BirdLock-debug.log.");
        }
    }
}
