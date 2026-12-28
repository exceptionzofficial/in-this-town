using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using InThisTown.Core;

namespace InThisTown.Runtime
{
    /// <summary>
    /// Implements the IN THIS TOWN main menu matching the sample layout:
    /// PLAY (FREE FOR ALL / TEAMS / SOLO + HOST / JOIN + Lobby), ARMORY, STANDINGS, and STORE.
    /// </summary>
    public sealed class MainMenuController : MonoBehaviour
    {
        private GameObject _menuRoot;
        private Transform _menuSafeRoot;
        private Text _coinsText;
        private Text _dropsText;
        private Text _levelText;
        private InputField _callsignInput;
        private InputField _roomCodeInput;
        private InputField _serverUrlInput;

        private GameObject _playTab;
        private GameObject _armoryTab;
        private GameObject _standingsTab;
        private GameObject _storeTab;
        private GameObject _lobbyOverlay;

        private Text _equippedCardText;
        private Text _statusMessageText;
        private Text _lobbyTitleText;
        private Text _lobbyPlayersText;
        private Button _startMatchBtn;

        private readonly Button[] _modeBtns = new Button[3];
        private RectTransform _armoryListRoot;
        private RectTransform _standingsListRoot;
        private Text _storeStatusText;

        private GameMode _selectedMode = GameMode.FreeForAll;
        private PlayerProfileData _profile;

        public GameMode SelectedMode => _selectedMode;

        public event Action<GameMode> HostRequested;
        public event Action<string> JoinRequested;
        public event Action StartMatchRequested;
        public event Action LeaveLobbyRequested;
        public event Action<string> EquipWeaponRequested;
        public event Action<string> UpgradeWeaponRequested;
        public event Action RefreshStandingsRequested;
        public event Action OpenDropRequested;
        public event Action BuyCrateRequested;
        public event Action<string, string> ProfileSettingsChanged;

        public void Build(Transform canvasRoot, PlayerProfileData profile)
        {
            _profile = profile;
            _menuRoot = UiStyleFactory.CreateFullStretchPanel("MainMenu", canvasRoot, UiStyleFactory.NavyBg).gameObject;
            var safeRt = UiStyleFactory.CreateRect("MenuSafeArea", _menuRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiStyleFactory.ApplySafeArea(safeRt, 0.015f);
            _menuSafeRoot = safeRt;

            BuildTopNavigation();
            BuildPlayTab();
            BuildArmoryTab();
            BuildStandingsTab();
            BuildStoreTab();
            BuildLobbyPanel();

            SwitchTab(0);
            RefreshProfile(profile);
        }

        public void SetVisible(bool visible)
        {
            if (_menuRoot != null) _menuRoot.SetActive(visible);
        }

        public void RefreshProfile(PlayerProfileData profile)
        {
            _profile = profile;
            if (profile == null) return;

            int level = ProgressionMath.ComputeLevelFromXp(profile.TotalXp);
            if (_coinsText != null) _coinsText.text = $"{profile.Coins} COINS";
            if (_dropsText != null) _dropsText.text = $"{profile.LootDrops} DROP" + (profile.LootDrops == 1 ? "" : "S");
            if (_levelText != null) _levelText.text = $"LVL {level}";

            WeaponDefinition eq = WeaponCatalog.GetById(profile.EquippedPrimaryId);
            int wLvl = profile.GetWeaponLevel(eq.Id);
            if (_equippedCardText != null)
            {
                _equippedCardText.text = $"{eq.Rarity.ToString().ToUpper()} · LVL {wLvl}\n{eq.DisplayName}\n{eq.Subtitle}";
            }

            RebuildArmoryRows();
        }

        public void SetStatus(string message, bool isError = false)
        {
            if (_statusMessageText == null) return;
            _statusMessageText.text = message ?? string.Empty;
            _statusMessageText.color = isError ? UiStyleFactory.AlertRed : UiStyleFactory.CyanAccent;
        }

        public void ShowLobby(RoomStatePayload room, bool isHost)
        {
            if (_lobbyOverlay == null) return;
            _lobbyOverlay.SetActive(true);
            _lobbyTitleText.text = $"ROOM {room.roomCode}  ·  {room.mode}";

            var sb = new System.Text.StringBuilder();
            if (room.players != null)
            {
                for (int i = 0; i < room.players.Count; i++)
                {
                    var p = room.players[i];
                    string hostTag = p.isHost ? " [HOST]" : string.Empty;
                    string teamTag = room.mode == "TEAMS" ? $" ({p.team})" : string.Empty;
                    sb.AppendLine($"• {p.callsign}{teamTag}{hostTag}  —  {p.weaponId}");
                }
            }
            _lobbyPlayersText.text = sb.ToString();
            if (_startMatchBtn != null) _startMatchBtn.gameObject.SetActive(isHost);
        }

        public void HideLobby()
        {
            if (_lobbyOverlay != null) _lobbyOverlay.SetActive(false);
        }

        public void PopulateStandings(List<LeaderboardEntry> entries, string errorMessage)
        {
            if (_standingsListRoot == null) return;
            for (int i = _standingsListRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(_standingsListRoot.GetChild(i).gameObject);
            }

            if (!string.IsNullOrEmpty(errorMessage))
            {
                UiStyleFactory.CreateText("OfflineMsg", _standingsListRoot,
                    $"Server offline ({errorMessage}).\nStart the Node server in Server/server.js for global standings.",
                    24, UiStyleFactory.MutedSlate);
                return;
            }

            if (entries == null || entries.Count == 0)
            {
                UiStyleFactory.CreateText("EmptyMsg", _standingsListRoot,
                    "No completed matches recorded yet.\nPlay a match to appear on the In This Town leaderboard!",
                    24, UiStyleFactory.MutedSlate);
                return;
            }

            int maxRows = Mathf.Min(7, entries.Count);
            for (int i = 0; i < maxRows; i++)
            {
                LeaderboardEntry e = entries[i];
                int acc = ProgressionMath.ComputeAccuracyPercent(e.shotsHit, e.shotsFired);
                var row = UiStyleFactory.CreatePanel($"LeaderRow_{i}", _standingsListRoot, UiStyleFactory.CardBg,
                    new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -40f - i * 74f), new Vector2(0f, 64f));
                string line = $"#{i + 1}   {e.callsign}   ·   LVL {e.level}   ·   {e.wins}W / {e.kills} TAGS   ·   {acc}% ACC   ·   {e.damage} DMG";
                UiStyleFactory.CreateText("RowLabel", row.transform, line, 22,
                    i == 0 ? UiStyleFactory.GoldAccent : UiStyleFactory.SoftWhite, TextAnchor.MiddleLeft, FontStyle.Bold,
                    Vector2.zero, Vector2.one, new Vector2(22f, 0f), new Vector2(-44f, 0f));
            }
        }

        public void SetStoreFeedback(string msg)
        {
            if (_storeStatusText != null) _storeStatusText.text = msg;
        }

        private void BuildTopNavigation()
        {
            var header = UiStyleFactory.CreatePanel("HeaderBar", _menuSafeRoot, new Color(0.05f, 0.09f, 0.18f, 0.96f),
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -52f), new Vector2(0f, 104f), false);

            UiStyleFactory.CreateText("BrandTitle", header.transform, "IN THIS TOWN", 34, UiStyleFactory.SoftWhite,
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(180f, 0f), new Vector2(320f, 80f));

            string[] tabs = { "PLAY", "ARMORY", "STANDINGS", "STORE" };
            for (int i = 0; i < tabs.Length; i++)
            {
                int tabIndex = i;
                UiStyleFactory.CreateButton($"Tab_{tabs[i]}", header.transform, tabs[i],
                    new Color(0.11f, 0.20f, 0.38f, 1f), UiStyleFactory.SoftWhite, 22,
                    new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(440f + i * 185f, 0f), new Vector2(170f, 56f),
                    () => SwitchTab(tabIndex));
            }

            _levelText = UiStyleFactory.CreateText("LevelBadge", header.transform, "LVL 4", 22, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleRight, FontStyle.Bold, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-430f, 0f), new Vector2(120f, 44f));
            _coinsText = UiStyleFactory.CreateText("CoinsBadge", header.transform, "466 COINS", 22, UiStyleFactory.GoldAccent,
                TextAnchor.MiddleRight, FontStyle.Bold, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-240f, 0f), new Vector2(200f, 44f));
            _dropsText = UiStyleFactory.CreateText("DropsBadge", header.transform, "1 DROP", 22, UiStyleFactory.SoftWhite,
                TextAnchor.MiddleRight, FontStyle.Bold, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-70f, 0f), new Vector2(130f, 44f));
        }

        private void BuildPlayTab()
        {
            _playTab = UiStyleFactory.CreateRect("PlayTab", _menuSafeRoot, Vector2.zero, Vector2.one, new Vector2(0f, -52f), new Vector2(-80f, -140f)).gameObject;

            // Left panel: Selected Loadout Card & Player Callsign/Server
            var leftCard = UiStyleFactory.CreatePanel("LoadoutPanel", _playTab.transform, UiStyleFactory.PanelBg,
                new Vector2(0f, 0.5f), new Vector2(0.46f, 0.94f), Vector2.zero, new Vector2(-20f, 0f));

            _equippedCardText = UiStyleFactory.CreateText("EquippedInfo", leftCard.transform,
                "RARE · LVL 4\nLOCUST\n50-Round Compact AR SMG", 30, UiStyleFactory.SoftWhite,
                TextAnchor.UpperLeft, FontStyle.Bold, new Vector2(0f, 0.45f), new Vector2(1f, 1f), new Vector2(28f, -24f), new Vector2(-56f, -32f));

            UiStyleFactory.CreateText("CallsignLbl", leftCard.transform, "CALLSIGN", 18, UiStyleFactory.MutedSlate,
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(28f, 185f), new Vector2(-56f, 30f));
            _callsignInput = UiStyleFactory.CreateInputField("CallsignInput", leftCard.transform, "Enter Callsign", _profile?.Callsign ?? "PLAYER",
                new Color(0.06f, 0.11f, 0.20f, 1f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 138f), new Vector2(-56f, 52f));
            _callsignInput.onEndEdit.AddListener(_ => CommitProfileInputs());

            UiStyleFactory.CreateText("ServerLbl", leftCard.transform, "MULTIPLAYER SERVER (WS)", 18, UiStyleFactory.MutedSlate,
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(28f, 82f), new Vector2(-56f, 30f));
            _serverUrlInput = UiStyleFactory.CreateInputField("ServerUrlInput", leftCard.transform, PlayerProfileData.DefaultServerWsUrl,
                _profile?.ServerUrl ?? PlayerProfileData.DefaultServerWsUrl,
                new Color(0.06f, 0.11f, 0.20f, 1f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 38f), new Vector2(-56f, 50f));
            _serverUrlInput.onEndEdit.AddListener(_ => CommitProfileInputs());

            // Right panel: Mode selector + HOST / JOIN
            var rightCard = UiStyleFactory.CreatePanel("MatchPanel", _playTab.transform, UiStyleFactory.PanelBg,
                new Vector2(0.48f, 0.14f), new Vector2(1f, 0.94f), Vector2.zero, Vector2.zero);

            UiStyleFactory.CreateText("ModeHeading", rightCard.transform, "SELECT GAME MODE", 22, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(28f, -44f), new Vector2(-56f, 38f));

            string[] modeLabels = { "FREE FOR ALL", "TEAMS", "SOLO" };
            for (int i = 0; i < 3; i++)
            {
                GameMode mode = (GameMode)i;
                int idx = i;
                _modeBtns[idx] = UiStyleFactory.CreateButton($"Mode_{modeLabels[i]}", rightCard.transform, modeLabels[i],
                    UiStyleFactory.CardBg, UiStyleFactory.SoftWhite, 22,
                    new Vector2(0.18f + i * 0.32f, 0.78f), new Vector2(0.18f + i * 0.32f, 0.78f),
                    Vector2.zero, new Vector2(240f, 86f), () => SelectMode(mode));
            }
            SelectMode(GameMode.FreeForAll);

            UiStyleFactory.CreateText("RoomCodeLbl", rightCard.transform, "ROOM CODE (TO JOIN)", 18, UiStyleFactory.MutedSlate,
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(28f, 44f), new Vector2(-56f, 30f));
            _roomCodeInput = UiStyleFactory.CreateInputField("RoomCodeInput", rightCard.transform, "e.g. A7K92B", string.Empty,
                new Color(0.06f, 0.11f, 0.20f, 1f), new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, -4f), new Vector2(-56f, 58f));

            UiStyleFactory.CreateButton("JoinBtn", rightCard.transform, "JOIN", new Color(0.14f, 0.66f, 0.42f, 1f), UiStyleFactory.SoftWhite, 28,
                new Vector2(0.27f, 0.22f), new Vector2(0.27f, 0.22f), Vector2.zero, new Vector2(330f, 84f),
                () =>
                {
                    CommitProfileInputs();
                    JoinRequested?.Invoke(_roomCodeInput.text);
                });

            UiStyleFactory.CreateButton("HostBtn", rightCard.transform, "HOST", UiStyleFactory.CobaltBlue, UiStyleFactory.SoftWhite, 28,
                new Vector2(0.73f, 0.22f), new Vector2(0.73f, 0.22f), Vector2.zero, new Vector2(330f, 84f),
                () =>
                {
                    CommitProfileInputs();
                    HostRequested?.Invoke(_selectedMode);
                });

            _statusMessageText = UiStyleFactory.CreateText("StatusMsg", _playTab.transform,
                "Choose FREE FOR ALL, TEAMS, or SOLO. SOLO works offline against AR Drones!", 22, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0f, 0f), new Vector2(1f, 0.12f), Vector2.zero, Vector2.zero);
        }

        private void BuildArmoryTab()
        {
            _armoryTab = UiStyleFactory.CreateRect("ArmoryTab", _menuSafeRoot, Vector2.zero, Vector2.one, new Vector2(0f, -52f), new Vector2(-80f, -140f)).gameObject;
            var panel = UiStyleFactory.CreatePanel("ArmoryPanel", _armoryTab.transform, UiStyleFactory.PanelBg,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiStyleFactory.CreateText("Title", panel.transform, "ARMORY — EQUIP & UPGRADE WEAPONS", 26, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(32f, -46f), new Vector2(-64f, 44f));
            _armoryListRoot = UiStyleFactory.CreateRect("ArmoryRows", panel.transform, Vector2.zero, Vector2.one, new Vector2(0f, -40f), new Vector2(-64f, -120f));
        }

        private void RebuildArmoryRows()
        {
            if (_armoryListRoot == null || _profile == null) return;
            for (int i = _armoryListRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(_armoryListRoot.GetChild(i).gameObject);
            }

            IReadOnlyList<WeaponDefinition> weapons = WeaponCatalog.All;
            for (int i = 0; i < weapons.Count; i++)
            {
                WeaponDefinition w = weapons[i];
                int lvl = _profile.GetWeaponLevel(w.Id);
                int dmg = ProgressionMath.ComputeWeaponDamage(w, lvl, HitZone.Torso);
                int cost = ProgressionMath.GetUpgradeCostCoins(lvl);
                bool equipped = string.Equals(_profile.EquippedPrimaryId, w.Id, StringComparison.OrdinalIgnoreCase);

                var row = UiStyleFactory.CreatePanel($"WeaponRow_{w.Id}", _armoryListRoot,
                    equipped ? new Color(0.14f, 0.30f, 0.58f, 0.96f) : UiStyleFactory.CardBg,
                    new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -92f - i * 190f), new Vector2(0f, 168f));

                string info = $"{w.DisplayName}  [{w.Rarity.ToString().ToUpper()} · LVL {lvl}]\n" +
                              $"DMG {dmg}  |  {w.FireRateRpm:0} RPM  |  MAG {w.MagazineSize}/{w.ReserveAmmoMax}\n{w.Subtitle}";
                UiStyleFactory.CreateText("Info", row.transform, info, 23, UiStyleFactory.SoftWhite,
                    TextAnchor.MiddleLeft, FontStyle.Bold, Vector2.zero, new Vector2(0.62f, 1f), new Vector2(28f, 0f), new Vector2(-36f, 0f));

                string weaponId = w.Id;
                UiStyleFactory.CreateButton("EquipBtn", row.transform, equipped ? "EQUIPPED" : "EQUIP",
                    equipped ? new Color(0.16f, 0.58f, 0.38f, 1f) : UiStyleFactory.CobaltBlue, UiStyleFactory.SoftWhite, 22,
                    new Vector2(0.73f, 0.5f), new Vector2(0.73f, 0.5f), Vector2.zero, new Vector2(200f, 70f),
                    () => EquipWeaponRequested?.Invoke(weaponId));

                UiStyleFactory.CreateButton("UpgradeBtn", row.transform, $"UPGRADE\n({cost} C)",
                    new Color(0.76f, 0.54f, 0.14f, 1f), UiStyleFactory.SoftWhite, 20,
                    new Vector2(0.90f, 0.5f), new Vector2(0.90f, 0.5f), Vector2.zero, new Vector2(210f, 70f),
                    () => UpgradeWeaponRequested?.Invoke(weaponId));
            }
        }

        private void BuildStandingsTab()
        {
            _standingsTab = UiStyleFactory.CreateRect("StandingsTab", _menuSafeRoot, Vector2.zero, Vector2.one, new Vector2(0f, -52f), new Vector2(-80f, -140f)).gameObject;
            var panel = UiStyleFactory.CreatePanel("StandingsPanel", _standingsTab.transform, UiStyleFactory.PanelBg,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiStyleFactory.CreateText("Title", panel.transform, "GLOBAL STANDINGS — IN THIS TOWN", 26, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0f, 1f), new Vector2(0.75f, 1f), new Vector2(32f, -46f), new Vector2(-64f, 44f));

            UiStyleFactory.CreateButton("RefreshBtn", panel.transform, "REFRESH", UiStyleFactory.CobaltBlue, UiStyleFactory.SoftWhite, 20,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-130f, -46f), new Vector2(180f, 48f),
                () => RefreshStandingsRequested?.Invoke());

            _standingsListRoot = UiStyleFactory.CreateRect("StandingsRows", panel.transform, Vector2.zero, Vector2.one, new Vector2(0f, -40f), new Vector2(-64f, -120f));
        }

        private void BuildStoreTab()
        {
            _storeTab = UiStyleFactory.CreateRect("StoreTab", _menuSafeRoot, Vector2.zero, Vector2.one, new Vector2(0f, -52f), new Vector2(-80f, -140f)).gameObject;
            var panel = UiStyleFactory.CreatePanel("StorePanel", _storeTab.transform, UiStyleFactory.PanelBg,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            UiStyleFactory.CreateText("Title", panel.transform, "SUPPLY STORE & DROPS", 28, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -64f), new Vector2(680f, 54f));

            UiStyleFactory.CreateButton("OpenDropBtn", panel.transform, "OPEN LOOT DROP", new Color(0.14f, 0.66f, 0.42f, 1f), UiStyleFactory.SoftWhite, 26,
                new Vector2(0.32f, 0.52f), new Vector2(0.32f, 0.52f), Vector2.zero, new Vector2(380f, 110f),
                () => OpenDropRequested?.Invoke());

            UiStyleFactory.CreateButton("BuyCrateBtn", panel.transform, "BUY SUPPLY CRATE\n(150 COINS)", UiStyleFactory.CobaltBlue, UiStyleFactory.SoftWhite, 24,
                new Vector2(0.68f, 0.52f), new Vector2(0.68f, 0.52f), Vector2.zero, new Vector2(380f, 110f),
                () => BuyCrateRequested?.Invoke());

            _storeStatusText = UiStyleFactory.CreateText("StoreFeedback", panel.transform, "Earn +1 DROP for every match victory!", 24, UiStyleFactory.GoldAccent,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0.5f, 0.22f), new Vector2(0.5f, 0.22f), Vector2.zero, new Vector2(840f, 60f));
        }

        private void BuildLobbyPanel()
        {
            _lobbyOverlay = UiStyleFactory.CreateFullStretchPanel("LobbyOverlay", _menuRoot.transform, new Color(0.04f, 0.08f, 0.16f, 0.96f)).gameObject;
            var card = UiStyleFactory.CreatePanel("LobbyCard", _lobbyOverlay.transform, UiStyleFactory.PanelBg,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780f, 540f));

            _lobbyTitleText = UiStyleFactory.CreateText("LobbyTitle", card.transform, "ROOM CODE", 34, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -54f), new Vector2(0f, 64f));

            _lobbyPlayersText = UiStyleFactory.CreateText("LobbyPlayers", card.transform, "Waiting for players...", 24, UiStyleFactory.SoftWhite,
                TextAnchor.UpperLeft, FontStyle.Bold, Vector2.zero, Vector2.one, new Vector2(40f, -40f), new Vector2(-80f, -200f));

            _startMatchBtn = UiStyleFactory.CreateButton("StartMatchBtn", card.transform, "START MATCH", UiStyleFactory.CobaltBlue, UiStyleFactory.SoftWhite, 28,
                new Vector2(0.68f, 0f), new Vector2(0.68f, 0f), new Vector2(0f, 68f), new Vector2(300f, 76f),
                () => StartMatchRequested?.Invoke());

            UiStyleFactory.CreateButton("LeaveLobbyBtn", card.transform, "LEAVE ROOM", UiStyleFactory.AlertRed, UiStyleFactory.SoftWhite, 26,
                new Vector2(0.32f, 0f), new Vector2(0.32f, 0f), new Vector2(0f, 68f), new Vector2(260f, 76f),
                () => LeaveLobbyRequested?.Invoke());

            _lobbyOverlay.SetActive(false);
        }

        private void SwitchTab(int index)
        {
            if (_playTab != null) _playTab.SetActive(index == 0);
            if (_armoryTab != null) _armoryTab.SetActive(index == 1);
            if (_standingsTab != null) _standingsTab.SetActive(index == 2);
            if (_storeTab != null) _storeTab.SetActive(index == 3);
            if (index == 2) RefreshStandingsRequested?.Invoke();
        }

        private void SelectMode(GameMode mode)
        {
            _selectedMode = mode;
            for (int i = 0; i < 3; i++)
            {
                if (_modeBtns[i] == null) continue;
                var img = _modeBtns[i].GetComponent<Image>();
                if (img != null) img.color = (i == (int)mode) ? UiStyleFactory.CobaltBlue : UiStyleFactory.CardBg;
            }
        }

        private void CommitProfileInputs()
        {
            if (_callsignInput == null || _serverUrlInput == null) return;
            ProfileSettingsChanged?.Invoke(_callsignInput.text, _serverUrlInput.text);
        }
    }
}
