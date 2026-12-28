using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using InThisTown.Core;

namespace InThisTown.Runtime
{
    /// <summary>
    /// Ultra-clean minimalist AR shooter HUD matching the reference Light Wars AR style:
    /// vertical segmented ammo tick-bar, slim vertical HP gauge, hollow white circular
    /// AIM / FIRE rings, radial crimson edge damage vignette, bold outlined floating
    /// damage numbers (75, 200, 25), sharp X hitmarker, and crisp AI target brackets.
    /// </summary>
    public sealed class GameHudController : MonoBehaviour
    {
        private const int AmmoTickCount = 20;

        private sealed class FloatingDamageItem
        {
            public Text Label;
            public float ExpireAt;
            public Vector2 Velocity;
        }

        private sealed class DroneRadarItem
        {
            public RectTransform Root;
            public RectTransform ArrowRt;
            public Image BadgeBg;
            public Image ArrowImg;
            public Text Label;
        }

        private sealed class PersonBoxUiItem
        {
            public RectTransform Root;
            public Image[] Corners;
            public Text Label;
            public GameObject HeadDot;
        }

        private GameObject _hudRoot;
        private GameObject _resultsRoot;
        private GameObject _pauseRoot;

        // Top HUD (ultra minimal)
        private Text _modeBannerText;
        private Text _timerText;
        private Text _promptText;
        private Image _promptBg;
        private Text _taggedBannerText;
        private float _taggedBannerUntil;
        private Button _torchBtn;
        private Image _torchBtnImg;
        private Text _torchBtnLabel;
        private Image _statusBadgeBg;
        private Text _statusBadgeText;
        private bool _lastTorchOn = true;
        private string _lastStatusBadge;

        // Left Edge Vertical HP Bar & Hollow AIM Ring
        private Image _hpFillBar;
        private Image _shieldFillBar;
        private Text _hpText;
        private Text _shieldText;
        private Button _aimBtn;
        private Text _aimBtnLabel;
        private readonly Button[] _tacticalBtns = new Button[3];
        private readonly Text[] _tacticalCounts = new Text[3];

        // Right Edge Vertical Segmented Ammo Tick-Bar & Hollow FIRE Ring
        private readonly Image[] _ammoTicks = new Image[AmmoTickCount];
        private Text _ammoText;
        private Text _reserveText;
        private Text _weaponNameText;
        private Button _fireBtn;

        // Screen FX & Reticle
        private Image _redHitFlash;
        private Image _flashbangOverlay;
        private GameObject _hitmarkerGroup;
        private float _hitmarkerUntil;
        private float _redFlashAlpha;
        private float _flashbangAlpha;
        private RectTransform _crosshairTop;
        private RectTransform _crosshairBot;
        private RectTransform _crosshairLeft;
        private RectTransform _crosshairRight;
        private float _crosshairSpread;
        private GameObject _reloadProgressBg;
        private Image _reloadProgressFill;

        // Floating Layers
        private RectTransform _floatingLayer;
        private readonly List<FloatingDamageItem> _floatingItems = new List<FloatingDamageItem>();
        private readonly List<RectTransform> _ammoMarkerPool = new List<RectTransform>();
        private readonly List<DroneRadarItem> _droneRadarPool = new List<DroneRadarItem>();
        private readonly List<PersonBoxUiItem> _personBoxPool = new List<PersonBoxUiItem>();

        // Post-Match Results
        private Text _resultOutcomeText;
        private Text _resultSubtitleText;
        private RectTransform _resultRowsRoot;
        private Text _resultXpSummaryText;
        private Image _resultXpBarFill;

        // Dirty-check caches
        private int _lastHp = -1;
        private int _lastShield = -1;
        private int _lastMag = -1;
        private int _lastReserve = -1;
        private string _lastWeaponName;
        private int _lastRemainingSec = -1;
        private string _lastModeWire;
        private string _lastPrompt;

        public bool IsFireHeld { get; private set; }
        public bool IsAimToggled { get; private set; }
        public bool IsPaused => _pauseRoot != null && _pauseRoot.activeSelf;

        public event Action FirePressedOnce;
        public event Action ReloadClicked;
        public event Action SwapWeaponClicked;
        public event Action<TacticalType> TacticalClicked;
        public event Action TorchClicked;
        public event Action RunItBackClicked;
        public event Action ContinueToMenuClicked;
        public event Action QuitMatchClicked;
        public event Action<bool> PauseChanged;

        public void Build(Transform canvasRoot)
        {
            var hudRt = UiStyleFactory.CreateRect("GameplayHUD", canvasRoot, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _hudRoot = hudRt.gameObject;

            BuildScreenEffects();

            var safeRt = UiStyleFactory.CreateRect("HudSafeContainer", hudRt, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            UiStyleFactory.ApplySafeArea(safeRt, 0.015f);

            BuildTopHud(safeRt);
            BuildLeftHud(safeRt);
            BuildRightHud(safeRt);
            BuildReticle(hudRt);
            BuildPauseOverlay(canvasRoot);
            BuildResultsScreen(canvasRoot);

            SetGameplayVisible(false);
            SetResultsVisible(false);
            SetPauseVisible(false);
        }

        private void BuildScreenEffects()
        {
            // Radial crimson edge damage vignette matching reference video 00:19, 00:39, 00:43 (center stays crystal clear!)
            _redHitFlash = UiStyleFactory.CreateFullStretchPanel("RedDamageVignette", _hudRoot.transform, new Color(0.95f, 0.12f, 0.16f, 0f), false);
            _redHitFlash.sprite = UiStyleFactory.VignetteSprite;

            _flashbangOverlay = UiStyleFactory.CreateFullStretchPanel("FlashbangOverlay", _hudRoot.transform, new Color(1f, 1f, 1f, 0f), false);
            _floatingLayer = UiStyleFactory.CreateRect("FloatingLayer", _hudRoot.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        private void BuildTopHud(Transform parent)
        {
            // Minimal hollow top-left pause circle + timer text matching reference 00:16 / 00:39
            var pauseBtn = UiStyleFactory.CreateButton("PauseBtn", parent, "||", new Color(0f, 0f, 0f, 0.25f),
                UiStyleFactory.SoftWhite, 20, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(36f, -34f), new Vector2(52f, 52f),
                () => SetPauseVisible(true), true);
            pauseBtn.GetComponent<Image>().sprite = UiStyleFactory.RingSprite;

            _timerText = UiStyleFactory.CreateText("TimerText", parent, "01:30", 22, UiStyleFactory.SoftWhite,
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(118f, -34f), new Vector2(96f, 36f));

            _modeBannerText = UiStyleFactory.CreateText("ModeText", parent, "SOLO", 14, new Color(1f, 1f, 1f, 0.72f),
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(220f, 24f));

            _torchBtn = UiStyleFactory.CreateButton("TorchBtn", parent, "LIGHT", new Color(0.05f, 0.08f, 0.14f, 0.56f),
                UiStyleFactory.SoftWhite, 14, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-58f, -34f), new Vector2(88f, 34f),
                () => TorchClicked?.Invoke());
            _torchBtnImg = _torchBtn.GetComponent<Image>();
            _torchBtnLabel = _torchBtn.GetComponentInChildren<Text>();

            _statusBadgeBg = UiStyleFactory.CreatePanel("StatusBadge", parent, new Color(0.04f, 0.07f, 0.12f, 0.58f),
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-190f, -34f), new Vector2(150f, 32f));
            _statusBadgeText = UiStyleFactory.CreateText("BadgeText", _statusBadgeBg.transform, "", 13, UiStyleFactory.CyanAccent);
            _statusBadgeBg.gameObject.SetActive(false);

            // Compact center floating pill (+1 MAGAZINE, LOW MAG, etc. matching 00:41!)
            _promptBg = UiStyleFactory.CreatePanel("PromptBanner", parent, new Color(0.05f, 0.07f, 0.11f, 0.74f),
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -66f), new Vector2(360f, 34f));
            _promptText = UiStyleFactory.CreateText("PromptText", _promptBg.transform, "", 16, UiStyleFactory.SoftWhite);
            _promptBg.gameObject.SetActive(false);

            // Sleek dark TAGGED BY card with copper-gold accent
            var taggedBg = UiStyleFactory.CreatePanel("TaggedBanner", parent, new Color(0.08f, 0.10f, 0.14f, 0.90f),
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -128f), new Vector2(420f, 52f));
            var taggedBar = UiStyleFactory.CreatePanel("TaggedAccent", taggedBg.transform, UiStyleFactory.AlertRed,
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(3f, 0f), new Vector2(6f, 0f), false);
            taggedBar.raycastTarget = false;
            _taggedBannerText = UiStyleFactory.CreateText("TaggedText", taggedBg.transform, "", 20, UiStyleFactory.SoftWhite);
            _taggedBannerText.transform.parent.gameObject.SetActive(false);
        }

        private void BuildLeftHud(Transform parent)
        {
            // Minimalist vertical thin HP bar & number on left edge (matches video 00:15..00:43!)
            _hpText = UiStyleFactory.CreateText("HpValue", parent, "520", 20, UiStyleFactory.SoftWhite,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(34f, 168f), new Vector2(72f, 32f));
            _shieldText = UiStyleFactory.CreateText("ShieldValue", parent, "", 13, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(34f, 146f), new Vector2(72f, 20f));

            var hpTrack = UiStyleFactory.CreatePanel("HpBarTrack", parent, new Color(1f, 1f, 1f, 0.22f),
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(34f, 18f), new Vector2(8f, 250f), false);
            hpTrack.raycastTarget = false;
            var fillRt = UiStyleFactory.CreateRect("HpFill", hpTrack.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _hpFillBar = fillRt.gameObject.AddComponent<Image>();
            _hpFillBar.color = UiStyleFactory.SoftWhite;
            _hpFillBar.type = Image.Type.Filled;
            _hpFillBar.fillMethod = Image.FillMethod.Vertical;
            _hpFillBar.fillOrigin = 0;
            _hpFillBar.raycastTarget = false;

            var shdTrackRt = UiStyleFactory.CreateRect("ShdFill", hpTrack.transform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(6f, 0f), new Vector2(4f, 0f));
            _shieldFillBar = shdTrackRt.gameObject.AddComponent<Image>();
            _shieldFillBar.color = UiStyleFactory.CyanAccent;
            _shieldFillBar.type = Image.Type.Filled;
            _shieldFillBar.fillMethod = Image.FillMethod.Vertical;
            _shieldFillBar.fillOrigin = 0;
            _shieldFillBar.fillAmount = 0f;
            _shieldFillBar.raycastTarget = false;

            // Hollow thin circular AIM button matching reference video!
            _aimBtn = CreateHollowRingButton("AimButton", parent, "AIM", 19,
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(138f, 148f), 118f,
                () =>
                {
                    IsAimToggled = !IsAimToggled;
                    RefreshAimVisual();
                });
            _aimBtnLabel = _aimBtn.GetComponentInChildren<Text>();

            // Small translucent tactical pills neatly tucked along bottom-left corner
            string[] names = { "MED", "SHD", "FLS" };
            Color[] colors =
            {
                new Color(0.18f, 0.72f, 0.48f, 0.62f),
                new Color(0.20f, 0.54f, 0.90f, 0.62f),
                new Color(0.88f, 0.56f, 0.22f, 0.62f)
            };
            for (int i = 0; i < 3; i++)
            {
                TacticalType type = (TacticalType)i;
                int idx = i;
                var btn = UiStyleFactory.CreateButton($"Tactical_{i}", parent, names[i], colors[i],
                    UiStyleFactory.SoftWhite, 13, new Vector2(0f, 0f), new Vector2(0f, 0f),
                    new Vector2(46f + i * 74f, 40f), new Vector2(66f, 36f),
                    () => TacticalClicked?.Invoke(type));
                _tacticalBtns[idx] = btn;
                _tacticalCounts[idx] = UiStyleFactory.CreateText("Count", btn.transform, "1", 12, UiStyleFactory.SoftWhite,
                    TextAnchor.UpperRight, FontStyle.Bold, Vector2.zero, Vector2.one, new Vector2(-3f, -1f), new Vector2(-6f, -3f));
            }
        }

        private void BuildRightHud(Transform parent)
        {
            // Minimalist vertical SEGMENTED AMMO TICK-BAR matching video 00:14–00:43!
            _ammoText = UiStyleFactory.CreateText("AmmoValue", parent, "50", 22, UiStyleFactory.SoftWhite,
                TextAnchor.MiddleRight, FontStyle.Bold, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-66f, 168f), new Vector2(56f, 32f));
            _reserveText = UiStyleFactory.CreateText("ReserveValue", parent, "/100", 13, new Color(1f, 1f, 1f, 0.68f),
                TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 166f), new Vector2(54f, 28f));
            _weaponNameText = UiStyleFactory.CreateText("WeaponLabel", parent, "LOCUST", 11, new Color(0.95f, 0.68f, 0.34f, 0.90f),
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-36f, -124f), new Vector2(90f, 20f));

            var tickStack = UiStyleFactory.CreateRect("AmmoTicks", parent, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-36f, 18f), new Vector2(18f, 250f));
            float step = 250f / AmmoTickCount;
            for (int i = 0; i < AmmoTickCount; i++)
            {
                float y = -125f + step * (i + 0.5f);
                var tick = UiStyleFactory.CreatePanel($"Tick_{i}", tickStack, UiStyleFactory.SoftWhite,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(16f, step * 0.64f), false);
                tick.raycastTarget = false;
                _ammoTicks[i] = tick;
            }

            // Hollow thin circular FIRE trigger matching reference video!
            _fireBtn = CreateHollowRingButton("FireButton", parent, "FIRE", 20,
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-148f, 148f), 130f, null);
            UiStyleFactory.AttachHoldHandlers(
                _fireBtn.gameObject,
                () =>
                {
                    if (IsPaused) return;
                    IsFireHeld = true;
                    _fireBtn.transform.localScale = Vector3.one * 0.92f;
                    var img = _fireBtn.GetComponent<Image>();
                    if (img != null) img.color = new Color(0.95f, 0.28f, 0.24f, 0.42f);
                    FirePressedOnce?.Invoke();
                },
                () =>
                {
                    IsFireHeld = false;
                    _fireBtn.transform.localScale = Vector3.one;
                    var img = _fireBtn.GetComponent<Image>();
                    if (img != null) img.color = new Color(1f, 1f, 1f, 0.14f);
                });

            // Clean hollow circular RELOAD & SWAP controls matching 00:15!
            CreateHollowRingButton("ReloadButton", parent, "R", 20,
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-148f, 256f), 58f,
                () => ReloadClicked?.Invoke());

            CreateHollowRingButton("SwapButton", parent, "SWAP", 13,
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-148f, 44f), 62f,
                () => SwapWeaponClicked?.Invoke());
        }

        private static Button CreateHollowRingButton(
            string name,
            Transform parent,
            string label,
            int fontSize,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pos,
            float diameter,
            Action onClick)
        {
            var rt = UiStyleFactory.CreateRect(name, parent, anchorMin, anchorMax, pos, new Vector2(diameter, diameter));
            var hitBg = rt.gameObject.AddComponent<Image>();
            hitBg.sprite = UiStyleFactory.CircleSprite;
            hitBg.color = new Color(1f, 1f, 1f, 0.14f);

            var ringRt = UiStyleFactory.CreateRect("Ring", rt, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var ringImg = ringRt.gameObject.AddComponent<Image>();
            ringImg.sprite = UiStyleFactory.RingSprite;
            ringImg.color = new Color(1f, 1f, 1f, 0.88f);
            ringImg.raycastTarget = false;

            var btn = hitBg.gameObject.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
            colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            colors.fadeDuration = 0.05f;
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            UiStyleFactory.CreateText("Label", rt, label, fontSize, UiStyleFactory.SoftWhite, TextAnchor.MiddleCenter, FontStyle.Bold);
            return btn;
        }

        private void BuildReticle(Transform parent)
        {
            var center = UiStyleFactory.CreateRect("Crosshair", parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(64f, 64f));
            var dot = UiStyleFactory.CreatePanel("Dot", center, new Color(1f, 1f, 1f, 0.90f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(4f, 4f), false);
            dot.sprite = UiStyleFactory.CircleSprite;
            dot.raycastTarget = false;

            _crosshairTop = UiStyleFactory.CreatePanel("Top", center, new Color(1f, 1f, 1f, 0.85f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 13f), new Vector2(2f, 8f), false).rectTransform;
            _crosshairBot = UiStyleFactory.CreatePanel("Bot", center, new Color(1f, 1f, 1f, 0.85f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -13f), new Vector2(2f, 8f), false).rectTransform;
            _crosshairLeft = UiStyleFactory.CreatePanel("Left", center, new Color(1f, 1f, 1f, 0.85f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-13f, 0f), new Vector2(8f, 2f), false).rectTransform;
            _crosshairRight = UiStyleFactory.CreatePanel("Right", center, new Color(1f, 1f, 1f, 0.85f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(13f, 0f), new Vector2(8f, 2f), false).rectTransform;

            // Crisp 4-prong open-center diagonal X hitmarker (matches reference frame 00:43!)
            _hitmarkerGroup = UiStyleFactory.CreateRect("Hitmarker", parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(48f, 48f)).gameObject;
            float[] angles = { 45f, -45f, 135f, -135f };
            for (int i = 0; i < 4; i++)
            {
                float rad = angles[i] * Mathf.Deg2Rad;
                var seg = UiStyleFactory.CreatePanel($"Prong_{i}", _hitmarkerGroup.transform, Color.white,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(Mathf.Cos(rad) * 14f, Mathf.Sin(rad) * 14f),
                    new Vector2(13f, 3.5f), false);
                seg.transform.localRotation = Quaternion.Euler(0f, 0f, angles[i]);
                seg.raycastTarget = false;
            }
            _hitmarkerGroup.SetActive(false);

            var reloadBgImg = UiStyleFactory.CreatePanel("ReloadProgressBg", parent, new Color(0.04f, 0.06f, 0.10f, 0.72f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -44f), new Vector2(118f, 6f), false);
            reloadBgImg.raycastTarget = false;
            var rFillRt = UiStyleFactory.CreateRect("Fill", reloadBgImg.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _reloadProgressFill = rFillRt.gameObject.AddComponent<Image>();
            _reloadProgressFill.color = UiStyleFactory.SoftWhite;
            _reloadProgressFill.type = Image.Type.Filled;
            _reloadProgressFill.fillMethod = Image.FillMethod.Horizontal;
            _reloadProgressFill.raycastTarget = false;
            _reloadProgressBg = reloadBgImg.gameObject;
            _reloadProgressBg.SetActive(false);
        }

        private void BuildPauseOverlay(Transform canvasRoot)
        {
            _pauseRoot = UiStyleFactory.CreateFullStretchPanel("PauseOverlay", canvasRoot, new Color(0.02f, 0.04f, 0.09f, 0.84f)).gameObject;
            var card = UiStyleFactory.CreatePanel("PauseCard", _pauseRoot.transform, UiStyleFactory.PanelBg,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(460f, 320f));

            UiStyleFactory.CreateText("PauseTitle", card.transform, "PAUSED", 34, UiStyleFactory.SoftWhite,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -62f), new Vector2(0f, 60f));

            UiStyleFactory.CreateButton("ResumeBtn", card.transform, "RESUME", UiStyleFactory.CobaltBlue, UiStyleFactory.SoftWhite, 24,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 8f), new Vector2(300f, 64f),
                () => SetPauseVisible(false));

            UiStyleFactory.CreateButton("LeaveBtn", card.transform, "LEAVE MATCH", UiStyleFactory.AlertRed, UiStyleFactory.SoftWhite, 24,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -78f), new Vector2(300f, 64f),
                () =>
                {
                    SetPauseVisible(false);
                    QuitMatchClicked?.Invoke();
                });
        }

        private void BuildResultsScreen(Transform canvasRoot)
        {
            _resultsRoot = UiStyleFactory.CreateFullStretchPanel("ResultsScreen", canvasRoot, new Color(0.03f, 0.06f, 0.14f, 0.95f)).gameObject;

            _resultOutcomeText = UiStyleFactory.CreateText("Outcome", _resultsRoot.transform, "VICTORY", 60, UiStyleFactory.CyanAccent,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -76f), new Vector2(680f, 80f));
            _resultSubtitleText = UiStyleFactory.CreateText("Subtitle", _resultsRoot.transform, "FREE FOR ALL · 2 PLAYERS", 24, UiStyleFactory.MutedSlate,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -134f), new Vector2(680f, 38f));

            var tableBg = UiStyleFactory.CreatePanel("ResultsTable", _resultsRoot.transform, UiStyleFactory.PanelBg,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 38f), new Vector2(960f, 430f));
            _resultRowsRoot = UiStyleFactory.CreateRect("Rows", tableBg.transform, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-36f, -36f));

            _resultXpSummaryText = UiStyleFactory.CreateText("XpSummary", _resultsRoot.transform, "+120 XP   +80 COINS   +1 DROP", 24, UiStyleFactory.GoldAccent,
                TextAnchor.MiddleCenter, FontStyle.Bold, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 224f), new Vector2(820f, 42f));

            var xpBg = UiStyleFactory.CreatePanel("XpBarBg", _resultsRoot.transform, new Color(0.10f, 0.16f, 0.28f, 1f),
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 174f), new Vector2(720f, 20f));
            var xpFillRt = UiStyleFactory.CreateRect("XpFill", xpBg.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _resultXpBarFill = xpFillRt.gameObject.AddComponent<Image>();
            _resultXpBarFill.sprite = UiStyleFactory.RoundedRectSprite;
            _resultXpBarFill.color = UiStyleFactory.CyanAccent;
            _resultXpBarFill.type = Image.Type.Filled;
            _resultXpBarFill.fillMethod = Image.FillMethod.Horizontal;

            UiStyleFactory.CreateButton("RunItBackBtn", _resultsRoot.transform, "RUN IT BACK", UiStyleFactory.CobaltBlue, UiStyleFactory.SoftWhite, 26,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-180f, 84f), new Vector2(300f, 72f),
                () => RunItBackClicked?.Invoke());

            UiStyleFactory.CreateButton("ContinueBtn", _resultsRoot.transform, "CONTINUE", UiStyleFactory.CardBg, UiStyleFactory.SoftWhite, 26,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(180f, 84f), new Vector2(300f, 72f),
                () => ContinueToMenuClicked?.Invoke());
        }

        private void Update()
        {
            if (_crosshairSpread > 0.01f && _crosshairTop != null)
            {
                _crosshairSpread = Mathf.Lerp(_crosshairSpread, 0f, Time.deltaTime * 18f);
                float d = 13f + _crosshairSpread;
                _crosshairTop.anchoredPosition = new Vector2(0f, d);
                _crosshairBot.anchoredPosition = new Vector2(0f, -d);
                _crosshairLeft.anchoredPosition = new Vector2(-d, 0f);
                _crosshairRight.anchoredPosition = new Vector2(d, 0f);
            }

            if (_redFlashAlpha > 0f && _redHitFlash != null)
            {
                _redFlashAlpha = Mathf.Max(0f, _redFlashAlpha - Time.deltaTime * 1.9f);
                _redHitFlash.color = new Color(0.95f, 0.12f, 0.16f, _redFlashAlpha);
            }

            if (_flashbangAlpha > 0f && _flashbangOverlay != null)
            {
                _flashbangAlpha = Mathf.Max(0f, _flashbangAlpha - Time.deltaTime * 0.65f);
                _flashbangOverlay.color = new Color(1f, 1f, 1f, _flashbangAlpha);
            }

            if (_hitmarkerGroup != null && _hitmarkerGroup.activeSelf && Time.unscaledTime >= _hitmarkerUntil)
            {
                _hitmarkerGroup.SetActive(false);
            }

            if (_taggedBannerText != null && _taggedBannerText.transform.parent.gameObject.activeSelf && Time.unscaledTime >= _taggedBannerUntil)
            {
                _taggedBannerText.transform.parent.gameObject.SetActive(false);
            }

            for (int i = _floatingItems.Count - 1; i >= 0; i--)
            {
                var item = _floatingItems[i];
                if (Time.unscaledTime >= item.ExpireAt)
                {
                    Destroy(item.Label.gameObject);
                    _floatingItems.RemoveAt(i);
                    continue;
                }
                item.Label.rectTransform.anchoredPosition += item.Velocity * Time.deltaTime;
                Color c = item.Label.color;
                c.a = Mathf.Clamp01((item.ExpireAt - Time.unscaledTime) * 1.55f);
                item.Label.color = c;
            }
        }

        public void ExpandCrosshair(float kick = 10f)
        {
            _crosshairSpread = Mathf.Min(20f, _crosshairSpread + kick);
        }

        public void SetGameplayVisible(bool visible)
        {
            if (_hudRoot != null) _hudRoot.SetActive(visible);
            if (!visible)
            {
                IsFireHeld = false;
                IsAimToggled = false;
                if (_fireBtn != null) _fireBtn.transform.localScale = Vector3.one;
                if (_reloadProgressBg != null) _reloadProgressBg.SetActive(false);
                UpdateDetectedPersonBoxes(null);
                RefreshAimVisual();
            }
        }

        public void SetResultsVisible(bool visible)
        {
            if (_resultsRoot != null) _resultsRoot.SetActive(visible);
        }

        public void SetPauseVisible(bool visible)
        {
            bool changed = _pauseRoot != null && _pauseRoot.activeSelf != visible;
            if (_pauseRoot != null) _pauseRoot.SetActive(visible);
            if (visible)
            {
                IsFireHeld = false;
                if (_fireBtn != null) _fireBtn.transform.localScale = Vector3.one;
            }
            if (changed) PauseChanged?.Invoke(visible);
        }

        public void SetTorchVisual(bool isOn, bool visible)
        {
            if (_torchBtn == null) return;
            if (_torchBtn.gameObject.activeSelf != visible) _torchBtn.gameObject.SetActive(visible);
            if (!visible || isOn == _lastTorchOn) return;
            _lastTorchOn = isOn;
            if (_torchBtnImg != null)
            {
                _torchBtnImg.color = isOn ? new Color(0.95f, 0.66f, 0.20f, 0.92f) : new Color(0.05f, 0.08f, 0.14f, 0.56f);
            }
            if (_torchBtnLabel != null)
            {
                _torchBtnLabel.text = isOn ? "LIGHT ON" : "LIGHT";
                _torchBtnLabel.color = isOn ? new Color(0.05f, 0.06f, 0.08f, 1f) : UiStyleFactory.SoftWhite;
            }
        }

        public void SetStatusBadge(bool isLowLight, bool isGyroFallback, bool isTorchOn, string aiLabel = null, string locationLabel = null)
        {
            if (_statusBadgeBg == null || _statusBadgeText == null) return;
            string badge = isGyroFallback
                ? "GYRO AIM"
                : (isLowLight && isTorchOn ? "LOW LIGHT · TORCH" : (isLowLight ? "LOW LIGHT" : (isTorchOn ? "TORCH ON" : (aiLabel ?? locationLabel ?? string.Empty))));

            if (string.Equals(badge, _lastStatusBadge)) return;
            _lastStatusBadge = badge;

            if (string.IsNullOrEmpty(badge))
            {
                _statusBadgeBg.gameObject.SetActive(false);
                return;
            }
            _statusBadgeBg.gameObject.SetActive(true);
            _statusBadgeText.text = badge;
            _statusBadgeText.color = (isGyroFallback || isTorchOn || isLowLight)
                ? UiStyleFactory.GoldAccent
                : UiStyleFactory.CyanAccent;
        }

        public void UpdateReloadProgress(bool isReloading, float progress01)
        {
            if (_reloadProgressBg == null) return;
            if (_reloadProgressBg.activeSelf != isReloading)
            {
                _reloadProgressBg.SetActive(isReloading);
            }
            if (isReloading && _reloadProgressFill != null)
            {
                _reloadProgressFill.fillAmount = Mathf.Clamp01(progress01);
            }
        }

        public void UpdateVitals(int hp, int maxHp, int shield, int magAmmo, int magSize, int reserveAmmo, string weaponName)
        {
            if (hp != _lastHp || shield != _lastShield)
            {
                _lastHp = hp;
                _lastShield = shield;
                float hpRatio = Mathf.Clamp01(hp / (float)Mathf.Max(1, maxHp));
                if (_hpFillBar != null)
                {
                    _hpFillBar.fillAmount = hpRatio;
                    _hpFillBar.color = hpRatio > 0.55f
                        ? UiStyleFactory.SoftWhite
                        : (hpRatio > 0.28f ? new Color(0.98f, 0.72f, 0.28f, 1f) : UiStyleFactory.AlertRed);
                }
                if (_shieldFillBar != null) _shieldFillBar.fillAmount = Mathf.Clamp01(shield / 200f);
                if (_hpText != null) _hpText.text = Mathf.Max(0, hp).ToString();
                if (_shieldText != null) _shieldText.text = shield > 0 ? $"+{shield}" : string.Empty;
            }

            if (magAmmo != _lastMag || reserveAmmo != _lastReserve || !string.Equals(weaponName, _lastWeaponName))
            {
                _lastMag = magAmmo;
                _lastReserve = reserveAmmo;
                _lastWeaponName = weaponName;
                float magRatio = Mathf.Clamp01(magAmmo / (float)Mathf.Max(1, magSize));
                int litTicks = magAmmo <= 0 ? 0 : Mathf.Clamp(Mathf.CeilToInt(magRatio * AmmoTickCount), 1, AmmoTickCount);
                for (int i = 0; i < AmmoTickCount; i++)
                {
                    Image t = _ammoTicks[i];
                    if (t == null) continue;
                    if (i < litTicks)
                    {
                        t.color = magRatio <= 0.20f ? UiStyleFactory.AlertRed : UiStyleFactory.SoftWhite;
                    }
                    else
                    {
                        t.color = new Color(1f, 1f, 1f, 0.16f);
                    }
                }
                if (_ammoText != null)
                {
                    _ammoText.text = magAmmo.ToString();
                    _ammoText.color = magAmmo == 0 ? UiStyleFactory.AlertRed : UiStyleFactory.SoftWhite;
                }
                if (_reserveText != null) _reserveText.text = $"/{reserveAmmo}";
                if (_weaponNameText != null) _weaponNameText.text = weaponName;
            }
        }

        public void UpdateMatchHeader(string modeWire, int remainingSec)
        {
            if (!string.Equals(modeWire, _lastModeWire) && _modeBannerText != null)
            {
                _lastModeWire = modeWire;
                _modeBannerText.text = modeWire;
            }
            if (remainingSec != _lastRemainingSec && _timerText != null)
            {
                _lastRemainingSec = remainingSec;
                _timerText.text = ProgressionMath.FormatMatchClock(remainingSec);
            }
        }

        public void UpdateTacticalCounts(int medkits, int shields, int flashes)
        {
            int[] counts = { medkits, shields, flashes };
            for (int i = 0; i < 3; i++)
            {
                if (_tacticalCounts[i] != null) _tacticalCounts[i].text = counts[i].ToString();
                if (_tacticalBtns[i] != null) _tacticalBtns[i].interactable = counts[i] > 0;
            }
        }

        public void SetPrompt(string text, Color? color = null)
        {
            if (_promptBg == null || _promptText == null) return;
            if (string.Equals(text, _lastPrompt)) return;
            _lastPrompt = text;

            if (string.IsNullOrEmpty(text))
            {
                _promptBg.gameObject.SetActive(false);
                return;
            }
            _promptBg.gameObject.SetActive(true);
            _promptText.text = text;
            _promptText.color = color ?? UiStyleFactory.SoftWhite;
        }

        public void ShowHitmarker(bool headshot)
        {
            if (_hitmarkerGroup == null) return;
            _hitmarkerGroup.SetActive(true);
            _hitmarkerUntil = Time.unscaledTime + 0.14f;
            var imgs = _hitmarkerGroup.GetComponentsInChildren<Image>();
            Color c = headshot ? UiStyleFactory.AlertRed : Color.white;
            for (int i = 0; i < imgs.Length; i++) imgs[i].color = c;
        }

        public void SpawnDamageNumber(int damage, bool headshot)
        {
            if (_floatingLayer == null) return;
            Vector2 jitter = new Vector2(UnityEngine.Random.Range(-42f, 42f), UnityEngine.Random.Range(14f, 58f));
            Color col = headshot ? new Color(1f, 0.80f, 0.30f, 1f) : UiStyleFactory.SoftWhite;
            int size = headshot ? 48 : 36;

            var lbl = UiStyleFactory.CreateText("DmgNum", _floatingLayer, damage.ToString(), size, col,
                TextAnchor.MiddleCenter, FontStyle.Bold,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), jitter, new Vector2(180f, 62f));

            // Crisp dark outline matching high-contrast white numbers in video 00:15, 00:16, 00:43!
            var outline = lbl.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.88f);
            outline.effectDistance = new Vector2(2f, -2f);

            _floatingItems.Add(new FloatingDamageItem
            {
                Label = lbl,
                ExpireAt = Time.unscaledTime + 0.72f,
                Velocity = new Vector2(UnityEngine.Random.Range(-18f, 18f), 92f)
            });
        }

        public void TriggerDamageFlash()
        {
            _redFlashAlpha = 0.78f;
        }

        public void TriggerFlashbang()
        {
            _flashbangAlpha = 0.95f;
        }

        public void ShowTaggedBanner(string attackerCallsign)
        {
            if (_taggedBannerText == null) return;
            _taggedBannerText.text = $"TAGGED BY  {attackerCallsign}";
            _taggedBannerText.transform.parent.gameObject.SetActive(true);
            _taggedBannerUntil = Time.unscaledTime + 2.5f;
        }

        public void UpdateAmmoFloorMarkers(IReadOnlyList<AmmoMarkerProjection> projections, bool guideOffscreenNearest = false)
        {
            int needed = projections != null ? projections.Count : 0;
            while (_ammoMarkerPool.Count < needed)
            {
                var bg = UiStyleFactory.CreatePanel($"AmmoMarker_{_ammoMarkerPool.Count}", _floatingLayer,
                    new Color(0.05f, 0.08f, 0.14f, 0.76f),
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(88f, 36f));
                bg.raycastTarget = false;
                UiStyleFactory.CreateText("Label", bg.transform, "4 M", 14, UiStyleFactory.CyanAccent);
                _ammoMarkerPool.Add(bg.rectTransform);
            }

            Rect layerRect = _floatingLayer != null ? _floatingLayer.rect : new Rect(-960f, -540f, 1920f, 1080f);
            float minX = -(layerRect.width * 0.5f - 280f);
            float maxX = layerRect.width * 0.5f - 280f;
            float minY = -(layerRect.height * 0.5f - 180f);
            float maxY = layerRect.height * 0.5f - 130f;
            if (minX > maxX) { minX = -120f; maxX = 120f; }
            if (minY > maxY) { minY = -90f; maxY = 90f; }

            for (int i = 0; i < _ammoMarkerPool.Count; i++)
            {
                RectTransform marker = _ammoMarkerPool[i];
                if (i >= needed || projections[i].DistanceMeters > 14f || (projections[i].IsBehindCamera && !(guideOffscreenNearest && i == 0)))
                {
                    if (marker.gameObject.activeSelf) marker.gameObject.SetActive(false);
                    continue;
                }

                AmmoMarkerProjection p = projections[i];
                if (!marker.gameObject.activeSelf) marker.gameObject.SetActive(true);
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_floatingLayer, p.ScreenPos, null, out Vector2 localPos))
                {
                    if (p.IsBehindCamera)
                    {
                        localPos = -localPos;
                        if (localPos.sqrMagnitude < 1f) localPos = Vector2.down;
                        localPos = localPos.normalized * Mathf.Min(Mathf.Abs(minX), Mathf.Abs(maxX));
                    }
                    localPos.x = Mathf.Clamp(localPos.x, minX, maxX);
                    localPos.y = Mathf.Clamp(localPos.y, minY, maxY);
                    marker.anchoredPosition = localPos;
                }
                var lbl = marker.GetComponentInChildren<Text>();
                if (lbl != null) lbl.text = $"AMMO · {Mathf.RoundToInt(p.DistanceMeters)}M";
            }
        }

        public void UpdateDetectedPersonBoxes(IReadOnlyList<IdentifiedPersonMarker> markers, string fallbackCallsign = "ENEMY")
        {
            if (_floatingLayer == null) return;
            int needed = markers != null ? markers.Count : 0;
            while (_personBoxPool.Count < needed)
            {
                var root = UiStyleFactory.CreateRect($"AiBox_{_personBoxPool.Count}", _floatingLayer,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(140f, 220f));

                var corners = new Image[8];
                Color c = UiStyleFactory.AlertRed;
                corners[0] = UiStyleFactory.CreatePanel("TL_H", root, c, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(15f, -2f), new Vector2(30f, 3.5f), false);
                corners[1] = UiStyleFactory.CreatePanel("TL_V", root, c, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(2f, -15f), new Vector2(3.5f, 30f), false);
                corners[2] = UiStyleFactory.CreatePanel("TR_H", root, c, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-15f, -2f), new Vector2(30f, 3.5f), false);
                corners[3] = UiStyleFactory.CreatePanel("TR_V", root, c, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-2f, -15f), new Vector2(3.5f, 30f), false);
                corners[4] = UiStyleFactory.CreatePanel("BL_H", root, c, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(15f, 2f), new Vector2(30f, 3.5f), false);
                corners[5] = UiStyleFactory.CreatePanel("BL_V", root, c, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(2f, 15f), new Vector2(3.5f, 30f), false);
                corners[6] = UiStyleFactory.CreatePanel("BR_H", root, c, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-15f, 2f), new Vector2(30f, 3.5f), false);
                corners[7] = UiStyleFactory.CreatePanel("BR_V", root, c, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-2f, 15f), new Vector2(3.5f, 30f), false);
                for (int k = 0; k < 8; k++) corners[k].raycastTarget = false;

                var headDot = UiStyleFactory.CreatePanel("HeadRing", root, UiStyleFactory.GoldAccent,
                    new Vector2(0.5f, 0.87f), new Vector2(0.5f, 0.87f), Vector2.zero, new Vector2(14f, 14f), false);
                headDot.sprite = UiStyleFactory.RingSprite;
                headDot.raycastTarget = false;

                var lbl = UiStyleFactory.CreateText("Tag", root, "", 16, UiStyleFactory.SoftWhite,
                    TextAnchor.MiddleCenter, FontStyle.Bold,
                    new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 16f), new Vector2(240f, 26f));

                _personBoxPool.Add(new PersonBoxUiItem
                {
                    Root = root,
                    Corners = corners,
                    Label = lbl,
                    HeadDot = headDot.gameObject
                });
            }

            Rect layerRect = _floatingLayer.rect;
            for (int i = 0; i < _personBoxPool.Count; i++)
            {
                PersonBoxUiItem ui = _personBoxPool[i];
                if (i >= needed)
                {
                    if (ui.Root.gameObject.activeSelf) ui.Root.gameObject.SetActive(false);
                    continue;
                }

                IdentifiedPersonMarker m = markers[i];
                if (!ui.Root.gameObject.activeSelf) ui.Root.gameObject.SetActive(true);

                float lx = (m.Box.NormX - 0.5f) * layerRect.width;
                float ly = (m.Box.NormY - 0.5f) * layerRect.height;
                float lw = Mathf.Clamp(m.Box.NormWidth * layerRect.width, 64f, layerRect.width * 0.72f);
                float lh = Mathf.Clamp(m.Box.NormHeight * layerRect.height, 92f, layerRect.height * 0.86f);
                ui.Root.anchoredPosition = new Vector2(lx, ly);
                ui.Root.sizeDelta = new Vector2(lw, lh);

                bool targeted = 0.5f >= m.Box.MinX - 0.055f && 0.5f <= m.Box.MaxX + 0.055f &&
                                0.5f >= m.Box.MinY - 0.055f && 0.5f <= m.Box.MaxY + 0.055f;
                Color col = targeted ? UiStyleFactory.GoldAccent : UiStyleFactory.AlertRed;
                for (int k = 0; k < ui.Corners.Length; k++) ui.Corners[k].color = col;
                ui.HeadDot.SetActive(true);
                ui.Label.color = col;
                string tagName = !string.IsNullOrEmpty(m.MatchedCallsign) && m.MatchedCallsign != "ENEMY"
                    ? m.MatchedCallsign
                    : fallbackCallsign;
                ui.Label.text = $"{tagName} · {m.Box.EstimatedDistanceMeters:F1}M";
            }
        }

        public void UpdateDroneRadarMarkers(IReadOnlyList<TargetIndicatorProjection> projections)
        {
            if (_floatingLayer == null) return;
            int needed = projections != null ? projections.Count : 0;
            while (_droneRadarPool.Count < needed)
            {
                int idx = _droneRadarPool.Count;
                var bg = UiStyleFactory.CreatePanel($"Radar_{idx}", _floatingLayer,
                    new Color(0.04f, 0.08f, 0.14f, 0.80f),
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(118f, 38f));
                bg.raycastTarget = false;

                var arrowRt = UiStyleFactory.CreateRect("Arrow", bg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(22f, 22f));
                var arrowImg = arrowRt.gameObject.AddComponent<Image>();
                arrowImg.sprite = UiStyleFactory.ArrowSprite;
                arrowImg.color = UiStyleFactory.GoldAccent;
                arrowImg.raycastTarget = false;

                var lbl = UiStyleFactory.CreateText("Label", bg.transform, "", 14, UiStyleFactory.SoftWhite);
                _droneRadarPool.Add(new DroneRadarItem
                {
                    Root = bg.rectTransform,
                    ArrowRt = arrowRt,
                    BadgeBg = bg,
                    ArrowImg = arrowImg,
                    Label = lbl
                });
            }

            Rect layerRect = _floatingLayer.rect;
            float maxX = Mathf.Max(260f, layerRect.width * 0.5f - 135f);
            float maxY = Mathf.Max(160f, layerRect.height * 0.5f - 115f);

            for (int i = 0; i < _droneRadarPool.Count; i++)
            {
                DroneRadarItem item = _droneRadarPool[i];
                if (i >= needed)
                {
                    if (item.Root.gameObject.activeSelf) item.Root.gameObject.SetActive(false);
                    continue;
                }

                TargetIndicatorProjection p = projections[i];
                if (!p.IsOffScreen && !p.IsChargingShot)
                {
                    if (item.Root.gameObject.activeSelf) item.Root.gameObject.SetActive(false);
                    continue;
                }

                if (!item.Root.gameObject.activeSelf) item.Root.gameObject.SetActive(true);

                if (p.IsOffScreen)
                {
                    float c = Mathf.Cos(p.EdgeAngleRad);
                    float s = Mathf.Sin(p.EdgeAngleRad);
                    float scaleX = Mathf.Abs(c) > 0.001f ? maxX / Mathf.Abs(c) : float.MaxValue;
                    float scaleY = Mathf.Abs(s) > 0.001f ? maxY / Mathf.Abs(s) : float.MaxValue;
                    float reach = Mathf.Min(scaleX, scaleY);
                    item.Root.anchoredPosition = new Vector2(c * reach, s * reach);

                    if (!item.ArrowRt.gameObject.activeSelf) item.ArrowRt.gameObject.SetActive(true);
                    Vector2 arrowOffset = new Vector2(c, s).normalized * 72f;
                    item.ArrowRt.anchoredPosition = new Vector2(Mathf.Clamp(arrowOffset.x, -70f, 70f), Mathf.Clamp(arrowOffset.y, -34f, 34f));
                    item.ArrowRt.localRotation = Quaternion.Euler(0f, 0f, p.EdgeAngleRad * Mathf.Rad2Deg);
                }
                else
                {
                    if (item.ArrowRt.gameObject.activeSelf) item.ArrowRt.gameObject.SetActive(false);
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_floatingLayer, p.ScreenPos, null, out Vector2 onScreenLocal))
                    {
                        item.Root.anchoredPosition = new Vector2(
                            Mathf.Clamp(onScreenLocal.x, -maxX, maxX),
                            Mathf.Clamp(onScreenLocal.y - 62f, -maxY, maxY));
                    }
                }

                if (p.IsChargingShot)
                {
                    bool flash = Mathf.Sin(Time.unscaledTime * 22f) > 0f;
                    item.BadgeBg.color = flash ? new Color(0.95f, 0.16f, 0.22f, 0.94f) : new Color(0.55f, 0.10f, 0.14f, 0.90f);
                    item.ArrowImg.color = UiStyleFactory.AlertRed;
                    item.Label.color = UiStyleFactory.SoftWhite;
                    item.Label.text = $"! LOCK !\n{p.DistanceMeters:F1}M";
                }
                else
                {
                    item.BadgeBg.color = new Color(0.04f, 0.08f, 0.14f, 0.80f);
                    item.ArrowImg.color = UiStyleFactory.GoldAccent;
                    item.Label.color = UiStyleFactory.GoldAccent;
                    item.Label.text = $"{p.Callsign} · {p.DistanceMeters:F0}M";
                }
            }
        }

        public void ShowMatchResults(MatchEndedPayload payload, string localCallsign, int totalXpAfter, int localPlayerId = -1)
        {
            SetGameplayVisible(false);
            SetPauseVisible(false);
            SetResultsVisible(true);

            for (int i = _resultRowsRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(_resultRowsRoot.GetChild(i).gameObject);
            }

            bool localWon = false;
            int xpEarned = 60;
            int coinsEarned = 35;
            int dropsEarned = 0;

            if (payload != null && payload.results != null)
            {
                for (int i = 0; i < payload.results.Count; i++)
                {
                    var r = payload.results[i];
                    bool isLocal = localPlayerId > 0
                        ? r.id == localPlayerId
                        : string.Equals(r.callsign, localCallsign, StringComparison.OrdinalIgnoreCase);
                    if (isLocal)
                    {
                        localWon = r.won;
                        xpEarned = r.xpEarned;
                        coinsEarned = r.coinsEarned;
                        dropsEarned = r.dropsEarned;
                    }

                    var rowBg = UiStyleFactory.CreatePanel($"Row_{i}", _resultRowsRoot,
                        isLocal ? new Color(0.15f, 0.34f, 0.68f, 0.92f) : UiStyleFactory.CardBg,
                        new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -45f - i * 84f), new Vector2(0f, 74f));

                    string rowText = $"#{r.rank}   {r.callsign}   ·   {r.weaponId}   ·   {r.kills} TAGS   ·   {r.accuracy}% ACC   ·   {r.damage} DMG";
                    UiStyleFactory.CreateText("RowText", rowBg.transform, rowText, 24,
                        r.won ? UiStyleFactory.GoldAccent : UiStyleFactory.SoftWhite, TextAnchor.MiddleLeft, FontStyle.Bold,
                        Vector2.zero, Vector2.one, new Vector2(24f, 0f), new Vector2(-48f, 0f));
                }
            }

            _resultOutcomeText.text = localWon ? "VICTORY" : "DEFEAT";
            _resultOutcomeText.color = localWon ? UiStyleFactory.CyanAccent : UiStyleFactory.AlertRed;
            _resultSubtitleText.text = $"{payload?.mode ?? "FREE FOR ALL"} · {payload?.playerCount ?? 1} PLAYERS";
            _resultXpSummaryText.text = $"+{xpEarned} XP   +{coinsEarned} COINS" + (dropsEarned > 0 ? $"   +{dropsEarned} DROP" : string.Empty);

            if (_resultXpBarFill != null)
            {
                _resultXpBarFill.fillAmount = ProgressionMath.ComputeLevelProgress01(totalXpAfter);
            }
        }

        private void RefreshAimVisual()
        {
            if (_aimBtn != null)
            {
                var img = _aimBtn.GetComponent<Image>();
                if (img != null) img.color = IsAimToggled ? new Color(0.95f, 0.56f, 0.22f, 0.36f) : new Color(1f, 1f, 1f, 0.14f);
            }
            if (_aimBtnLabel != null)
            {
                _aimBtnLabel.text = IsAimToggled ? "ADS" : "AIM";
            }
        }
    }
}
