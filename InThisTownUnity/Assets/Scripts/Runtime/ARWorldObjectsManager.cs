using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using InThisTown.Core;
using Random = UnityEngine.Random;

namespace InThisTown.Runtime
{
    public sealed class AmmoMarkerProjection
    {
        public string DropId;
        public Vector3 ScreenPos;
        public float DistanceMeters;
        public bool IsBehindCamera;
    }

    public sealed class TargetIndicatorProjection
    {
        public string Callsign;
        public Vector3 ScreenPos;
        public float DistanceMeters;
        public bool IsBehindCamera;
        public bool IsOffScreen;
        public float EdgeAngleRad;
        public bool IsChargingShot;
        public float ChargeProgress;
        public float HpRatio;
    }

    public sealed class VirtualCombatantTarget : MonoBehaviour
    {
        public string TargetCallsign = "DRONE";
        public bool IsDrone = true;
        public int Hp = 160;
        public int MaxHp = 160;
        public float OrbitAngle;
        public float OrbitRadius = 2.6f;
        public float OrbitSpeed = 0.4f;
        public float HeightOffset = 1.25f;
        public float NextFireTime;
        public float OutOfViewSeconds;
        public bool IsChargingShot;
        public float ChargeStartedAt;
        public float ChargeDuration = 0.78f;

        public Vector3 SmoothOffsetVel;
        public Vector3 KnockbackVel;
        public Transform GimbalTurret;
        public Transform HeadTransform;
        public Transform HpBarRoot;
        public Transform HpBarFillPivot;
        public Renderer HpBarFillRenderer;
        public Material EyeMat;
        public LineRenderer TelegraphLaser;
        public readonly List<Transform> Rotors = new List<Transform>();
        public readonly List<Renderer> FlashRenderers = new List<Renderer>();
        public Color BaseBodyColor;
        public float HitFlashUntil;
    }

    /// <summary>
    /// Spawns and updates sculpted 3D Hunter Combat Drones, realistic Ammo Crates,
    /// camera-safe explosion wreckage/sparks, dodgable red plasma projectiles with
    /// laser charge telegraphs, anti-hide drone AI, and HUD radar projections.
    /// </summary>
    public sealed class ARWorldObjectsManager : MonoBehaviour
    {
        private const int MaxLocalAmmoDrops = 3;

        private sealed class SparkParticle
        {
            public GameObject Go;
            public Vector3 Velocity;
            public Vector3 Spin;
            public float ExpireAt;
            public bool Active;
        }

        private sealed class DroneBolt
        {
            public GameObject Go;
            public Vector3 Velocity;
            public float ExpireAt;
            public int Damage;
            public string SourceCallsign;
            public bool Active;
        }

        private ARCameraAndFloorManager _cameraManager;
        private readonly Dictionary<string, GameObject> _ammoObjects = new Dictionary<string, GameObject>();
        private readonly List<VirtualCombatantTarget> _targets = new List<VirtualCombatantTarget>();
        private readonly List<AmmoMarkerProjection> _ammoProjections = new List<AmmoMarkerProjection>();
        private readonly List<TargetIndicatorProjection> _targetProjections = new List<TargetIndicatorProjection>();
        private readonly List<SparkParticle> _sparkPool = new List<SparkParticle>(32);
        private readonly List<DroneBolt> _boltPool = new List<DroneBolt>(8);

        private float _nextGlobalDroneAttackAt;
        private Vector3 _smoothedAnchorPos;
        private bool _anchorInitialized;

        public event Action<int, string> OnIncomingDroneAttack;
        public event Action OnDroneChargeStarted;
        public event Action OnDroneShotFired;
        public event Action<string> OnAutoAmmoPickup;

        public IReadOnlyList<AmmoMarkerProjection> AmmoProjections => _ammoProjections;
        public IReadOnlyList<TargetIndicatorProjection> TargetProjections => _targetProjections;
        public int ActiveTargetCount => _targets.Count;

        public void Initialize(ARCameraAndFloorManager cameraManager)
        {
            _cameraManager = cameraManager;
            PrewarmPools();
        }

        private void PrewarmPools()
        {
            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.18f);
            Mesh bulletMesh = ProceduralModelFactory.GetBulletWarheadMesh();

            Material sparkCyan = MaterialFactory.Create(new Color(0.25f, 0.92f, 1f), 0.2f, true, 3.0f);
            Material emberOrange = MaterialFactory.Create(new Color(1f, 0.56f, 0.16f), 0.2f, true, 2.8f);
            Material droneBoltMat = MaterialFactory.Create(new Color(1f, 0.20f, 0.22f), 0.1f, true, 3.8f);

            for (int i = 0; i < 32; i++)
            {
                var g = ProceduralModelFactory.CreateMeshPart(transform, $"WreckDebris_{i}", bevel, Vector3.zero, Vector3.one * 0.03f,
                    (i % 2 == 0) ? sparkCyan : emberOrange);
                g.SetActive(false);
                _sparkPool.Add(new SparkParticle { Go = g });
            }

            for (int i = 0; i < 8; i++)
            {
                var root = new GameObject($"DronePlasmaBolt_{i}");
                root.transform.SetParent(transform, false);
                ProceduralModelFactory.CreateMeshPart(root.transform, "Core", bulletMesh, Vector3.zero, new Vector3(3.2f, 3.2f, 4.5f), droneBoltMat);
                ProceduralModelFactory.CreateMeshPart(root.transform, "Tail", bevel, new Vector3(0f, 0f, -0.14f), new Vector3(0.028f, 0.028f, 0.28f), droneBoltMat);
                root.SetActive(false);
                _boltPool.Add(new DroneBolt { Go = root });
            }
        }

        public void SyncAmmoDrops(List<NetAmmoDropInfo> drops)
        {
            var wantedIds = new HashSet<string>();
            if (drops != null)
            {
                for (int i = 0; i < drops.Count; i++)
                {
                    var d = drops[i];
                    if (!d.active) continue;
                    wantedIds.Add(d.id);
                    if (!_ammoObjects.ContainsKey(d.id))
                    {
                        _ammoObjects[d.id] = CreateAmmoCrateObject(d.id, d.x, d.z);
                    }
                }
            }

            var toRemove = new List<string>();
            foreach (var kv in _ammoObjects)
            {
                if (!wantedIds.Contains(kv.Key))
                {
                    if (kv.Value != null) Destroy(kv.Value);
                    toRemove.Add(kv.Key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                _ammoObjects.Remove(toRemove[i]);
            }
        }

        public void SpawnLocalAmmoDrops(int desiredTotalCount = 3)
        {
            int cap = Mathf.Min(MaxLocalAmmoDrops, desiredTotalCount);
            int toAdd = Mathf.Max(0, cap - _ammoObjects.Count);
            if (toAdd <= 0) return;

            float baseAngle = GetForwardYawRadians();
            for (int i = 0; i < toAdd; i++)
            {
                float angle = baseAngle + Random.Range(-0.95f, 0.95f);
                float radius = Random.Range(2.1f, 3.4f);
                string id = $"local_ammo_{Time.frameCount}_{i}_{Random.Range(100, 999)}";
                _ammoObjects[id] = CreateAmmoCrateObject(id, Mathf.Sin(angle) * radius, Mathf.Cos(angle) * radius);
            }
        }

        public void SpawnSoloTargets(int count, bool humanoidPractice)
        {
            ClearTargets();
            _anchorInitialized = false;
            float baseAngle = GetForwardYawRadians();
            for (int i = 0; i < count; i++)
            {
                float spread = count > 1 ? Mathf.Lerp(-0.62f, 0.62f, i / (float)(count - 1)) : 0f;
                float angle = baseAngle + spread;
                float radius = Random.Range(2.25f, 3.15f);
                var target = humanoidPractice
                    ? CreateHumanoidPracticeTarget($"RIVAL_{i + 1}", angle, radius)
                    : CreateDroneTarget($"DRONE-{i + 1}", angle, radius);
                target.NextFireTime = Time.time + 2.4f + i * 1.4f;
                _targets.Add(target);
            }
            _nextGlobalDroneAttackAt = Time.time + 2.2f;
        }

        public void SpawnSingleSoloTarget(bool humanoidPractice)
        {
            float angle = GetForwardYawRadians() + Random.Range(-0.68f, 0.68f);
            float radius = Random.Range(2.25f, 3.15f);
            string label = humanoidPractice ? $"RIVAL_{Random.Range(1, 99)}" : $"DRONE-{Random.Range(1, 99)}";
            var target = humanoidPractice
                ? CreateHumanoidPracticeTarget(label, angle, radius)
                : CreateDroneTarget(label, angle, radius);
            target.NextFireTime = Time.time + Random.Range(2.4f, 3.6f);
            _targets.Add(target);
        }

        public void ClearAll()
        {
            ClearTargets();
            foreach (var kv in _ammoObjects)
            {
                if (kv.Value != null) Destroy(kv.Value);
            }
            _ammoObjects.Clear();
            _ammoProjections.Clear();
            _targetProjections.Clear();
            _anchorInitialized = false;

            for (int i = 0; i < _sparkPool.Count; i++)
            {
                _sparkPool[i].Active = false;
                if (_sparkPool[i].Go != null) _sparkPool[i].Go.SetActive(false);
            }
            for (int i = 0; i < _boltPool.Count; i++)
            {
                _boltPool[i].Active = false;
                if (_boltPool[i].Go != null) _boltPool[i].Go.SetActive(false);
            }
        }

        public void ClearTargets()
        {
            for (int i = 0; i < _targets.Count; i++)
            {
                if (_targets[i] != null) Destroy(_targets[i].gameObject);
            }
            _targets.Clear();
            _targetProjections.Clear();
        }

        public bool TryRaycastTarget(
            Camera cam,
            out VirtualCombatantTarget hitTarget,
            out HitZone zone,
            out Vector3 hitPoint,
            out Vector3 hitNormal,
            out bool hitSolid)
        {
            hitTarget = null;
            zone = HitZone.None;
            hitSolid = false;
            hitPoint = cam.transform.position + cam.transform.forward * 24f;
            hitNormal = -cam.transform.forward;

            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (Physics.Raycast(ray, out RaycastHit hit, 45f))
            {
                hitPoint = hit.point;
                hitNormal = hit.normal;
                hitSolid = true;
                var target = hit.collider.GetComponentInParent<VirtualCombatantTarget>();
                if (target != null)
                {
                    hitTarget = target;
                    zone = HitZone.Torso;
                    if (target.HeadTransform != null)
                    {
                        Vector3 toHead = target.HeadTransform.position - ray.origin;
                        float along = Vector3.Dot(toHead, ray.direction);
                        if (along > 0f)
                        {
                            // Exact ray-to-head-center perpendicular distance avoids outer hull collider blocking crits
                            float perpDist = Vector3.Cross(ray.direction, toHead).magnitude;
                            float headRadius = target.IsDrone ? 0.155f : 0.22f;
                            if (perpDist <= headRadius || (!target.IsDrone && hit.point.y >= target.HeadTransform.position.y - 0.16f))
                            {
                                zone = HitZone.Head;
                            }
                        }
                    }
                    return true;
                }
            }
            return false;
        }

        public bool DamageVirtualTarget(VirtualCombatantTarget target, int damage, Vector3 shotDirection, out bool destroyed)
        {
            destroyed = false;
            if (target == null) return false;
            target.Hp -= damage;
            target.HitFlashUntil = Time.time + 0.08f;

            // Physical bullet knockback stagger impulse!
            target.KnockbackVel += shotDirection.normalized * (target.IsDrone ? 1.55f : 0.7f);

            for (int i = 0; i < target.FlashRenderers.Count; i++)
            {
                if (target.FlashRenderers[i] != null)
                {
                    Material fm = target.FlashRenderers[i].sharedMaterial;
                    fm.color = Color.white;
                    if (fm.HasProperty("_BaseColor")) fm.SetColor("_BaseColor", Color.white);
                }
            }

            // ONLY adjust horizontal fill pivot scale X so HP bar NEVER blows up in Y/Z!
            if (target.HpBarFillPivot != null)
            {
                float ratio = Mathf.Clamp01(target.Hp / (float)Mathf.Max(1, target.MaxHp));
                target.HpBarFillPivot.localScale = new Vector3(Mathf.Max(0.001f, ratio), 1f, 1f);
                if (target.HpBarFillRenderer != null)
                {
                    Color hpCol = ratio > 0.5f
                        ? Color.Lerp(new Color(0.98f, 0.78f, 0.18f), new Color(0.18f, 0.94f, 0.52f), (ratio - 0.5f) * 2f)
                        : Color.Lerp(new Color(0.98f, 0.20f, 0.24f), new Color(0.98f, 0.78f, 0.18f), ratio * 2f);
                    Material m = target.HpBarFillRenderer.sharedMaterial;
                    m.color = hpCol;
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", hpCol);
                    if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", hpCol * 1.6f);
                }
            }

            if (target.Hp <= 0)
            {
                destroyed = true;
                SpawnExplosionBurst(target.transform.position);
                _targets.Remove(target);
                Destroy(target.gameObject);
            }
            return true;
        }

        public void UpdateWorld(bool matchActive, bool allowDroneFire)
        {
            float dt = Time.deltaTime;
            if (dt <= 0.0001f) return;

            UpdateSparks();
            UpdateDroneBolts(matchActive);
            if (!matchActive || _cameraManager == null || _cameraManager.MainCamera == null) return;

            Camera cam = _cameraManager.MainCamera;
            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;

            if (!_anchorInitialized)
            {
                _smoothedAnchorPos = camPos;
                _anchorInitialized = true;
            }
            else
            {
                // Anchor tracks player gently so you can actually walk up toward targets indoors!
                _smoothedAnchorPos = Vector3.Lerp(_smoothedAnchorPos, camPos, dt * 1.8f);
            }

            UpdateAmmoCrates(cam, camPos, dt);
            UpdateDronesAndProjections(cam, camPos, camFwd, allowDroneFire, dt);
        }

        private void UpdateAmmoCrates(Camera cam, Vector3 camPos, float dt)
        {
            _ammoProjections.Clear();
            string pickedId = null;

            foreach (var kv in _ammoObjects)
            {
                GameObject crate = kv.Value;
                if (crate == null) continue;
                crate.transform.Rotate(Vector3.up, 72f * dt, Space.World);
                Vector3 pos = crate.transform.position;
                pos.y = _cameraManager.FloorHeightY + 0.18f + Mathf.Sin(Time.time * 2.6f) * 0.035f;
                crate.transform.position = pos;

                float dist = Vector3.Distance(new Vector3(camPos.x, 0f, camPos.z), new Vector3(pos.x, 0f, pos.z));
                Vector3 screen = cam.WorldToScreenPoint(pos + Vector3.up * 0.36f);
                bool behind = screen.z < 0f;

                _ammoProjections.Add(new AmmoMarkerProjection
                {
                    DropId = kv.Key,
                    ScreenPos = screen,
                    DistanceMeters = dist,
                    IsBehindCamera = behind
                });

                bool aimedAtFloorCrate = !behind && dist < 5.0f &&
                    Mathf.Abs(screen.x - Screen.width * 0.5f) < Screen.width * 0.11f &&
                    Mathf.Abs(screen.y - Screen.height * 0.5f) < Screen.height * 0.14f;

                if (dist < 1.85f || aimedAtFloorCrate)
                {
                    pickedId = kv.Key;
                }
            }

            if (!string.IsNullOrEmpty(pickedId))
            {
                if (_ammoObjects.TryGetValue(pickedId, out GameObject pickedGo))
                {
                    Destroy(pickedGo);
                    _ammoObjects.Remove(pickedId);
                }
                OnAutoAmmoPickup?.Invoke(pickedId);
            }
        }

        private void UpdateDronesAndProjections(Camera cam, Vector3 camPos, Vector3 camFwd, bool allowDroneFire, float dt)
        {
            _targetProjections.Clear();
            float playerYaw = GetForwardYawRadians();
            float halfW = Screen.width * 0.5f;
            float halfH = Screen.height * 0.5f;

            // Gentle separation so drones don't clip through each other
            for (int i = 0; i < _targets.Count; i++)
            {
                for (int j = i + 1; j < _targets.Count; j++)
                {
                    VirtualCombatantTarget a = _targets[i];
                    VirtualCombatantTarget b = _targets[j];
                    if (a == null || b == null) continue;
                    float dAng = Mathf.DeltaAngle(a.OrbitAngle * Mathf.Rad2Deg, b.OrbitAngle * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    if (Mathf.Abs(dAng) < 0.42f)
                    {
                        float push = (dAng >= 0f ? -1f : 1f) * 1.15f * dt;
                        a.OrbitAngle += push;
                        b.OrbitAngle -= push;
                    }
                }
            }

            for (int i = 0; i < _targets.Count; i++)
            {
                VirtualCombatantTarget t = _targets[i];
                if (t == null) continue;

                // Evaluate visibility on screen so solo drones NEVER stay lost behind you
                Vector3 curPos = t.transform.position;
                Vector3 screenPt = cam.WorldToScreenPoint(curPos);
                bool behindCam = screenPt.z < 0.05f;
                bool insideViewport = !behindCam &&
                    screenPt.x > Screen.width * 0.07f && screenPt.x < Screen.width * 0.93f &&
                    screenPt.y > Screen.height * 0.08f && screenPt.y < Screen.height * 0.92f;

                if (insideViewport)
                {
                    t.OutOfViewSeconds = 0f;
                }
                else
                {
                    t.OutOfViewSeconds += dt;
                }

                float angFromFwdDeg = Mathf.DeltaAngle(playerYaw * Mathf.Rad2Deg, t.OrbitAngle * Mathf.Rad2Deg);

                if (t.OutOfViewSeconds > 1.8f)
                {
                    // Gently glide back into forward engagement cone without jumping across the player
                    float desiredSlot = playerYaw + ((i % 2 == 0) ? 0.28f : -0.28f);
                    float pullDeg = Mathf.DeltaAngle(t.OrbitAngle * Mathf.Rad2Deg, desiredSlot * Mathf.Rad2Deg);
                    t.OrbitAngle += Mathf.Clamp(pullDeg * Mathf.Deg2Rad, -1.6f * dt, 1.6f * dt);
                }
                else if (!t.IsChargingShot)
                {
                    // Stay inside a tight ±55° playable forward arc so slight head turns never lose drones!
                    if (angFromFwdDeg > 55f && t.OrbitSpeed > 0f) t.OrbitSpeed = -Mathf.Abs(t.OrbitSpeed);
                    if (angFromFwdDeg < -55f && t.OrbitSpeed < 0f) t.OrbitSpeed = Mathf.Abs(t.OrbitSpeed);
                    t.OrbitAngle += t.OrbitSpeed * dt;
                }

                t.OrbitRadius = Mathf.Clamp(t.OrbitRadius, 2.25f, 3.15f);
                t.KnockbackVel = Vector3.Lerp(t.KnockbackVel, Vector3.zero, dt * 6.5f);

                float desiredY = t.IsDrone
                    ? Mathf.Clamp(camPos.y + (t.HeightOffset - 1.32f), _cameraManager.FloorHeightY + 0.85f, camPos.y + 0.40f)
                      + Mathf.Sin(Time.time * 2.2f + i * 1.3f) * 0.11f
                    : _cameraManager.FloorHeightY;

                Vector3 desiredPos = new Vector3(
                    _smoothedAnchorPos.x + Mathf.Sin(t.OrbitAngle) * t.OrbitRadius,
                    desiredY,
                    _smoothedAnchorPos.z + Mathf.Cos(t.OrbitAngle) * t.OrbitRadius
                );

                Vector3 nextPos = Vector3.SmoothDamp(curPos, desiredPos, ref t.SmoothOffsetVel, 0.30f) + t.KnockbackVel * dt;
                t.transform.position = nextPos;

                Vector3 toCamFlat = new Vector3(camPos.x - nextPos.x, 0f, camPos.z - nextPos.z);
                if (toCamFlat.sqrMagnitude > 0.001f)
                {
                    Quaternion yawRot = Quaternion.LookRotation(toCamFlat.normalized, Vector3.up);
                    if (t.IsDrone)
                    {
                        float bankRoll = Mathf.Clamp(-t.OrbitSpeed * 28f, -18f, 18f);
                        float pitchTilt = Mathf.Clamp(Vector3.Dot(t.KnockbackVel, toCamFlat.normalized) * -8f, -16f, 16f);
                        t.transform.rotation = Quaternion.Slerp(t.transform.rotation, yawRot * Quaternion.Euler(pitchTilt, 0f, bankRoll), dt * 8f);
                    }
                    else
                    {
                        t.transform.rotation = yawRot;
                    }
                }

                if (t.GimbalTurret != null)
                {
                    t.GimbalTurret.LookAt(camPos);
                }

                for (int r = 0; r < t.Rotors.Count; r++)
                {
                    if (t.Rotors[r] != null) t.Rotors[r].Rotate(Vector3.up, 960f * dt, Space.Self);
                }

                if (t.HpBarRoot != null)
                {
                    t.HpBarRoot.rotation = Quaternion.LookRotation(camPos - t.HpBarRoot.position, Vector3.up);
                }

                if (Time.time >= t.HitFlashUntil)
                {
                    for (int f = 0; f < t.FlashRenderers.Count; f++)
                    {
                        Renderer rend = t.FlashRenderers[f];
                        if (rend != null && rend.sharedMaterial.color != t.BaseBodyColor)
                        {
                            Material fm = rend.sharedMaterial;
                            fm.color = t.BaseBodyColor;
                            if (fm.HasProperty("_BaseColor")) fm.SetColor("_BaseColor", t.BaseBodyColor);
                        }
                    }
                }

                // Fair Telegraphed Projectile Attack (ONLY attacks when in front & staggered!)
                float chargeProgress = 0f;
                Vector3 toDroneDir = (nextPos - camPos).normalized;
                bool inFrontCone = Vector3.Dot(camFwd, toDroneDir) > 0.25f;

                if (allowDroneFire && t.IsDrone)
                {
                    if (!t.IsChargingShot)
                    {
                        if (t.TelegraphLaser != null && t.TelegraphLaser.enabled) t.TelegraphLaser.enabled = false;
                        if (inFrontCone && Time.time >= t.NextFireTime && Time.time >= _nextGlobalDroneAttackAt)
                        {
                            t.IsChargingShot = true;
                            t.ChargeStartedAt = Time.time;
                            _nextGlobalDroneAttackAt = Time.time + 2.2f;
                            OnDroneChargeStarted?.Invoke();
                        }
                    }
                    else
                    {
                        chargeProgress = Mathf.Clamp01((Time.time - t.ChargeStartedAt) / t.ChargeDuration);
                        if (!inFrontCone && chargeProgress < 0.55f)
                        {
                            // Cancel unfair off-screen charge if player turned away early
                            t.IsChargingShot = false;
                            if (t.TelegraphLaser != null) t.TelegraphLaser.enabled = false;
                            t.NextFireTime = Time.time + 1.4f;
                        }
                        else
                        {
                            if (t.TelegraphLaser != null)
                            {
                                t.TelegraphLaser.enabled = true;
                                Vector3 beamStart = t.HeadTransform != null ? t.HeadTransform.position : nextPos;
                                t.TelegraphLaser.SetPosition(0, beamStart);
                                t.TelegraphLaser.SetPosition(1, camPos - Vector3.up * 0.14f);
                                float w = Mathf.Lerp(0.004f, 0.014f, chargeProgress);
                                t.TelegraphLaser.startWidth = w;
                                t.TelegraphLaser.endWidth = w * 0.4f;
                            }

                            if (t.EyeMat != null)
                            {
                                Color c = Color.Lerp(new Color(1f, 0.20f, 0.22f), new Color(1f, 0.92f, 0.35f), chargeProgress);
                                if (t.EyeMat.HasProperty("_EmissionColor")) t.EyeMat.SetColor("_EmissionColor", c * (2.6f + chargeProgress * 2.5f));
                            }

                            if (chargeProgress >= 1f)
                            {
                                t.IsChargingShot = false;
                                t.NextFireTime = Time.time + Random.Range(3.2f, 4.8f);
                                if (t.TelegraphLaser != null) t.TelegraphLaser.enabled = false;
                                if (t.EyeMat != null && t.EyeMat.HasProperty("_EmissionColor"))
                                {
                                    t.EyeMat.SetColor("_EmissionColor", new Color(1f, 0.20f, 0.24f) * 2.6f);
                                }
                                FireDronePlasmaBolt(t, camPos - Vector3.up * 0.08f);
                            }
                        }
                    }
                }
                else if (t.TelegraphLaser != null && t.TelegraphLaser.enabled)
                {
                    t.TelegraphLaser.enabled = false;
                }

                Vector3 scr = cam.WorldToScreenPoint(nextPos);
                bool isBehind = scr.z < 0f;
                Vector2 dirFromCenter = new Vector2(scr.x - halfW, scr.y - halfH);
                if (isBehind) dirFromCenter = -dirFromCenter;
                float edgeAngle = Mathf.Atan2(dirFromCenter.y, dirFromCenter.x);
                bool offScreen = isBehind || scr.x < Screen.width * 0.06f || scr.x > Screen.width * 0.94f ||
                                 scr.y < Screen.height * 0.06f || scr.y > Screen.height * 0.94f;

                _targetProjections.Add(new TargetIndicatorProjection
                {
                    Callsign = t.TargetCallsign,
                    ScreenPos = scr,
                    DistanceMeters = Vector3.Distance(camPos, nextPos),
                    IsBehindCamera = isBehind,
                    IsOffScreen = offScreen,
                    EdgeAngleRad = edgeAngle,
                    IsChargingShot = t.IsChargingShot,
                    ChargeProgress = chargeProgress,
                    HpRatio = Mathf.Clamp01(t.Hp / (float)Mathf.Max(1, t.MaxHp))
                });
            }
        }

        private void FireDronePlasmaBolt(VirtualCombatantTarget drone, Vector3 aimTargetPos)
        {
            Vector3 muzzle = drone.transform.position - Vector3.up * 0.12f + drone.transform.forward * 0.26f;
            Vector3 dir = (aimTargetPos - muzzle).normalized;
            OnDroneShotFired?.Invoke();

            for (int i = 0; i < _boltPool.Count; i++)
            {
                DroneBolt b = _boltPool[i];
                if (!b.Active)
                {
                    b.Active = true;
                    b.Go.transform.position = muzzle;
                    b.Go.transform.rotation = Quaternion.LookRotation(dir);
                    b.Velocity = dir * 8.2f; // Fast enough to threaten, slow enough to physically sidestep in AR!
                    b.ExpireAt = Time.time + 1.5f;
                    b.Damage = Random.Range(24, 38);
                    b.SourceCallsign = drone.TargetCallsign;
                    b.Go.SetActive(true);
                    return;
                }
            }
        }

        private void UpdateDroneBolts(bool matchActive)
        {
            float dt = Time.deltaTime;
            Vector3 camPos = (_cameraManager != null && _cameraManager.MainCamera != null)
                ? _cameraManager.MainCamera.transform.position
                : Vector3.zero;

            for (int i = 0; i < _boltPool.Count; i++)
            {
                DroneBolt b = _boltPool[i];
                if (!b.Active) continue;
                if (!matchActive || Time.time >= b.ExpireAt)
                {
                    b.Active = false;
                    b.Go.SetActive(false);
                    continue;
                }

                Vector3 prevPos = b.Go.transform.position;
                Vector3 nextPos = prevPos + b.Velocity * dt;
                b.Go.transform.position = nextPos;

                // Continuous segment-to-point check prevents plasma bolts from tunneling past player during frame hitches
                Vector3 seg = nextPos - prevPos;
                float segLenSq = seg.sqrMagnitude;
                float tProj = segLenSq > 0.000001f ? Mathf.Clamp01(Vector3.Dot(camPos - prevPos, seg) / segLenSq) : 0f;
                Vector3 closest = prevPos + seg * tProj;
                if (Vector3.Distance(closest, camPos) <= 0.42f)
                {
                    b.Active = false;
                    b.Go.SetActive(false);
                    OnIncomingDroneAttack?.Invoke(b.Damage, b.SourceCallsign);
                }
            }
        }

        private float GetForwardYawRadians()
        {
            if (_cameraManager == null || _cameraManager.MainCamera == null) return 0f;
            Vector3 fwd = Vector3.ProjectOnPlane(_cameraManager.MainCamera.transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 0.001f) return 0f;
            return Mathf.Atan2(fwd.x, fwd.z);
        }

        private void SpawnExplosionBurst(Vector3 center)
        {
            int count = 0;
            for (int i = 0; i < _sparkPool.Count && count < 14; i++)
            {
                SparkParticle s = _sparkPool[i];
                if (!s.Active)
                {
                    s.Active = true;
                    s.Go.transform.position = center;
                    s.Go.transform.localScale = Vector3.one * Random.Range(0.025f, 0.048f);
                    s.Velocity = Random.onUnitSphere * Random.Range(2.0f, 4.4f);
                    s.Spin = new Vector3(Random.Range(-480f, 480f), Random.Range(-480f, 480f), Random.Range(-480f, 480f));
                    s.ExpireAt = Time.time + 0.48f;
                    s.Go.SetActive(true);
                    count++;
                }
            }
        }

        private void UpdateSparks()
        {
            float dt = Time.deltaTime;
            Vector3 camPos = (_cameraManager != null && _cameraManager.MainCamera != null)
                ? _cameraManager.MainCamera.transform.position
                : Vector3.zero;

            for (int i = 0; i < _sparkPool.Count; i++)
            {
                SparkParticle s = _sparkPool[i];
                if (!s.Active) continue;
                if (Time.time >= s.ExpireAt || s.Go == null || Vector3.Distance(s.Go.transform.position, camPos) < 0.45f)
                {
                    s.Active = false;
                    if (s.Go != null) s.Go.SetActive(false);
                    continue;
                }
                s.Velocity.y -= 7.2f * dt;
                s.Go.transform.position += s.Velocity * dt;
                s.Go.transform.Rotate(s.Spin * dt, Space.Self);
                s.Go.transform.localScale *= Mathf.Max(0.25f, 1f - dt * 2.1f);
            }
        }

        private GameObject CreateAmmoCrateObject(string id, float relX, float relZ)
        {
            Vector3 pos = _cameraManager != null
                ? _cameraManager.GetFloorPositionRelative(relX, relZ)
                : new Vector3(relX, -1.25f, relZ);

            var root = new GameObject(id);
            root.transform.position = pos + Vector3.up * 0.18f;

            Texture2D metalTex = ProceduralModelFactory.GetBrushedMetalTexture();
            Texture2D carbonTex = ProceduralModelFactory.GetCarbonWeaveTexture();
            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.15f);

            Material caseMat = MaterialFactory.Create(new Color(0.14f, 0.18f, 0.24f), 0.50f, false, 0f, carbonTex, 0.35f);
            Material trimMat = MaterialFactory.Create(new Color(0.26f, 0.30f, 0.36f), 0.65f, false, 0f, metalTex, 0.8f);
            Material glowCyan = MaterialFactory.Create(new Color(0.16f, 0.90f, 1f), 0.2f, true, 2.4f);
            Material beamMat = MaterialFactory.Create(new Color(0.16f, 0.90f, 1f, 0.28f), 0.1f, true, 1.8f, null, 0f, true);

            ProceduralModelFactory.CreateMeshPart(root.transform, "LowerCase", bevel, Vector3.zero, new Vector3(0.38f, 0.14f, 0.28f), caseMat);
            ProceduralModelFactory.CreateMeshPart(root.transform, "UpperLid", bevel, new Vector3(0f, 0.08f, 0f), new Vector3(0.36f, 0.045f, 0.26f), trimMat);
            ProceduralModelFactory.CreateMeshPart(root.transform, "LatchL", bevel, new Vector3(-0.12f, 0.04f, 0.14f), new Vector3(0.04f, 0.07f, 0.02f), glowCyan);
            ProceduralModelFactory.CreateMeshPart(root.transform, "LatchR", bevel, new Vector3(0.12f, 0.04f, 0.14f), new Vector3(0.04f, 0.07f, 0.02f), glowCyan);
            ProceduralModelFactory.CreateMeshPart(root.transform, "HoloMag", bevel, new Vector3(0f, 0.25f, 0f), new Vector3(0.10f, 0.15f, 0.042f), glowCyan, Quaternion.Euler(0f, 0f, 14f));
            ProceduralModelFactory.CreateMeshPart(root.transform, "NightBeacon", bevel, new Vector3(0f, 0.55f, 0f), new Vector3(0.03f, 0.85f, 0.03f), beamMat);
            return root;
        }

        private VirtualCombatantTarget CreateDroneTarget(string callsign, float angle, float radius)
        {
            var root = new GameObject(callsign);
            Color baseColor = new Color(0.18f, 0.21f, 0.27f);
            Texture2D carbonTex = ProceduralModelFactory.GetCarbonWeaveTexture();
            Texture2D metalTex = ProceduralModelFactory.GetBrushedMetalTexture();
            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.16f);

            Material hullMat = MaterialFactory.Create(baseColor, 0.55f, false, 0f, carbonTex, 0.45f);
            Material armorMat = MaterialFactory.Create(new Color(0.28f, 0.32f, 0.38f), 0.78f, false, 0f, metalTex, 0.86f);
            Material copperMat = MaterialFactory.Create(new Color(0.86f, 0.52f, 0.22f), 0.72f, true, 0.45f, ProceduralModelFactory.GetBrassTexture(), 0.84f);
            Material darkCarbon = MaterialFactory.Create(new Color(0.08f, 0.09f, 0.11f), 0.32f, false, 0f, carbonTex, 0.2f);
            Material visorMat = MaterialFactory.Create(new Color(1f, 0.20f, 0.24f), 0.15f, true, 2.8f);
            Material rotorGlowMat = MaterialFactory.Create(new Color(0.18f, 0.90f, 1f), 0.2f, true, 2.4f);

            // Faceted Stealth Armored Drone Hull (generous bounds prevent accidental edge frustum-cull pop-outs!)
            ProceduralModelFactory.EnsureSafeBounds(bevel, 1.35f);
            Vector2[] hullProfile =
            {
                new Vector2(-0.24f, -0.045f),
                new Vector2(0.18f, -0.065f),
                new Vector2(0.26f, -0.01f),
                new Vector2(0.22f, 0.075f),
                new Vector2(-0.14f, 0.092f),
                new Vector2(-0.26f, 0.02f)
            };
            Mesh hullMesh = ProceduralModelFactory.CreateExtrudedSideProfileMesh("drone_stealth_hull", hullProfile, 0.34f, 0.032f);
            ProceduralModelFactory.EnsureSafeBounds(hullMesh, 1.35f);
            GameObject core = ProceduralModelFactory.CreateMeshPart(root.transform, "StealthHull", hullMesh, Vector3.zero, Vector3.one, hullMat);
            GameObject cowl = ProceduralModelFactory.CreateMeshPart(root.transform, "TopCowl", bevel, new Vector3(0f, 0.095f, -0.02f), new Vector3(0.24f, 0.055f, 0.30f), armorMat);
            ProceduralModelFactory.CreateMeshPart(root.transform, "CopperStripeL", bevel, new Vector3(-0.16f, 0.048f, 0.01f), new Vector3(0.024f, 0.024f, 0.32f), copperMat);
            ProceduralModelFactory.CreateMeshPart(root.transform, "CopperStripeR", bevel, new Vector3(0.16f, 0.048f, 0.01f), new Vector3(0.024f, 0.024f, 0.32f), copperMat);

            // Rear Ion Exhaust Thrusters (bright at night!)
            ProceduralModelFactory.CreateMeshPart(root.transform, "ExhaustL", bevel, new Vector3(-0.10f, 0.01f, -0.25f), new Vector3(0.06f, 0.045f, 0.04f), rotorGlowMat);
            ProceduralModelFactory.CreateMeshPart(root.transform, "ExhaustR", bevel, new Vector3(0.10f, 0.01f, -0.25f), new Vector3(0.06f, 0.045f, 0.04f), rotorGlowMat);

            // Articulated Gimbal Turret + Optical Sensor Eye (headshot zone!) + Twin Hollow-Bore Cannons
            var gimbal = new GameObject("GimbalTurret").transform;
            gimbal.SetParent(root.transform, false);
            gimbal.localPosition = new Vector3(0f, -0.02f, 0.23f);

            ProceduralModelFactory.CreateMeshPart(gimbal, "OpticCowling", bevel, new Vector3(0f, 0.025f, 0.01f), new Vector3(0.20f, 0.095f, 0.10f), darkCarbon);
            var eye = AddPrimitive(gimbal, PrimitiveType.Sphere, new Vector3(0f, 0.01f, 0.055f), new Vector3(0.135f, 0.088f, 0.08f), visorMat);

            Mesh cannonTube = ProceduralModelFactory.GetHollowTubeMesh("drone_cannon", 0.022f, 0.010f, 0.19f, 12);
            ProceduralModelFactory.CreateMeshPart(gimbal, "CannonL", cannonTube, new Vector3(-0.10f, -0.075f, 0.04f), Vector3.one, armorMat);
            ProceduralModelFactory.CreateMeshPart(gimbal, "CannonR", cannonTube, new Vector3(0.10f, -0.075f, 0.04f), Vector3.one, armorMat);

            var target = root.AddComponent<VirtualCombatantTarget>();
            target.TargetCallsign = callsign;
            target.IsDrone = true;
            target.Hp = 150;
            target.MaxHp = 150;
            target.OrbitAngle = angle;
            target.OrbitRadius = radius;
            target.OrbitSpeed = Random.Range(0.14f, 0.26f) * (Random.value > 0.5f ? 1f : -1f);
            target.HeightOffset = Random.Range(1.18f, 1.52f);
            target.NextFireTime = Time.time + Random.Range(2.4f, 4.2f);
            target.GimbalTurret = gimbal;
            target.HeadTransform = eye.transform;
            target.EyeMat = visorMat;
            target.BaseBodyColor = baseColor;
            target.FlashRenderers.Add(core.GetComponent<Renderer>());
            target.FlashRenderers.Add(cowl.GetComponent<Renderer>());

            // Warning Telegraph Laser
            var teleGo = new GameObject("TelegraphLaser");
            teleGo.transform.SetParent(root.transform, false);
            var teleLine = teleGo.AddComponent<LineRenderer>();
            teleLine.positionCount = 2;
            teleLine.enabled = false;
            teleLine.shadowCastingMode = ShadowCastingMode.Off;
            teleLine.sharedMaterial = MaterialFactory.Create(new Color(1f, 0.16f, 0.20f, 0.85f), 0.1f, true, 3.2f, null, 0f, true);
            target.TelegraphLaser = teleLine;

            // 4 Ducted Fan Shrouds + Pitched 3-Blade Rotors
            Mesh ductMesh = ProceduralModelFactory.GetHollowTubeMesh("drone_duct", 0.145f, 0.122f, 0.042f, 18);
            Mesh propMesh = ProceduralModelFactory.GetPropellerBladeMesh();
            ProceduralModelFactory.EnsureSafeBounds(ductMesh, 0.65f);
            ProceduralModelFactory.EnsureSafeBounds(propMesh, 0.65f);

            Vector3[] armDirs =
            {
                new Vector3(-0.34f, 0.075f, 0.26f),
                new Vector3(0.34f, 0.075f, 0.26f),
                new Vector3(-0.34f, 0.075f, -0.26f),
                new Vector3(0.34f, 0.075f, -0.26f)
            };
            for (int i = 0; i < armDirs.Length; i++)
            {
                Vector3 tip = armDirs[i];
                var arm = ProceduralModelFactory.CreateMeshPart(root.transform, $"Arm_{i}", bevel, tip * 0.5f, new Vector3(0.055f, 0.038f, tip.magnitude), darkCarbon);
                arm.transform.LookAt(root.transform.TransformPoint(tip));

                var shroudPod = new GameObject($"DuctPod_{i}").transform;
                shroudPod.SetParent(root.transform, false);
                shroudPod.localPosition = tip;

                // Rotate hollow Z tube 90 deg X so circular fan faces vertically (Y axis)
                ProceduralModelFactory.CreateMeshPart(shroudPod, "DuctShroud", ductMesh, Vector3.zero, Vector3.one, darkCarbon, Quaternion.Euler(90f, 0f, 0f));
                ProceduralModelFactory.CreateMeshPart(shroudPod, "StatorRing", ductMesh, Vector3.zero, new Vector3(0.84f, 0.84f, 0.45f), rotorGlowMat, Quaternion.Euler(90f, 0f, 0f));

                var rotorSpin = ProceduralModelFactory.CreateMeshPart(shroudPod, "Propeller", propMesh, Vector3.zero, new Vector3(0.88f, 1f, 0.88f), armorMat);
                target.Rotors.Add(rotorSpin.transform);
            }

            AttachHpBar(target, 0.44f);

            var hitCol = root.AddComponent<SphereCollider>();
            hitCol.radius = 0.56f;
            return target;
        }

        private VirtualCombatantTarget CreateHumanoidPracticeTarget(string callsign, float angle, float radius)
        {
            var root = new GameObject(callsign);
            Color suitColor = new Color(0.16f, 0.22f, 0.32f);
            Material suitMat = MaterialFactory.Create(suitColor, 0.35f, true, 0.35f);
            Material armorMat = MaterialFactory.Create(new Color(0.15f, 0.85f, 1f), 0.3f, true, 1.4f);
            Material headMat = MaterialFactory.Create(new Color(0.88f, 0.72f, 0.60f), 0.35f);

            var torso = AddPrimitive(root.transform, PrimitiveType.Capsule, new Vector3(0f, 0.92f, 0f), new Vector3(0.52f, 0.62f, 0.34f), suitMat);
            ProceduralModelFactory.CreateMeshPart(root.transform, "ChestPlate", ProceduralModelFactory.GetBeveledBoxMesh(), new Vector3(0f, 1.05f, 0.14f), new Vector3(0.34f, 0.28f, 0.12f), armorMat);
            var head = AddPrimitive(root.transform, PrimitiveType.Sphere, new Vector3(0f, 1.66f, 0f), Vector3.one * 0.30f, headMat);

            var target = root.AddComponent<VirtualCombatantTarget>();
            target.TargetCallsign = callsign;
            target.IsDrone = false;
            target.Hp = 320;
            target.MaxHp = 320;
            target.OrbitAngle = angle;
            target.OrbitRadius = radius;
            target.OrbitSpeed = Random.Range(0.22f, 0.38f);
            target.HeightOffset = 0f;
            target.NextFireTime = Time.time + Random.Range(3.2f, 5.0f);
            target.HeadTransform = head.transform;
            target.BaseBodyColor = suitColor;
            target.FlashRenderers.Add(torso.GetComponent<Renderer>());

            AttachHpBar(target, 2.05f);

            var cap = root.AddComponent<CapsuleCollider>();
            cap.center = new Vector3(0f, 1.0f, 0f);
            cap.radius = 0.42f;
            cap.height = 1.95f;
            return target;
        }

        private static void AttachHpBar(VirtualCombatantTarget target, float localY)
        {
            var barRoot = new GameObject("HpBar").transform;
            barRoot.SetParent(target.transform, false);
            barRoot.localPosition = new Vector3(0f, localY, 0f);

            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.18f);
            Material bgMat = MaterialFactory.Create(new Color(0.05f, 0.08f, 0.12f), 0.1f);
            Material fillMat = MaterialFactory.Create(new Color(0.18f, 0.94f, 0.52f), 0.1f, true, 1.6f);

            ProceduralModelFactory.CreateMeshPart(barRoot, "Bg", bevel, Vector3.zero, new Vector3(0.58f, 0.056f, 0.012f), bgMat);

            // HpBarRoot rotates +Z toward the camera, so viewer's LEFT is +X; anchor fill pivot at +0.27m so bar drains left-aligned
            var fillPivot = new GameObject("HpBarFillPivot").transform;
            fillPivot.SetParent(barRoot, false);
            fillPivot.localPosition = new Vector3(0.27f, 0f, 0.014f);

            var fillBar = ProceduralModelFactory.CreateMeshPart(fillPivot, "FillBar", bevel, new Vector3(-0.27f, 0f, 0f), new Vector3(0.54f, 0.036f, 0.014f), fillMat);

            target.HpBarRoot = barRoot;
            target.HpBarFillPivot = fillPivot;
            target.HpBarFillRenderer = fillBar.GetComponent<Renderer>();
        }

        private static GameObject AddPrimitive(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }
    }
}
