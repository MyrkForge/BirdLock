using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BirdLock.Config;
using BirdLock.Integration;
using UnityEngine;
using ValheimModShared;

namespace BirdLock.Tracking
{
    internal sealed class BirdLockState
    {
        private const float BreakRangeFactor = 1.25f;
        private const float MaxTrackedSpeed = 25f;
        private const float VelocitySmoothing = 8f;

        private readonly BirdLockConfig _config;
        private readonly TargetLockOnBridge _bridge;
        private readonly DiagnosticLogger _logger;

        private readonly AccessTools.FieldRef<RandomFlyingBird, ZNetView>? _birdNviewRef;
        private readonly AccessTools.FieldRef<RandomFlyingBird, bool>? _birdLodVisibleRef;
        private readonly int _landedZdoHash;

        private RandomFlyingBird? _target;
        private bool _isLocked;
        private Collider? _cachedCollider;
        private Vector3 _lastPos;
        private float _lastSeenTime;
        private bool _lastVisible;
        private float _lastVisCheckTime;
        private readonly RaycastHit[] _losHits = new RaycastHit[8];

        public RandomFlyingBird? Target => IsTargetAlive(_target) ? _target : null;
        public bool IsLocked => _config.Enabled.Value && _isLocked;
        public bool HasTarget => _config.Enabled.Value && Target != null;
        public Vector3 Velocity { get; private set; }
        public bool IsCurrentlyVisible => _lastVisible;

        public BirdLockState(BirdLockConfig config, TargetLockOnBridge bridge, DiagnosticLogger logger)
        {
            _config = config;
            _bridge = bridge;
            _logger = logger;

            _birdNviewRef = TryFieldRef<RandomFlyingBird, ZNetView>("m_nview");
            _birdLodVisibleRef = TryFieldRef<RandomFlyingBird, bool>("m_lodVisible");

            FieldInfo? landedField = AccessTools.Field(typeof(ZDOVars), "s_landed");
            _landedZdoHash = landedField != null && landedField.GetValue(null) is int h
                ? h
                : "landed".GetStableHashCode();
        }

        public Vector3 AimPoint
        {
            get
            {
                RandomFlyingBird? bird = Target;
                if (bird == null)
                {
                    return Vector3.zero;
                }

                return GetAimPoint(bird, ref _cachedCollider);
            }
        }

        public bool IsTargetFlying
        {
            get
            {
                RandomFlyingBird? bird = Target;
                return bird != null && !IsLanded(bird);
            }
        }

        public void Set(RandomFlyingBird bird)
        {
            _target = bird;
            _isLocked = true;
            _cachedCollider = null;
            _lastPos = GetAimPoint(bird, ref _cachedCollider);
            Velocity = Vector3.zero;
            _lastSeenTime = Time.time;
            _lastVisible = true;
            _lastVisCheckTime = Time.time;

            string prefab = Utils.GetPrefabName(bird.gameObject);
            string state = IsLanded(bird) ? "landed" : "flying";
            float dist = Player.m_localPlayer != null
                ? Vector3.Distance(Player.m_localPlayer.transform.position, _lastPos)
                : 0f;
            _logger.Debug($"[BirdLock] Locked {prefab} ({state}) at {dist:0.0} m.");
        }

        public void Clear(string reason)
        {
            if (_isLocked || _target != null)
            {
                _logger.Debug($"[BirdLock] Lock released: {reason}");
            }

            _isLocked = false;
            _target = null;
            _cachedCollider = null;
            Velocity = Vector3.zero;
            _lastVisible = false;
        }

        public bool IsLanded(RandomFlyingBird bird)
        {
            ZNetView? nview = _birdNviewRef != null ? _birdNviewRef(bird) : bird.GetComponent<ZNetView>();
            if (nview != null && nview.IsValid())
            {
                ZDO? zdo = nview.GetZDO();
                if (zdo != null)
                {
                    return zdo.GetBool(_landedZdoHash);
                }
            }

            if (!bird.m_singleModel && bird.m_landedModel != null)
            {
                return bird.m_landedModel.activeSelf;
            }

            return false;
        }

        public bool IsTargetable(RandomFlyingBird? bird)
        {
            if (!_config.Enabled.Value || !IsTargetAlive(bird))
            {
                return false;
            }

            RandomFlyingBird b = bird!;

            if (_birdLodVisibleRef != null && !_birdLodVisibleRef(b))
            {
                return false;
            }

            ZNetView? nview = _birdNviewRef != null ? _birdNviewRef(b) : b.GetComponent<ZNetView>();
            if (nview != null && !nview.IsValid())
            {
                return false;
            }

            string prefab = Utils.GetPrefabName(b.gameObject);
            if (_bridge.IsPrefabIgnoredByTargetLockOn(prefab))
            {
                return false;
            }

            if (prefab.Equals("Crow", StringComparison.OrdinalIgnoreCase) && !_config.LockCrows.Value)
            {
                return false;
            }

            if ((prefab.Equals("Seagal", StringComparison.OrdinalIgnoreCase)
                 || prefab.Equals("Seagull", StringComparison.OrdinalIgnoreCase))
                && !_config.LockSeagulls.Value)
            {
                return false;
            }

            bool landed = IsLanded(b);
            if (landed && !_config.LockLandedBirds.Value)
            {
                return false;
            }

            if (!landed && !_config.LockFlyingBirds.Value)
            {
                return false;
            }

            return true;
        }

        public float EffectiveLockRange(Vector3 birdPos)
        {
            float baseRange = _config.MaxLockDistance.Value > 0.01f
                ? _config.MaxLockDistance.Value
                : _bridge.LockRange;

            if (!_config.RespectWeatherAndMist.Value)
            {
                return baseRange;
            }

            float range = baseRange;

            if (StealthSystem.instance != null)
            {
                float light = Mathf.Clamp01(StealthSystem.instance.GetLightFactor(birdPos));
                float darkFactor = Mathf.Lerp(_bridge.DarkRangeFactor, 1f, light);
                range *= darkFactor;
            }

            if (_bridge.WeatherHidesTargets)
            {
                float fogDist = _bridge.SightFogDistance();
                if (!float.IsInfinity(fogDist) && fogDist > 0f)
                {
                    range = Mathf.Min(range, fogDist);
                }
            }

            return Mathf.Max(6f, range);
        }

        public bool HasLineOfSight(Vector3 from, Vector3 birdPos, Player p, RandomFlyingBird bird)
        {
            Vector3 delta = birdPos - from;
            float rayDist = delta.magnitude;
            if (rayDist > 0.05f)
            {
                int hitCount = Physics.RaycastNonAlloc(from, delta / rayDist, _losHits, rayDist, _bridge.SightMask, QueryTriggerInteraction.Ignore);
                Transform birdRoot = bird.transform;
                for (int i = 0; i < hitCount; i++)
                {
                    Transform hitTransform = _losHits[i].transform;
                    if (hitTransform != null && !hitTransform.IsChildOf(birdRoot))
                    {
                        return false;
                    }
                }
            }

            if (_config.RespectWeatherAndMist.Value && _bridge.WeatherHidesTargets)
            {
                float dist = Vector3.Distance(p.transform.position, birdPos);
                if (p.GetCurrentBiome() == Heightmap.Biome.Mistlands && dist > _bridge.MistRange)
                {
                    if (ParticleMist.IsMistBlocked(from, birdPos))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        public bool Keep(Player p)
        {
            RandomFlyingBird? bird = Target;
            if (!IsTargetable(bird))
            {
                return false;
            }

            Vector3 aim = AimPoint;
            float dist = Vector3.Distance(p.transform.position, aim);
            float maxDist = EffectiveLockRange(aim) * BreakRangeFactor;
            if (dist > maxDist)
            {
                return false;
            }

            GameCamera? cam = GameCamera.instance;
            if (cam == null)
            {
                return false;
            }

            if (Time.time - _lastVisCheckTime >= 0.08f)
            {
                _lastVisCheckTime = Time.time;
                _lastVisible = HasLineOfSight(cam.transform.position, aim, p, bird!);
            }

            if (_lastVisible)
            {
                _lastSeenTime = Time.time;
                return true;
            }

            return (Time.time - _lastSeenTime) <= _bridge.LostSightSeconds;
        }

        public void TrackVelocity()
        {
            if (!HasTarget)
            {
                Velocity = Vector3.zero;
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0.0001f)
            {
                return;
            }

            Vector3 pos = AimPoint;
            Vector3 raw = (pos - _lastPos) / dt;
            if (raw.sqrMagnitude > MaxTrackedSpeed * MaxTrackedSpeed)
            {
                raw = raw.normalized * MaxTrackedSpeed;
            }

            float t = 1f - Mathf.Exp(-VelocitySmoothing * dt);
            Velocity = Vector3.Lerp(Velocity, raw, t);
            _lastPos = pos;
        }

        public RandomFlyingBird? FindBestBird(Player p, float maxAngleDeg, out float bestAngleDeg)
        {
            bestAngleDeg = float.MaxValue;
            GameCamera? cam = GameCamera.instance;
            if (!_config.Enabled.Value || cam == null)
            {
                return null;
            }

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;
            RandomFlyingBird? best = null;

            List<IMonoUpdater>? instances = RandomFlyingBird.Instances;
            if (instances == null || instances.Count == 0)
            {
                return null;
            }

            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i] is not RandomFlyingBird bird || !IsTargetable(bird))
                {
                    continue;
                }

                Collider? col = null;
                Vector3 aim = GetAimPoint(bird, ref col);
                float dist = Vector3.Distance(p.transform.position, aim);
                if (dist > EffectiveLockRange(aim))
                {
                    continue;
                }

                Vector3 toBird = aim - camPos;
                if (toBird.sqrMagnitude < 0.01f)
                {
                    continue;
                }

                float angle = Vector3.Angle(camFwd, toBird);
                if (angle > maxAngleDeg || angle >= bestAngleDeg)
                {
                    continue;
                }

                if (!HasLineOfSight(camPos, aim, p, bird))
                {
                    continue;
                }

                bestAngleDeg = angle;
                best = bird;
            }

            return best;
        }

        public void CollectVisibleBirdsForCycle(Player p, float maxSwitchAngle, List<(RandomFlyingBird Bird, float SignedAngle)> results)
        {
            GameCamera? cam = GameCamera.instance;
            if (!_config.Enabled.Value || !_config.IncludeInTargetCycle.Value || cam == null)
            {
                return;
            }

            Vector3 camPos = cam.transform.position;
            Vector3 camFlatFwd = Flat(cam.transform.forward);
            if (camFlatFwd.sqrMagnitude < 0.0001f)
            {
                return;
            }

            List<IMonoUpdater>? instances = RandomFlyingBird.Instances;
            if (instances == null)
            {
                return;
            }

            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i] is not RandomFlyingBird bird)
                {
                    continue;
                }

                bool isCurrent = bird == _target;
                if (!isCurrent && !IsTargetable(bird))
                {
                    continue;
                }

                Collider? col = null;
                Vector3 aim = GetAimPoint(bird, ref col);
                float dist = Vector3.Distance(p.transform.position, aim);
                if (!isCurrent && dist > EffectiveLockRange(aim))
                {
                    continue;
                }

                Vector3 toFlat = Flat(aim - camPos);
                if (toFlat.sqrMagnitude < 0.0001f)
                {
                    continue;
                }

                float signed = Vector3.SignedAngle(camFlatFwd, toFlat, Vector3.up);
                if (!isCurrent && Mathf.Abs(signed) > maxSwitchAngle)
                {
                    continue;
                }

                if (!isCurrent && !HasLineOfSight(camPos, aim, p, bird))
                {
                    continue;
                }

                results.Add((bird, signed));
            }
        }

        public static Vector3 GetAimPoint(RandomFlyingBird bird, ref Collider? cached)
        {
            if (cached == null || !cached.enabled || !cached.gameObject.activeInHierarchy)
            {
                cached = FindBestCollider(bird);
            }

            if (cached != null)
            {
                return cached.bounds.center;
            }

            return bird.transform.position + Vector3.up * 0.15f;
        }

        private static Collider? FindBestCollider(RandomFlyingBird bird)
        {
            Collider? rootCol = bird.GetComponent<Collider>();
            if (rootCol != null && rootCol.enabled)
            {
                return rootCol;
            }

            Collider[] cols = bird.GetComponentsInChildren<Collider>(includeInactive: false);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null && cols[i].enabled)
                {
                    return cols[i];
                }
            }

            return null;
        }

        private static bool IsTargetAlive(RandomFlyingBird? bird)
        {
            return bird != null && bird.gameObject != null && bird.gameObject.activeInHierarchy;
        }

        public static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        private static AccessTools.FieldRef<TObj, TField>? TryFieldRef<TObj, TField>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<TObj, TField>(name);
            }
            catch
            {
                return null;
            }
        }
    }
}
