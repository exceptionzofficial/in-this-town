using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using InThisTown.Core;
#if INPUT_SYSTEM_PRESENT
using UnityEngine.InputSystem;
#endif

namespace InThisTown.Runtime
{
    /// <summary>
    /// Root application coordinator for In This Town.
    /// Auto-bootstraps on scene load so Play Mode works immediately in Unity Editor, Android, and iOS.
    /// </summary>
    public sealed class InThisTownApp : MonoBehaviour
    {
        private PlayerProfileData _profile;
        private NetworkClient _network;
        private ARCameraAndFloorManager _arManager;
        private MobileLocationCompassService _locationService;
        private VisionPersonDetector _visionDetector;
        private WeaponRigController _weaponRig;
        private FirstPersonAvatarLegs _avatarLegs;
        private ARWorldObjectsManager _worldObjects;
        private ProceduralAudioSynth _audio;
        private MainMenuController _menu;
        private GameHudController _hud;

        private bool _inMatch;
        private bool _isOfflineSolo;
        private GameMode _activeMode = GameMode.FreeForAll;
        private float _matchRemainingSec;
        private int _localHp = ProgressionMath.MaxPlayerHp;
        private int _localShield;
        private bool _localAlive = true;
        private string _localTeam = "FFA";

        // Multiplayer enemy tracking (GPS + Compass + per-enemy color lock)
        private readonly List<NetPlayerInfo> _roomEnemies = new List<NetPlayerInfo>(8);
        private readonly List<NetPlayerPoseInfo> _enemyPoses = new List<NetPlayerPoseInfo>(8);
        private readonly List<TargetIndicatorProjection> _enemyRadarProjections = new List<TargetIndicatorProjection>(8);
        private int _primaryEnemyId;
        private float _nextPoseSendAt;

        // Weapon & tactical runtime state
        private sealed class WeaponAmmoState
        {
            public int Mag;
            public int Reserve;
        }

        private readonly Dictionary<string, WeaponAmmoState> _matchWeaponAmmo = new Dictionary<string, WeaponAmmoState>(4);
        private readonly Dictionary<string, float> _pendingAmmoPickups = new Dictionary<string, float>(4);
        private WeaponDefinition _currentWeapon;
        private int _currentWeaponLevel = 4;
        private int _magAmmo;
        private int _reserveAmmo;
        private bool _isReloading;
        private float _reloadElapsed;
        private float _respawnRemainingSec;
        private float _nextFireAt;
        private int _medkits = 1;
        private int _shields = 2;
        private int _flashes = 2;

        // Match telemetry
        private int _localKills;
        private int _localDeaths;
        private int _localDamage;
        private int _shotsFired;
        private int _shotsHit;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void BootstrapOnLoad()
        {
            if (FindAnyObjectByType<InThisTownApp>() != null) return;
            var root = new GameObject("InThisTownApp");
            root.AddComponent<InThisTownApp>();
        }

        private void Awake()
        {
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            UiStyleFactory.EnsureEventSystem();

            _profile = ProfileStore.Load();
            _audio = gameObject.AddComponent<ProceduralAudioSynth>();
            _network = gameObject.AddComponent<NetworkClient>();
            _arManager = gameObject.AddComponent<ARCameraAndFloorManager>();
            _locationService = gameObject.AddComponent<MobileLocationCompassService>();
            _visionDetector = gameObject.AddComponent<VisionPersonDetector>();
            _weaponRig = gameObject.AddComponent<WeaponRigController>();
            _avatarLegs = gameObject.AddComponent<FirstPersonAvatarLegs>();
            _worldObjects = gameObject.AddComponent<ARWorldObjectsManager>();
            _menu = gameObject.AddComponent<MainMenuController>();
            _hud = gameObject.AddComponent<GameHudController>();

            Camera cam = EnsureMainCamera();
            Canvas canvas = UiStyleFactory.CreateMainCanvas("InThisTownCanvas");
            RawImage webcamRaw = CreateWebcamBackdrop(canvas.transform);

            _menu.Build(canvas.transform, _profile);
            _hud.Build(canvas.transform);
            WireEvents();

            try
            {
                _arManager.Initialize(cam, webcamRaw);
                _locationService.Initialize();
                _visionDetector.Initialize(_arManager);
                _visionDetector.VisionScanningEnabled = false;
                _worldObjects.Initialize(_arManager);
                _arManager.SetSimulatorEnvironmentVisible(false);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[InThisTown] AR initialization error: {ex}");
                _menu.SetStatus($"Camera/AR init warning: {ex.Message}", true);
            }

            try
            {
                _weaponRig.Initialize(cam);
                _avatarLegs.Initialize(_arManager);
                SetWeaponById(_profile.EquippedPrimaryId);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[InThisTown] Weapon rig error: {ex}");
                _menu.SetStatus($"Weapon init warning: {ex.Message}", true);
            }
        }

        private void WireEvents()
        {
            _network.RoomJoined += OnRoomJoined;
            _network.RoomStateUpdated += OnRoomStateUpdated;
            _network.RoomPosesUpdated += OnRoomPosesUpdated;
            _network.MatchStarted += OnMatchStarted;
            _network.MatchTimerUpdated += sec => _matchRemainingSec = sec;
            _network.PlayerDamaged += OnNetworkPlayerDamaged;
            _network.PlayerTagged += OnNetworkPlayerTagged;
            _network.AmmoPickedUp += OnNetworkAmmoPickedUp;
            _network.TacticalFlashed += _ => _hud.TriggerFlashbang();
            _network.MatchEnded += OnNetworkMatchEnded;
            _network.ServerError += msg =>
            {
                if (_inMatch) _hud.SetPrompt(msg, UiStyleFactory.AlertRed);
                else _menu.SetStatus(msg, true);
            };
            _network.ConnectionLost += msg =>
            {
                if (_inMatch && !_isOfflineSolo)
                {
                    ReturnToMainMenu();
                }
                _menu.SetStatus($"Disconnected: {msg}", true);
            };

            _menu.HostRequested += OnHostRequested;
            _menu.JoinRequested += OnJoinRequested;
            _menu.StartMatchRequested += () => _network.StartMatch();
            _menu.LeaveLobbyRequested += () =>
            {
                _network.Disconnect();
                _menu.HideLobby();
            };
            _menu.EquipWeaponRequested += OnEquipWeapon;
            _menu.UpgradeWeaponRequested += OnUpgradeWeapon;
            _menu.RefreshStandingsRequested += RefreshStandings;
            _menu.OpenDropRequested += OnOpenLootDrop;
            _menu.BuyCrateRequested += OnBuySupplyCrate;
            _menu.ProfileSettingsChanged += OnProfileSettingsChanged;

            _hud.FirePressedOnce += TryFireShot;
            _hud.ReloadClicked += TryStartReload;
            _hud.SwapWeaponClicked += SwapWeapon;
            _hud.TacticalClicked += UseTactical;
            _hud.TorchClicked += () =>
            {
                _arManager.ToggleTorch();
                _audio.PlayClick();
            };
            _hud.RunItBackClicked += OnRunItBack;
            _hud.ContinueToMenuClicked += ReturnToMainMenu;
            _hud.QuitMatchClicked += ReturnToMainMenu;
            _hud.PauseChanged += paused =>
            {
                if (_isOfflineSolo) Time.timeScale = paused ? 0f : 1f;
            };

            _worldObjects.OnAutoAmmoPickup += HandleLocalAmmoPickup;
            _worldObjects.OnIncomingDroneAttack += HandleDroneAttack;
            _worldObjects.OnDroneChargeStarted += () => _audio.PlayDroneCharge();
            _worldObjects.OnDroneShotFired += () => _audio.PlayDroneShot();
        }

        private void Update()
        {
            if (!_inMatch || _hud.IsPaused) return;

            if (_isOfflineSolo)
            {
                _matchRemainingSec -= Time.deltaTime;
                if (_matchRemainingSec <= 0f)
                {
                    _matchRemainingSec = 0f;
                    FinishOfflineSoloMatch();
                    return;
                }
            }

            if (!_localAlive && !_isOfflineSolo && _respawnRemainingSec > 0f)
            {
                _respawnRemainingSec = Mathf.Max(0f, _respawnRemainingSec - Time.deltaTime);
            }

            float reloadProgress = 0f;
            if (_isReloading)
            {
                float dur = Mathf.Max(0.1f, _currentWeapon.ReloadSeconds);
                _reloadElapsed += Time.deltaTime;
                reloadProgress = Mathf.Clamp01(_reloadElapsed / dur);
                if (_reloadElapsed >= dur)
                {
                    CompleteReload();
                    reloadProgress = 0f;
                }
            }
            _weaponRig.SetMagazineState(_magAmmo, _currentWeapon.MagazineSize, _isReloading, reloadProgress);
            _hud.UpdateReloadProgress(_isReloading, reloadProgress);

#if INPUT_SYSTEM_PRESENT
            Keyboard kb = Keyboard.current;
            bool aiming = _hud.IsAimToggled || (kb != null && kb.vKey.isPressed);
            _weaponRig.UpdateRig(aiming, _isReloading);

            // Continuous automatic fire or desktop Space/F keybind
            bool fireKey = kb != null && (kb.spaceKey.isPressed || kb.fKey.isPressed);
            bool fireDown = kb != null && (kb.spaceKey.wasPressedThisFrame || kb.fKey.wasPressedThisFrame);
            if (_currentWeapon.IsAutomatic && (_hud.IsFireHeld || fireKey))
            {
                TryFireShot();
            }
            else if (!_currentWeapon.IsAutomatic && fireDown)
            {
                TryFireShot();
            }

            if (kb != null && kb.rKey.wasPressedThisFrame) TryStartReload();
            if (kb != null && kb.tabKey.wasPressedThisFrame) SwapWeapon();
#else
            bool aiming = _hud.IsAimToggled || Input.GetKey(KeyCode.V);
            _weaponRig.UpdateRig(aiming, _isReloading);

            // Continuous automatic fire or desktop Space/F keybind
            bool fireKey = Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.F);
            bool fireDown = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.F);
            if (_currentWeapon.IsAutomatic && (_hud.IsFireHeld || fireKey))
            {
                TryFireShot();
            }
            else if (!_currentWeapon.IsAutomatic && fireDown)
            {
                TryFireShot();
            }

            if (Input.GetKeyDown(KeyCode.R)) TryStartReload();
            if (Input.GetKeyDown(KeyCode.Tab)) SwapWeapon();
#endif

            bool floorTracked = _arManager.UpdateFloorDetection();
            _avatarLegs.UpdateLegs(_inMatch);
            _worldObjects.UpdateWorld(_inMatch, _isOfflineSolo);
            bool lowAmmoGuide = _magAmmo <= 15 && _reserveAmmo <= _currentWeapon.MagazineSize;
            _hud.UpdateAmmoFloorMarkers(_worldObjects.AmmoProjections, lowAmmoGuide);

            if (!_isOfflineSolo && _activeMode != GameMode.Solo)
            {
                SendPoseIfDue();
                UpdateEnemyGpsRadar();
                _hud.UpdateDroneRadarMarkers(_enemyRadarProjections);
                NetPlayerInfo primaryEnemy = GetPrimaryEnemy();
                string tagLabel = (_roomEnemies.Count == 1 && primaryEnemy != null) ? primaryEnemy.callsign : "ENEMY";
                _hud.UpdateDetectedPersonBoxes(_visionDetector.IdentifiedMarkers, tagLabel);
            }
            else
            {
                _hud.UpdateDroneRadarMarkers(_worldObjects.TargetProjections);
                _hud.UpdateDetectedPersonBoxes(null);
            }

            _hud.SetTorchVisual(_arManager.IsTorchOn, true);
            string aiLabel = (!_isOfflineSolo && _activeMode != GameMode.Solo) ? _visionDetector.StatusLabel : null;
            string locLabel = (!_isOfflineSolo && _activeMode != GameMode.Solo) ? _locationService.StatusLabel : null;
            _hud.SetStatusBadge(_arManager.IsLowLight, _arManager.IsGyroFallbackActive, _arManager.IsTorchOn, aiLabel, locLabel);
            _hud.UpdateMatchHeader(ProgressionMath.ToWireMode(_activeMode), Mathf.CeilToInt(_matchRemainingSec));
            _hud.UpdateVitals(_localHp, ProgressionMath.MaxPlayerHp, _localShield, _magAmmo, _currentWeapon.MagazineSize, _reserveAmmo, _currentWeapon.DisplayName);

            if (!_localAlive && !_isOfflineSolo)
            {
                _hud.SetPrompt($"TAGGED — RESPAWN IN {Mathf.CeilToInt(_respawnRemainingSec)}S", UiStyleFactory.AlertRed);
            }
            else if (_magAmmo == 0 && _reserveAmmo == 0)
            {
                _hud.SetPrompt("NO AMMO! FOLLOW CYAN AMMO CRATE", UiStyleFactory.AlertRed);
            }
            else if (_magAmmo == 0)
            {
                _hud.SetPrompt("TAP RELOAD", UiStyleFactory.AlertRed);
            }
            else if (!floorTracked && lowAmmoGuide)
            {
                _hud.SetPrompt("LOW AMMO — COLLECT CYAN CRATE", UiStyleFactory.GoldAccent);
            }
            else if (_magAmmo <= Mathf.Max(3, _currentWeapon.MagazineSize / 5))
            {
                _hud.SetPrompt("LOW MAG", UiStyleFactory.GoldAccent);
            }
            else if (_activeMode != GameMode.Solo && _arManager.IsUsingLiveCamera && !_visionDetector.HasTargetInView && _worldObjects.ActiveTargetCount == 0)
            {
                _hud.SetPrompt(_arManager.IsLowLight ? "LOW LIGHT · TAP LIGHT IF DARK" : "AIM AT OPPONENT", UiStyleFactory.SoftWhite);
            }
            else
            {
                _hud.SetPrompt(string.Empty);
            }
        }

        private async void OnHostRequested(GameMode mode)
        {
            _activeMode = mode;
            if (mode == GameMode.Solo)
            {
                StartOfflineSoloMatch();
                return;
            }

            _menu.SetStatus("Connecting to In This Town server...");
            bool ok = await EnsureConnectedAsync();
            if (!ok)
            {
                _menu.SetStatus("Server unreachable. Start Server/server.js or play SOLO mode!", true);
                return;
            }
            _network.HostRoom(_profile.Callsign, mode, _profile.EquippedPrimaryId, 90);
        }

        private async void OnJoinRequested(string roomCode)
        {
            if (string.IsNullOrWhiteSpace(roomCode))
            {
                _menu.SetStatus("Enter a 6-character room code to join.", true);
                return;
            }
            _menu.SetStatus($"Joining room {roomCode.Trim().ToUpper()}...");
            bool ok = await EnsureConnectedAsync();
            if (!ok)
            {
                _menu.SetStatus("Server unreachable. Check server URL or start Server/server.js.", true);
                return;
            }
            _network.JoinRoom(roomCode.Trim().ToUpper(), _profile.Callsign, _profile.EquippedPrimaryId);
        }

        private async Task<bool> EnsureConnectedAsync()
        {
            if (_network.IsConnected) return true;
            return await _network.ConnectAsync(_profile.ServerUrl);
        }

        private void OnRoomJoined(RoomJoinedPayload joined)
        {
            _menu.SetStatus($"Joined room {joined.roomCode}");
        }

        private void OnRoomStateUpdated(RoomStatePayload state)
        {
            if (state.state == "lobby")
            {
                _menu.ShowLobby(state, state.hostId == _network.LocalPlayerId);
            }

            if (state.state == "playing" && _inMatch && state.players != null)
            {
                _roomEnemies.Clear();
                for (int i = 0; i < state.players.Count; i++)
                {
                    if (state.players[i].id == _network.LocalPlayerId)
                    {
                        _localHp = state.players[i].hp;
                        _localShield = state.players[i].shield;
                        _localAlive = state.players[i].alive;
                        _localTeam = state.players[i].team ?? "FFA";
                        if (_localAlive) _respawnRemainingSec = 0f;
                    }
                }
                for (int i = 0; i < state.players.Count; i++)
                {
                    NetPlayerInfo p = state.players[i];
                    if (p.id == _network.LocalPlayerId) continue;
                    if (_activeMode == GameMode.Teams && string.Equals(p.team, _localTeam, StringComparison.OrdinalIgnoreCase)) continue;
                    _roomEnemies.Add(p);
                }
                EnsureValidPrimaryEnemy();
                _worldObjects.SyncAmmoDrops(state.ammoDrops);
            }
        }

        private void OnRoomPosesUpdated(RoomPosesPayload payload)
        {
            _enemyPoses.Clear();
            if (payload == null || payload.poses == null) return;
            for (int i = 0; i < payload.poses.Count; i++)
            {
                NetPlayerPoseInfo p = payload.poses[i];
                if (p.id == _network.LocalPlayerId) continue;
                if (_activeMode == GameMode.Teams && string.Equals(p.team, _localTeam, StringComparison.OrdinalIgnoreCase)) continue;
                _enemyPoses.Add(p);
            }
        }

        private void EnsureValidPrimaryEnemy()
        {
            if (_roomEnemies.Count == 0)
            {
                _primaryEnemyId = 0;
                return;
            }
            if (!_roomEnemies.Exists(e => e.id == _primaryEnemyId))
            {
                _primaryEnemyId = _roomEnemies[0].id;
            }
        }

        private NetPlayerInfo GetPrimaryEnemy()
        {
            // Prefer an alive connected enemy whose outdoor GPS bearing matches the camera direction
            if (_locationService.HasGpsFix && _locationService.HasHeading && _locationService.AccuracyMeters <= 12f)
            {
                float bestAbsDelta = 181f;
                NetPlayerInfo bestEnemy = null;
                for (int i = 0; i < _enemyPoses.Count; i++)
                {
                    NetPlayerPoseInfo pose = _enemyPoses[i];
                    if (!pose.alive || !pose.hasGps || pose.accuracyMeters > 12f) continue;
                    float bearing = GeoLocationMath.ComputeBearingDegrees(_locationService.Latitude, _locationService.Longitude, pose.lat, pose.lon);
                    float absDelta = Mathf.Abs(GeoLocationMath.NormalizeAngleDeltaDeg(bearing, _locationService.HeadingDeg));
                    if (absDelta < bestAbsDelta)
                    {
                        bestAbsDelta = absDelta;
                        bestEnemy = _roomEnemies.Find(e => e.id == pose.id);
                    }
                }
                if (bestEnemy != null) return bestEnemy;
            }

            for (int i = 0; i < _roomEnemies.Count; i++)
            {
                if (_roomEnemies[i].id == _primaryEnemyId && _roomEnemies[i].alive) return _roomEnemies[i];
            }
            for (int i = 0; i < _roomEnemies.Count; i++)
            {
                if (_roomEnemies[i].alive) return _roomEnemies[i];
            }
            return _roomEnemies.Count > 0 ? _roomEnemies[0] : null;
        }

        private void SendPoseIfDue()
        {
            if (!_network.IsConnected || Time.unscaledTime < _nextPoseSendAt) return;
            _nextPoseSendAt = Time.unscaledTime + 0.25f;

            _network.SendPose(new PlayerPoseRequest
            {
                hasGps = _locationService.HasGpsFix,
                lat = _locationService.Latitude,
                lon = _locationService.Longitude,
                accuracyMeters = _locationService.AccuracyMeters,
                hasHeading = _locationService.HasHeading,
                headingDeg = _locationService.HeadingDeg
            });
        }

        private void UpdateEnemyGpsRadar()
        {
            _enemyRadarProjections.Clear();
            if (!_locationService.HasGpsFix || !_locationService.HasHeading) return;

            for (int i = 0; i < _enemyPoses.Count; i++)
            {
                NetPlayerPoseInfo p = _enemyPoses[i];
                if (!p.alive || !p.hasGps) continue;

                double dist = GeoLocationMath.ComputeDistanceMeters(_locationService.Latitude, _locationService.Longitude, p.lat, p.lon);
                float bearing = GeoLocationMath.ComputeBearingDegrees(_locationService.Latitude, _locationService.Longitude, p.lat, p.lon);
                float deltaDeg = GeoLocationMath.NormalizeAngleDeltaDeg(bearing, _locationService.HeadingDeg);
                bool offScreen = Mathf.Abs(deltaDeg) > 35f;

                float edgeAngleRad = (90f - deltaDeg) * Mathf.Deg2Rad;
                _enemyRadarProjections.Add(new TargetIndicatorProjection
                {
                    Callsign = p.callsign,
                    DistanceMeters = (float)dist,
                    IsOffScreen = offScreen,
                    IsBehindCamera = Mathf.Abs(deltaDeg) > 90f,
                    EdgeAngleRad = edgeAngleRad,
                    IsChargingShot = false,
                    HpRatio = 1f
                });
            }
        }

        private void OnMatchStarted(MatchStartedPayload started)
        {
            _isOfflineSolo = false;
            _activeMode = ProgressionMath.ParseWireMode(started.mode);
            _visionDetector.VisionScanningEnabled = (_activeMode != GameMode.Solo);
            _worldObjects.ClearAll();
            BeginMatchState(started.durationSec);
            _worldObjects.SyncAmmoDrops(started.ammoDrops);
            if (!_arManager.IsUsingLiveCamera)
            {
                _worldObjects.SpawnSoloTargets(2, true);
            }
        }

        private void StartOfflineSoloMatch()
        {
            _isOfflineSolo = true;
            _activeMode = GameMode.Solo;
            BeginMatchState(60);
            _visionDetector.VisionScanningEnabled = (_activeMode != GameMode.Solo);
            _worldObjects.ClearAll();
            _worldObjects.SpawnLocalAmmoDrops(3);
            _worldObjects.SpawnSoloTargets(3, !_arManager.IsUsingLiveCamera);
        }

        private void BeginMatchState(int durationSec)
        {
            Time.timeScale = 1f;
            _inMatch = true;
            _isReloading = false;
            _reloadElapsed = 0f;
            _respawnRemainingSec = 0f;
            _pendingAmmoPickups.Clear();
            _roomEnemies.Clear();
            _enemyPoses.Clear();
            _enemyRadarProjections.Clear();
            _primaryEnemyId = 0;
            _visionDetector.ClearDetections();
            _matchWeaponAmmo.Clear();
            _currentWeapon = null;
            _weaponRig.ResetRigVisuals();
            _visionDetector.VisionScanningEnabled = (_activeMode != GameMode.Solo);
            _matchRemainingSec = durationSec;
            _localHp = ProgressionMath.MaxPlayerHp;
            _localShield = 0;
            _localAlive = true;
            _localKills = 0;
            _localDeaths = 0;
            _localDamage = 0;
            _shotsFired = 0;
            _shotsHit = 0;
            _medkits = 1;
            _shields = 2;
            _flashes = 2;

            SetWeaponById(_profile.EquippedPrimaryId);
            _menu.HideLobby();
            _menu.SetVisible(false);
            _hud.SetResultsVisible(false);
            _hud.SetPauseVisible(false);
            _hud.UpdateReloadProgress(false, 0f);
            _hud.SetGameplayVisible(true);
            _hud.SetTorchVisual(_arManager.IsTorchOn, true);
            _hud.UpdateTacticalCounts(_medkits, _shields, _flashes);
            _arManager.SetSimulatorEnvironmentVisible(!_arManager.IsUsingLiveCamera);
        }

        private void TryFireShot()
        {
            if (!_inMatch || _hud.IsPaused || !_localAlive || _isReloading || Time.unscaledTime < _nextFireAt) return;
            if (_magAmmo <= 0)
            {
                if (_reserveAmmo > 0) TryStartReload();
                return;
            }

            _magAmmo--;
            _shotsFired++;
            _nextFireAt = Time.unscaledTime + _currentWeapon.FireIntervalSeconds;
            _audio.PlayWeaponFire(_currentWeapon.Id == "WARDEN_9");
            _hud.ExpandCrosshair(_currentWeapon.Id == "WARDEN_9" ? 14f : 7f);

            Camera cam = _arManager.MainCamera;
            Vector3 shotDir = cam.transform.forward;
            Vector3 hitPoint = cam.transform.position + shotDir * 24f;

            // 1. Check 3D AR Drones / Practice Silhouettes (and solid environment obstacles)
            bool hitTarget = _worldObjects.TryRaycastTarget(cam, out VirtualCombatantTarget virtualTarget, out HitZone vZone, out Vector3 worldPt, out Vector3 hitNormal, out bool hitSolid);
            if (hitSolid)
            {
                hitPoint = worldPt;
            }
            if (hitTarget)
            {
                int dmg = ProgressionMath.ComputeWeaponDamage(_currentWeapon, _currentWeaponLevel, vZone);
                bool headshot = vZone == HitZone.Head;
                RegisterLocalHitVisuals(dmg, headshot);

                _worldObjects.DamageVirtualTarget(virtualTarget, dmg, shotDir, out bool destroyed);
                if (destroyed)
                {
                    _audio.PlayDroneExplode();
                    if (_isOfflineSolo)
                    {
                        _localKills++;
                        _hud.SetPrompt("DRONE ELIMINATED (+1 TAG)", UiStyleFactory.CyanAccent);
                        _worldObjects.SpawnSingleSoloTarget(!_arManager.IsUsingLiveCamera);
                    }
                    else
                    {
                        _worldObjects.SpawnSingleSoloTarget(true);
                    }
                }

                if (!_isOfflineSolo)
                {
                    NetPlayerInfo target = GetPrimaryEnemy();
                    _network.SendHit(target != null ? target.id : 0, target != null ? target.callsign : null, dmg, _currentWeapon.Id, headshot);
                }

                _weaponRig.TriggerFireEffect(hitPoint, true, hitNormal, headshot);
                return;
            }

            // 2. Light Wars AR flow: hit any AI-detected real person under crosshair immediately (no LOCK blocker!)
            if (!_isOfflineSolo && _activeMode != GameMode.Solo)
            {
                PersonCrosshairHit hit = _visionDetector.EvaluatePersonCrosshairHit(0.055f);
                if (hit.Hit)
                {
                    int dmg = ProgressionMath.ComputeWeaponDamage(_currentWeapon, _currentWeaponLevel, hit.Zone);
                    bool headshot = hit.Zone == HitZone.Head;
                    hitPoint = cam.transform.position + shotDir * hit.Box.EstimatedDistanceMeters;
                    RegisterLocalHitVisuals(dmg, headshot);
                    NetPlayerInfo target = GetPrimaryEnemy();
                    _network.SendHit(target != null ? target.id : 0, target != null ? target.callsign : null, dmg, _currentWeapon.Id, headshot);
                    _weaponRig.TriggerFireEffect(hitPoint, true, -shotDir, headshot);
                    return;
                }
            }

            if (!_isOfflineSolo) _network.SendMiss();
            _weaponRig.TriggerFireEffect(hitPoint, hitSolid, hitNormal, false);
        }

        private void RegisterLocalHitVisuals(int dmg, bool headshot)
        {
            _shotsHit++;
            _localDamage += dmg;
            _audio.PlayHitmarker(headshot);
            _hud.ShowHitmarker(headshot);
            _hud.SpawnDamageNumber(dmg, headshot);
        }

        private void TryStartReload()
        {
            if (_isReloading || _reserveAmmo <= 0 || _magAmmo >= _currentWeapon.MagazineSize) return;
            _isReloading = true;
            _reloadElapsed = 0f;
            _audio.PlayReload();
        }

        private void CompleteReload()
        {
            _isReloading = false;
            int needed = _currentWeapon.MagazineSize - _magAmmo;
            int take = Mathf.Min(needed, _reserveAmmo);
            _magAmmo += take;
            _reserveAmmo -= take;
        }

        private void SwapWeapon()
        {
            _isReloading = false;
            string nextId = _currentWeapon.Id == _profile.EquippedPrimaryId
                ? _profile.EquippedSecondaryId
                : _profile.EquippedPrimaryId;
            SetWeaponById(nextId);
            if (!_isOfflineSolo) _network.SelectWeapon(nextId);
            _audio.PlayClick();
        }

        private void SetWeaponById(string weaponId)
        {
            if (_inMatch && _currentWeapon != null)
            {
                if (!_matchWeaponAmmo.TryGetValue(_currentWeapon.Id, out WeaponAmmoState prevState))
                {
                    prevState = new WeaponAmmoState();
                    _matchWeaponAmmo[_currentWeapon.Id] = prevState;
                }
                prevState.Mag = _magAmmo;
                prevState.Reserve = _reserveAmmo;
            }

            _currentWeapon = WeaponCatalog.GetById(weaponId);
            _currentWeaponLevel = _profile.GetWeaponLevel(_currentWeapon.Id);

            if (_inMatch && _matchWeaponAmmo.TryGetValue(_currentWeapon.Id, out WeaponAmmoState saved))
            {
                _magAmmo = saved.Mag;
                _reserveAmmo = saved.Reserve;
            }
            else
            {
                _magAmmo = _currentWeapon.MagazineSize;
                _reserveAmmo = _currentWeapon.ReserveAmmoMax;
                if (_inMatch)
                {
                    _matchWeaponAmmo[_currentWeapon.Id] = new WeaponAmmoState { Mag = _magAmmo, Reserve = _reserveAmmo };
                }
            }

            _weaponRig.EquipWeapon(_currentWeapon);
            _weaponRig.SetMagazineState(_magAmmo, _currentWeapon.MagazineSize, false, 0f);
        }

        private void UseTactical(TacticalType type)
        {
            if (!_inMatch || _hud.IsPaused || !_localAlive) return;
            if (type == TacticalType.Medkit && _medkits > 0)
            {
                _medkits--;
                _localHp = Mathf.Min(ProgressionMath.MaxPlayerHp, _localHp + 160);
            }
            else if (type == TacticalType.Shield && _shields > 0)
            {
                _shields--;
                _localShield = Mathf.Min(200, _localShield + 120);
            }
            else if (type == TacticalType.Flash && _flashes > 0)
            {
                _flashes--;
            }
            else
            {
                return;
            }

            if (!_isOfflineSolo) _network.SendUseTactical(type);
            _hud.UpdateTacticalCounts(_medkits, _shields, _flashes);
            _audio.PlayClick();
        }

        private void HandleLocalAmmoPickup(string dropId)
        {
            if (_isOfflineSolo)
            {
                AddAmmoSupplyToAllMatchWeapons();
                _audio.PlayAmmoPickup();
                _hud.SetPrompt("+1 MAGAZINE", UiStyleFactory.CyanAccent);
                _worldObjects.SpawnLocalAmmoDrops(3);
                return;
            }

            // In multiplayer, let authoritative server ammo_picked_up grant the magazine ONCE (avoids double ammo)
            if (_pendingAmmoPickups.TryGetValue(dropId, out float retryAfter) && Time.unscaledTime < retryAfter)
            {
                return;
            }
            _pendingAmmoPickups[dropId] = Time.unscaledTime + 1.5f;
            _network.SendPickupAmmo(dropId);
        }

        private void AddAmmoSupplyToAllMatchWeapons()
        {
            _reserveAmmo = Mathf.Min(_currentWeapon.ReserveAmmoMax, _reserveAmmo + _currentWeapon.MagazineSize);
            foreach (var kv in _matchWeaponAmmo)
            {
                if (string.Equals(kv.Key, _currentWeapon.Id, StringComparison.OrdinalIgnoreCase))
                {
                    kv.Value.Reserve = _reserveAmmo;
                }
                else
                {
                    WeaponDefinition def = WeaponCatalog.GetById(kv.Key);
                    kv.Value.Reserve = Mathf.Min(def.ReserveAmmoMax, kv.Value.Reserve + def.MagazineSize);
                }
            }
        }

        private void HandleDroneAttack(int damage, string droneCallsign)
        {
            if (!_inMatch || _hud.IsPaused || !_localAlive) return;
            int remaining = damage;
            if (_localShield > 0)
            {
                int absorbed = Mathf.Min(_localShield, remaining);
                _localShield -= absorbed;
                remaining -= absorbed;
            }
            _localHp = Mathf.Max(0, _localHp - remaining);
            _audio.PlayHurt();
            _hud.TriggerDamageFlash();

            if (_localHp <= 0)
            {
                _localDeaths++;
                _localHp = ProgressionMath.MaxPlayerHp;
                _hud.ShowTaggedBanner(droneCallsign);
            }
        }

        private void OnNetworkPlayerDamaged(PlayerDamagedPayload payload)
        {
            if (payload.targetId == _network.LocalPlayerId)
            {
                _localHp = payload.targetHp;
                _localShield = payload.targetShield;
                _audio.PlayHurt();
                _hud.TriggerDamageFlash();
            }
        }

        private void OnNetworkPlayerTagged(PlayerTaggedPayload payload)
        {
            if (payload.targetId == _network.LocalPlayerId)
            {
                _localAlive = false;
                _respawnRemainingSec = Mathf.Max(1f, payload.respawnSec);
                _hud.ShowTaggedBanner(payload.attackerCallsign);
            }
            else if (payload.attackerId == _network.LocalPlayerId)
            {
                _localKills++;
            }
        }

        private void OnNetworkAmmoPickedUp(AmmoPickedUpPayload payload)
        {
            _pendingAmmoPickups.Remove(payload.dropId);
            if (payload.playerId == _network.LocalPlayerId)
            {
                AddAmmoSupplyToAllMatchWeapons();
                _audio.PlayAmmoPickup();
                _hud.SetPrompt("+1 MAGAZINE", UiStyleFactory.CyanAccent);
            }
        }

        private void OnNetworkMatchEnded(MatchEndedPayload payload)
        {
            Time.timeScale = 1f;
            _inMatch = false;
            _isReloading = false;
            _respawnRemainingSec = 0f;
            _visionDetector.VisionScanningEnabled = false;
            _visionDetector.ClearDetections();
            _hud.UpdateDetectedPersonBoxes(null);
            _worldObjects.ClearAll();
            _weaponRig.ResetRigVisuals();
            _avatarLegs.SetVisible(false);
            _arManager.SetTorchEnabled(false);
            _arManager.SetSimulatorEnvironmentVisible(false);

            if (payload != null && payload.results != null)
            {
                for (int i = 0; i < payload.results.Count; i++)
                {
                    if (payload.results[i].id == _network.LocalPlayerId)
                    {
                        ApplyRewards(payload.results[i].xpEarned, payload.results[i].coinsEarned, payload.results[i].dropsEarned);
                        break;
                    }
                }
            }

            _audio.PlayVictory();
            _hud.ShowMatchResults(payload, _profile.Callsign, _profile.TotalXp, _network.LocalPlayerId);
        }

        private void FinishOfflineSoloMatch()
        {
            Time.timeScale = 1f;
            _inMatch = false;
            _isReloading = false;
            _visionDetector.VisionScanningEnabled = false;
            _visionDetector.ClearDetections();
            _hud.UpdateDetectedPersonBoxes(null);
            _worldObjects.ClearAll();
            _weaponRig.ResetRigVisuals();
            _avatarLegs.SetVisible(false);
            _arManager.SetTorchEnabled(false);
            _arManager.SetSimulatorEnvironmentVisible(false);

            bool won = _localKills > _localDeaths || _localDamage >= 180;
            int acc = ProgressionMath.ComputeAccuracyPercent(_shotsHit, _shotsFired);
            int xp = (won ? 120 : 45) + _localKills * 25;
            int coins = (won ? 80 : 30) + _localKills * 15;
            int drops = won ? 1 : 0;

            var localResult = new MatchResultPlayerPayload
            {
                id = 1,
                callsign = _profile.Callsign,
                team = "SOLO",
                weaponId = _currentWeapon.Id,
                rank = 1,
                won = won,
                kills = _localKills,
                deaths = _localDeaths,
                damage = _localDamage,
                shotsFired = _shotsFired,
                shotsHit = _shotsHit,
                accuracy = acc,
                xpEarned = xp,
                coinsEarned = coins,
                dropsEarned = drops
            };

            ApplyRewards(xp, coins, drops);
            _network.SubmitLocalMatchResult(_profile.HttpBaseUrl, localResult);

            var payload = new MatchEndedPayload
            {
                mode = "SOLO",
                playerCount = 1,
                results = new List<MatchResultPlayerPayload> { localResult }
            };
            _audio.PlayVictory();
            _hud.ShowMatchResults(payload, _profile.Callsign, _profile.TotalXp);
        }

        private void ApplyRewards(int xp, int coins, int drops)
        {
            _profile.TotalXp += xp;
            _profile.Coins += coins;
            _profile.LootDrops += drops;
            ProfileStore.Save(_profile);
            _menu.RefreshProfile(_profile);
        }

        private void OnRunItBack()
        {
            _audio.PlayClick();
            if (_isOfflineSolo)
            {
                StartOfflineSoloMatch();
            }
            else
            {
                _network.RunItBack();
            }
        }

        private void ReturnToMainMenu()
        {
            Time.timeScale = 1f;
            _inMatch = false;
            _isReloading = false;
            _respawnRemainingSec = 0f;
            _visionDetector.VisionScanningEnabled = false;
            _visionDetector.ClearDetections();
            _hud.UpdateDetectedPersonBoxes(null);
            _worldObjects.ClearAll();
            _weaponRig.ResetRigVisuals();
            _avatarLegs.SetVisible(false);
            _arManager.SetTorchEnabled(false);
            _arManager.SetSimulatorEnvironmentVisible(false);
            if (!_isOfflineSolo) _network.Disconnect();
            _hud.SetGameplayVisible(false);
            _hud.SetResultsVisible(false);
            _menu.HideLobby();
            _menu.RefreshProfile(_profile);
            _menu.SetVisible(true);
        }

        private void OnDestroy()
        {
            Time.timeScale = 1f;
        }

        private void OnEquipWeapon(string weaponId)
        {
            _profile.EquippedPrimaryId = weaponId;
            ProfileStore.Save(_profile);
            SetWeaponById(weaponId);
            _menu.RefreshProfile(_profile);
            _audio.PlayClick();
        }

        private void OnUpgradeWeapon(string weaponId)
        {
            int curLvl = _profile.GetWeaponLevel(weaponId);
            int cost = ProgressionMath.GetUpgradeCostCoins(curLvl);
            if (_profile.Coins < cost)
            {
                _menu.SetStoreFeedback($"Need {cost} COINS to upgrade {weaponId}.");
                return;
            }
            _profile.Coins -= cost;
            _profile.SetWeaponLevel(weaponId, curLvl + 1);
            ProfileStore.Save(_profile);
            _menu.RefreshProfile(_profile);
            _audio.PlayAmmoPickup();
        }

        private void RefreshStandings()
        {
            _network.FetchLeaderboard(_profile.HttpBaseUrl, (list, err) => _menu.PopulateStandings(list, err));
        }

        private void OnOpenLootDrop()
        {
            if (_profile.LootDrops <= 0)
            {
                _menu.SetStoreFeedback("No loot drops available. Win a match or buy a crate!");
                return;
            }
            _profile.LootDrops--;
            int bonusCoins = UnityEngine.Random.Range(75, 160);
            int bonusXp = UnityEngine.Random.Range(45, 95);
            _profile.Coins += bonusCoins;
            _profile.TotalXp += bonusXp;
            ProfileStore.Save(_profile);
            _menu.RefreshProfile(_profile);
            _menu.SetStoreFeedback($"DROP OPENED! +{bonusCoins} COINS   +{bonusXp} XP");
            _audio.PlayVictory();
        }

        private void OnBuySupplyCrate()
        {
            const int cratePrice = 150;
            if (_profile.Coins < cratePrice)
            {
                _menu.SetStoreFeedback("Not enough coins (150 COINS needed).");
                return;
            }
            _profile.Coins -= cratePrice;
            _profile.LootDrops++;
            ProfileStore.Save(_profile);
            _menu.RefreshProfile(_profile);
            _menu.SetStoreFeedback("Purchased +1 Supply Drop! Click OPEN LOOT DROP.");
            _audio.PlayClick();
        }

        private void OnProfileSettingsChanged(string callsign, string serverUrl)
        {
            if (!string.IsNullOrWhiteSpace(callsign))
            {
                _profile.Callsign = callsign.Trim().ToUpper();
            }
            if (!string.IsNullOrWhiteSpace(serverUrl))
            {
                _profile.ServerUrl = serverUrl.Trim();
                _profile.HttpBaseUrl = DeriveHttpBaseUrl(_profile.ServerUrl);
            }
            ProfileStore.Save(_profile);
            _menu.RefreshProfile(_profile);
        }

        private static string DeriveHttpBaseUrl(string wsUrl)
        {
            if (string.IsNullOrEmpty(wsUrl)) return PlayerProfileData.DefaultServerHttpUrl;
            string s = wsUrl.Replace("wss://", "https://").Replace("ws://", "http://");
            if (s.EndsWith("/ws", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 3);
            }
            return s.TrimEnd('/');
        }

        private static Camera EnsureMainCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera");
                go.tag = "MainCamera";
                cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 120f;
            return cam;
        }

        private static RawImage CreateWebcamBackdrop(Transform canvasTransform)
        {
            var rt = UiStyleFactory.CreateRect("CameraFeedBackdrop", canvasTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            rt.SetAsFirstSibling();
            var raw = rt.gameObject.AddComponent<RawImage>();
            raw.raycastTarget = false;
            raw.gameObject.SetActive(false);
            return raw;
        }
    }
}
