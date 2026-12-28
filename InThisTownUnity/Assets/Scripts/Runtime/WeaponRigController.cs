using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using InThisTown.Core;

namespace InThisTown.Runtime
{
    /// <summary>
    /// High-detail first-person weapon rig styled after the reference AR shooter:
    /// matte obsidian polymer frames, brushed gunmetal slides with machined serrations,
    /// iconic copper-gold striker backplate & exposed chamber hood, silver stainless magazines,
    /// sculpted tactical gloved hands with bronze/carbon knuckle armor & forearm cuffs,
    /// two-handed canted side-profile reload animation, ejecting brass shell casings,
    /// spire-point tracer bullets, muzzle smoke puffs, and slide lock-back.
    /// </summary>
    public sealed class WeaponRigController : MonoBehaviour
    {
        private sealed class ActiveBullet
        {
            public GameObject Root;
            public GameObject TrailObj;
            public Vector3 StartPos;
            public Vector3 TargetPos;
            public Vector3 HitNormal;
            public bool DidHit;
            public bool IsHeadshot;
            public float Progress;
            public float Speed;
            public bool Active;
        }

        private sealed class ActiveCasing
        {
            public GameObject Go;
            public Vector3 Velocity;
            public Vector3 AngularVel;
            public float ExpireAt;
            public bool Active;
        }

        private sealed class ImpactSpark
        {
            public GameObject Go;
            public Vector3 Velocity;
            public float ExpireAt;
            public bool Active;
        }

        private sealed class SmokePuff
        {
            public GameObject Go;
            public Material Mat;
            public Vector3 Velocity;
            public float StartedAt;
            public float Duration;
            public bool Active;
        }

        private Camera _cam;
        private Transform _rigPivot;
        private Transform _currentModel;
        private Transform _muzzlePoint;
        private Transform _ejectionPort;
        private Transform _laserEmitPoint;
        private Transform _reciprocatingPart;
        private Vector3 _recipBaseLocalPos;
        private Transform _magazinePart;
        private Vector3 _magBaseLocalPos;
        private Transform _leftSupportHand;
        private Vector3 _leftHandBasePos;
        private Quaternion _leftHandBaseRot;
        private Material _magAmmoIndicatorMat;

        private Light _muzzleLight;
        private GameObject _muzzleFlashGroup;
        private LineRenderer _aimLaserLine;

        // Shared reference palette materials (Obsidian + Gunmetal + Copper-Gold + Silver Steel + Tactical Leather)
        private Material _obsidianMat;
        private Material _gunmetalMat;
        private Material _steelBrightMat;
        private Material _copperGoldMat;
        private Material _silverMagMat;
        private Material _darkBoreMat;
        private Material _gloveLeatherMat;
        private Material _knuckleArmorMat;
        private Material _sleeveFabricMat;
        private Material _sightDotMat;

        // Balanced center-bottom framing matching the reference AR view
        private Vector3 _hipLocalPos = new Vector3(0.024f, -0.140f, 0.44f);
        private Vector3 _adsLocalPos = new Vector3(0.0f, -0.095f, 0.30f);
        private Quaternion _hipLocalRot = Quaternion.Euler(0f, -2.5f, 0f);
        // Side-profile canted reload matching reference video (shows gun side, copper chamber & silver mag!)
        private readonly Vector3 _reloadOffset = new Vector3(0.045f, -0.015f, -0.04f);

        private float _recoilZ;
        private float _recoilRotX;
        private float _boltKickZ;
        private float _adsWeight;
        private bool _isReloading;
        private bool _slideLockedBack;
        private float _reloadProgress;
        private float _baseFov = 60f;
        private WeaponDefinition _activeWeapon;
        private Quaternion _lastCamRot;
        private Vector2 _swayOffset;

        private readonly List<ActiveBullet> _bulletPool = new List<ActiveBullet>(10);
        private readonly List<ActiveCasing> _casingPool = new List<ActiveCasing>(14);
        private readonly List<ImpactSpark> _sparkPool = new List<ImpactSpark>(24);
        private readonly List<SmokePuff> _smokePool = new List<SmokePuff>(10);

        public void Initialize(Camera cam)
        {
            _cam = cam;
            _baseFov = cam.fieldOfView;
            _lastCamRot = cam.transform.rotation;

            InitSharedMaterials();

            var rigGo = new GameObject("WeaponRigPivot");
            rigGo.transform.SetParent(_cam.transform, false);
            rigGo.transform.localPosition = _hipLocalPos;
            _rigPivot = rigGo.transform;

            var laserGo = new GameObject("TacticalAimLaser");
            laserGo.transform.SetParent(transform, false);
            _aimLaserLine = laserGo.AddComponent<LineRenderer>();
            _aimLaserLine.positionCount = 2;
            _aimLaserLine.startWidth = 0.0022f;
            _aimLaserLine.endWidth = 0.0009f;
            _aimLaserLine.shadowCastingMode = ShadowCastingMode.Off;
            _aimLaserLine.sharedMaterial = MaterialFactory.Create(new Color(0.95f, 0.56f, 0.22f, 0.48f), 0.1f, true, 2.0f, null, 0f, true);
            _aimLaserLine.enabled = false;

            PrewarmPools();
            EquipWeapon(WeaponCatalog.GetById("LOCUST"));
        }

        private void InitSharedMaterials()
        {
            Texture2D metalTex = ProceduralModelFactory.GetBrushedMetalTexture();
            Texture2D gripTex = ProceduralModelFactory.GetPolymerGripTexture();
            Texture2D carbonTex = ProceduralModelFactory.GetCarbonWeaveTexture();
            Texture2D brassTex = ProceduralModelFactory.GetBrassTexture();
            Texture2D leatherTex = ProceduralModelFactory.GetGloveLeatherTexture();
            Texture2D fabricTex = ProceduralModelFactory.GetTacticalFabricTexture();

            _obsidianMat = MaterialFactory.Create(new Color(0.09f, 0.10f, 0.12f), 0.30f, false, 0f, gripTex, 0.12f);
            _gunmetalMat = MaterialFactory.Create(new Color(0.24f, 0.27f, 0.33f), 0.78f, false, 0f, metalTex, 0.88f);
            _steelBrightMat = MaterialFactory.Create(new Color(0.54f, 0.58f, 0.65f), 0.88f, false, 0f, metalTex, 0.94f);
            _copperGoldMat = MaterialFactory.Create(new Color(0.88f, 0.53f, 0.22f), 0.76f, false, 0f, brassTex, 0.86f);
            _silverMagMat = MaterialFactory.Create(new Color(0.76f, 0.79f, 0.84f), 0.85f, false, 0f, metalTex, 0.92f);
            _darkBoreMat = MaterialFactory.Create(new Color(0.025f, 0.028f, 0.035f), 0.10f, false, 0f, null, 0.25f);
            _gloveLeatherMat = MaterialFactory.Create(new Color(0.11f, 0.11f, 0.13f), 0.42f, false, 0f, leatherTex, 0.14f);
            _knuckleArmorMat = MaterialFactory.Create(new Color(0.32f, 0.29f, 0.22f), 0.72f, false, 0f, carbonTex, 0.62f);
            _sleeveFabricMat = MaterialFactory.Create(new Color(0.13f, 0.14f, 0.16f), 0.24f, false, 0f, fabricTex, 0.08f);
            _sightDotMat = MaterialFactory.Create(new Color(0.95f, 0.98f, 1f), 0.1f, true, 2.8f);
        }

        public void EquipWeapon(WeaponDefinition weapon)
        {
            _activeWeapon = weapon ?? WeaponCatalog.GetById("LOCUST");
            _slideLockedBack = false;
            _boltKickZ = 0f;
            if (_currentModel != null) Destroy(_currentModel.gameObject);

            _reciprocatingPart = null;
            _magazinePart = null;
            _leftSupportHand = null;
            _ejectionPort = null;
            _laserEmitPoint = null;
            _magAmmoIndicatorMat = null;

            if (_activeWeapon.Id == "WARDEN_9")
            {
                // Matches reference video pistol close center-bottom two-handed stance!
                _hipLocalPos = new Vector3(0.012f, -0.102f, 0.355f);
                _adsLocalPos = new Vector3(0.0f, -0.056f, 0.285f);
                _hipLocalRot = Quaternion.Euler(0f, -1.5f, 0f);
                _currentModel = BuildWardenPistolModel();
            }
            else if (_activeWeapon.Id == "VIPER_V")
            {
                _hipLocalPos = new Vector3(0.024f, -0.130f, 0.445f);
                _adsLocalPos = new Vector3(0.0f, -0.095f, 0.295f);
                _hipLocalRot = Quaternion.Euler(0f, -2.5f, 0f);
                _currentModel = BuildViperModel();
            }
            else
            {
                _hipLocalPos = new Vector3(0.026f, -0.136f, 0.445f);
                _adsLocalPos = new Vector3(0.0f, -0.100f, 0.295f);
                _hipLocalRot = Quaternion.Euler(0f, -3.0f, 0f);
                _currentModel = BuildLocustModel();
            }

            _currentModel.SetParent(_rigPivot, false);
            CreateMuzzleEffects();
        }

        public void SetMagazineState(int currentMag, int maxMag, bool isReloading, float reloadProgress01)
        {
            _slideLockedBack = (_activeWeapon != null && _activeWeapon.Id == "WARDEN_9" && currentMag <= 0 && !isReloading);
            _reloadProgress = Mathf.Clamp01(reloadProgress01);

            if (_magAmmoIndicatorMat != null && maxMag > 0)
            {
                float ratio = Mathf.Clamp01(currentMag / (float)maxMag);
                Color c = Color.Lerp(new Color(1f, 0.25f, 0.20f), new Color(0.95f, 0.62f, 0.24f), ratio);
                _magAmmoIndicatorMat.color = c;
                if (_magAmmoIndicatorMat.HasProperty("_BaseColor")) _magAmmoIndicatorMat.SetColor("_BaseColor", c);
                if (_magAmmoIndicatorMat.HasProperty("_EmissionColor")) _magAmmoIndicatorMat.SetColor("_EmissionColor", c * (0.7f + ratio * 1.4f));
            }
        }

        public void ResetRigVisuals()
        {
            _adsWeight = 0f;
            _recoilZ = 0f;
            _recoilRotX = 0f;
            _boltKickZ = 0f;
            _isReloading = false;
            _slideLockedBack = false;
            _swayOffset = Vector2.zero;
            if (_cam != null) _cam.fieldOfView = _baseFov;
            if (_aimLaserLine != null) _aimLaserLine.enabled = false;
            if (_muzzleLight != null) _muzzleLight.enabled = false;
            if (_muzzleFlashGroup != null) _muzzleFlashGroup.SetActive(false);

            for (int i = 0; i < _bulletPool.Count; i++)
            {
                _bulletPool[i].Active = false;
                if (_bulletPool[i].Root != null) _bulletPool[i].Root.SetActive(false);
            }
            for (int i = 0; i < _casingPool.Count; i++)
            {
                _casingPool[i].Active = false;
                if (_casingPool[i].Go != null) _casingPool[i].Go.SetActive(false);
            }
            for (int i = 0; i < _sparkPool.Count; i++)
            {
                _sparkPool[i].Active = false;
                if (_sparkPool[i].Go != null) _sparkPool[i].Go.SetActive(false);
            }
            for (int i = 0; i < _smokePool.Count; i++)
            {
                _smokePool[i].Active = false;
                if (_smokePool[i].Go != null) _smokePool[i].Go.SetActive(false);
            }
        }

        public void UpdateRig(bool isAiming, bool isReloading)
        {
            float dt = Time.deltaTime;
            if (dt <= 0.0001f) return;

            UpdatePooledProjectiles();
            UpdatePooledCasings();
            UpdatePooledSparks();
            UpdatePooledSmoke();

            if (_rigPivot == null || _cam == null) return;
            _isReloading = isReloading;

            float targetAds = (isAiming && !isReloading) ? 1f : 0f;
            _adsWeight = Mathf.Lerp(_adsWeight, targetAds, dt * 16f);
            _recoilZ = Mathf.Lerp(_recoilZ, 0f, dt * 18f);
            _recoilRotX = Mathf.Lerp(_recoilRotX, 0f, dt * 16f);
            _boltKickZ = Mathf.Lerp(_boltKickZ, 0f, dt * 26f);

            // Animate physical blowback slide / bolt (or lock open when empty!)
            if (_reciprocatingPart != null)
            {
                float lockOffset = _slideLockedBack ? -0.048f : 0f;
                float reloadRack = (isReloading && _reloadProgress > 0.78f)
                    ? Mathf.Sin((_reloadProgress - 0.78f) / 0.22f * Mathf.PI) * 0.044f
                    : 0f;
                float kick = Mathf.Max(Mathf.Max(_boltKickZ, Mathf.Abs(lockOffset)), reloadRack);
                _reciprocatingPart.localPosition = _recipBaseLocalPos + new Vector3(0f, 0f, -kick);
            }

            // Two-handed reload animation matching reference video: drop silver mag + left hand inserts fresh mag
            float magDrop = 0f;
            if (_isReloading)
            {
                magDrop = _reloadProgress < 0.55f
                    ? Mathf.Clamp01(_reloadProgress / 0.35f) * 0.145f
                    : Mathf.Clamp01(1f - (_reloadProgress - 0.55f) / 0.25f) * 0.145f;
            }
            if (_magazinePart != null)
            {
                _magazinePart.localPosition = _magBaseLocalPos + new Vector3(0f, -magDrop, _isReloading ? -magDrop * 0.26f : 0f);
            }
            if (_leftSupportHand != null)
            {
                if (_isReloading)
                {
                    float grabWeight = Mathf.Sin(_reloadProgress * Mathf.PI);
                    Vector3 magTarget = _magBaseLocalPos + new Vector3(-0.042f, -magDrop + 0.015f, -magDrop * 0.2f);
                    _leftSupportHand.localPosition = Vector3.Lerp(_leftHandBasePos, magTarget, grabWeight);
                    _leftSupportHand.localRotation = Quaternion.Slerp(_leftHandBaseRot, Quaternion.Euler(-18f, 26f, -20f), grabWeight);
                }
                else
                {
                    _leftSupportHand.localPosition = Vector3.Lerp(_leftSupportHand.localPosition, _leftHandBasePos, dt * 16f);
                    _leftSupportHand.localRotation = Quaternion.Slerp(_leftSupportHand.localRotation, _leftHandBaseRot, dt * 16f);
                }
            }

            // Subtle inertia sway
            Quaternion deltaRot = _cam.transform.rotation * Quaternion.Inverse(_lastCamRot);
            _lastCamRot = _cam.transform.rotation;
            deltaRot.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            float swayScale = Mathf.Lerp(0.0020f, 0.0004f, _adsWeight);
            Vector2 targetSway = new Vector2(
                Mathf.Clamp(-axis.y * angle * swayScale, -0.020f, 0.020f),
                Mathf.Clamp(axis.x * angle * swayScale, -0.015f, 0.015f)
            );
            _swayOffset = Vector2.Lerp(_swayOffset, targetSway, dt * 12f);

            float bob = Mathf.Sin(Time.time * 2.2f) * 0.0018f * (1f - _adsWeight);
            float reloadWeight = _isReloading ? Mathf.Sin(_reloadProgress * Mathf.PI) : 0f;

            Vector3 targetPos = Vector3.Lerp(_hipLocalPos, _adsLocalPos, _adsWeight);
            targetPos += _reloadOffset * reloadWeight;
            targetPos.x += _swayOffset.x;
            targetPos.y += _swayOffset.y + bob;
            targetPos.z -= _recoilZ;

            _rigPivot.localPosition = Vector3.Lerp(_rigPivot.localPosition, targetPos, dt * 22f);

            // Signature side-profile reload tilt matching video frames 00:16, 00:17, 00:40!
            Quaternion baseHipAds = Quaternion.Slerp(_hipLocalRot, Quaternion.identity, _adsWeight);
            Quaternion reloadRot = Quaternion.Euler(14f * reloadWeight, -54f * reloadWeight, -26f * reloadWeight);
            Quaternion swayRot = Quaternion.Euler(-_recoilRotX, _swayOffset.x * 65f, -_swayOffset.x * 95f);
            _rigPivot.localRotation = Quaternion.Slerp(_rigPivot.localRotation, baseHipAds * reloadRot * swayRot, dt * 18f);

            float adsFov = _activeWeapon != null ? _activeWeapon.AdsFov : 48f;
            _cam.fieldOfView = Mathf.Lerp(_baseFov, adsFov, _adsWeight);

            UpdateLaserSight();
        }

        public void TriggerFireEffect(Vector3 hitWorldPoint, bool didHit = false, Vector3? hitNormal = null, bool isHeadshot = false)
        {
            bool isPistol = _activeWeapon != null && _activeWeapon.Id == "WARDEN_9";
            float adsReduce = Mathf.Lerp(1f, 0.52f, _adsWeight);
            _recoilZ = (isPistol ? 0.052f : 0.026f) * adsReduce;
            _recoilRotX = (isPistol ? 8.8f : 3.0f) * adsReduce;
            _boltKickZ = isPistol ? 0.052f : 0.036f;

            SpawnPooledBullet(hitWorldPoint, didHit, hitNormal ?? -_cam.transform.forward, isHeadshot);
            SpawnPooledCasing();
            SpawnPooledSmoke();
            StartCoroutine(ShowMuzzleFlashRoutine());
        }

        private void UpdateLaserSight()
        {
            if (_aimLaserLine == null || _laserEmitPoint == null || _isReloading || !_rigPivot.gameObject.activeInHierarchy)
            {
                if (_aimLaserLine != null && _aimLaserLine.enabled) _aimLaserLine.enabled = false;
                return;
            }

            if (_adsWeight < 0.15f)
            {
                if (_aimLaserLine.enabled) _aimLaserLine.enabled = false;
                return;
            }

            _aimLaserLine.enabled = true;
            Vector3 origin = _laserEmitPoint.position;
            Vector3 end = _cam.transform.position + _cam.transform.forward * 14f;
            if (Physics.Raycast(_cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)), out RaycastHit hit, 25f))
            {
                end = hit.point;
            }
            _aimLaserLine.SetPosition(0, origin);
            _aimLaserLine.SetPosition(1, end);
        }

        private IEnumerator ShowMuzzleFlashRoutine()
        {
            if (_muzzleLight != null) _muzzleLight.enabled = true;
            if (_muzzleFlashGroup != null)
            {
                _muzzleFlashGroup.SetActive(true);
                _muzzleFlashGroup.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 180f));
                _muzzleFlashGroup.transform.localScale = Vector3.one * Random.Range(0.85f, 1.25f);
            }

            yield return new WaitForSeconds(0.042f);

            if (_muzzleLight != null) _muzzleLight.enabled = false;
            if (_muzzleFlashGroup != null) _muzzleFlashGroup.SetActive(false);
        }

        private void PrewarmPools()
        {
            Mesh bulletMesh = ProceduralModelFactory.GetBulletWarheadMesh();
            Mesh casingMesh = ProceduralModelFactory.GetShellCasingMesh();
            Mesh bevelMesh = ProceduralModelFactory.GetBeveledBoxMesh(0.18f);

            Material brassMat = MaterialFactory.Create(new Color(0.95f, 0.72f, 0.30f), 0.78f, true, 0.8f, ProceduralModelFactory.GetBrassTexture(), 0.9f);
            Material tracerMat = MaterialFactory.Create(new Color(1f, 0.76f, 0.32f, 0.92f), 0.2f, true, 3.4f);
            Material casingMat = MaterialFactory.Create(new Color(0.92f, 0.68f, 0.26f), 0.85f, false, 0f, ProceduralModelFactory.GetBrassTexture(), 0.90f);
            Material sparkMat = MaterialFactory.Create(new Color(1f, 0.72f, 0.24f), 0.2f, true, 3.4f);

            for (int i = 0; i < 10; i++)
            {
                var root = new GameObject($"BulletProj_{i}");
                root.transform.SetParent(transform, false);
                ProceduralModelFactory.CreateMeshPart(root.transform, "Warhead", bulletMesh, Vector3.zero, Vector3.one * 1.45f, brassMat);
                var trail = ProceduralModelFactory.CreateMeshPart(root.transform, "TracerTail", bevelMesh, new Vector3(0f, 0f, -0.18f), new Vector3(0.011f, 0.011f, 0.34f), tracerMat);
                root.SetActive(false);
                _bulletPool.Add(new ActiveBullet { Root = root, TrailObj = trail });
            }

            for (int i = 0; i < 14; i++)
            {
                // Slightly upscaled shell casing so spinning brass pops dramatically like frames 00:39/00:43!
                var casing = ProceduralModelFactory.CreateMeshPart(transform, $"BrassCasing_{i}", casingMesh, Vector3.zero, Vector3.one * 1.85f, casingMat);
                casing.SetActive(false);
                _casingPool.Add(new ActiveCasing { Go = casing });
            }

            for (int i = 0; i < 24; i++)
            {
                var sp = ProceduralModelFactory.CreateMeshPart(transform, $"ImpactSpark_{i}", bevelMesh, Vector3.zero, Vector3.one * 0.018f, sparkMat);
                sp.SetActive(false);
                _sparkPool.Add(new ImpactSpark { Go = sp });
            }

            for (int i = 0; i < 10; i++)
            {
                Material smokeMat = MaterialFactory.Create(new Color(0.90f, 0.92f, 0.95f, 0.34f), 0.05f, false, 0f, null, 0f, true);
                var puff = AddPrimitivePart(transform, $"MuzzleSmoke_{i}", PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.028f, smokeMat);
                puff.SetActive(false);
                _smokePool.Add(new SmokePuff { Go = puff, Mat = smokeMat });
            }
        }

        private void SpawnPooledBullet(Vector3 targetPoint, bool didHit, Vector3 hitNormal, bool isHeadshot)
        {
            if (_muzzlePoint == null || _cam == null) return;
            for (int i = 0; i < _bulletPool.Count; i++)
            {
                ActiveBullet b = _bulletPool[i];
                if (!b.Active)
                {
                    Vector3 start = _muzzlePoint.position;
                    b.StartPos = start;
                    b.TargetPos = targetPoint;
                    b.HitNormal = hitNormal.sqrMagnitude > 0.01f ? hitNormal.normalized : -_cam.transform.forward;
                    b.DidHit = didHit;
                    b.IsHeadshot = isHeadshot;
                    b.Progress = 0f;
                    b.Speed = 95f;
                    b.Active = true;
                    b.Root.transform.position = start;
                    float segDist = Vector3.Distance(start, targetPoint);
                    if (b.TrailObj != null)
                    {
                        float tailLen = Mathf.Clamp(segDist * 0.65f, 0.04f, 0.34f);
                        b.TrailObj.transform.localPosition = new Vector3(0f, 0f, -tailLen * 0.5f);
                        b.TrailObj.transform.localScale = new Vector3(0.011f, 0.011f, tailLen);
                    }
                    Vector3 dir = (targetPoint - start).normalized;
                    if (dir.sqrMagnitude > 0.001f) b.Root.transform.rotation = Quaternion.LookRotation(dir);
                    b.Root.SetActive(true);
                    return;
                }
            }
        }

        private void SpawnPooledCasing()
        {
            if (_ejectionPort == null || _cam == null) return;
            for (int i = 0; i < _casingPool.Count; i++)
            {
                ActiveCasing c = _casingPool[i];
                if (!c.Active)
                {
                    c.Active = true;
                    c.Go.transform.position = _ejectionPort.position;
                    c.Go.transform.rotation = _ejectionPort.rotation * Quaternion.Euler(0f, 90f, 0f);
                    c.Velocity = _cam.transform.right * Random.Range(0.75f, 1.45f)
                               + _cam.transform.up * Random.Range(1.75f, 2.35f)
                               - _cam.transform.forward * Random.Range(0.15f, 0.55f);
                    c.AngularVel = new Vector3(Random.Range(540f, 980f), Random.Range(380f, 760f), Random.Range(520f, 960f));
                    c.ExpireAt = Time.time + 0.85f;
                    c.Go.SetActive(true);
                    return;
                }
            }
        }

        private void SpawnPooledSmoke()
        {
            if (_muzzlePoint == null || _cam == null) return;
            for (int i = 0; i < _smokePool.Count; i++)
            {
                SmokePuff s = _smokePool[i];
                if (!s.Active)
                {
                    s.Active = true;
                    s.StartedAt = Time.time;
                    s.Duration = Random.Range(0.30f, 0.48f);
                    s.Go.transform.position = _muzzlePoint.position + _cam.transform.forward * 0.02f;
                    s.Go.transform.localScale = Vector3.one * 0.025f;
                    s.Velocity = _cam.transform.forward * Random.Range(0.22f, 0.45f)
                               + _cam.transform.up * Random.Range(0.22f, 0.38f)
                               + _cam.transform.right * Random.Range(-0.10f, 0.10f);
                    s.Go.SetActive(true);
                    return;
                }
            }
        }

        private void SpawnImpactSparks(Vector3 pos, Vector3 normal, int count)
        {
            int spawned = 0;
            for (int i = 0; i < _sparkPool.Count && spawned < count; i++)
            {
                ImpactSpark sp = _sparkPool[i];
                if (!sp.Active)
                {
                    sp.Active = true;
                    sp.Go.transform.position = pos;
                    sp.Go.transform.localScale = Vector3.one * Random.Range(0.015f, 0.032f);
                    Vector3 reflect = (normal + Random.onUnitSphere * 0.75f).normalized;
                    sp.Velocity = reflect * Random.Range(2.4f, 5.2f);
                    sp.ExpireAt = Time.time + 0.26f;
                    sp.Go.SetActive(true);
                    spawned++;
                }
            }
        }

        private void UpdatePooledProjectiles()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < _bulletPool.Count; i++)
            {
                ActiveBullet b = _bulletPool[i];
                if (!b.Active) continue;
                float dist = Mathf.Max(0.25f, Vector3.Distance(b.StartPos, b.TargetPos));
                b.Progress += (b.Speed * dt) / dist;
                if (b.Progress >= 1f)
                {
                    b.Active = false;
                    b.Root.SetActive(false);
                    if (b.DidHit)
                    {
                        SpawnImpactSparks(b.TargetPos, b.HitNormal, b.IsHeadshot ? 8 : 5);
                    }
                    continue;
                }
                b.Root.transform.position = Vector3.Lerp(b.StartPos, b.TargetPos, b.Progress);
            }
        }

        private void UpdatePooledCasings()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < _casingPool.Count; i++)
            {
                ActiveCasing c = _casingPool[i];
                if (!c.Active) continue;
                if (Time.time >= c.ExpireAt)
                {
                    c.Active = false;
                    c.Go.SetActive(false);
                    continue;
                }
                c.Velocity.y -= 9.81f * dt;
                c.Go.transform.position += c.Velocity * dt;
                c.Go.transform.Rotate(c.AngularVel * dt, Space.Self);
            }
        }

        private void UpdatePooledSparks()
        {
            float dt = Time.deltaTime;
            Vector3 camPos = _cam != null ? _cam.transform.position : Vector3.zero;
            for (int i = 0; i < _sparkPool.Count; i++)
            {
                ImpactSpark s = _sparkPool[i];
                if (!s.Active) continue;
                if (Time.time >= s.ExpireAt || Vector3.Distance(s.Go.transform.position, camPos) < 0.35f)
                {
                    s.Active = false;
                    s.Go.SetActive(false);
                    continue;
                }
                s.Velocity.y -= 7.5f * dt;
                s.Go.transform.position += s.Velocity * dt;
                s.Go.transform.localScale *= Mathf.Max(0.2f, 1f - dt * 3.2f);
            }
        }

        private void UpdatePooledSmoke()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < _smokePool.Count; i++)
            {
                SmokePuff s = _smokePool[i];
                if (!s.Active) continue;
                float age = (Time.time - s.StartedAt) / Mathf.Max(0.05f, s.Duration);
                if (age >= 1f)
                {
                    s.Active = false;
                    s.Go.SetActive(false);
                    continue;
                }
                s.Go.transform.position += s.Velocity * dt;
                s.Go.transform.localScale = Vector3.one * Mathf.Lerp(0.025f, 0.115f, age);
                float alpha = (1f - age) * 0.30f;
                Color c = new Color(0.90f, 0.92f, 0.95f, alpha);
                s.Mat.color = c;
                if (s.Mat.HasProperty("_BaseColor")) s.Mat.SetColor("_BaseColor", c);
            }
        }

        private void CreateMuzzleEffects()
        {
            if (_muzzlePoint == null) _muzzlePoint = new GameObject("MuzzlePoint").transform;
            _muzzlePoint.SetParent(_currentModel, false);
            _muzzlePoint.localPosition = _activeWeapon.Id == "WARDEN_9"
                ? new Vector3(0f, 0.026f, 0.255f)
                : new Vector3(0f, 0.024f, 0.395f);

            var lightGo = new GameObject("MuzzleLight");
            lightGo.transform.SetParent(_muzzlePoint, false);
            _muzzleLight = lightGo.AddComponent<Light>();
            _muzzleLight.type = LightType.Point;
            _muzzleLight.color = new Color(1f, 0.72f, 0.34f);
            _muzzleLight.intensity = 3.2f;
            _muzzleLight.range = 5.2f;
            _muzzleLight.enabled = false;

            _muzzleFlashGroup = new GameObject("MuzzleFlashStar");
            _muzzleFlashGroup.transform.SetParent(_muzzlePoint, false);
            Material flashMat = MaterialFactory.Create(new Color(1f, 0.70f, 0.22f), 0.1f, true, 3.6f);
            Material coreMat = MaterialFactory.Create(Color.white, 0.1f, true, 4.0f);

            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.18f);
            AddPrimitivePart(_muzzleFlashGroup.transform, "Core", PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.032f, coreMat);
            ProceduralModelFactory.CreateMeshPart(_muzzleFlashGroup.transform, "SpikeH", bevel, Vector3.zero, new Vector3(0.095f, 0.012f, 0.012f), flashMat);
            ProceduralModelFactory.CreateMeshPart(_muzzleFlashGroup.transform, "SpikeV", bevel, Vector3.zero, new Vector3(0.012f, 0.095f, 0.012f), flashMat);
            ProceduralModelFactory.CreateMeshPart(_muzzleFlashGroup.transform, "ConeZ", bevel, new Vector3(0f, 0f, 0.044f), new Vector3(0.015f, 0.015f, 0.090f), flashMat);
            _muzzleFlashGroup.SetActive(false);
        }

        // ---- Sculpted First-Person Tactical Gloved Hands + Carbon/Bronze Knuckle Armor + Forearms ----
        private Transform BuildGlovedHand(Transform parent, string name, Vector3 pos, Quaternion rot, bool isLeft, bool pistolSupport)
        {
            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.22f);
            var hand = new GameObject(name).transform;
            hand.SetParent(parent, false);
            hand.localPosition = pos;
            hand.localRotation = rot;

            float mirror = isLeft ? -1f : 1f;

            // Sculpted palm pad
            ProceduralModelFactory.CreateMeshPart(hand, "Palm", bevel, new Vector3(0f, -0.008f, -0.012f), new Vector3(0.052f, 0.072f, 0.078f), _gloveLeatherMat);

            // Armored bronze-carbon knuckle guard across top/back of hand (iconic highlight seen in video 00:14/00:18/00:42!)
            ProceduralModelFactory.CreateMeshPart(hand, "KnucklePlate", bevel, new Vector3(mirror * 0.014f, 0.024f, -0.004f), new Vector3(0.046f, 0.022f, 0.052f), _knuckleArmorMat, Quaternion.Euler(10f, 0f, mirror * -16f));

            // 4 articulated curved fingers wrapping around the grip
            for (int f = 0; f < 4; f++)
            {
                float fy = 0.018f - f * 0.0175f;
                ProceduralModelFactory.CreateMeshPart(hand, $"FingerProx_{f}", bevel, new Vector3(-mirror * 0.016f, fy, 0.028f), new Vector3(0.036f, 0.015f, 0.036f), _gloveLeatherMat, Quaternion.Euler(0f, mirror * 24f, 0f));
                ProceduralModelFactory.CreateMeshPart(hand, $"FingerDist_{f}", bevel, new Vector3(-mirror * 0.034f, fy, 0.032f), new Vector3(0.026f, 0.014f, 0.024f), _gloveLeatherMat, Quaternion.Euler(0f, mirror * 62f, 0f));
            }

            // Thumb curving forward along the frame
            Vector3 thumbPos = pistolSupport ? new Vector3(-mirror * 0.012f, 0.030f, 0.032f) : new Vector3(-mirror * 0.022f, 0.028f, 0.024f);
            ProceduralModelFactory.CreateMeshPart(hand, "Thumb", bevel, thumbPos, new Vector3(0.018f, 0.020f, 0.052f), _gloveLeatherMat, Quaternion.Euler(-8f, -mirror * 12f, 0f));

            // Wrist strap + ribbed nylon tactical cuff + forearm jacket sleeve extending cleanly off bottom edge
            ProceduralModelFactory.CreateMeshPart(hand, "WristStrap", bevel, new Vector3(mirror * 0.008f, -0.020f, -0.056f), new Vector3(0.054f, 0.062f, 0.032f), _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(hand, "ForearmSleeve", bevel, new Vector3(mirror * 0.026f, -0.052f, -0.155f), new Vector3(0.068f, 0.072f, 0.195f), _sleeveFabricMat, Quaternion.Euler(14f, mirror * -12f, 0f));

            return hand;
        }

        private Transform BuildWardenPistolModel()
        {
            var root = new GameObject("Weapon_WARDEN_9").transform;
            _magAmmoIndicatorMat = MaterialFactory.Create(new Color(0.95f, 0.62f, 0.24f), 0.2f, true, 1.8f);
            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.16f);

            // Obsidian Stippled Polymer Frame + Beavertail + Rail
            ProceduralModelFactory.CreateMeshPart(root, "Frame", bevel, new Vector3(0f, -0.011f, 0.07f), new Vector3(0.034f, 0.026f, 0.255f), _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "Grip", bevel, new Vector3(0f, -0.076f, -0.022f), new Vector3(0.035f, 0.122f, 0.056f), _obsidianMat, Quaternion.Euler(-16f, 0f, 0f));
            ProceduralModelFactory.CreateMeshPart(root, "TriggerGuard", bevel, new Vector3(0f, -0.042f, 0.046f), new Vector3(0.014f, 0.008f, 0.058f), _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "Trigger", bevel, new Vector3(0f, -0.025f, 0.042f), new Vector3(0.007f, 0.024f, 0.012f), _copperGoldMat, Quaternion.Euler(20f, 0f, 0f));

            // Iconic COPPER-GOLD Exposed Chamber & Barrel Hood (matches video frames 00:16, 00:17, 00:19, 00:40!)
            Mesh barrelTube = ProceduralModelFactory.GetHollowTubeMesh("warden_barrel_gold", 0.0085f, 0.0046f, 0.242f, 14);
            ProceduralModelFactory.CreateMeshPart(root, "CopperBarrel", barrelTube, new Vector3(0f, 0.025f, 0.118f), Vector3.one, _copperGoldMat);
            ProceduralModelFactory.CreateMeshPart(root, "CopperChamberHood", bevel, new Vector3(0f, 0.028f, 0.070f), new Vector3(0.025f, 0.023f, 0.048f), _copperGoldMat);
            ProceduralModelFactory.CreateMeshPart(root, "MuzzleBore", bevel, new Vector3(0f, 0.025f, 0.232f), new Vector3(0.009f, 0.009f, 0.02f), _darkBoreMat);

            // Reciprocating Brushed Gunmetal Blowback Slide + Front/Rear Serrations + Copper-Gold Rear Striker Plate!
            var slideGroup = new GameObject("BlowbackSlideGroup").transform;
            slideGroup.SetParent(root, false);
            slideGroup.localPosition = new Vector3(0f, 0.025f, 0.080f);
            _reciprocatingPart = slideGroup;
            _recipBaseLocalPos = slideGroup.localPosition;

            ProceduralModelFactory.CreateMeshPart(slideGroup, "SlideBody", bevel, Vector3.zero, new Vector3(0.039f, 0.038f, 0.278f), _gunmetalMat);
            ProceduralModelFactory.CreateMeshPart(slideGroup, "TopFlatCut", bevel, new Vector3(0f, 0.019f, 0.004f), new Vector3(0.028f, 0.005f, 0.268f), _obsidianMat);

            // Diagonal side serrations (rear & front)
            for (int s = 0; s < 5; s++)
            {
                ProceduralModelFactory.CreateMeshPart(slideGroup, $"RearSerr_{s}", bevel, new Vector3(0f, 0f, -0.106f + s * 0.0115f), new Vector3(0.041f, 0.032f, 0.004f), _obsidianMat, Quaternion.Euler(14f, 0f, 0f));
                if (s < 3)
                {
                    ProceduralModelFactory.CreateMeshPart(slideGroup, $"FrontSerr_{s}", bevel, new Vector3(0f, 0f, 0.072f + s * 0.0115f), new Vector3(0.041f, 0.032f, 0.004f), _obsidianMat, Quaternion.Euler(14f, 0f, 0f));
                }
            }

            // Iconic COPPER-GOLD rectangular rear backplate (center-view highlight seen in ALL frames!)
            ProceduralModelFactory.CreateMeshPart(slideGroup, "CopperBackplate", bevel, new Vector3(0f, -0.002f, -0.139f), new Vector3(0.024f, 0.028f, 0.006f), _copperGoldMat);

            // Crisp low-profile box iron sights with glowing center dot
            ProceduralModelFactory.CreateMeshPart(slideGroup, "RearNotchL", bevel, new Vector3(-0.012f, 0.026f, -0.122f), new Vector3(0.008f, 0.014f, 0.014f), _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(slideGroup, "RearNotchR", bevel, new Vector3(0.012f, 0.026f, -0.122f), new Vector3(0.008f, 0.014f, 0.014f), _obsidianMat);
            AddPrimitivePart(slideGroup, "RearDotL", PrimitiveType.Sphere, new Vector3(-0.012f, 0.028f, -0.129f), Vector3.one * 0.0038f, _sightDotMat);
            AddPrimitivePart(slideGroup, "RearDotR", PrimitiveType.Sphere, new Vector3(0.012f, 0.028f, -0.129f), Vector3.one * 0.0038f, _sightDotMat);
            ProceduralModelFactory.CreateMeshPart(slideGroup, "FrontPost", bevel, new Vector3(0f, 0.025f, 0.122f), new Vector3(0.006f, 0.014f, 0.012f), _obsidianMat);
            AddPrimitivePart(slideGroup, "FrontDot", PrimitiveType.Sphere, new Vector3(0f, 0.031f, 0.122f), Vector3.one * 0.0048f, _sightDotMat);

            var ejectGo = new GameObject("EjectionPortPoint");
            ejectGo.transform.SetParent(root, false);
            ejectGo.transform.localPosition = new Vector3(0.024f, 0.036f, 0.072f);
            _ejectionPort = ejectGo.transform;

            // Brushed SILVER Stainless Magazine (slides diagonally out on reload just like 00:17 & 00:40!)
            var magRoot = new GameObject("SilverMagazine").transform;
            magRoot.SetParent(root, false);
            magRoot.localPosition = new Vector3(0f, -0.095f, -0.028f);
            _magazinePart = magRoot;
            _magBaseLocalPos = magRoot.localPosition;
            ProceduralModelFactory.CreateMeshPart(magRoot, "MagSteelBody", bevel, Vector3.zero, new Vector3(0.028f, 0.092f, 0.046f), _silverMagMat, Quaternion.Euler(-16f, 0f, 0f));
            ProceduralModelFactory.CreateMeshPart(magRoot, "MagBasePlate", bevel, new Vector3(0f, -0.048f, -0.012f), new Vector3(0.036f, 0.015f, 0.058f), _obsidianMat, Quaternion.Euler(-16f, 0f, 0f));
            ProceduralModelFactory.CreateMeshPart(magRoot, "MagFollowerGold", bevel, new Vector3(0f, 0.044f, 0.012f), new Vector3(0.022f, 0.008f, 0.036f), _copperGoldMat, Quaternion.Euler(-16f, 0f, 0f));

            // Compact Underbarrel Laser Module
            ProceduralModelFactory.CreateMeshPart(root, "LaserRail", bevel, new Vector3(0f, -0.029f, 0.165f), new Vector3(0.025f, 0.020f, 0.068f), _obsidianMat);
            var laserLens = AddPrimitivePart(root, "LaserDot", PrimitiveType.Sphere, new Vector3(0f, -0.029f, 0.200f), Vector3.one * 0.008f, _copperGoldMat);
            _laserEmitPoint = laserLens.transform;

            // TWO-HANDED TACTICAL GLOVED HANDS holding the pistol firmly!
            BuildGlovedHand(root, "RightGlovedHand", new Vector3(0.028f, -0.058f, -0.025f), Quaternion.Euler(10f, -8f, 0f), false, false);
            _leftSupportHand = BuildGlovedHand(root, "LeftGlovedHand", new Vector3(-0.038f, -0.056f, 0.005f), Quaternion.Euler(10f, 16f, 10f), true, true);
            _leftHandBasePos = _leftSupportHand.localPosition;
            _leftHandBaseRot = _leftSupportHand.localRotation;
            return root;
        }

        private Transform BuildLocustModel()
        {
            var root = new GameObject("Weapon_LOCUST").transform;
            _magAmmoIndicatorMat = MaterialFactory.Create(new Color(0.95f, 0.62f, 0.24f), 0.2f, true, 1.8f);
            Material glassLensMat = MaterialFactory.Create(new Color(0.88f, 0.94f, 1f, 0.07f), 0.98f, false, 0f, null, 0.12f, true);
            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.14f);

            // Obsidian Bullpup P90 Chassis + Brushed Gunmetal Upper + Copper-Gold Accent Plates
            Vector2[] lowerProfile =
            {
                new Vector2(-0.25f, -0.075f),
                new Vector2(0.16f, -0.072f),
                new Vector2(0.25f, -0.025f),
                new Vector2(0.25f, 0.025f),
                new Vector2(0.08f, 0.048f),
                new Vector2(-0.25f, 0.036f)
            };
            Mesh chassisMesh = ProceduralModelFactory.CreateExtrudedSideProfileMesh("locust_chassis", lowerProfile, 0.054f, 0.006f);
            ProceduralModelFactory.CreateMeshPart(root, "ChassisHull", chassisMesh, Vector3.zero, Vector3.one, _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "CopperRearPlate", bevel, new Vector3(0f, 0.008f, -0.248f), new Vector3(0.042f, 0.068f, 0.012f), _copperGoldMat);
            ProceduralModelFactory.CreateMeshPart(root, "ButtPad", bevel, new Vector3(0f, -0.020f, -0.258f), new Vector3(0.050f, 0.110f, 0.020f), _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "ThumbGrip", bevel, new Vector3(0f, -0.048f, 0.04f), new Vector3(0.042f, 0.086f, 0.052f), _obsidianMat, Quaternion.Euler(19f, 0f, 0f));
            ProceduralModelFactory.CreateMeshPart(root, "ForeGrip", bevel, new Vector3(0f, -0.042f, 0.19f), new Vector3(0.044f, 0.078f, 0.048f), _obsidianMat, Quaternion.Euler(-14f, 0f, 0f));
            ProceduralModelFactory.CreateMeshPart(root, "Trigger", bevel, new Vector3(0f, -0.042f, 0.115f), new Vector3(0.009f, 0.030f, 0.016f), _copperGoldMat, Quaternion.Euler(22f, 0f, 0f));

            // Machined Gunmetal Upper Receiver + Picatinny Rail
            ProceduralModelFactory.CreateMeshPart(root, "UpperReceiver", bevel, new Vector3(0f, 0.044f, 0.12f), new Vector3(0.056f, 0.042f, 0.25f), _gunmetalMat);
            for (int t = 0; t < 8; t++)
            {
                ProceduralModelFactory.CreateMeshPart(root, $"RailTooth_{t}", bevel, new Vector3(0f, 0.068f, 0.04f + t * 0.024f), new Vector3(0.032f, 0.009f, 0.014f), _obsidianMat);
            }

            // Reciprocating Charging Bolt + Exposed Copper-Gold Chamber
            GameObject bolt = ProceduralModelFactory.CreateMeshPart(root, "BoltHandle", bevel, new Vector3(0.034f, 0.036f, 0.14f), new Vector3(0.018f, 0.014f, 0.038f), _copperGoldMat);
            _reciprocatingPart = bolt.transform;
            _recipBaseLocalPos = bolt.transform.localPosition;

            ProceduralModelFactory.CreateMeshPart(root, "EjectionPort", bevel, new Vector3(0.027f, 0.044f, 0.07f), new Vector3(0.008f, 0.018f, 0.044f), _darkBoreMat);
            ProceduralModelFactory.CreateMeshPart(root, "CopperChamber", bevel, new Vector3(0.022f, 0.044f, 0.07f), new Vector3(0.008f, 0.013f, 0.036f), _copperGoldMat);
            var ejectGo = new GameObject("EjectionPortPoint");
            ejectGo.transform.SetParent(root, false);
            ejectGo.transform.localPosition = new Vector3(0.036f, 0.044f, 0.07f);
            _ejectionPort = ejectGo.transform;

            // Hollow Fluted Gunmetal Barrel & Copper Muzzle Brake Ring
            Mesh shroudMesh = ProceduralModelFactory.GetHollowTubeMesh("locust_shroud", 0.017f, 0.010f, 0.12f, 16);
            Mesh compMesh = ProceduralModelFactory.GetHollowTubeMesh("locust_comp", 0.021f, 0.009f, 0.090f, 16);
            ProceduralModelFactory.CreateMeshPart(root, "BarrelShroud", shroudMesh, new Vector3(0f, 0.024f, 0.28f), Vector3.one, _gunmetalMat);
            ProceduralModelFactory.CreateMeshPart(root, "CopperRingA", bevel, new Vector3(0f, 0.024f, 0.27f), new Vector3(0.040f, 0.036f, 0.012f), _copperGoldMat);
            ProceduralModelFactory.CreateMeshPart(root, "Compensator", compMesh, new Vector3(0f, 0.024f, 0.36f), Vector3.one, _obsidianMat);

            // Top Silver-Trimmed Magazine with Live Ammo Glow Spine & Brass Rounds
            var magRoot = new GameObject("TopMagazine").transform;
            magRoot.SetParent(root, false);
            magRoot.localPosition = new Vector3(0f, 0.058f, -0.055f);
            _magazinePart = magRoot;
            _magBaseLocalPos = magRoot.localPosition;
            ProceduralModelFactory.CreateMeshPart(magRoot, "MagCasing", bevel, Vector3.zero, new Vector3(0.046f, 0.024f, 0.22f), _silverMagMat);
            ProceduralModelFactory.CreateMeshPart(magRoot, "MagAmmoGlow", bevel, new Vector3(0f, 0.007f, 0f), new Vector3(0.014f, 0.014f, 0.17f), _magAmmoIndicatorMat);

            // Side Laser Module
            ProceduralModelFactory.CreateMeshPart(root, "SideLaser", bevel, new Vector3(0.037f, 0.026f, 0.21f), new Vector3(0.020f, 0.022f, 0.078f), _obsidianMat);
            var laserLens = AddPrimitivePart(root, "LaserEmitter", PrimitiveType.Sphere, new Vector3(0.037f, 0.026f, 0.250f), Vector3.one * 0.009f, _copperGoldMat);
            _laserEmitPoint = laserLens.transform;

            // Sleek Open Holographic Sight (reticle center y = +0.100m)
            ProceduralModelFactory.CreateMeshPart(root, "OpticBase", bevel, new Vector3(0f, 0.072f, 0.11f), new Vector3(0.040f, 0.010f, 0.064f), _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "OpticStrutL", bevel, new Vector3(-0.020f, 0.099f, 0.115f), new Vector3(0.0036f, 0.044f, 0.028f), _steelBrightMat);
            ProceduralModelFactory.CreateMeshPart(root, "OpticStrutR", bevel, new Vector3(0.020f, 0.099f, 0.115f), new Vector3(0.0036f, 0.044f, 0.028f), _steelBrightMat);
            ProceduralModelFactory.CreateMeshPart(root, "OpticHood", bevel, new Vector3(0f, 0.123f, 0.115f), new Vector3(0.044f, 0.0042f, 0.032f), _copperGoldMat);
            ProceduralModelFactory.CreateMeshPart(root, "OpticGlass", bevel, new Vector3(0f, 0.100f, 0.118f), new Vector3(0.037f, 0.042f, 0.0018f), glassLensMat);
            AddPrimitivePart(root, "HoloCenterDot", PrimitiveType.Sphere, new Vector3(0f, 0.100f, 0.120f), Vector3.one * 0.0040f, _copperGoldMat);

            // Tactical Gloved Hands gripping thumbhole + foregrip!
            BuildGlovedHand(root, "RightGlovedHand", new Vector3(0.032f, -0.048f, 0.032f), Quaternion.Euler(14f, -10f, 0f), false, false);
            _leftSupportHand = BuildGlovedHand(root, "LeftGlovedHand", new Vector3(-0.034f, -0.042f, 0.178f), Quaternion.Euler(-8f, 18f, 12f), true, false);
            _leftHandBasePos = _leftSupportHand.localPosition;
            _leftHandBaseRot = _leftSupportHand.localRotation;
            return root;
        }

        private Transform BuildViperModel()
        {
            var root = new GameObject("Weapon_VIPER_V").transform;
            _magAmmoIndicatorMat = MaterialFactory.Create(new Color(0.95f, 0.62f, 0.24f), 0.2f, true, 1.8f);
            Material glassLensMat = MaterialFactory.Create(new Color(1f, 0.36f, 0.28f, 0.08f), 0.98f, false, 0f, null, 0.12f, true);
            Mesh bevel = ProceduralModelFactory.GetBeveledBoxMesh(0.14f);

            // Gunmetal Upper + Copper-Gold Striker Plate & Accents
            ProceduralModelFactory.CreateMeshPart(root, "UpperBody", bevel, new Vector3(0f, 0.032f, 0.07f), new Vector3(0.054f, 0.052f, 0.41f), _gunmetalMat);
            ProceduralModelFactory.CreateMeshPart(root, "CopperRearCap", bevel, new Vector3(0f, 0.032f, -0.136f), new Vector3(0.042f, 0.042f, 0.010f), _copperGoldMat);
            for (int t = 0; t < 10; t++)
            {
                ProceduralModelFactory.CreateMeshPart(root, $"TopRail_{t}", bevel, new Vector3(0f, 0.062f, -0.06f + t * 0.028f), new Vector3(0.030f, 0.009f, 0.014f), _obsidianMat);
            }

            // Skeleton Stock
            ProceduralModelFactory.CreateMeshPart(root, "StockArmTop", bevel, new Vector3(0f, 0.028f, -0.20f), new Vector3(0.024f, 0.016f, 0.18f), _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "StockArmBot", bevel, new Vector3(0f, -0.005f, -0.20f), new Vector3(0.020f, 0.014f, 0.17f), _gunmetalMat, Quaternion.Euler(-12f, 0f, 0f));
            ProceduralModelFactory.CreateMeshPart(root, "StockPad", bevel, new Vector3(0f, -0.015f, -0.29f), new Vector3(0.036f, 0.110f, 0.026f), _obsidianMat);

            // Obsidian Lower Magwell + Grip
            Vector2[] vectorLower =
            {
                new Vector2(0.05f, -0.008f),
                new Vector2(0.15f, -0.105f),
                new Vector2(0.24f, -0.092f),
                new Vector2(0.26f, 0.008f),
                new Vector2(0.06f, 0.012f)
            };
            Mesh vecMesh = ProceduralModelFactory.CreateExtrudedSideProfileMesh("viper_lower", vectorLower, 0.050f, 0.005f);
            ProceduralModelFactory.CreateMeshPart(root, "LowerHousing", vecMesh, Vector3.zero, Vector3.one, _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "Grip", bevel, new Vector3(0f, -0.054f, -0.045f), new Vector3(0.038f, 0.110f, 0.050f), _obsidianMat, Quaternion.Euler(-17f, 0f, 0f));

            // Brushed Silver Extended Vector Magazine
            var magRoot = new GameObject("ExtMagazine").transform;
            magRoot.SetParent(root, false);
            magRoot.localPosition = new Vector3(0f, -0.14f, 0.175f);
            magRoot.localRotation = Quaternion.Euler(15f, 0f, 0f);
            _magazinePart = magRoot;
            _magBaseLocalPos = magRoot.localPosition;
            ProceduralModelFactory.CreateMeshPart(magRoot, "MagStick", bevel, Vector3.zero, new Vector3(0.032f, 0.155f, 0.042f), _silverMagMat);
            ProceduralModelFactory.CreateMeshPart(magRoot, "MagWindowGlow", bevel, new Vector3(0f, -0.03f, 0.018f), new Vector3(0.034f, 0.080f, 0.010f), _magAmmoIndicatorMat);

            // Copper Charging Bolt + Ejection Port
            GameObject bolt = ProceduralModelFactory.CreateMeshPart(root, "BoltHandle", bevel, new Vector3(-0.031f, 0.035f, 0.15f), new Vector3(0.016f, 0.014f, 0.034f), _copperGoldMat);
            _reciprocatingPart = bolt.transform;
            _recipBaseLocalPos = bolt.transform.localPosition;

            ProceduralModelFactory.CreateMeshPart(root, "EjectionPort", bevel, new Vector3(0.025f, 0.034f, 0.11f), new Vector3(0.008f, 0.020f, 0.048f), _darkBoreMat);
            var ejectGo = new GameObject("EjectionPortPoint");
            ejectGo.transform.SetParent(root, false);
            ejectGo.transform.localPosition = new Vector3(0.034f, 0.036f, 0.11f);
            _ejectionPort = ejectGo.transform;

            // Hollow Suppressor Shroud + Copper Tip Collar
            Mesh shroudMesh = ProceduralModelFactory.GetHollowTubeMesh("viper_shroud", 0.020f, 0.010f, 0.125f, 16);
            ProceduralModelFactory.CreateMeshPart(root, "Shroud", shroudMesh, new Vector3(0f, 0.022f, 0.325f), Vector3.one, _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "CopperTipCollar", bevel, new Vector3(0f, 0.022f, 0.372f), new Vector3(0.042f, 0.042f, 0.012f), _copperGoldMat);

            // Underbarrel Tactical Laser
            ProceduralModelFactory.CreateMeshPart(root, "UnderLaser", bevel, new Vector3(0f, -0.006f, 0.27f), new Vector3(0.024f, 0.020f, 0.065f), _obsidianMat);
            var laserLens = AddPrimitivePart(root, "LaserEmitter", PrimitiveType.Sphere, new Vector3(0f, -0.006f, 0.305f), Vector3.one * 0.009f, _copperGoldMat);
            _laserEmitPoint = laserLens.transform;

            // Sleek Open Red-Dot Reflex Sight (reticle center y = +0.095m)
            ProceduralModelFactory.CreateMeshPart(root, "SightBase", bevel, new Vector3(0f, 0.069f, 0.06f), new Vector3(0.036f, 0.009f, 0.054f), _obsidianMat);
            ProceduralModelFactory.CreateMeshPart(root, "SightStrutL", bevel, new Vector3(-0.018f, 0.094f, 0.062f), new Vector3(0.0036f, 0.042f, 0.024f), _steelBrightMat);
            ProceduralModelFactory.CreateMeshPart(root, "SightStrutR", bevel, new Vector3(0.018f, 0.094f, 0.062f), new Vector3(0.0036f, 0.042f, 0.024f), _steelBrightMat);
            ProceduralModelFactory.CreateMeshPart(root, "SightHood", bevel, new Vector3(0f, 0.116f, 0.062f), new Vector3(0.040f, 0.0040f, 0.028f), _copperGoldMat);
            ProceduralModelFactory.CreateMeshPart(root, "SightGlass", bevel, new Vector3(0f, 0.095f, 0.064f), new Vector3(0.033f, 0.038f, 0.0018f), glassLensMat);
            AddPrimitivePart(root, "RedDot", PrimitiveType.Sphere, new Vector3(0f, 0.095f, 0.065f), Vector3.one * 0.0040f, _copperGoldMat);

            // Tactical Gloved Hands gripping grip + angled magwell!
            BuildGlovedHand(root, "RightGlovedHand", new Vector3(0.032f, -0.054f, -0.042f), Quaternion.Euler(14f, -10f, 0f), false, false);
            _leftSupportHand = BuildGlovedHand(root, "LeftGlovedHand", new Vector3(-0.034f, -0.052f, 0.165f), Quaternion.Euler(-10f, 18f, 12f), true, false);
            _leftHandBasePos = _leftSupportHand.localPosition;
            _leftHandBaseRot = _leftSupportHand.localRotation;
            return root;
        }

        private static GameObject AddPrimitivePart(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (rot.HasValue) go.transform.localRotation = rot.Value;
            var renderer = go.GetComponent<Renderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }
    }
}
