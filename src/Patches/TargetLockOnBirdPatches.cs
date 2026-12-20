using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BirdLock.Config;
using BirdLock.Integration;
using BirdLock.Tracking;
using UnityEngine;
using ValheimModShared;

namespace BirdLock.Patches
{
    internal static class TargetLockOnBirdPatches
    {
        private struct CycleEntry
        {
            public Character? Char;
            public int Node;
            public RandomFlyingBird? Bird;
            public float SignedAngle;
        }

        private static readonly List<CycleEntry> CycleBuffer = new List<CycleEntry>(32);
        private static readonly List<(RandomFlyingBird Bird, float SignedAngle)> BirdCycleBuffer = new List<(RandomFlyingBird, float)>(16);

        private static BirdLockConfig? _config;
        private static TargetLockOnBridge? _bridge;
        private static BirdLockState? _state;
        private static DiagnosticLogger? _logger;
        private static bool _switchingToBird;

        public static void Apply(
            Harmony harmony,
            BirdLockConfig config,
            TargetLockOnBridge bridge,
            BirdLockState state,
            DiagnosticLogger logger)
        {
            _config = config;
            _bridge = bridge;
            _state = state;
            _logger = logger;

            int patched = 0;

            // 1. Lock lifecycle, acquisition, cycling, aim point, and velocity
            patched += TryPatch(harmony, AccessTools.Method(bridge.LockType, "Tick", new[] { typeof(Player) }),
                prefix: nameof(LockTickPrefix));
            patched += TryPatch(harmony, AccessTools.Method(bridge.LockType, "Acquire", new[] { typeof(Player) }),
                prefix: nameof(LockAcquirePrefix));
            patched += TryPatch(harmony, AccessTools.Method(bridge.LockType, "Cycle", new[] { typeof(Player), typeof(int) }),
                prefix: nameof(LockCyclePrefix));
            patched += TryPatch(harmony, AccessTools.Method(bridge.LockType, "Set", new[] { typeof(Character), typeof(int) }),
                postfix: nameof(LockSetPostfix));
            patched += TryPatch(harmony, AccessTools.Method(bridge.LockType, "Clear", new[] { typeof(string) }),
                postfix: nameof(LockClearPostfix));
            patched += TryPatch(harmony, AccessTools.PropertyGetter(bridge.LockType, "AimPoint"),
                prefix: nameof(LockAimPointPrefix));
            patched += TryPatch(harmony, AccessTools.PropertyGetter(bridge.LockType, "TargetVelocity"),
                prefix: nameof(LockTargetVelocityPrefix));

            // 2. Camera steering, facing, and API
            patched += TryPatch(harmony, AccessTools.Method(bridge.SteerType, "Apply", Type.EmptyTypes),
                postfix: nameof(SteerApplyPostfix));
            patched += TryPatch(harmony, AccessTools.Method(bridge.FacingType, "TargetYaw"),
                prefix: nameof(FacingTargetYawPrefix));
            patched += TryPatch(harmony, AccessTools.PropertyGetter(bridge.ApiType, "CameraBusy"),
                postfix: nameof(ApiCameraBusyPostfix));

            // 3. Free-aim suppression, marker, and trajectory preview
            patched += TryPatch(harmony, AccessTools.Method(bridge.FramingType, "FreeAimOn"),
                prefix: nameof(FramingFreeAimOnPrefix));
            patched += TryPatch(harmony, AccessTools.Method(bridge.MarkerType, "Tick", new[] { typeof(EnemyHud) }),
                prefix: nameof(MarkerTickPrefix));
            patched += TryPatch(harmony, AccessTools.Method(bridge.TrajectoryType, "Tick", new[] { typeof(Player) }),
                prefix: nameof(TrajectoryTickPrefix));

            // 4. Valheim Player & Attack hooks (run cleanly alongside TargetLockOn when bird-locked)
            patched += TryPatch(harmony, AccessTools.Method(typeof(Player), "AlwaysRotateCamera", Type.EmptyTypes),
                postfix: nameof(PlayerAlwaysRotateCameraPostfix));
            patched += TryPatch(harmony, AccessTools.PropertyGetter(typeof(Player), "AttackTowardsPlayerLookDir"),
                postfix: nameof(PlayerAttackTowardsLookDirPostfix));
            patched += TryPatch(harmony, AccessTools.Method(typeof(Player), "SetMouseLook", new[] { typeof(Vector2) }),
                prefix: nameof(PlayerSetMouseLookPrefix));
            patched += TryPatch(harmony, AccessTools.Method(typeof(Attack), "GetMeleeAttackDir"),
                postfix: nameof(AttackGetMeleeAttackDirPostfix));
            patched += TryPatch(harmony, AccessTools.Method(typeof(Attack), "GetProjectileSpawnPoint"),
                postfix: nameof(AttackGetProjectileSpawnPointPostfix));

            logger.Info($"[Patches] Installed {patched} BirdLock Harmony hooks.");
        }

        public static void Unbind()
        {
            _state?.Clear("shutdown");
            _config = null;
            _bridge = null;
            _state = null;
            _logger = null;
        }

        private static int TryPatch(Harmony harmony, MethodBase? target, string? prefix = null, string? postfix = null)
        {
            if (target == null)
            {
                _logger?.Warn($"[Patches] Skipped missing target for {prefix ?? postfix}.");
                return 0;
            }

            try
            {
                harmony.Patch(
                    target,
                    prefix: prefix != null ? new HarmonyMethod(typeof(TargetLockOnBirdPatches), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(TargetLockOnBirdPatches), postfix) : null);
                return 1;
            }
            catch (Exception ex)
            {
                _logger?.Error($"[Patches] Failed patching {target.DeclaringType?.Name}.{target.Name}: {ex.Message}");
                return 0;
            }
        }

        // -----------------------------------------------------------------
        // 1. Lock lifecycle, acquisition & unified target cycling
        // -----------------------------------------------------------------

        private static bool LockTickPrefix(Player p)
        {
            if (_state == null || _bridge == null || _config == null)
            {
                return true;
            }

            if (!_config.Enabled.Value)
            {
                if (_state.IsLocked) _state.Clear("mod disabled");
                return true;
            }

            if (!_state.IsLocked)
            {
                return true;
            }

            if (p == null)
            {
                _state.Clear("no player");
                return true;
            }

            if (!_bridge.LockAllowed(p))
            {
                _state.Clear("player busy");
                _bridge.ResetInput();
                return false;
            }

            bool birdDied = _state.Target == null;
            if (birdDied || !_state.Keep(p))
            {
                _state.Clear(birdDied ? "bird gone" : "out of range or sight");
                if (birdDied && _bridge.RelockOnKill && _bridge.LockAllowed(p))
                {
                    AcquireBestOverall(p, _bridge.SwitchAngle);
                }
                return false;
            }

            if (_bridge.TakeInput(p) && !_bridge.HudInRadial())
            {
                if (_bridge.LockPressed(p))
                {
                    _state.Clear("button");
                    return false;
                }

                int dir = _bridge.CycleInput();
                if (dir != 0)
                {
                    CycleUnified(p, dir);
                    return false;
                }
            }

            _state.TrackVelocity();
            return false;
        }

        private static bool LockAcquirePrefix(Player p)
        {
            if (_state == null || _bridge == null || _config == null || !_config.Enabled.Value || p == null)
            {
                return true;
            }

            if (_state.IsLocked)
            {
                _state.Clear("button");
                return false;
            }

            // Let TargetLockOn lock a directly hovered creature first
            Character? hovered = p.GetHoverCreature();
            if (hovered != null && _bridge.LockTargetable(hovered, p))
            {
                float hoverDist = Vector3.Distance(p.transform.position, hovered.transform.position);
                if (_bridge.LockInLockRange(p, hovered, hoverDist))
                {
                    return true;
                }
            }

            return !AcquireBestOverall(p, _bridge.LockAngle, preferVanillaFallbackWhenNoBird: true);
        }

        private static bool AcquireBestOverall(Player p, float maxAngle, bool preferVanillaFallbackWhenNoBird = false)
        {
            if (_state == null || _bridge == null) return false;
            GameCamera? cam = GameCamera.instance;
            if (cam == null) return false;

            RandomFlyingBird? bestBird = _state.FindBestBird(p, maxAngle, out float birdAngle);
            if (bestBird == null)
            {
                return !preferVanillaFallbackWhenNoBird && TryRelockBestCharacter(p, maxAngle);
            }

            Character? bestChar = _bridge.LockBest(p, maxAngle, out int bestNode);
            if (bestChar != null)
            {
                Vector3 charPos = _bridge.NodePosition(bestChar, bestNode);
                float charAngle = Vector3.Angle(cam.transform.forward, charPos - cam.transform.position);
                if (charAngle <= birdAngle)
                {
                    if (!preferVanillaFallbackWhenNoBird)
                    {
                        _bridge.LockSet(bestChar, bestNode);
                        return true;
                    }
                    return false; // let TargetLockOn acquire bestChar cleanly
                }
            }

            SwitchToBird(bestBird);
            return true;
        }

        private static bool TryRelockBestCharacter(Player p, float maxAngle)
        {
            if (_bridge == null) return false;
            Character? bestChar = _bridge.LockBest(p, maxAngle, out int node);
            if (bestChar == null) return false;
            _bridge.LockSet(bestChar, node);
            return true;
        }

        private static bool LockCyclePrefix(Player p, int dir)
        {
            if (_state == null || _bridge == null || _config == null || !_config.Enabled.Value || !_config.IncludeInTargetCycle.Value)
            {
                return true;
            }

            CycleUnified(p, dir);
            return false;
        }

        private static void CycleUnified(Player p, int dir)
        {
            if (_state == null || _bridge == null) return;
            GameCamera? cam = GameCamera.instance;
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            Vector3 camFlatFwd = BirdLockState.Flat(cam.transform.forward);
            if (camFlatFwd.sqrMagnitude < 0.0001f) return;

            float switchAngle = _bridge.SwitchAngle;
            Character? currentChar = _bridge.CurrentCharacterTarget;
            int currentNode = _bridge.CurrentCharacterNode;
            RandomFlyingBird? currentBird = _state.Target;

            CycleBuffer.Clear();

            // Gather eligible Character targets (matching TargetLockOn.Lock.Cycle)
            List<Character> chars = Character.GetAllCharacters();
            for (int i = 0; i < chars.Count; i++)
            {
                Character c = chars[i];
                bool isCurrentChar = c == currentChar;
                if (!isCurrentChar && !_bridge.LockTargetable(c, p)) continue;

                float dist = Vector3.Distance(p.transform.position, c.transform.position);
                if (!isCurrentChar && !_bridge.LockInLockRange(p, c, dist)) continue;

                Vector3 center = c.GetCenterPoint();
                Vector3 flat = BirdLockState.Flat(center - camPos);
                if (flat.sqrMagnitude < 0.0001f) continue;

                float signed = Vector3.SignedAngle(camFlatFwd, flat, Vector3.up);
                if (!isCurrentChar && Mathf.Abs(signed) > switchAngle) continue;
                if (!isCurrentChar && !_bridge.SightCheck(c, camPos)) continue;

                int nodeCount = _bridge.NodeCountFor(c);
                for (int n = 0; n < nodeCount; n++)
                {
                    Vector3 nodePos = _bridge.NodePosition(c, n);
                    float nodeAngle = Vector3.SignedAngle(camFlatFwd, BirdLockState.Flat(nodePos - camPos), Vector3.up);
                    CycleBuffer.Add(new CycleEntry { Char = c, Node = n, SignedAngle = nodeAngle });
                }
            }

            // Gather eligible ambient birds
            BirdCycleBuffer.Clear();
            _state.CollectVisibleBirdsForCycle(p, switchAngle, BirdCycleBuffer);
            for (int i = 0; i < BirdCycleBuffer.Count; i++)
            {
                CycleBuffer.Add(new CycleEntry
                {
                    Bird = BirdCycleBuffer[i].Bird,
                    SignedAngle = BirdCycleBuffer[i].SignedAngle
                });
            }

            if (CycleBuffer.Count <= 1) return;

            CycleBuffer.Sort((a, b) => a.SignedAngle.CompareTo(b.SignedAngle));

            int idx = -1;
            for (int i = 0; i < CycleBuffer.Count; i++)
            {
                CycleEntry e = CycleBuffer[i];
                if (currentBird != null && e.Bird == currentBird)
                {
                    idx = i;
                    break;
                }
                if (currentChar != null && e.Char == currentChar && e.Node == currentNode)
                {
                    idx = i;
                    break;
                }
            }

            int nextIdx = idx < 0
                ? (dir > 0 ? 0 : CycleBuffer.Count - 1)
                : (idx + (dir > 0 ? 1 : -1) + CycleBuffer.Count) % CycleBuffer.Count;

            CycleEntry next = CycleBuffer[nextIdx];
            if (next.Bird != null)
            {
                SwitchToBird(next.Bird);
            }
            else if (next.Char != null)
            {
                _state.Clear("switched to creature");
                _bridge.LockSet(next.Char, next.Node);
            }
        }

        private static void SwitchToBird(RandomFlyingBird bird)
        {
            if (_bridge == null || _state == null) return;
            _switchingToBird = true;
            try
            {
                if (_bridge.CurrentCharacterTarget != null)
                {
                    _bridge.LockClear("switched to bird");
                }
                _state.Set(bird);
            }
            finally
            {
                _switchingToBird = false;
            }
        }

        private static void LockSetPostfix()
        {
            if (!_switchingToBird && _state != null && _state.IsLocked)
            {
                _state.Clear("character locked");
            }
        }

        private static void LockClearPostfix()
        {
            if (!_switchingToBird && _state != null && _state.IsLocked)
            {
                _state.Clear("targetlockon clear");
            }
        }

        private static bool LockAimPointPrefix(ref Vector3 __result)
        {
            if (_state != null && _state.HasTarget)
            {
                __result = _state.AimPoint;
                return false;
            }
            return true;
        }

        private static bool LockTargetVelocityPrefix(ref Vector3 __result)
        {
            if (_state != null && _state.HasTarget)
            {
                __result = _state.Velocity;
                return false;
            }
            return true;
        }

        // -----------------------------------------------------------------
        // 2. Camera steering, facing, strafe & mouse look
        // -----------------------------------------------------------------

        private static void SteerApplyPostfix()
        {
            if (_state == null || _bridge == null || !_state.HasTarget || !_bridge.HasLookRefs)
            {
                return;
            }

            Player? p = Player.m_localPlayer;
            GameCamera? cam = GameCamera.instance;
            if (p == null || cam == null)
            {
                return;
            }

            Vector3 toTarget = _state.AimPoint - cam.transform.position;
            Vector3 flat = BirdLockState.Flat(toTarget);

            float speed = Mathf.Max(1f, _bridge.CameraSpeed);
            float t = 1f - Mathf.Exp(-speed * Time.deltaTime);

            float horiz = flat.magnitude;
            if (horiz > 0.5f)
            {
                ref Quaternion lookYaw = ref _bridge.LookYawRef(p);
                Quaternion desiredYaw = Quaternion.LookRotation(flat.normalized, Vector3.up);
                lookYaw = Quaternion.Slerp(lookYaw, desiredYaw, t);
            }

            if (_bridge.SteerPitchLocked(p))
            {
                float desiredPitch = -Mathf.Atan2(toTarget.y, horiz) * Mathf.Rad2Deg;
                ref float lookPitch = ref _bridge.LookPitchRef(p);
                lookPitch = Mathf.Clamp(Mathf.LerpAngle(lookPitch, desiredPitch, t), -89f, 89f);
            }

            p.SetMouseLook(Vector2.zero);
        }

        private static bool FacingTargetYawPrefix(Character c, ref Quaternion yaw, ref bool __result)
        {
            if (_state == null || !_state.HasTarget || c != Player.m_localPlayer)
            {
                return true;
            }

            Vector3 flat = BirdLockState.Flat(_state.AimPoint - c.transform.position);
            if (flat.sqrMagnitude < 0.01f)
            {
                return true;
            }

            yaw = Quaternion.LookRotation(flat.normalized, Vector3.up);
            __result = true;
            return false;
        }

        private static void ApiCameraBusyPostfix(ref bool __result)
        {
            if (_state != null && _state.HasTarget)
            {
                __result = true;
            }
        }

        private static void PlayerAlwaysRotateCameraPostfix(Player __instance, ref bool __result)
        {
            if (_state == null || _bridge == null || !_state.HasTarget) return;
            if (__instance == Player.m_localPlayer && _bridge.StrafeWhileLocked && !__instance.IsRunning() && !__instance.IsSwimming())
            {
                __result = true;
            }
        }

        private static void PlayerAttackTowardsLookDirPostfix(Player __instance, ref bool __result)
        {
            if (_state == null || _bridge == null || !_state.HasTarget) return;
            if (__instance == Player.m_localPlayer && _bridge.AttackTowardsTarget)
            {
                __result = true;
            }
        }

        private static void PlayerSetMouseLookPrefix(Player __instance, ref Vector2 mouseLook)
        {
            if (_state == null || _bridge == null || !_state.HasTarget) return;
            if (__instance != Player.m_localPlayer) return;

            mouseLook.x = 0f;
            if (_bridge.SteerPitchLocked(__instance))
            {
                mouseLook.y = 0f;
            }
        }

        // -----------------------------------------------------------------
        // 3. Ballistic aim, melee aim, projectile spawn & trajectory arc
        // -----------------------------------------------------------------

        private static Vector3 SolveBirdAim(object shotBoxed, ItemDrop.ItemData? weapon, Attack atk, out bool reachable)
        {
            reachable = false;
            if (_state == null || _bridge == null)
            {
                return Vector3.forward;
            }

            Vector3 target = _bridge.AimTarget();
            Vector3 origin = _bridge.GetShotOrigin(shotBoxed);

            Vector3 vel = _bridge.LeadMovingTargets ? _state.Velocity : Vector3.zero;
            if (!_state.IsTargetFlying)
            {
                vel.y = 0f;
            }

            float cap = weapon != null && _bridge.BallisticsIsBomb(weapon, atk)
                ? _bridge.BombLockRange
                : 0f;

            Vector3 aim = Vector3.forward;
            float flightTime = 0f;

            for (int i = 0; i < 3; i++)
            {
                Vector3 leadPoint = _bridge.AimCap(origin, target + vel * Mathf.Min(flightTime, 3f), cap);
                reachable = _bridge.BallisticsSolve(shotBoxed, leadPoint, out aim, out flightTime);
                if (vel.sqrMagnitude < 0.01f)
                {
                    break;
                }
            }

            return aim;
        }

        private static void AttackGetMeleeAttackDirPostfix(Attack __instance, ref Transform originJoint, ref Vector3 attackDir)
        {
            if (_state == null || _bridge == null || !_state.HasTarget || !_bridge.AttackTowardsTarget) return;
            if (_bridge.GetAttackCharacter(__instance) != Player.m_localPlayer || originJoint == null) return;

            Vector3 toTarget = _state.AimPoint - originJoint.position;
            if (toTarget.sqrMagnitude < 0.001f) return;

            Vector3 dir = toTarget.normalized;
            Vector3 flat = BirdLockState.Flat(dir);
            if (flat.sqrMagnitude > 0.0001f && __instance.m_maxYAngle > 0f)
            {
                float maxPitch = __instance.m_maxYAngle * Mathf.Deg2Rad;
                float pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(dir.y, -1f, 1f)), -maxPitch, maxPitch);
                dir = (flat.normalized * Mathf.Cos(pitch) + Vector3.up * Mathf.Sin(pitch)).normalized;
            }

            attackDir = dir;
        }

        private static void AttackGetProjectileSpawnPointPostfix(Attack __instance, ref Vector3 spawnPoint, ref Vector3 aimDir)
        {
            if (_state == null || _bridge == null || !_state.HasTarget || !_bridge.BallisticAim) return;

            Player? p = Player.m_localPlayer;
            if (p == null || _bridge.GetAttackCharacter(__instance) != p) return;

            ItemDrop.ItemData? weapon = _bridge.GetAttackWeapon(__instance);
            ItemDrop.ItemData? ammo = _bridge.GetAttackAmmo(__instance);
            float draw = _bridge.GetAttackDraw(__instance);

            if (!_bridge.BallisticsBuild(__instance, ammo, draw, spawnPoint, out object? shotBoxed) || shotBoxed == null)
            {
                return;
            }

            Vector3 solvedDir = SolveBirdAim(shotBoxed, weapon, __instance, out bool reachable);
            if (solvedDir.sqrMagnitude > 0.0001f)
            {
                aimDir = solvedDir.normalized;
                _logger?.Debug($"[BirdLock] Projectile aimed at bird (reachable={reachable}, lead={_state.Velocity.magnitude:0.0} m/s).");
            }
        }

        private static bool TrajectoryTickPrefix(Player p)
        {
            if (_state == null || _bridge == null || !_state.HasTarget)
            {
                return true;
            }

            if (!_bridge.TrajectoryLine || p == null)
            {
                _bridge.TrajectoryHide();
                return false;
            }

            if (!_bridge.TrajectoryAiming(p, out ItemDrop.ItemData? weapon, out Attack? atk)
                || weapon == null
                || atk == null
                || !_bridge.BallisticsIsBomb(weapon, atk))
            {
                _bridge.TrajectoryHide();
                return false;
            }

            Quaternion bodyYaw = _bridge.FacingBodyYaw(p);
            Vector3 jointLocal = _bridge.BallisticsJointLocal(p, atk);
            if (_bridge.GetTrajectoryJointAtk() != atk)
            {
                _bridge.SetTrajectoryJoint(jointLocal);
                _bridge.SetTrajectoryJointAtk(atk);
            }
            else
            {
                jointLocal = Vector3.Lerp(_bridge.GetTrajectoryJoint(), jointLocal, 1f - Mathf.Exp(-12f * Time.deltaTime));
                _bridge.SetTrajectoryJoint(jointLocal);
            }

            Vector3 spawn = _bridge.BallisticsSpawnPoint(p, atk, bodyYaw, jointLocal);
            float draw = p.GetAttackDrawPercentage();
            ItemDrop.ItemData? ammo = _bridge.BallisticsFindAmmo(p, weapon);

            if (!_bridge.BallisticsBuild(atk, ammo, draw, spawn, out object? shotBoxed) || shotBoxed == null)
            {
                _bridge.TrajectoryHide();
                return false;
            }

            Vector3 aim = _bridge.BallisticAim
                ? SolveBirdAim(shotBoxed, weapon, atk, out _)
                : p.GetLookDir();

            Vector3 launchDir = _bridge.BallisticsLaunch(aim, _bridge.GetShotLaunchAngle(shotBoxed));
            Vector3[]? pts = _bridge.TrajectoryPoints;
            if (pts == null || pts.Length == 0 || !_bridge.TrajectoryEnsure())
            {
                return false;
            }

            int count = _bridge.BallisticsTrace(shotBoxed, launchDir, pts, p.transform, out bool hit, out RaycastHit hitInfo);
            if (count < 2)
            {
                _bridge.TrajectoryHide();
                return false;
            }

            _bridge.TrajectoryStyle();
            LineRenderer? line = _bridge.TrajectoryLineRenderer;
            if (line != null)
            {
                line.positionCount = count;
                for (int i = 0; i < count; i++)
                {
                    line.SetPosition(i, pts[i]);
                }
                line.enabled = true;
            }

            LineRenderer? ring = _bridge.TrajectoryRingRenderer;
            if (_bridge.ImpactMarker && hit)
            {
                _bridge.TrajectoryImpact(hitInfo, _bridge.GetShotRadius(shotBoxed));
            }
            else if (ring != null)
            {
                ring.enabled = false;
            }

            return false;
        }

        // -----------------------------------------------------------------
        // 4. Free-aim suppression & Visual Lock-On Marker / Crosshair Lock
        // -----------------------------------------------------------------

        private static bool FramingFreeAimOnPrefix(ref bool __result)
        {
            if (_state != null && _state.HasTarget)
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static bool MarkerTickPrefix(EnemyHud hud)
        {
            if (_state == null || _bridge == null || !_state.HasTarget)
            {
                return true;
            }

            int style = _bridge.LockMarkerStyleValue; // 0 = Crosshair, 1 = Ring, 2 = Off
            Camera? cam = Utils.GetMainCamera();
            if (style == 2 || cam == null || !_state.IsCurrentlyVisible)
            {
                _bridge.CrosshairRestore();
                _bridge.MarkerHide();
                return false;
            }

            Vector3 aimPoint = _state.AimPoint;
            Vector3 screenPos = Utils.WorldToScreenPointScaled(cam, aimPoint);
            if (screenPos.z <= 0f)
            {
                _bridge.CrosshairRestore();
                _bridge.MarkerHide();
                return false;
            }

            if (style == 0) // Crosshair
            {
                _bridge.MarkerHide();
                _bridge.CrosshairFollow(cam, screenPos);
                return false;
            }

            // Ring
            _bridge.CrosshairRestore();
            if (!_bridge.MarkerEnsure(hud))
            {
                return false;
            }

            _bridge.MarkerStyle();
            RectTransform? rt = _bridge.MarkerRectTransform;
            if (rt != null)
            {
                rt.position = new Vector3(screenPos.x, screenPos.y, 0f);
                if (!rt.gameObject.activeSelf)
                {
                    rt.gameObject.SetActive(true);
                }
            }

            return false;
        }
    }
}
