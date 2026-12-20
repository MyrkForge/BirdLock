using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using ValheimModShared;

namespace BirdLock.Integration
{
    internal sealed class TargetLockOnBridge
    {
        private readonly DiagnosticLogger _logger;

        // Types
        public Type? LockType { get; private set; }
        public Type? AimType { get; private set; }
        public Type? BallisticsType { get; private set; }
        public Type? SteerType { get; private set; }
        public Type? FacingType { get; private set; }
        public Type? FramingType { get; private set; }
        public Type? MarkerType { get; private set; }
        public Type? CrosshairLockType { get; private set; }
        public Type? TrajectoryType { get; private set; }
        public Type? SightType { get; private set; }
        public Type? ApiType { get; private set; }
        public Type? PluginType { get; private set; }
        public Type? RType { get; private set; }
        public Type? NodesType { get; private set; }
        public Type? ShotType { get; private set; }

        // Config entries from VKTR.TargetLockOn.Plugin
        private ConfigEntry<float>? _cfgLockRange;
        private ConfigEntry<float>? _cfgLockAngle;
        private ConfigEntry<float>? _cfgSwitchAngle;
        private ConfigEntry<float>? _cfgLostSightSeconds;
        private ConfigEntry<float>? _cfgDarkRangeFactor;
        private ConfigEntry<float>? _cfgMistRange;
        private ConfigEntry<bool>? _cfgRelockOnKill;
        private ConfigEntry<bool>? _cfgWeatherHidesTargets;
        private ConfigEntry<float>? _cfgCameraSpeed;
        private ConfigEntry<bool>? _cfgStrafeWhileLocked;
        private ConfigEntry<bool>? _cfgAttackTowardsTarget;
        private ConfigEntry<bool>? _cfgBallisticAim;
        private ConfigEntry<bool>? _cfgLeadMovingTargets;
        private ConfigEntry<float>? _cfgBombLockRange;
        private ConfigEntry<bool>? _cfgTrajectoryLine;
        private ConfigEntry<bool>? _cfgImpactMarker;
        private FieldInfo? _cfgLockMarkerStyleField;
        private FieldInfo? _cfgIgnoreTargetsField;

        // Cached methods / properties / fields
        private PropertyInfo? _lockTargetProp;
        private FieldInfo? _lockNodeField;
        private FieldInfo? _lockIgnoreSetField;
        private MethodInfo? _lockAllowedMethod;
        private MethodInfo? _lockTargetableMethod;
        private MethodInfo? _lockInLockRangeMethod;
        private MethodInfo? _lockBestMethod;
        private MethodInfo? _lockSetMethod;
        private MethodInfo? _lockClearMethod;
        private MethodInfo? _lockLockPressedMethod;
        private MethodInfo? _lockCycleInputMethod;
        private MethodInfo? _lockResetInputMethod;
        private MethodInfo? _lockRefreshIgnoreMethod;
        private MethodInfo? _nodesForMethod;
        private MethodInfo? _nodesPositionMethod;

        private MethodInfo? _sightMaskGetter;
        private MethodInfo? _sightFogDistanceMethod;
        private MethodInfo? _sightCheckMethod;

        private MethodInfo? _steerPitchLockedMethod;
        private MethodInfo? _aimTargetMethod;
        private MethodInfo? _aimCapMethod;
        private MethodInfo? _aimTowardMethod;

        private MethodInfo? _ballisticsIsBombMethod;
        private MethodInfo? _ballisticsBuildMethod;
        private MethodInfo? _ballisticsSolveMethod;
        private MethodInfo? _ballisticsFindAmmoMethod;
        private MethodInfo? _ballisticsJointLocalMethod;
        private MethodInfo? _ballisticsSpawnPointMethod;
        private MethodInfo? _ballisticsLaunchMethod;
        private MethodInfo? _ballisticsTraceMethod;

        private FieldInfo? _shotOriginField;
        private FieldInfo? _shotLaunchAngleField;
        private FieldInfo? _shotRadiusField;

        private MethodInfo? _markerEnsureMethod;
        private MethodInfo? _markerHideMethod;
        private MethodInfo? _markerStyleMethod;
        private FieldInfo? _markerRtField;
        private MethodInfo? _crosshairFollowMethod;
        private MethodInfo? _crosshairRestoreMethod;

        private MethodInfo? _facingBodyYawMethod;
        private MethodInfo? _trajectoryAimingMethod;
        private MethodInfo? _trajectoryHideMethod;
        private MethodInfo? _trajectoryEnsureMethod;
        private MethodInfo? _trajectoryStyleMethod;
        private MethodInfo? _trajectoryImpactMethod;
        private FieldInfo? _trajectoryPtsField;
        private FieldInfo? _trajectoryLineField;
        private FieldInfo? _trajectoryRingField;
        private FieldInfo? _trajectoryJointField;
        private FieldInfo? _trajectoryJointAtkField;

        // VKTR.TargetLockOn.R delegates
        private AccessTools.FieldRef<Player, float>? _lookPitchRef;
        private AccessTools.FieldRef<Character, Quaternion>? _lookYawRef;
        private Func<Player, bool>? _takeInputFunc;
        private AccessTools.FieldRef<Attack, Humanoid>? _attackCharacterRef;
        private AccessTools.FieldRef<Attack, ItemDrop.ItemData>? _attackWeaponRef;
        private AccessTools.FieldRef<Attack, ItemDrop.ItemData>? _attackAmmoRef;
        private AccessTools.FieldRef<Attack, float>? _attackDrawRef;

        // Valheim Hud.InRadial
        private MethodInfo? _hudInRadialMethod;

        public bool IsReady { get; private set; }

        public TargetLockOnBridge(DiagnosticLogger logger)
        {
            _logger = logger;
        }

        public bool Initialize()
        {
            LockType = AccessTools.TypeByName("VKTR.TargetLockOn.Lock");
            AimType = AccessTools.TypeByName("VKTR.TargetLockOn.Aim");
            BallisticsType = AccessTools.TypeByName("VKTR.TargetLockOn.Ballistics");
            SteerType = AccessTools.TypeByName("VKTR.TargetLockOn.Steer");
            FacingType = AccessTools.TypeByName("VKTR.TargetLockOn.Facing");
            FramingType = AccessTools.TypeByName("VKTR.TargetLockOn.Framing");
            MarkerType = AccessTools.TypeByName("VKTR.TargetLockOn.Marker");
            CrosshairLockType = AccessTools.TypeByName("VKTR.TargetLockOn.CrosshairLock");
            TrajectoryType = AccessTools.TypeByName("VKTR.TargetLockOn.Trajectory");
            SightType = AccessTools.TypeByName("VKTR.TargetLockOn.Sight");
            ApiType = AccessTools.TypeByName("VKTR.TargetLockOn.Api");
            PluginType = AccessTools.TypeByName("VKTR.TargetLockOn.Plugin");
            RType = AccessTools.TypeByName("VKTR.TargetLockOn.R");
            NodesType = AccessTools.TypeByName("VKTR.TargetLockOn.Nodes");
            ShotType = AccessTools.TypeByName("VKTR.TargetLockOn.Shot");

            if (LockType == null || PluginType == null || SteerType == null || FacingType == null)
            {
                _logger.Error("[Bridge] Required VKTR.TargetLockOn types were not found. Is VKTR/TargetLockOn installed and loaded?");
                return false;
            }

            // Config entries
            _cfgLockRange = GetStaticField<ConfigEntry<float>>(PluginType, "LockRange");
            _cfgLockAngle = GetStaticField<ConfigEntry<float>>(PluginType, "LockAngle");
            _cfgSwitchAngle = GetStaticField<ConfigEntry<float>>(PluginType, "SwitchAngle");
            _cfgLostSightSeconds = GetStaticField<ConfigEntry<float>>(PluginType, "LostSightSeconds");
            _cfgDarkRangeFactor = GetStaticField<ConfigEntry<float>>(PluginType, "DarkRangeFactor");
            _cfgMistRange = GetStaticField<ConfigEntry<float>>(PluginType, "MistRange");
            _cfgRelockOnKill = GetStaticField<ConfigEntry<bool>>(PluginType, "RelockOnKill");
            _cfgWeatherHidesTargets = GetStaticField<ConfigEntry<bool>>(PluginType, "WeatherHidesTargets");
            _cfgCameraSpeed = GetStaticField<ConfigEntry<float>>(PluginType, "CameraSpeed");
            _cfgStrafeWhileLocked = GetStaticField<ConfigEntry<bool>>(PluginType, "StrafeWhileLocked");
            _cfgAttackTowardsTarget = GetStaticField<ConfigEntry<bool>>(PluginType, "AttackTowardsTarget");
            _cfgBallisticAim = GetStaticField<ConfigEntry<bool>>(PluginType, "BallisticAim");
            _cfgLeadMovingTargets = GetStaticField<ConfigEntry<bool>>(PluginType, "LeadMovingTargets");
            _cfgBombLockRange = GetStaticField<ConfigEntry<float>>(PluginType, "BombLockRange");
            _cfgTrajectoryLine = GetStaticField<ConfigEntry<bool>>(PluginType, "TrajectoryLine");
            _cfgImpactMarker = GetStaticField<ConfigEntry<bool>>(PluginType, "ImpactMarker");
            _cfgLockMarkerStyleField = AccessTools.Field(PluginType, "LockMarkerStyle");
            _cfgIgnoreTargetsField = AccessTools.Field(PluginType, "IgnoreTargets");

            // Lock members
            _lockTargetProp = AccessTools.Property(LockType, "Target");
            _lockNodeField = AccessTools.Field(LockType, "_node");
            _lockIgnoreSetField = AccessTools.Field(LockType, "_ignore");
            _lockAllowedMethod = AccessTools.Method(LockType, "Allowed", new[] { typeof(Player) });
            _lockTargetableMethod = AccessTools.Method(LockType, "Targetable", new[] { typeof(Character), typeof(Player) });
            _lockInLockRangeMethod = AccessTools.Method(LockType, "InLockRange", new[] { typeof(Player), typeof(Character), typeof(float) });
            _lockBestMethod = AccessTools.Method(LockType, "Best");
            _lockSetMethod = AccessTools.Method(LockType, "Set", new[] { typeof(Character), typeof(int) });
            _lockClearMethod = AccessTools.Method(LockType, "Clear", new[] { typeof(string) });
            _lockLockPressedMethod = AccessTools.Method(LockType, "LockPressed", new[] { typeof(Player) });
            _lockCycleInputMethod = AccessTools.Method(LockType, "CycleInput", Type.EmptyTypes);
            _lockResetInputMethod = AccessTools.Method(LockType, "ResetInput", Type.EmptyTypes);
            _lockRefreshIgnoreMethod = AccessTools.Method(LockType, "RefreshIgnore", Type.EmptyTypes);

            if (NodesType != null)
            {
                _nodesForMethod = AccessTools.Method(NodesType, "For", new[] { typeof(Character) });
                _nodesPositionMethod = AccessTools.Method(NodesType, "Position", new[] { typeof(Character), typeof(int) });
            }

            if (SightType != null)
            {
                _sightMaskGetter = AccessTools.PropertyGetter(SightType, "Mask");
                _sightFogDistanceMethod = AccessTools.Method(SightType, "FogDistance", Type.EmptyTypes);
                _sightCheckMethod = AccessTools.Method(SightType, "Check", new[] { typeof(Character), typeof(Vector3) });
            }

            _steerPitchLockedMethod = AccessTools.Method(SteerType, "PitchLocked", new[] { typeof(Player) });

            if (AimType != null)
            {
                _aimTargetMethod = AccessTools.Method(AimType, "AimTarget", Type.EmptyTypes);
                _aimCapMethod = AccessTools.Method(AimType, "Cap", new[] { typeof(Vector3), typeof(Vector3), typeof(float) });
                _aimTowardMethod = AccessTools.Method(AimType, "Toward");
            }

            if (BallisticsType != null)
            {
                _ballisticsIsBombMethod = AccessTools.Method(BallisticsType, "IsBomb", new[] { typeof(ItemDrop.ItemData), typeof(Attack) });
                _ballisticsBuildMethod = AccessTools.Method(BallisticsType, "Build");
                _ballisticsSolveMethod = AccessTools.Method(BallisticsType, "Solve");
                _ballisticsFindAmmoMethod = AccessTools.Method(BallisticsType, "FindAmmo", new[] { typeof(Humanoid), typeof(ItemDrop.ItemData) });
                _ballisticsJointLocalMethod = AccessTools.Method(BallisticsType, "JointLocal", new[] { typeof(Humanoid), typeof(Attack) });
                _ballisticsSpawnPointMethod = AccessTools.Method(BallisticsType, "SpawnPoint", new[] { typeof(Humanoid), typeof(Attack), typeof(Quaternion), typeof(Vector3) });
                _ballisticsLaunchMethod = AccessTools.Method(BallisticsType, "Launch", new[] { typeof(Vector3), typeof(float) });
                _ballisticsTraceMethod = AccessTools.Method(BallisticsType, "Trace");
            }

            if (ShotType != null)
            {
                _shotOriginField = AccessTools.Field(ShotType, "Origin");
                _shotLaunchAngleField = AccessTools.Field(ShotType, "LaunchAngle");
                _shotRadiusField = AccessTools.Field(ShotType, "Radius");
            }

            if (MarkerType != null)
            {
                _markerEnsureMethod = AccessTools.Method(MarkerType, "Ensure", new[] { typeof(EnemyHud) });
                _markerHideMethod = AccessTools.Method(MarkerType, "Hide", Type.EmptyTypes);
                _markerStyleMethod = AccessTools.Method(MarkerType, "Style", Type.EmptyTypes);
                _markerRtField = AccessTools.Field(MarkerType, "_rt");
            }

            if (CrosshairLockType != null)
            {
                _crosshairFollowMethod = AccessTools.Method(CrosshairLockType, "Follow", new[] { typeof(Camera), typeof(Vector3) });
                _crosshairRestoreMethod = AccessTools.Method(CrosshairLockType, "Restore", Type.EmptyTypes);
            }

            _facingBodyYawMethod = AccessTools.Method(FacingType, "BodyYaw", new[] { typeof(Character) });

            if (TrajectoryType != null)
            {
                _trajectoryAimingMethod = AccessTools.Method(TrajectoryType, "Aiming");
                _trajectoryHideMethod = AccessTools.Method(TrajectoryType, "Hide", Type.EmptyTypes);
                _trajectoryEnsureMethod = AccessTools.Method(TrajectoryType, "Ensure", Type.EmptyTypes);
                _trajectoryStyleMethod = AccessTools.Method(TrajectoryType, "Style", Type.EmptyTypes);
                _trajectoryImpactMethod = AccessTools.Method(TrajectoryType, "Impact", new[] { typeof(RaycastHit), typeof(float) });
                _trajectoryPtsField = AccessTools.Field(TrajectoryType, "_pts");
                _trajectoryLineField = AccessTools.Field(TrajectoryType, "_line");
                _trajectoryRingField = AccessTools.Field(TrajectoryType, "_ring");
                _trajectoryJointField = AccessTools.Field(TrajectoryType, "_joint");
                _trajectoryJointAtkField = AccessTools.Field(TrajectoryType, "_jointAtk");
            }

            if (RType != null)
            {
                _lookPitchRef = GetStaticField<AccessTools.FieldRef<Player, float>>(RType, "LookPitch");
                _lookYawRef = GetStaticField<AccessTools.FieldRef<Character, Quaternion>>(RType, "LookYaw");
                _takeInputFunc = GetStaticField<Func<Player, bool>>(RType, "TakeInput");
                _attackCharacterRef = GetStaticField<AccessTools.FieldRef<Attack, Humanoid>>(RType, "AttackCharacter");
                _attackWeaponRef = GetStaticField<AccessTools.FieldRef<Attack, ItemDrop.ItemData>>(RType, "AttackWeapon");
                _attackAmmoRef = GetStaticField<AccessTools.FieldRef<Attack, ItemDrop.ItemData>>(RType, "AttackAmmo");
                _attackDrawRef = GetStaticField<AccessTools.FieldRef<Attack, float>>(RType, "AttackDraw");
            }

            _hudInRadialMethod = AccessTools.Method(typeof(Hud), "InRadial", Type.EmptyTypes);

            IsReady = _lockAllowedMethod != null
                && _lockLockPressedMethod != null
                && _lockCycleInputMethod != null
                && _lockSetMethod != null
                && _lockClearMethod != null;

            _logger.Info($"[Bridge] VKTR.TargetLockOn reflection bridge ready={IsReady} (Shot={(ShotType != null)}, Ballistics={(BallisticsType != null)}, Trajectory={(TrajectoryType != null)})");
            return IsReady;
        }

        // Config accessors with safe defaults
        public float LockRange => _cfgLockRange?.Value ?? 40f;
        public float LockAngle => _cfgLockAngle?.Value ?? 45f;
        public float SwitchAngle => _cfgSwitchAngle?.Value ?? 60f;
        public float LostSightSeconds => _cfgLostSightSeconds?.Value ?? 1.5f;
        public float DarkRangeFactor => _cfgDarkRangeFactor?.Value ?? 0.65f;
        public float MistRange => _cfgMistRange?.Value ?? 18f;
        public bool RelockOnKill => _cfgRelockOnKill?.Value ?? true;
        public bool WeatherHidesTargets => _cfgWeatherHidesTargets?.Value ?? true;
        public float CameraSpeed => _cfgCameraSpeed?.Value ?? 12f;
        public bool StrafeWhileLocked => _cfgStrafeWhileLocked?.Value ?? true;
        public bool AttackTowardsTarget => _cfgAttackTowardsTarget?.Value ?? true;
        public bool BallisticAim => _cfgBallisticAim?.Value ?? true;
        public bool LeadMovingTargets => _cfgLeadMovingTargets?.Value ?? true;
        public float BombLockRange => _cfgBombLockRange?.Value ?? 25f;
        public bool TrajectoryLine => _cfgTrajectoryLine?.Value ?? true;
        public bool ImpactMarker => _cfgImpactMarker?.Value ?? true;

        public int LockMarkerStyleValue
        {
            get
            {
                if (_cfgLockMarkerStyleField == null) return 1; // Ring
                object? entry = _cfgLockMarkerStyleField.GetValue(null);
                if (entry == null) return 1;
                PropertyInfo? valProp = entry.GetType().GetProperty("Value");
                object? val = valProp?.GetValue(entry);
                return val != null ? Convert.ToInt32(val) : 1;
            }
        }

        public Character? CurrentCharacterTarget => _lockTargetProp?.GetValue(null) as Character;
        public int CurrentCharacterNode => _lockNodeField != null ? (int)_lockNodeField.GetValue(null) : 0;

        public bool IsPrefabIgnoredByTargetLockOn(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;
            _lockRefreshIgnoreMethod?.Invoke(null, null);
            if (_lockIgnoreSetField?.GetValue(null) is HashSet<string> set)
            {
                return set.Contains(prefabName);
            }
            return false;
        }

        public bool LockAllowed(Player p) => _lockAllowedMethod != null && (bool)_lockAllowedMethod.Invoke(null, new object[] { p });
        public bool LockTargetable(Character c, Player p) => _lockTargetableMethod != null && (bool)_lockTargetableMethod.Invoke(null, new object[] { c, p });
        public bool LockInLockRange(Player p, Character c, float dist) => _lockInLockRangeMethod != null && (bool)_lockInLockRangeMethod.Invoke(null, new object[] { p, c, dist });
        public bool LockPressed(Player p) => _lockLockPressedMethod != null && (bool)_lockLockPressedMethod.Invoke(null, new object[] { p });
        public int CycleInput() => _lockCycleInputMethod != null ? (int)_lockCycleInputMethod.Invoke(null, null) : 0;
        public void ResetInput() => _lockResetInputMethod?.Invoke(null, null);
        public void LockSet(Character c, int node) => _lockSetMethod?.Invoke(null, new object[] { c, node });
        public void LockClear(string reason) => _lockClearMethod?.Invoke(null, new object[] { reason });

        public Character? LockBest(Player p, float angle, out int bestNode)
        {
            bestNode = 0;
            if (_lockBestMethod == null) return null;
            object?[] args = { p, angle, 0 };
            var result = _lockBestMethod.Invoke(null, args) as Character;
            bestNode = args[2] is int n ? n : 0;
            return result;
        }

        public int NodeCountFor(Character c)
        {
            if (_nodesForMethod?.Invoke(null, new object[] { c }) is Array arr)
            {
                return arr.Length;
            }
            return 1;
        }

        public Vector3 NodePosition(Character c, int index)
        {
            if (_nodesPositionMethod != null)
            {
                return (Vector3)_nodesPositionMethod.Invoke(null, new object[] { c, index });
            }
            return c.GetCenterPoint();
        }

        public int SightMask => _sightMaskGetter != null ? (int)_sightMaskGetter.Invoke(null, null) : LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
        public float SightFogDistance() => _sightFogDistanceMethod != null ? (float)_sightFogDistanceMethod.Invoke(null, null) : float.PositiveInfinity;
        public bool SightCheck(Character c, Vector3 from) => _sightCheckMethod != null && (bool)_sightCheckMethod.Invoke(null, new object[] { c, from });

        public bool TakeInput(Player p) => _takeInputFunc != null ? _takeInputFunc(p) : true;
        public bool HudInRadial() => _hudInRadialMethod != null && (bool)_hudInRadialMethod.Invoke(null, null);
        public bool SteerPitchLocked(Player p) => _steerPitchLockedMethod != null && (bool)_steerPitchLockedMethod.Invoke(null, new object[] { p });

        public ref float LookPitchRef(Player p) => ref _lookPitchRef!(p);
        public ref Quaternion LookYawRef(Character c) => ref _lookYawRef!(c);
        public bool HasLookRefs => _lookPitchRef != null && _lookYawRef != null;

        public Humanoid? GetAttackCharacter(Attack atk) => _attackCharacterRef != null ? _attackCharacterRef(atk) : null;
        public ItemDrop.ItemData? GetAttackWeapon(Attack atk) => _attackWeaponRef != null ? _attackWeaponRef(atk) : null;
        public ItemDrop.ItemData? GetAttackAmmo(Attack atk) => _attackAmmoRef != null ? _attackAmmoRef(atk) : null;
        public float GetAttackDraw(Attack atk) => _attackDrawRef != null ? _attackDrawRef(atk) : 0f;

        public Vector3 AimTarget() => _aimTargetMethod != null ? (Vector3)_aimTargetMethod.Invoke(null, null) : Vector3.zero;
        public Vector3 AimCap(Vector3 origin, Vector3 point, float cap) => _aimCapMethod != null ? (Vector3)_aimCapMethod.Invoke(null, new object[] { origin, point, cap }) : point;

        public Vector3 AimToward(ref object shotBoxed, ItemDrop.ItemData? weapon, Attack atk, out bool reachable)
        {
            reachable = false;
            if (_aimTowardMethod == null) return Vector3.forward;
            object?[] args = { shotBoxed, weapon, atk, false };
            var dir = (Vector3)_aimTowardMethod.Invoke(null, args);
            shotBoxed = args[0]!;
            reachable = args[3] is bool b && b;
            return dir;
        }

        public bool BallisticsIsBomb(ItemDrop.ItemData? item, Attack atk)
        {
            return _ballisticsIsBombMethod != null && (bool)_ballisticsIsBombMethod.Invoke(null, new object?[] { item, atk });
        }

        public bool BallisticsBuild(Attack atk, ItemDrop.ItemData? ammo, float draw, Vector3 origin, out object? shotBoxed)
        {
            shotBoxed = null;
            if (_ballisticsBuildMethod == null || ShotType == null) return false;
            object boxed = Activator.CreateInstance(ShotType);
            object?[] args = { atk, ammo, draw, origin, boxed };
            bool ok = (bool)_ballisticsBuildMethod.Invoke(null, args);
            shotBoxed = args[4];
            return ok;
        }

        public bool BallisticsSolve(object shotBoxed, Vector3 target, out Vector3 aim, out float time)
        {
            aim = Vector3.forward;
            time = 0f;
            if (_ballisticsSolveMethod == null) return false;
            object?[] args = { shotBoxed, target, Vector3.zero, 0f };
            bool ok = (bool)_ballisticsSolveMethod.Invoke(null, args);
            aim = (Vector3)args[2]!;
            time = (float)args[3]!;
            return ok;
        }

        public Vector3 GetShotOrigin(object shotBoxed) => _shotOriginField != null ? (Vector3)_shotOriginField.GetValue(shotBoxed) : Vector3.zero;
        public float GetShotLaunchAngle(object shotBoxed) => _shotLaunchAngleField != null ? (float)_shotLaunchAngleField.GetValue(shotBoxed) : 0f;
        public float GetShotRadius(object shotBoxed) => _shotRadiusField != null ? (float)_shotRadiusField.GetValue(shotBoxed) : 0f;

        public ItemDrop.ItemData? BallisticsFindAmmo(Humanoid h, ItemDrop.ItemData weapon) =>
            _ballisticsFindAmmoMethod?.Invoke(null, new object[] { h, weapon }) as ItemDrop.ItemData;

        public Vector3 BallisticsJointLocal(Humanoid h, Attack atk) =>
            _ballisticsJointLocalMethod != null ? (Vector3)_ballisticsJointLocalMethod.Invoke(null, new object[] { h, atk }) : Vector3.zero;

        public Vector3 BallisticsSpawnPoint(Humanoid h, Attack atk, Quaternion body, Vector3 jointLocal) =>
            _ballisticsSpawnPointMethod != null ? (Vector3)_ballisticsSpawnPointMethod.Invoke(null, new object[] { h, atk, body, jointLocal }) : h.transform.position;

        public Vector3 BallisticsLaunch(Vector3 aim, float launchAngle) =>
            _ballisticsLaunchMethod != null ? (Vector3)_ballisticsLaunchMethod.Invoke(null, new object[] { aim, launchAngle }) : aim;

        public int BallisticsTrace(object shotBoxed, Vector3 launchDir, Vector3[] pts, Transform shooter, out bool hit, out RaycastHit hitInfo)
        {
            hit = false;
            hitInfo = default;
            if (_ballisticsTraceMethod == null) return 0;
            object?[] args = { shotBoxed, launchDir, pts, shooter, false, default(RaycastHit) };
            int count = (int)_ballisticsTraceMethod.Invoke(null, args);
            hit = args[4] is bool b && b;
            hitInfo = args[5] is RaycastHit rh ? rh : default;
            return count;
        }

        public Quaternion FacingBodyYaw(Character c) =>
            _facingBodyYawMethod != null ? (Quaternion)_facingBodyYawMethod.Invoke(null, new object[] { c }) : c.GetLookYaw();

        public void CrosshairFollow(Camera cam, Vector3 target) => _crosshairFollowMethod?.Invoke(null, new object[] { cam, target });
        public void CrosshairRestore() => _crosshairRestoreMethod?.Invoke(null, null);
        public bool MarkerEnsure(EnemyHud hud) => _markerEnsureMethod != null && (bool)_markerEnsureMethod.Invoke(null, new object[] { hud });
        public void MarkerHide() => _markerHideMethod?.Invoke(null, null);
        public void MarkerStyle() => _markerStyleMethod?.Invoke(null, null);
        public RectTransform? MarkerRectTransform => _markerRtField?.GetValue(null) as RectTransform;

        public bool TrajectoryAiming(Player p, out ItemDrop.ItemData? weapon, out Attack? atk)
        {
            weapon = null;
            atk = null;
            if (_trajectoryAimingMethod == null) return false;
            object?[] args = { p, null, null };
            bool ok = (bool)_trajectoryAimingMethod.Invoke(null, args);
            weapon = args[1] as ItemDrop.ItemData;
            atk = args[2] as Attack;
            return ok;
        }

        public void TrajectoryHide() => _trajectoryHideMethod?.Invoke(null, null);
        public bool TrajectoryEnsure() => _trajectoryEnsureMethod != null && (bool)_trajectoryEnsureMethod.Invoke(null, null);
        public void TrajectoryStyle() => _trajectoryStyleMethod?.Invoke(null, null);
        public void TrajectoryImpact(RaycastHit hit, float radius) => _trajectoryImpactMethod?.Invoke(null, new object[] { hit, radius });
        public Vector3[]? TrajectoryPoints => _trajectoryPtsField?.GetValue(null) as Vector3[];
        public LineRenderer? TrajectoryLineRenderer => _trajectoryLineField?.GetValue(null) as LineRenderer;
        public LineRenderer? TrajectoryRingRenderer => _trajectoryRingField?.GetValue(null) as LineRenderer;

        public Vector3 GetTrajectoryJoint() => _trajectoryJointField != null ? (Vector3)_trajectoryJointField.GetValue(null) : Vector3.zero;
        public void SetTrajectoryJoint(Vector3 v) => _trajectoryJointField?.SetValue(null, v);
        public Attack? GetTrajectoryJointAtk() => _trajectoryJointAtkField?.GetValue(null) as Attack;
        public void SetTrajectoryJointAtk(Attack? a) => _trajectoryJointAtkField?.SetValue(null, a);

        private static T? GetStaticField<T>(Type type, string fieldName) where T : class
        {
            FieldInfo? fi = AccessTools.Field(type, fieldName);
            return fi?.GetValue(null) as T;
        }
    }
}
