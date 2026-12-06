using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Full Cat Quest storybook parchment, oak wood & burnished gold UI matching src/style.css,
/// src/ui/hudController.ts, src/ui/minimapController.ts, and src/ui/screensController.ts:
/// - Transparent Title Screen over live orbiting sunlit Miaou-bourg diorama
/// - Parchment Hero Card with real hero_portrait.png, HP/MP/XP bars, gold/key icons, buff chips
/// - Top-Center Boss Bar, Top-Right Wood Icon Buttons & Active Quest Card
/// - Bottom-Right Live MinimapControl, Bottom-Center Interact Prompt & 7-Spell Hotbar with real icons & cooldowns
/// - Outlined Floating Combat Numbers, Portrait Dialogue Box, Zone Banner Toast
/// - Full Modals: Inventaire & Sorts, Forge de Kit-Chat, Journal & Bestiaire, Carte de l'Archipel,
///   Pause & Options (Audio sliders, Weather, Shake, Wildlife, Damage Numbers), Défaite & Victoire!
/// </summary>
public partial class UiController : CanvasLayer
{
    // Exact Cat Quest Parchment, Wood & Gold Palette from src/style.css
    private const string ColParchLight = "#fdf6e4";
    private const string ColParchBase = "#f5e8cc";
    private const string ColParchDark = "#e4cfa3";
    private const string ColParchEdge = "#caa871";
    private const string ColWoodLight = "#875534";
    private const string ColWoodBase = "#5e3922";
    private const string ColWoodDark = "#382012";
    private const string ColInk = "#2b1e16";
    private const string ColInkSoft = "#563e2d";
    private const string ColGoldBright = "#ffe58a";
    private const string ColGoldMid = "#f2be42";
    private const string ColGoldDeep = "#b57b18";

    private GameEngine _engine = null!;
    private Camera3D _camera = null!;
    private AudioController _audio = null!;
    private GameRuntimeOptions _options = null!;

    private string? _pendingSpellId;
    private Control _root = null!;

    // Title overlay (transparent over live Miaou-bourg!)
    private Control _titleOverlay = null!;
    private Button _continueBtn = null!;

    // HUD
    private Control _hudRoot = null!;
    private Label _levelBadgeLabel = null!;
    private Label _zoneNameLabel = null!;
    private Label _goldLabel = null!;
    private PanelContainer _runicKeyBadge = null!;
    private ProgressBar _hpBar = null!;
    private Label _hpLabel = null!;
    private ProgressBar _mpBar = null!;
    private Label _mpLabel = null!;
    private ProgressBar _xpBar = null!;
    private HBoxContainer _statusChipsBox = null!;
    private Button _muteBtn = null!;

    private PanelContainer _bossPanel = null!;
    private Label _bossNameLabel = null!;
    private Label _bossPhaseLabel = null!;
    private ProgressBar _bossHpBar = null!;

    private Label _questTitleLabel = null!;
    private Label _questDescLabel = null!;

    private MinimapControl _minimap = null!;
    private Label _minimapZoneLabel = null!;

    // Maritime Grand Galleon Wind Compass & Knots HUD (shown while sailing)
    private PanelContainer _maritimePanel = null!;
    private MaritimeCompassControl _maritimeCompass = null!;
    private Label _maritimeKnotsLabel = null!;
    private Label _maritimeWindLabel = null!;

    // Full-screen atmospheric mist vignette during dungeon entry/exit cinematics
    private ColorRect _dungeonMistOverlay = null!;

    private PanelContainer _interactPanel = null!;
    private Label _interactLabel = null!;
    private PanelContainer _toastPanel = null!;
    private Label _toastLabel = null!;

    // Ornate Loot Pickup Showcase Card (Sprite + Name + Rarity + Stat Bonuses)
    private PanelContainer _lootBannerPanel = null!;
    private TextureRect _lootBannerIcon = null!;
    private Label _lootBannerHeader = null!;
    private Label _lootBannerTitle = null!;
    private Label _lootBannerStats = null!;
    private float _lootBannerTimer;

    // Grandiose Level-Up Ascension Banner
    private PanelContainer _levelUpBannerPanel = null!;
    private Label _levelUpBannerTitle = null!;
    private Label _levelUpBannerSub = null!;
    private float _levelUpBannerTimer;

    // Dialogue box with speaker portrait
    private PanelContainer _dialoguePanel = null!;
    private TextureRect _dialoguePortrait = null!;
    private Label _dialogueSpeaker = null!;
    private Label _dialogueCounter = null!;
    private Label _dialogueBody = null!;

    // 7-Spell Hotbar
    private readonly Dictionary<string, (Button Btn, Label LvLabel, Label CdLabel, ColorRect CdMask)> _spellSlots = new();

    // Dynamic Modal / End-Screen container
    private ColorRect _modalBackdrop = null!;
    private PanelContainer _modalPanel = null!;
    private Label _modalTitle = null!;
    private VBoxContainer _modalBody = null!;
    private WorldMapControl _worldMapControl = null!;
    private string _renderedModalKey = "";
    private string _activeJournalTab = "quests"; // quests | bestiary

    // Floating combat numbers
    private Control _floatingLayer = null!;
    private readonly List<FloatingText> _floatingTexts = new();

    private sealed class FloatingText
    {
        public required Label Node { get; init; }
        public Vector3 WorldPos { get; set; }
        public float Elapsed { get; set; }
        public float Duration { get; init; } = 0.9f;
    }

    public bool IsUiBlockingGameplay =>
        _engine.State.ScreenMode != "playing"
        || _engine.State.ActiveModal != "none"
        || _engine.State.Dialogue.Active;

    public string? ConsumePendingSpell()
    {
        string? s = _pendingSpellId;
        _pendingSpellId = null;
        return s;
    }

    public void Initialize(GameEngine engine, Camera3D camera, AudioController audio, GameRuntimeOptions options)
    {
        _engine = engine;
        _camera = camera;
        _audio = audio;
        _options = options;
        Layer = 10;

        _root = new Control { Name = "UiRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        _floatingLayer = new Control { Name = "FloatingNumbers", MouseFilter = Control.MouseFilterEnum.Ignore };
        _floatingLayer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_floatingLayer);

        BuildHud();
        BuildDialogueBox();
        BuildModalOverlay();
        BuildTitleScreen();
    }

    // =========================================================================
    // STORYBOOK STYLE HELPERS
    // =========================================================================

    private static Color Hex(string hex, float alpha = 1f)
    {
        Color c = Color.FromHtml(hex);
        return new Color(c.R, c.G, c.B, alpha);
    }

    private static StyleBoxFlat MakeParchmentBox(int radius = 12, int pad = 12, string bg = ColParchBase, string border = ColWoodBase, int borderW = 3, float alpha = 0.96f)
    {
        var sb = new StyleBoxFlat
        {
            BgColor = Hex(bg, alpha),
            BorderColor = Hex(border),
            ShadowColor = new Color(0.08f, 0.04f, 0.01f, 0.35f),
            ShadowSize = 6,
            ShadowOffset = new Vector2(0, 3),
        };
        sb.SetBorderWidthAll(borderW);
        sb.SetCornerRadiusAll(radius);
        sb.SetContentMarginAll(pad);
        return sb;
    }

    private static StyleBoxFlat MakeWoodBox(int radius = 10, int pad = 8, string bg = ColWoodBase, string border = ColGoldMid, int borderW = 2, float alpha = 0.95f)
    {
        var sb = new StyleBoxFlat
        {
            BgColor = Hex(bg, alpha),
            BorderColor = Hex(border),
            ShadowColor = new Color(0.05f, 0.02f, 0.0f, 0.42f),
            ShadowSize = 5,
            ShadowOffset = new Vector2(0, 2),
        };
        sb.SetBorderWidthAll(borderW);
        sb.SetCornerRadiusAll(radius);
        sb.SetContentMarginAll(pad);
        return sb;
    }

    private static Button MakeGoldButton(string text, int fontSize = 16, float minW = 140f, float minH = 40f)
    {
        var btn = new Button { Text = text, CustomMinimumSize = new Vector2(minW, minH) };
        btn.AddThemeStyleboxOverride("normal", MakeWoodBox(10, 8, ColGoldMid, ColWoodDark, 2));
        btn.AddThemeStyleboxOverride("hover", MakeWoodBox(10, 8, ColGoldBright, ColWoodDark, 2));
        btn.AddThemeStyleboxOverride("pressed", MakeWoodBox(10, 8, ColGoldDeep, ColWoodDark, 2));
        btn.AddThemeColorOverride("font_color", Hex(ColInk));
        btn.AddThemeColorOverride("font_hover_color", Hex(ColInk));
        btn.AddThemeColorOverride("font_pressed_color", Hex(ColParchLight));
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        return btn;
    }

    private static Button MakeWoodButton(string text, int fontSize = 15, float minW = 120f, float minH = 38f)
    {
        var btn = new Button { Text = text, CustomMinimumSize = new Vector2(minW, minH) };
        btn.AddThemeStyleboxOverride("normal", MakeWoodBox(10, 8, ColWoodBase, ColGoldMid, 2));
        btn.AddThemeStyleboxOverride("hover", MakeWoodBox(10, 8, ColWoodLight, ColGoldBright, 2));
        btn.AddThemeStyleboxOverride("pressed", MakeWoodBox(10, 8, ColWoodDark, ColGoldMid, 2));
        btn.AddThemeColorOverride("font_color", Hex(ColParchLight));
        btn.AddThemeColorOverride("font_hover_color", Hex(ColGoldBright));
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        return btn;
    }

    private static Label MakeInkLabel(string text, int size = 14, string hex = ColInk)
    {
        var l = new Label { Text = text };
        l.AddThemeColorOverride("font_color", Hex(hex));
        l.AddThemeFontSizeOverride("font_size", size);
        return l;
    }

    private static ProgressBar MakeStyledBar(string fillHex, float height = 16f, float minW = 195f)
    {
        var bar = new ProgressBar
        {
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(minW, height),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var bg = new StyleBoxFlat { BgColor = Hex(ColWoodDark, 0.92f), BorderColor = Hex(ColWoodLight) };
        bg.SetBorderWidthAll(1);
        bg.SetCornerRadiusAll(5);
        var fill = new StyleBoxFlat { BgColor = Hex(fillHex) };
        fill.SetCornerRadiusAll(4);
        bar.AddThemeStyleboxOverride("background", bg);
        bar.AddThemeStyleboxOverride("fill", fill);
        return bar;
    }

    // =========================================================================
    // TITLE SCREEN (TRANSPARENT OVER LIVE SUNLIT MIAOU-BOURG DIORAMA!)
    // =========================================================================

    private void BuildTitleScreen()
    {
        _titleOverlay = new Control { Name = "TitleOverlay" };
        _titleOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_titleOverlay);

        // Top Crest Banner (leaves center-village clearly visible!)
        var topPanel = new PanelContainer();
        topPanel.AddThemeStyleboxOverride("panel", MakeParchmentBox(16, 18, ColParchLight, ColWoodBase, 4, 0.94f));
        topPanel.AnchorLeft = 0.5f; topPanel.AnchorRight = 0.5f;
        topPanel.AnchorTop = 0.06f; topPanel.AnchorBottom = 0.06f;
        topPanel.OffsetLeft = -290f; topPanel.OffsetRight = 290f;
        _titleOverlay.AddChild(topPanel);

        var crestBox = new VBoxContainer();
        crestBox.AddThemeConstantOverride("separation", 4);
        topPanel.AddChild(crestBox);

        var emblem = MakeInkLabel("★  ROYAUME DE FÉLINGARD  ★", 12, ColGoldDeep);
        emblem.HorizontalAlignment = HorizontalAlignment.Center;
        crestBox.AddChild(emblem);

        var title = MakeInkLabel("Les Chroniques de Félingard", 32, ColInk);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        crestBox.AddChild(title);

        var sub = MakeInkLabel("L'Éveil du Sang-de-Dragon — Action-RPG 3D Stylisé", 15, ColInkSoft);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        crestBox.AddChild(sub);

        // Center-Bottom Action Card
        var actionPanel = new PanelContainer();
        actionPanel.AddThemeStyleboxOverride("panel", MakeWoodBox(14, 16, ColWoodDark, ColGoldMid, 3, 0.88f));
        actionPanel.AnchorLeft = 0.5f; actionPanel.AnchorRight = 0.5f;
        actionPanel.AnchorTop = 0.58f; actionPanel.AnchorBottom = 0.58f;
        actionPanel.OffsetLeft = -170f; actionPanel.OffsetRight = 170f;
        _titleOverlay.AddChild(actionPanel);

        var btnCol = new VBoxContainer();
        btnCol.AddThemeConstantOverride("separation", 10);
        actionPanel.AddChild(btnCol);

        var newBtn = MakeGoldButton("⚔  Nouvelle Partie", 18, 280f, 46f);
        newBtn.Pressed += () =>
        {
            _audio.PlaySfx("ui_interact");
            _engine.StartNewGame();
        };
        btnCol.AddChild(newBtn);

        _continueBtn = MakeWoodButton("📜  Continuer l'Aventure", 16, 280f, 42f);
        _continueBtn.Pressed += () =>
        {
            _audio.PlaySfx("ui_interact");
            _engine.LoadSavedGame();
        };
        btnCol.AddChild(_continueBtn);

        var quitBtn = MakeWoodButton("Quitter le jeu", 14, 280f, 36f);
        quitBtn.Pressed += () => GetTree().Quit();
        btnCol.AddChild(quitBtn);

        // Warm translucent controls memo footer
        var footer = new PanelContainer();
        footer.AddThemeStyleboxOverride("panel", MakeWoodBox(10, 8, ColWoodDark, ColParchEdge, 2, 0.80f));
        footer.AnchorLeft = 0.5f; footer.AnchorRight = 0.5f;
        footer.AnchorTop = 1f; footer.AnchorBottom = 1f;
        footer.OffsetLeft = -380f; footer.OffsetRight = 380f;
        footer.OffsetTop = -48f; footer.OffsetBottom = -12f;
        _titleOverlay.AddChild(footer);

        var controlsLbl = new Label
        {
            Text = "ZQSD / Flèches : Déplacer & Naviguer   •   Clic / J : Attaquer   •   Espace : Esquive   •   1-7 : Sorts   •   E : Interagir   •   I : Inventaire   •   M : Carte",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        controlsLbl.AddThemeColorOverride("font_color", Hex(ColParchLight));
        controlsLbl.AddThemeFontSizeOverride("font_size", 12);
        footer.AddChild(controlsLbl);
    }

    // =========================================================================
    // STORYBOOK HUD
    // =========================================================================

    private void BuildHud()
    {
        _hudRoot = new Control { Name = "HudRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
        _hudRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_hudRoot);

        // --- TOP-LEFT: Parchment Hero Card with real portrait & gold/key icons ---
        var heroPanel = new PanelContainer { Position = new Vector2(16, 16) };
        heroPanel.AddThemeStyleboxOverride("panel", MakeParchmentBox(14, 12, ColParchBase, ColWoodBase, 3));
        _hudRoot.AddChild(heroPanel);

        var heroH = new HBoxContainer();
        heroH.AddThemeConstantOverride("separation", 12);
        heroPanel.AddChild(heroH);

        // Portrait Frame + Level Pill
        var portraitCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        portraitCol.AddThemeConstantOverride("separation", 4);
        heroH.AddChild(portraitCol);

        var portraitFrame = new PanelContainer { CustomMinimumSize = new Vector2(68, 68) };
        portraitFrame.AddThemeStyleboxOverride("panel", MakeWoodBox(12, 3, ColWoodDark, ColGoldMid, 3));
        var portraitTex = new TextureRect
        {
            Texture = GlbHelper.LoadTexture("res://assets/characters/hero_portrait.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(60, 60),
        };
        portraitFrame.AddChild(portraitTex);
        portraitCol.AddChild(portraitFrame);

        var lvPill = new PanelContainer();
        lvPill.AddThemeStyleboxOverride("panel", MakeWoodBox(8, 2, ColGoldMid, ColWoodDark, 2));
        _levelBadgeLabel = MakeInkLabel("Niv. 1", 12, ColInk);
        _levelBadgeLabel.HorizontalAlignment = HorizontalAlignment.Center;
        lvPill.AddChild(_levelBadgeLabel);
        portraitCol.AddChild(lvPill);

        // Stats + Bars Column
        var barsCol = new VBoxContainer();
        barsCol.AddThemeConstantOverride("separation", 4);
        heroH.AddChild(barsCol);

        var headerRow = new HBoxContainer();
        headerRow.AddThemeConstantOverride("separation", 8);
        barsCol.AddChild(headerRow);

        _zoneNameLabel = MakeInkLabel("Félingard — Miaou-bourg", 13, ColInk);
        _zoneNameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        headerRow.AddChild(_zoneNameLabel);

        // Gold pill with real gold.png icon
        var goldPill = new PanelContainer();
        goldPill.AddThemeStyleboxOverride("panel", MakeWoodBox(8, 3, ColWoodDark, ColGoldMid, 1));
        var goldH = new HBoxContainer();
        goldH.AddThemeConstantOverride("separation", 4);
        goldH.AddChild(new TextureRect
        {
            Texture = GlbHelper.LoadTexture("res://assets/icons/ui/gold.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(16, 16),
        });
        _goldLabel = MakeInkLabel("50", 13, ColGoldBright);
        goldH.AddChild(_goldLabel);
        goldPill.AddChild(goldH);
        headerRow.AddChild(goldPill);

        // HP Bar with overlaid text
        var hpWrap = new Control { CustomMinimumSize = new Vector2(215, 18) };
        _hpBar = MakeStyledBar("#ef4444", 18, 215);
        _hpBar.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        hpWrap.AddChild(_hpBar);
        _hpLabel = MakeInkLabel("PV 100 / 100", 11, "#ffffff");
        _hpLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _hpLabel.VerticalAlignment = VerticalAlignment.Center;
        _hpLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        hpWrap.AddChild(_hpLabel);
        barsCol.AddChild(hpWrap);

        // MP Bar
        var mpWrap = new Control { CustomMinimumSize = new Vector2(215, 15) };
        _mpBar = MakeStyledBar("#3b82f6", 15, 215);
        _mpBar.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        mpWrap.AddChild(_mpBar);
        _mpLabel = MakeInkLabel("PM 100 / 100", 10, "#ffffff");
        _mpLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _mpLabel.VerticalAlignment = VerticalAlignment.Center;
        _mpLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        mpWrap.AddChild(_mpLabel);
        barsCol.AddChild(mpWrap);

        // XP Thin Bar
        _xpBar = MakeStyledBar("#eab308", 7, 215);
        barsCol.AddChild(_xpBar);

        // Status Chips + Runic Key Row
        var bottomInfoRow = new HBoxContainer();
        bottomInfoRow.AddThemeConstantOverride("separation", 6);
        barsCol.AddChild(bottomInfoRow);

        _runicKeyBadge = new PanelContainer { Visible = false };
        _runicKeyBadge.AddThemeStyleboxOverride("panel", MakeWoodBox(7, 2, "#581c87", "#c084fc", 1));
        var keyH = new HBoxContainer();
        keyH.AddThemeConstantOverride("separation", 3);
        keyH.AddChild(new TextureRect
        {
            Texture = GlbHelper.LoadTexture("res://assets/icons/ui/key.png"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(14, 14),
        });
        keyH.AddChild(MakeInkLabel("Clé Runique", 10, "#f3e8ff"));
        _runicKeyBadge.AddChild(keyH);
        bottomInfoRow.AddChild(_runicKeyBadge);

        _statusChipsBox = new HBoxContainer();
        _statusChipsBox.AddThemeConstantOverride("separation", 4);
        bottomInfoRow.AddChild(_statusChipsBox);

        // --- TOP-CENTER: Boss Health Bar ---
        _bossPanel = new PanelContainer { Visible = false };
        _bossPanel.AddThemeStyleboxOverride("panel", MakeWoodBox(12, 10, "#3b0d14", ColGoldMid, 3, 0.94f));
        _bossPanel.AnchorLeft = 0.5f; _bossPanel.AnchorRight = 0.5f;
        _bossPanel.OffsetLeft = -230; _bossPanel.OffsetRight = 230;
        _bossPanel.OffsetTop = 16; _bossPanel.OffsetBottom = 78;
        _hudRoot.AddChild(_bossPanel);

        var bossV = new VBoxContainer();
        bossV.AddThemeConstantOverride("separation", 4);
        _bossPanel.AddChild(bossV);
        var bossHead = new HBoxContainer();
        _bossNameLabel = MakeInkLabel("Boss", 15, ColGoldBright);
        _bossNameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _bossPhaseLabel = MakeInkLabel("Phase 1", 12, "#fca5a5");
        bossHead.AddChild(_bossNameLabel);
        bossHead.AddChild(_bossPhaseLabel);
        bossV.AddChild(bossHead);
        _bossHpBar = MakeStyledBar("#dc2626", 16, 420);
        bossV.AddChild(_bossHpBar);

        // --- TOP-RIGHT: Wood Icon Buttons + Parchment Active Quest Card ---
        var trCol = new VBoxContainer();
        trCol.AnchorLeft = 1f; trCol.AnchorRight = 1f;
        trCol.OffsetLeft = -286; trCol.OffsetRight = -16;
        trCol.OffsetTop = 16;
        trCol.AddThemeConstantOverride("separation", 8);
        _hudRoot.AddChild(trCol);

        var actionRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        actionRow.AddThemeConstantOverride("separation", 6);
        trCol.AddChild(actionRow);

        actionRow.AddChild(MakeIconActionButton("res://assets/icons/ui/inventory.png", "I", "Inventaire", () => _engine.ToggleModal("inventory")));
        actionRow.AddChild(MakeIconActionButton("res://assets/icons/ui/quests.png", "★", "Quêtes & Bestiaire", () => _engine.ToggleModal("quests")));
        actionRow.AddChild(MakeIconActionButton("res://assets/icons/ui/map.png", "M", "Carte", () => _engine.ToggleModal("map")));

        _muteBtn = MakeWoodButton("🔊", 14, 42, 36);
        _muteBtn.TooltipText = "Audio Muet / Actif";
        _muteBtn.Pressed += () =>
        {
            bool muted = _audio.ToggleMute();
            _muteBtn.Text = muted ? "🔇" : "🔊";
        };
        actionRow.AddChild(_muteBtn);

        var pauseBtn = MakeWoodButton("Éch", 12, 46, 36);
        pauseBtn.Pressed += () => _engine.ToggleModal("pause");
        actionRow.AddChild(pauseBtn);

        // Active Quest Parchment Card (clickable -> Journal)
        var questBtnWrap = new Button { Flat = true, CustomMinimumSize = new Vector2(268, 72) };
        questBtnWrap.AddThemeStyleboxOverride("normal", MakeParchmentBox(12, 10, ColParchBase, ColWoodBase, 2));
        questBtnWrap.AddThemeStyleboxOverride("hover", MakeParchmentBox(12, 10, ColParchLight, ColGoldMid, 2));
        questBtnWrap.Pressed += () => _engine.ToggleModal("quests");
        trCol.AddChild(questBtnWrap);

        var qv = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        qv.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        qv.AddThemeConstantOverride("separation", 3);
        questBtnWrap.AddChild(qv);

        _questTitleLabel = MakeInkLabel("★ Quête active", 13, ColWoodBase);
        _questTitleLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
        _questDescLabel = MakeInkLabel("", 12, ColInk);
        _questDescLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _questDescLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
        qv.AddChild(_questTitleLabel);
        qv.AddChild(_questDescLabel);

        // --- BOTTOM-RIGHT: Live Ornate Minimap Frame ---
        var mmPanel = new PanelContainer();
        mmPanel.AddThemeStyleboxOverride("panel", MakeWoodBox(12, 6, ColWoodBase, ColGoldMid, 3));
        mmPanel.AnchorLeft = 1f; mmPanel.AnchorRight = 1f;
        mmPanel.AnchorTop = 1f; mmPanel.AnchorBottom = 1f;
        mmPanel.OffsetLeft = -204; mmPanel.OffsetRight = -16;
        mmPanel.OffsetTop = -202; mmPanel.OffsetBottom = -16;
        _hudRoot.AddChild(mmPanel);

        var mmV = new VBoxContainer();
        mmV.AddThemeConstantOverride("separation", 4);
        mmPanel.AddChild(mmV);

        var mmClip = new Control { CustomMinimumSize = new Vector2(176, 148) };
        _minimap = new MinimapControl { Name = "MinimapCanvas" };
        _minimap.Initialize(_engine);
        _minimap.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        mmClip.AddChild(_minimap);

        // North badge
        var northBadge = new PanelContainer { Position = new Vector2(78, 3), MouseFilter = Control.MouseFilterEnum.Ignore };
        northBadge.AddThemeStyleboxOverride("panel", MakeWoodBox(6, 1, ColWoodDark, ColGoldMid, 1));
        northBadge.AddChild(MakeInkLabel("N", 10, ColGoldBright));
        mmClip.AddChild(northBadge);

        // Clickable transparent overlay to open full World Map
        var mmClick = new Button { Flat = true, TooltipText = "Ouvrir la Carte de l'Archipel [M]" };
        mmClick.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        mmClick.Pressed += () => _engine.ToggleModal("map");
        mmClip.AddChild(mmClick);
        mmV.AddChild(mmClip);

        var mmFooter = new HBoxContainer();
        _minimapZoneLabel = MakeInkLabel("Félingard", 11, ColParchLight);
        _minimapZoneLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var mKey = MakeInkLabel("[M]", 11, ColGoldBright);
        mmFooter.AddChild(_minimapZoneLabel);
        mmFooter.AddChild(mKey);
        mmV.AddChild(mmFooter);

        // --- BOTTOM-CENTER: Interact Prompt + 7-Spell Hotbar ---
        _interactPanel = new PanelContainer { Visible = false };
        _interactPanel.AddThemeStyleboxOverride("panel", MakeWoodBox(10, 8, ColWoodDark, ColGoldBright, 2));
        _interactPanel.AnchorLeft = 0.5f; _interactPanel.AnchorRight = 0.5f;
        _interactPanel.AnchorTop = 1f; _interactPanel.AnchorBottom = 1f;
        _interactPanel.OffsetLeft = -180; _interactPanel.OffsetRight = 180;
        _interactPanel.OffsetTop = -132; _interactPanel.OffsetBottom = -96;
        _hudRoot.AddChild(_interactPanel);

        _interactLabel = MakeInkLabel("[E] Interagir", 14, ColGoldBright);
        _interactLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _interactPanel.AddChild(_interactLabel);

        // Toast Banner (Top-Center under boss bar)
        _toastPanel = new PanelContainer { Visible = false };
        _toastPanel.AddThemeStyleboxOverride("panel", MakeParchmentBox(12, 9, ColParchLight, ColGoldDeep, 3));
        _toastPanel.AnchorLeft = 0.5f; _toastPanel.AnchorRight = 0.5f;
        _toastPanel.OffsetLeft = -230; _toastPanel.OffsetRight = 230;
        _toastPanel.OffsetTop = 86; _toastPanel.OffsetBottom = 128;
        _hudRoot.AddChild(_toastPanel);

        _toastLabel = MakeInkLabel("", 15, ColInk);
        _toastLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _toastPanel.AddChild(_toastLabel);

        // --- TOP-CENTER: Ornate Loot Pickup Showcase Card (Sprite + Name + Rarity + Stats) ---
        _lootBannerPanel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _lootBannerPanel.AddThemeStyleboxOverride("panel", MakeParchmentBox(14, 12, "#fff9e6", ColGoldDeep, 3, 0.98f));
        _lootBannerPanel.AnchorLeft = 0.5f; _lootBannerPanel.AnchorRight = 0.5f;
        _lootBannerPanel.OffsetLeft = -235; _lootBannerPanel.OffsetRight = 235;
        _lootBannerPanel.OffsetTop = 136; _lootBannerPanel.OffsetBottom = 216;
        _hudRoot.AddChild(_lootBannerPanel);

        var lootH = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        lootH.AddThemeConstantOverride("separation", 14);
        _lootBannerPanel.AddChild(lootH);

        var lootIconFrame = new PanelContainer { CustomMinimumSize = new Vector2(58, 58), MouseFilter = Control.MouseFilterEnum.Ignore };
        lootIconFrame.AddThemeStyleboxOverride("panel", MakeWoodBox(10, 4, ColWoodDark, ColGoldBright, 2));
        _lootBannerIcon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(50, 50),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        lootIconFrame.AddChild(_lootBannerIcon);
        lootH.AddChild(lootIconFrame);

        var lootV = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        lootV.AddThemeConstantOverride("separation", 2);
        _lootBannerHeader = MakeInkLabel("★ NOUVEL ÉQUIPEMENT OBTENU !", 11, ColGoldDeep);
        _lootBannerTitle = MakeInkLabel("Épée Royale", 17, ColInk);
        _lootBannerStats = MakeInkLabel("ATQ +10  •  MAG +5", 12, ColInkSoft);
        lootV.AddChild(_lootBannerHeader);
        lootV.AddChild(_lootBannerTitle);
        lootV.AddChild(_lootBannerStats);
        lootH.AddChild(lootV);

        // --- TOP-CENTER: Grandiose Level-Up Ascension Banner ---
        _levelUpBannerPanel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _levelUpBannerPanel.AddThemeStyleboxOverride("panel", MakeWoodBox(14, 12, ColWoodDark, ColGoldBright, 3, 0.96f));
        _levelUpBannerPanel.AnchorLeft = 0.5f; _levelUpBannerPanel.AnchorRight = 0.5f;
        _levelUpBannerPanel.OffsetLeft = -245; _levelUpBannerPanel.OffsetRight = 245;
        _levelUpBannerPanel.OffsetTop = 224; _levelUpBannerPanel.OffsetBottom = 288;
        _hudRoot.AddChild(_levelUpBannerPanel);

        var lvV = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        lvV.AddThemeConstantOverride("separation", 3);
        _levelUpBannerTitle = MakeInkLabel("★  NIVEAU SUPÉRIEUR !  ★", 19, ColGoldBright);
        _levelUpBannerTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _levelUpBannerSub = MakeInkLabel("PV & PM restaurés  •  Toutes les caractéristiques augmentent !", 12, ColParchLight);
        _levelUpBannerSub.HorizontalAlignment = HorizontalAlignment.Center;
        lvV.AddChild(_levelUpBannerTitle);
        lvV.AddChild(_levelUpBannerSub);
        _levelUpBannerPanel.AddChild(lvV);

        // --- BOTTOM-LEFT: Grand Galleon Maritime Wind Compass & Knots HUD ---
        _maritimePanel = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _maritimePanel.AddThemeStyleboxOverride("panel", MakeWoodBox(12, 8, ColWoodDark, ColGoldMid, 3, 0.92f));
        _maritimePanel.AnchorLeft = 0f; _maritimePanel.AnchorRight = 0f;
        _maritimePanel.AnchorTop = 1f; _maritimePanel.AnchorBottom = 1f;
        _maritimePanel.OffsetLeft = 16; _maritimePanel.OffsetRight = 186;
        _maritimePanel.OffsetTop = -194; _maritimePanel.OffsetBottom = -16;
        _hudRoot.AddChild(_maritimePanel);

        var marV = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        marV.AddThemeConstantOverride("separation", 4);
        _maritimePanel.AddChild(marV);

        var marTitle = MakeInkLabel("⚓ VENT & CAP", 11, ColGoldBright);
        marTitle.HorizontalAlignment = HorizontalAlignment.Center;
        marTitle.MouseFilter = Control.MouseFilterEnum.Ignore;
        marV.AddChild(marTitle);

        var compCenter = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _maritimeCompass = new MaritimeCompassControl { Name = "MaritimeCompass" };
        _maritimeCompass.Initialize(_engine);
        compCenter.AddChild(_maritimeCompass);
        marV.AddChild(compCenter);

        _maritimeKnotsLabel = MakeInkLabel("0.0 nds", 13, "#7dd3fc");
        _maritimeKnotsLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _maritimeKnotsLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
        marV.AddChild(_maritimeKnotsLabel);

        _maritimeWindLabel = MakeInkLabel("Plein Vent", 11, "#86efac");
        _maritimeWindLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _maritimeWindLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
        marV.AddChild(_maritimeWindLabel);

        BuildSpellHotbar();

        // Full-screen atmospheric mist overlay for heroic dungeon entry/exit cinematics
        _dungeonMistOverlay = new ColorRect
        {
            Name = "DungeonMistOverlay",
            Color = new Color(0.06f, 0.04f, 0.12f, 0f),
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _dungeonMistOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_dungeonMistOverlay);
    }

    private Button MakeIconActionButton(string iconPath, string keycap, string tooltip, Action onPressed)
    {
        var btn = new Button { CustomMinimumSize = new Vector2(54, 36), TooltipText = $"{tooltip} [{keycap}]" };
        btn.AddThemeStyleboxOverride("normal", MakeWoodBox(9, 4, ColWoodBase, ColGoldMid, 2));
        btn.AddThemeStyleboxOverride("hover", MakeWoodBox(9, 4, ColWoodLight, ColGoldBright, 2));
        btn.Pressed += () =>
        {
            _audio.PlaySfx("ui_interact");
            onPressed();
        };

        var h = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        h.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        h.AddThemeConstantOverride("separation", 4);
        h.AddChild(new TextureRect
        {
            Texture = GlbHelper.LoadTexture(iconPath),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(20, 20),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        var kl = MakeInkLabel(keycap, 11, ColGoldBright);
        kl.MouseFilter = Control.MouseFilterEnum.Ignore;
        h.AddChild(kl);
        btn.AddChild(h);
        return btn;
    }

    private void BuildSpellHotbar()
    {
        var barFrame = new PanelContainer();
        barFrame.AddThemeStyleboxOverride("panel", MakeWoodBox(14, 7, ColWoodDark, ColGoldMid, 2, 0.94f));
        barFrame.AnchorLeft = 0.5f; barFrame.AnchorRight = 0.5f;
        barFrame.AnchorTop = 1f; barFrame.AnchorBottom = 1f;
        barFrame.OffsetLeft = -270; barFrame.OffsetRight = 270;
        barFrame.OffsetTop = -84; barFrame.OffsetBottom = -14;
        _hudRoot.AddChild(barFrame);

        var hbox = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        hbox.AddThemeConstantOverride("separation", 6);
        barFrame.AddChild(hbox);

        for (int i = 0; i < GameConstants.AllSpellIds.Length; i++)
        {
            string spellId = GameConstants.AllSpellIds[i];
            if (!_engine.Db.Spells.TryGetValue(spellId, out var def)) continue;

            var btn = new Button
            {
                CustomMinimumSize = new Vector2(68, 56),
                TooltipText = $"{def.Name} ({def.MpCost} PM) — {def.ShortDesc}",
            };
            btn.AddThemeStyleboxOverride("normal", MakeWoodBox(9, 3, ColWoodBase, def.Color, 2));
            btn.AddThemeStyleboxOverride("hover", MakeWoodBox(9, 3, ColWoodLight, ColGoldBright, 2));
            string capturedId = spellId;
            btn.Pressed += () => _pendingSpellId = capturedId;

            // Real spell icon if present, else stylized elemental crest
            string iconPath = $"res://assets/icons/spells/{spellId}.png";
            var iconTex = GlbHelper.LoadTexture(iconPath);
            if (iconTex != null)
            {
                var tr = new TextureRect
                {
                    Texture = iconTex,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                tr.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                tr.OffsetLeft = 8; tr.OffsetRight = -8; tr.OffsetTop = 5; tr.OffsetBottom = -10;
                btn.AddChild(tr);
            }
            else
            {
                string glyph = spellId switch
                {
                    "aegis_purr" => "🛡",
                    "pounce_dash" => "⚡",
                    "meteor_paw" => "☄",
                    _ => "✦",
                };
                var sym = MakeInkLabel(glyph, 22, def.Color);
                sym.HorizontalAlignment = HorizontalAlignment.Center;
                sym.VerticalAlignment = VerticalAlignment.Center;
                sym.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                sym.MouseFilter = Control.MouseFilterEnum.Ignore;
                btn.AddChild(sym);
            }

            // Keycap top-left
            var keyLbl = MakeInkLabel($"{i + 1}", 10, ColGoldBright);
            keyLbl.Position = new Vector2(4, 1);
            keyLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
            btn.AddChild(keyLbl);

            // Level badge top-right
            var lvLbl = MakeInkLabel("N.1", 9, ColParchLight);
            lvLbl.AnchorLeft = 1f; lvLbl.AnchorRight = 1f;
            lvLbl.OffsetLeft = -24; lvLbl.OffsetRight = -3; lvLbl.OffsetTop = 1;
            lvLbl.HorizontalAlignment = HorizontalAlignment.Right;
            lvLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
            btn.AddChild(lvLbl);

            // MP cost pill bottom
            var mpLbl = MakeInkLabel($"{def.MpCost} PM", 9, "#93c5fd");
            mpLbl.AnchorTop = 1f; mpLbl.AnchorBottom = 1f; mpLbl.AnchorRight = 1f;
            mpLbl.OffsetTop = -14; mpLbl.OffsetBottom = -1;
            mpLbl.HorizontalAlignment = HorizontalAlignment.Center;
            mpLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
            btn.AddChild(mpLbl);

            // Cooldown dark mask & timer
            var cdMask = new ColorRect
            {
                Color = new Color(0.06f, 0.04f, 0.08f, 0.68f),
                Visible = false,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            cdMask.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            btn.AddChild(cdMask);

            var cdLbl = MakeInkLabel("", 15, "#ffffff");
            cdLbl.HorizontalAlignment = HorizontalAlignment.Center;
            cdLbl.VerticalAlignment = VerticalAlignment.Center;
            cdLbl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            cdLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
            btn.AddChild(cdLbl);

            hbox.AddChild(btn);
            _spellSlots[spellId] = (btn, lvLbl, cdLbl, cdMask);
        }
    }

    // =========================================================================
    // DIALOGUE BOX WITH REAL PORTRAITS
    // =========================================================================

    private void BuildDialogueBox()
    {
        _dialoguePanel = new PanelContainer { Visible = false };
        _dialoguePanel.AddThemeStyleboxOverride("panel", MakeParchmentBox(16, 16, ColParchLight, ColWoodBase, 4));
        _dialoguePanel.AnchorLeft = 0.5f; _dialoguePanel.AnchorRight = 0.5f;
        _dialoguePanel.AnchorTop = 1f; _dialoguePanel.AnchorBottom = 1f;
        _dialoguePanel.OffsetLeft = -380; _dialoguePanel.OffsetRight = 380;
        _dialoguePanel.OffsetTop = -182; _dialoguePanel.OffsetBottom = -20;
        _root.AddChild(_dialoguePanel);

        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", 16);
        _dialoguePanel.AddChild(h);

        var pFrame = new PanelContainer { CustomMinimumSize = new Vector2(104, 104) };
        pFrame.AddThemeStyleboxOverride("panel", MakeWoodBox(12, 4, ColWoodDark, ColGoldMid, 3));
        _dialoguePortrait = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(94, 94),
        };
        pFrame.AddChild(_dialoguePortrait);
        h.AddChild(pFrame);

        var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        v.AddThemeConstantOverride("separation", 6);
        h.AddChild(v);

        var headRow = new HBoxContainer();
        _dialogueSpeaker = MakeInkLabel("", 18, ColWoodBase);
        _dialogueSpeaker.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _dialogueCounter = MakeInkLabel("", 12, ColInkSoft);
        headRow.AddChild(_dialogueSpeaker);
        headRow.AddChild(_dialogueCounter);
        v.AddChild(headRow);

        _dialogueBody = MakeInkLabel("", 15, ColInk);
        _dialogueBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _dialogueBody.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        v.AddChild(_dialogueBody);

        var nextRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        var nextBtn = MakeGoldButton("Continuer  [E / Espace]", 13, 180, 32);
        nextBtn.Pressed += () =>
        {
            _audio.PlaySfx("ui_interact");
            _engine.AdvanceDialogue();
        };
        nextRow.AddChild(nextBtn);
        v.AddChild(nextRow);
    }

    // =========================================================================
    // MODAL OVERLAY (INVENTAIRE, FORGE, JOURNAL/BESTIAIRE, CARTE, PAUSE, END)
    // =========================================================================

    private void BuildModalOverlay()
    {
        _modalBackdrop = new ColorRect
        {
            Color = new Color(0.08f, 0.05f, 0.03f, 0.62f),
            Visible = false,
        };
        _modalBackdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_modalBackdrop);

        _modalPanel = new PanelContainer();
        _modalPanel.AddThemeStyleboxOverride("panel", MakeParchmentBox(18, 20, ColParchLight, ColWoodBase, 4));
        _modalPanel.AnchorLeft = 0.5f; _modalPanel.AnchorRight = 0.5f;
        _modalPanel.AnchorTop = 0.5f; _modalPanel.AnchorBottom = 0.5f;
        _modalPanel.OffsetLeft = -460; _modalPanel.OffsetRight = 460;
        _modalPanel.OffsetTop = -315; _modalPanel.OffsetBottom = 315;
        _modalBackdrop.AddChild(_modalPanel);

        var rootV = new VBoxContainer();
        rootV.AddThemeConstantOverride("separation", 12);
        _modalPanel.AddChild(rootV);

        var topRow = new HBoxContainer();
        _modalTitle = MakeInkLabel("Menu", 24, ColWoodBase);
        _modalTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        topRow.AddChild(_modalTitle);

        var closeBtn = MakeWoodButton("✕ Fermer", 14, 105, 34);
        closeBtn.Pressed += () =>
        {
            _audio.PlaySfx("ui_interact");
            if (_engine.State.ScreenMode == "paused" || _engine.State.ActiveModal != "none")
            {
                _engine.State.ActiveModal = "none";
                if (_engine.State.ScreenMode == "paused")
                    _engine.State.ScreenMode = "playing";
            }
        };
        topRow.AddChild(closeBtn);
        rootV.AddChild(topRow);

        var sep = new ColorRect { Color = Hex(ColParchEdge), CustomMinimumSize = new Vector2(0, 2) };
        rootV.AddChild(sep);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        rootV.AddChild(scroll);

        _modalBody = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _modalBody.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(_modalBody);

        _worldMapControl = new WorldMapControl { Name = "WorldMapCanvas", Visible = false };
        _worldMapControl.Initialize(_engine);
    }

    // =========================================================================
    // PER-FRAME SYNC
    // =========================================================================

    public void Sync(float dt, List<GameEvent> events)
    {
        var s = _engine.State;
        bool isTitle = s.ScreenMode == "title";
        _titleOverlay.Visible = isTitle;
        _continueBtn.Visible = s.HasSaveFile;
        _hudRoot.Visible = !isTitle;

        if (!isTitle)
        {
            ProcessCelebrationEvents(s, events);
            UpdateCelebrationBanners(dt);
            SyncHud(s, dt);
            SyncDialogue(s);
            SyncModalsAndEndScreens(s, dt);
            SyncDungeonMistOverlay(s);
        }
        else
        {
            _dialoguePanel.Visible = false;
            _modalBackdrop.Visible = false;
            _dungeonMistOverlay.Visible = false;
            _lootBannerPanel.Visible = false;
            _levelUpBannerPanel.Visible = false;
        }

        if (_options.ShowDamageNumbers)
            SpawnFloatingNumbers(events);
        UpdateFloatingNumbers(dt);
    }

    private void ProcessCelebrationEvents(GameState s, List<GameEvent> events)
    {
        foreach (var ev in events)
        {
            if (ev.Type == "loot_item" && !string.IsNullOrEmpty(ev.ItemId) && _engine.Db.Equipment.TryGetValue(ev.ItemId, out var def))
            {
                int lv = s.Player.Inventory.TryGetValue(ev.ItemId, out var owned) ? owned.Level : System.Math.Max(1, ev.ItemLevel);
                int upLv = s.Player.Inventory.TryGetValue(ev.ItemId, out var ownedUp) ? ownedUp.UpgradeLevel : 0;
                var eff = ProgressionSystem.ComputeEffectiveItemStats(def, lv, upLv);

                string rarityLabel = def.Rarity switch
                {
                    "epic" => "★ ÉQUIPEMENT ÉPIQUE OBTENU !",
                    "rare" => "✦ ÉQUIPEMENT RARE OBTENU !",
                    _ => "🎁 NOUVEL ÉQUIPEMENT OBTENU !",
                };
                string rarityHex = def.Rarity switch
                {
                    "epic" => "#9333ea",
                    "rare" => "#2563eb",
                    _ => ColGoldDeep,
                };

                _lootBannerIcon.Texture = ResolveEquipIconTexture(def.Id, def.Slot);
                _lootBannerHeader.Text = rarityLabel;
                _lootBannerHeader.AddThemeColorOverride("font_color", Hex(rarityHex));
                _lootBannerTitle.Text = $"{def.Name}  (Niv. {lv})";
                _lootBannerTitle.AddThemeColorOverride("font_color", Hex(rarityHex));
                _lootBannerStats.Text = $"ATQ +{eff.Atk}   •   MAG +{eff.Mag}   •   DÉF +{eff.Def}   •   PV +{eff.Hp}";
                _lootBannerPanel.AddThemeStyleboxOverride("panel", MakeParchmentBox(14, 12, "#fff9e6", rarityHex, 3, 0.98f));
                _lootBannerTimer = 3.8f;
            }
            else if (ev.Type == "level_up")
            {
                _levelUpBannerTitle.Text = $"★  NIVEAU {(int)ev.Value} ATTEINT !  ★";
                _levelUpBannerSub.Text = $"PV & PM restaurés  •  ATQ {s.Player.Stats.Atk}  •  MAG {s.Player.Stats.Mag}  •  DÉF {s.Player.Stats.Def}";
                _levelUpBannerTimer = 3.4f;
            }
        }
    }

    private void UpdateCelebrationBanners(float dt)
    {
        if (_lootBannerTimer > 0f)
        {
            _lootBannerTimer -= dt;
            _lootBannerPanel.Visible = true;
            float fade = Mathf.Clamp(_lootBannerTimer / 0.45f, 0f, 1f);
            _lootBannerPanel.Modulate = new Color(1f, 1f, 1f, fade);
        }
        else
        {
            _lootBannerPanel.Visible = false;
        }

        if (_levelUpBannerTimer > 0f)
        {
            _levelUpBannerTimer -= dt;
            _levelUpBannerPanel.Visible = true;
            float fade = Mathf.Clamp(_levelUpBannerTimer / 0.45f, 0f, 1f);
            _levelUpBannerPanel.Modulate = new Color(1f, 1f, 1f, fade);
        }
        else
        {
            _levelUpBannerPanel.Visible = false;
        }
    }

    private void SyncDungeonMistOverlay(GameState s)
    {
        var tr = s.DungeonTransition;
        if (tr == null)
        {
            _dungeonMistOverlay.Visible = false;
            return;
        }
        float u = Mathf.Clamp((float)(tr.Elapsed / System.Math.Max(0.1, tr.Duration)), 0f, 1f);
        float alpha = tr.Phase == "entering"
            ? Mathf.Pow(Mathf.Clamp((u - 0.35f) / 0.65f, 0f, 1f), 1.6f) * 0.96f
            : Mathf.Pow(Mathf.Clamp(1f - u / 0.72f, 0f, 1f), 1.4f) * 0.96f;
        Color accent = Color.FromHtml(tr.AccentColor);
        Color mist = new Color(0.04f, 0.03f, 0.08f, 1f).Lerp(accent, 0.22f);
        mist.A = alpha;
        _dungeonMistOverlay.Color = mist;
        _dungeonMistOverlay.Visible = alpha > 0.01f;
    }

    private void SyncHud(GameState s, float dt)
    {
        var p = s.Player;
        _levelBadgeLabel.Text = $"Niv. {p.Level}";
        _goldLabel.Text = p.Gold.ToString();
        _runicKeyBadge.Visible = p.HasRunicKey;

        string zoneText = s.ZoneId == "overworld"
            ? (_engine.Db.IslandsFile.CoastProfiles.TryGetValue(s.IslandId, out var cp) ? cp.Name : "Félingard")
            : (_engine.Db.DungeonsFile.Dungeons.TryGetValue(s.ZoneId, out var dg) ? dg.Name : s.ZoneId);
        if (s.ZoneId == "overworld" && s.IslandId == "felingard" && Mathf.Abs((float)p.X) < 16f && p.Z > 8 && p.Z < 35)
            zoneText = "Félingard — Miaou-bourg";
        _zoneNameLabel.Text = zoneText;
        _minimapZoneLabel.Text = zoneText;

        // Live Grand Galleon Maritime Wind Compass & Knots HUD
        bool showMaritime = s.ZoneId == "overworld" && s.Ship.IsSailing;
        _maritimePanel.Visible = showMaritime;
        if (showMaritime)
        {
            _maritimeCompass.Tick();
            _maritimeKnotsLabel.Text = $"{s.Ship.SpeedKnots:F1} nds";
            string allure = s.Ship.SailEfficiency >= 1.15
                ? "Plein Vent !"
                : (s.Ship.SailEfficiency >= 0.85 ? "Vent de Travers" : "Près serré");
            Color allureCol = s.Ship.SailEfficiency >= 1.15
                ? Color.FromHtml("#4ade80")
                : (s.Ship.SailEfficiency >= 0.85 ? Color.FromHtml("#fde047") : Color.FromHtml("#fb923c"));
            _maritimeWindLabel.Text = allure;
            _maritimeWindLabel.AddThemeColorOverride("font_color", allureCol);
        }

        _hpBar.MaxValue = p.MaxHp;
        _hpBar.Value = p.Hp;
        _hpLabel.Text = $"PV {p.Hp} / {p.MaxHp}";

        _mpBar.MaxValue = p.MaxMp;
        _mpBar.Value = p.Mp;
        _mpLabel.Text = $"PM {p.Mp} / {p.MaxMp}";

        _xpBar.MaxValue = System.Math.Max(1, p.XpToNext);
        _xpBar.Value = p.Xp;

        // Status & Buff Chips
        foreach (Node c in _statusChipsBox.GetChildren()) c.QueueFree();
        if (p.RegenTimer > 0.1) AddChip("Régén.", "#166534", "#bbf7d0");
        if (p.ShieldHp > 0.5 && p.ShieldTimer > 0.1) AddChip($"Égide {(int)p.ShieldHp}", "#854d0e", "#fef08a");
        foreach (var st in p.ActiveStatuses.Take(3))
            AddChip(st.Id.ToUpperInvariant(), "#7f1d1d", "#fecaca");

        // Boss Bar
        var boss = s.Enemies.FirstOrDefault(e => e.IsBoss && e.State != "dead" && (e.Aggroed || s.ZoneId != "overworld"));
        _bossPanel.Visible = boss != null;
        if (boss != null)
        {
            _bossNameLabel.Text = $"👑 {boss.Name}";
            _bossPhaseLabel.Text = boss.Phase >= 2 ? "PHASE II — FURIE !" : "Phase I";
            _bossHpBar.MaxValue = boss.MaxHp;
            _bossHpBar.Value = boss.Hp;
        }

        // Active Tracked Quest
        if (!string.IsNullOrEmpty(s.TrackedQuestId)
            && _engine.Db.Quests.TryGetValue(s.TrackedQuestId, out var qDef)
            && s.Quests.TryGetValue(s.TrackedQuestId, out var qProg))
        {
            _questTitleLabel.Text = $"★ {qDef.Title}";
            if (qProg.Status == "completed")
                _questDescLabel.Text = "Quête accomplie !";
            else if (qProg.StepIndex >= 0 && qProg.StepIndex < qDef.Steps.Count)
            {
                var st = qDef.Steps[qProg.StepIndex];
                string cnt = st.RequiredCount > 1 ? $" ({qProg.Counter}/{st.RequiredCount})" : "";
                _questDescLabel.Text = $"{st.Title}{cnt}";
            }
        }
        else
        {
            _questTitleLabel.Text = "★ Journal de Quêtes";
            _questDescLabel.Text = "Consultez le panneau de Miaou-bourg !";
        }

        // Minimap live update
        _minimap.Tick(dt);

        // Interact Prompt
        if (s.NearbyInteractable != null && !IsUiBlockingGameplay)
        {
            _interactPanel.Visible = true;
            _interactLabel.Text = $"[E]  {s.NearbyInteractable.Label}";
        }
        else
        {
            _interactPanel.Visible = false;
        }

        // Toast Banner
        _toastPanel.Visible = !string.IsNullOrEmpty(s.LastToastText) && s.LastToastTimer > 0.05;
        if (_toastPanel.Visible)
            _toastLabel.Text = s.LastToastText!;

        // 7-Spell Hotbar Cooldowns & Levels
        foreach (var kv in _spellSlots)
        {
            string sid = kv.Key;
            var (btn, lvLbl, cdLbl, cdMask) = kv.Value;
            int lv = p.SpellLevels.TryGetValue(sid, out int l) ? l : 1;
            double cd = p.SpellCooldowns.TryGetValue(sid, out double c) ? c : 0.0;
            int mpCost = _engine.Db.Spells.TryGetValue(sid, out var sd) ? sd.MpCost : 20;

            lvLbl.Text = $"N.{lv}";
            bool onCd = cd > 0.05;
            cdMask.Visible = onCd || p.Mp < mpCost;
            cdLbl.Text = onCd ? $"{cd:0.0}" : "";
            btn.Modulate = p.Mp < mpCost && !onCd ? new Color(0.65f, 0.72f, 0.85f) : Colors.White;
        }
    }

    private void AddChip(string text, string bg, string fg)
    {
        var p = new PanelContainer();
        p.AddThemeStyleboxOverride("panel", MakeWoodBox(6, 2, bg, fg, 1));
        p.AddChild(MakeInkLabel(text, 10, fg));
        _statusChipsBox.AddChild(p);
    }

    private void SyncDialogue(GameState s)
    {
        bool show = s.Dialogue.Active && s.Dialogue.CurrentIndex < s.Dialogue.Lines.Count;
        _dialoguePanel.Visible = show;
        if (!show) return;

        var line = s.Dialogue.Lines[s.Dialogue.CurrentIndex];
        _dialogueSpeaker.Text = line.Speaker;
        _dialogueCounter.Text = $"{s.Dialogue.CurrentIndex + 1} / {s.Dialogue.Lines.Count}";
        _dialogueBody.Text = line.Text;
        _dialoguePortrait.Texture = ResolvePortraitTexture(line.PortraitId);
    }

    private static Texture2D? ResolvePortraitTexture(string portraitId)
    {
        string path = portraitId switch
        {
            "hero" or "hero_portrait" => "res://assets/characters/hero_portrait.png",
            "mayor_moustache" or "mayor" => "res://assets/characters/mayor_moustache.png",
            "kit_chat" or "forgeron_griffe" or "forge" => "res://assets/characters/kit_chat.png",
            "innkeeper" => "res://assets/characters/innkeeper.png",
            "boss_rat_king" => "res://assets/characters/boss_rat_king.png",
            "boss_dragon_claw" => "res://assets/characters/boss_dragon_claw.png",
            _ => "res://assets/characters/miaou_sprit.png",
        };
        return GlbHelper.LoadTexture(path);
    }

    // =========================================================================
    // MODALS & END SCREENS
    // =========================================================================

    private string _lastPlayedModalName = "none";

    private void SyncModalsAndEndScreens(GameState s, float dt)
    {
        string currentModalName = s.ScreenMode == "paused" ? "pause" : s.ActiveModal;
        if (currentModalName != _lastPlayedModalName)
        {
            if (_lastPlayedModalName != "none" && currentModalName == "none")
            {
                string closeSfx = _lastPlayedModalName switch
                {
                    "inventory" => "ui_inventory_close",
                    "map" => "ui_map_close",
                    "quests" => "ui_quests_close",
                    "bestiary" => "ui_bestiary_close",
                    "forge" => "ui_forge_close",
                    _ => "ui_menu_close",
                };
                _audio.PlaySfx(closeSfx);
            }
            else if (currentModalName != "none")
            {
                string openSfx = currentModalName switch
                {
                    "inventory" => "ui_inventory_open",
                    "map" => "ui_map_open",
                    "quests" => "ui_quests_open",
                    "bestiary" => "ui_bestiary_open",
                    "forge" => "ui_forge_open",
                    _ => "ui_menu_open",
                };
                _audio.PlaySfx(openSfx);
            }
            _lastPlayedModalName = currentModalName;
        }

        string desiredKey = s.ScreenMode switch
        {
            "defeat" => "defeat",
            "victory" => "victory",
            "paused" => $"pause|{_options.WeatherOverride}|{_options.WildlifeDensity}|{_options.ShowDamageNumbers}|{_audio.Muted}",
            _ => s.ActiveModal == "none"
                ? ""
                : $"{s.ActiveModal}|{_activeJournalTab}|{s.Player.Gold}|{s.Player.Inventory.Count}|{string.Join(",", s.Player.Equipped.Values)}|{string.Join(",", s.Player.SpellLevels.Values)}|{s.TrackedQuestId}",
        };

        if (string.IsNullOrEmpty(desiredKey))
        {
            _modalBackdrop.Visible = false;
            _renderedModalKey = "";
            return;
        }

        _modalBackdrop.Visible = true;
        if (s.ActiveModal == "map" && _worldMapControl.Visible)
            _worldMapControl.Tick(dt);

        if (desiredKey == _renderedModalKey) return;
        _renderedModalKey = desiredKey;

        // Detach reusable WorldMapControl before clearing modal body
        if (_worldMapControl.GetParent() == _modalBody)
            _modalBody.RemoveChild(_worldMapControl);
        _worldMapControl.Visible = false;

        foreach (Node child in _modalBody.GetChildren())
            child.QueueFree();

        if (s.ScreenMode == "defeat") { BuildDefeatScreen(); return; }
        if (s.ScreenMode == "victory") { BuildVictoryScreen(); return; }

        switch (s.ActiveModal)
        {
            case "inventory": BuildInventoryModal(); break;
            case "forge": BuildForgeModal(); break;
            case "quests":
            case "bestiary": BuildJournalAndBestiaryModal(); break;
            case "map": BuildMapModal(); break;
            default: BuildPauseOptionsModal(); break;
        }
    }

    private void BuildInventoryModal()
    {
        var p = _engine.State.Player;
        _modalTitle.Text = $"🎒  Inventaire & Grimoire — Or : {p.Gold}";

        // Stats Summary Strip
        var statPanel = new PanelContainer();
        statPanel.AddThemeStyleboxOverride("panel", MakeParchmentBox(10, 10, ColParchDark, ColParchEdge, 2));
        var stRow = new HBoxContainer();
        stRow.AddThemeConstantOverride("separation", 24);
        stRow.AddChild(MakeInkLabel($"⚔ ATQ : {p.Stats.Atk}", 15, ColInk));
        stRow.AddChild(MakeInkLabel($"✨ MAG : {p.Stats.Mag}", 15, "#1d4ed8"));
        stRow.AddChild(MakeInkLabel($"🛡 DÉF : {p.Stats.Def}", 15, "#15803d"));
        stRow.AddChild(MakeInkLabel($"💥 CRIT : {(int)(p.Stats.CritChance * 100)}%", 15, "#b45309"));
        stRow.AddChild(MakeInkLabel($"❤ PV : {p.MaxHp}  •  💧 PM : {p.MaxMp}", 15, ColWoodBase));
        statPanel.AddChild(stRow);
        _modalBody.AddChild(statPanel);

        // Identify the Best Weapon in the player's inventory & currently equipped weapon stats
        string? bestWeaponId = null;
        double bestWeaponScore = double.MinValue;
        EquipmentStatBonusesDef? equippedWeaponEff = null;
        if (p.Equipped.TryGetValue("weapon", out string? curWepId)
            && !string.IsNullOrEmpty(curWepId)
            && p.Inventory.TryGetValue(curWepId, out var curWepOwned)
            && _engine.Db.Equipment.TryGetValue(curWepId, out var curWepDef))
        {
            equippedWeaponEff = ProgressionSystem.ComputeEffectiveItemStats(curWepDef, curWepOwned.Level, curWepOwned.UpgradeLevel);
        }

        foreach (var owned in p.Inventory.Values)
        {
            if (!_engine.Db.Equipment.TryGetValue(owned.Id, out var def) || def.Slot != "weapon") continue;
            var eff = ProgressionSystem.ComputeEffectiveItemStats(def, owned.Level, owned.UpgradeLevel);
            double score = eff.Atk * 1.15 + eff.Mag * 1.0 + eff.Def * 0.5 + eff.Hp * 0.15 + eff.CritChance * 100.0;
            if (score > bestWeaponScore)
            {
                bestWeaponScore = score;
                bestWeaponId = owned.Id;
            }
        }

        // Equipment Grid
        _modalBody.AddChild(MakeInkLabel("Équipements possédés", 17, ColWoodBase));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 8);
        _modalBody.AddChild(grid);

        foreach (var owned in p.Inventory.Values
            .OrderByDescending(i => i.Id == bestWeaponId)
            .ThenBy(i => i.Id))
        {
            if (!_engine.Db.Equipment.TryGetValue(owned.Id, out var def)) continue;
            bool equipped = p.Equipped.TryGetValue(def.Slot, out string? eqId) && eqId == def.Id;
            bool isBestWeapon = def.Slot == "weapon" && owned.Id == bestWeaponId;
            var eff = ProgressionSystem.ComputeEffectiveItemStats(def, owned.Level, owned.UpgradeLevel);

            string rarityCol = def.Rarity switch { "epic" => "#9333ea", "rare" => "#2573d9", _ => "#6f7c8a" };
            string borderCol = isBestWeapon ? "#d97706" : (equipped ? ColGoldDeep : rarityCol);
            string bgCol = isBestWeapon ? "#fff3c4" : (equipped ? "#fff6d1" : ColParchBase);
            int borderW = (isBestWeapon || equipped) ? 3 : 2;

            var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", MakeParchmentBox(10, 8, bgCol, borderCol, borderW));

            var h = new HBoxContainer();
            h.AddThemeConstantOverride("separation", 10);
            card.AddChild(h);

            h.AddChild(new TextureRect
            {
                Texture = ResolveEquipIconTexture(def.Id, def.Slot),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(44, 44),
            });

            var infoV = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            string forgeTag = owned.UpgradeLevel > 0 ? $" +{owned.UpgradeLevel}" : "";
            var titleRow = new HBoxContainer();
            titleRow.AddThemeConstantOverride("separation", 6);
            titleRow.AddChild(MakeInkLabel($"{def.Name}{forgeTag}  (N.{owned.Level})", 14, rarityCol));
            if (isBestWeapon)
            {
                var bestPill = new PanelContainer();
                bestPill.AddThemeStyleboxOverride("panel", MakeWoodBox(6, 2, "#b45309", ColGoldBright, 1));
                bestPill.AddChild(MakeInkLabel("★ MEILLEURE ARME", 10, ColGoldBright));
                titleRow.AddChild(bestPill);
            }
            infoV.AddChild(titleRow);
            infoV.AddChild(MakeInkLabel($"ATQ +{eff.Atk}  MAG +{eff.Mag}  DÉF +{eff.Def}  PV +{eff.Hp}", 11, ColInkSoft));

            if (def.Slot == "weapon" && !equipped && equippedWeaponEff != null)
            {
                int dAtk = eff.Atk - equippedWeaponEff.Atk;
                int dMag = eff.Mag - equippedWeaponEff.Mag;
                if (dAtk > 0 || dMag > 0)
                {
                    string dAtkStr = dAtk >= 0 ? $"+{dAtk} ATQ" : $"{dAtk} ATQ";
                    string dMagStr = dMag >= 0 ? $"+{dMag} MAG" : $"{dMag} MAG";
                    infoV.AddChild(MakeInkLabel($"▲ Gain vs équipée : {dAtkStr}  •  {dMagStr}", 11, "#15803d"));
                }
            }
            h.AddChild(infoV);

            string itemId = def.Id;
            string slot = def.Slot;
            if (equipped)
            {
                bool optional = GameConstants.OptionalEquipSlots.Contains(slot);
                var b = MakeWoodButton(optional ? "Retirer" : "Équipé", 12, 82, 32);
                b.Disabled = !optional;
                if (optional) b.Pressed += () => { _engine.UnequipSlot(slot); _renderedModalKey = ""; };
                h.AddChild(b);
            }
            else
            {
                var b = MakeGoldButton("Équiper", 12, 82, 32);
                b.Pressed += () => { _audio.PlaySfx("ui_interact"); _engine.EquipItem(itemId); _renderedModalKey = ""; };
                h.AddChild(b);
            }
            grid.AddChild(card);
        }

        // Grimoire Inspection Section (Read-only in Inventory — upgrades reserved exclusively for the Forge/Sanctuary!)
        _modalBody.AddChild(MakeInkLabel("Grimoire des Sorts (Consultation)", 17, ColWoodBase));
        _modalBody.AddChild(MakeInkLabel("💡 Pour améliorer vos sorts ou forger vos armes, rendez-vous à la Forge & Sanctuaire de Kit-Chat à Miaou-bourg.", 12, ColInkSoft));
        var spGrid = new GridContainer { Columns = 2 };
        spGrid.AddThemeConstantOverride("h_separation", 10);
        spGrid.AddThemeConstantOverride("v_separation", 8);
        _modalBody.AddChild(spGrid);

        foreach (string sid in GameConstants.AllSpellIds)
        {
            if (!_engine.Db.Spells.TryGetValue(sid, out var def)) continue;
            int lv = p.SpellLevels.TryGetValue(sid, out int l) ? l : 1;

            var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", MakeParchmentBox(10, 8, ColParchBase, ColWoodBase, 2));
            var h = new HBoxContainer();
            h.AddThemeConstantOverride("separation", 8);
            card.AddChild(h);

            var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            v.AddChild(MakeInkLabel($"{def.Name} — Niv. {lv}/{def.MaxLevel}  ({def.MpCost} PM)", 13, ColInk));
            v.AddChild(MakeInkLabel(def.ShortDesc, 11, ColInkSoft));
            h.AddChild(v);

            spGrid.AddChild(card);
        }
    }

    private void BuildForgeModal()
    {
        var p = _engine.State.Player;
        _modalTitle.Text = $"⚒  Forge & Sanctuaire de Kit-Chat — Votre Or : {p.Gold}";

        // Mystery Chest Banner
        var gachaCard = new PanelContainer();
        gachaCard.AddThemeStyleboxOverride("panel", MakeWoodBox(12, 14, ColWoodBase, ColGoldBright, 3));
        var gh = new HBoxContainer();
        gh.AddThemeConstantOverride("separation", 14);
        gachaCard.AddChild(gh);

        var gv = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        gv.AddChild(MakeInkLabel("🎁  Coffre Mystère de Kit-Chat", 17, ColGoldBright));
        gv.AddChild(MakeInkLabel("Tirez un équipement aléatoire (Commun 55%, Rare 35%, Épique 10%) ou montez le niveau d'un doublon !", 12, ColParchLight));
        gh.AddChild(gv);

        var openBtn = MakeGoldButton($"Ouvrir ({GameConstants.MysteryChestCost} Or)", 14, 165, 42);
        openBtn.Disabled = p.Gold < GameConstants.MysteryChestCost;
        openBtn.Pressed += () => { _engine.OpenMysteryChest(); _renderedModalKey = ""; };
        gh.AddChild(openBtn);
        _modalBody.AddChild(gachaCard);

        // Forge Upgrades (+1 / +2 / +3)
        _modalBody.AddChild(MakeInkLabel("Renforcer votre Équipement (+1 / +2 / +3)", 17, ColWoodBase));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 8);
        _modalBody.AddChild(grid);

        foreach (var owned in p.Inventory.Values.OrderBy(i => i.Id))
        {
            if (!_engine.Db.Equipment.TryGetValue(owned.Id, out var def)) continue;
            bool maxed = owned.UpgradeLevel >= GameConstants.MaxForgeUpgradeLevel;
            int cost = ProgressionSystem.GetForgeUpgradeCost(def, owned.UpgradeLevel);

            var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", MakeParchmentBox(10, 8, ColParchBase, ColWoodBase, 2));
            var h = new HBoxContainer();
            h.AddThemeConstantOverride("separation", 8);
            card.AddChild(h);

            h.AddChild(new TextureRect
            {
                Texture = ResolveEquipIconTexture(def.Id, def.Slot),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(40, 40),
            });
            var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            v.AddChild(MakeInkLabel($"{def.Name}  +{owned.UpgradeLevel}", 13, ColInk));
            v.AddChild(MakeInkLabel(maxed ? "Forge Maximale (+3)" : $"Prochain rang : +{owned.UpgradeLevel + 1}", 11, ColInkSoft));
            h.AddChild(v);

            string capId = def.Id;
            var btn = maxed ? MakeWoodButton("MAX", 12, 95, 32) : MakeGoldButton($"Forger ({cost})", 12, 115, 32);
            btn.Disabled = maxed || p.Gold < cost;
            btn.Pressed += () => { _engine.ForgeUpgrade(capId); _renderedModalKey = ""; };
            h.AddChild(btn);
            grid.AddChild(card);
        }

        // Spell Sanctuary Upgrades (reserved to the Forge/Sanctuary interface!)
        _modalBody.AddChild(MakeInkLabel("✨ Sanctuaire des Sorts — Améliorer votre Grimoire", 17, ColWoodBase));
        var spGrid = new GridContainer { Columns = 2 };
        spGrid.AddThemeConstantOverride("h_separation", 10);
        spGrid.AddThemeConstantOverride("v_separation", 8);
        _modalBody.AddChild(spGrid);

        foreach (string sid in GameConstants.AllSpellIds)
        {
            if (!_engine.Db.Spells.TryGetValue(sid, out var def)) continue;
            int lv = p.SpellLevels.TryGetValue(sid, out int l) ? l : 1;
            int cost = _engine.Db.GetSpellUpgradeCost(sid, lv);
            bool maxed = lv >= def.MaxLevel;

            var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", MakeParchmentBox(10, 8, ColParchBase, ColWoodBase, 2));
            var h = new HBoxContainer();
            h.AddThemeConstantOverride("separation", 8);
            card.AddChild(h);

            var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            v.AddChild(MakeInkLabel($"{def.Name} — Niv. {lv}/{def.MaxLevel}", 13, ColInk));
            v.AddChild(MakeInkLabel(def.ShortDesc, 11, ColInkSoft));
            h.AddChild(v);

            string capId = sid;
            var upBtn = maxed ? MakeWoodButton("MAX", 12, 92, 32) : MakeGoldButton($"{cost} Or", 12, 92, 32);
            upBtn.Disabled = maxed || p.Gold < cost;
            upBtn.Pressed += () => { _engine.UpgradeSpell(capId); _renderedModalKey = ""; };
            h.AddChild(upBtn);
            spGrid.AddChild(card);
        }
    }

    private void BuildJournalAndBestiaryModal()
    {
        _modalTitle.Text = _activeJournalTab == "quests" ? "📜  Journal de Quêtes" : "📖  Bestiaire de Félingard";

        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 10);
        var qTab = _activeJournalTab == "quests" ? MakeGoldButton("📜 Quêtes", 14, 140, 34) : MakeWoodButton("📜 Quêtes", 14, 140, 34);
        qTab.Pressed += () => { _activeJournalTab = "quests"; _renderedModalKey = ""; };
        var bTab = _activeJournalTab == "bestiary" ? MakeGoldButton("🐾 Bestiaire", 14, 140, 34) : MakeWoodButton("🐾 Bestiaire", 14, 140, 34);
        bTab.Pressed += () => { _activeJournalTab = "bestiary"; _renderedModalKey = ""; };
        tabs.AddChild(qTab);
        tabs.AddChild(bTab);
        _modalBody.AddChild(tabs);

        if (_activeJournalTab == "quests")
        {
            foreach (var q in _engine.Db.QuestList)
            {
                _engine.State.Quests.TryGetValue(q.Id, out var prog);
                string st = prog?.Status ?? "available";
                bool tracked = _engine.State.TrackedQuestId == q.Id;

                var card = new PanelContainer();
                card.AddThemeStyleboxOverride("panel", MakeParchmentBox(10, 10, tracked ? "#fff6d1" : ColParchBase, tracked ? ColGoldDeep : ColWoodBase, 2));
                var h = new HBoxContainer();
                card.AddChild(h);

                var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                string badge = q.IsMain ? "[Principale]" : "[Secondaire]";
                string statusStr = st switch { "completed" => "✅ Terminée", "active" => "⚡ En cours", _ => "📌 Disponible" };
                v.AddChild(MakeInkLabel($"{badge} {q.Title}  •  Niv. {q.RecommendedLevel}  —  {statusStr}", 14, ColWoodBase));
                v.AddChild(MakeInkLabel(q.Summary, 12, ColInkSoft));
                if (st == "active" && prog != null && prog.StepIndex < q.Steps.Count)
                    v.AddChild(MakeInkLabel($"Objectif : {q.Steps[prog.StepIndex].Title} ({prog.Counter}/{q.Steps[prog.StepIndex].RequiredCount})", 12, ColInk));
                h.AddChild(v);

                string capId = q.Id;
                if (st == "available")
                {
                    var acc = MakeGoldButton("Accepter", 12, 100, 34);
                    acc.Pressed += () => { _engine.AcceptQuest(capId); _renderedModalKey = ""; };
                    h.AddChild(acc);
                }
                else if (st == "active")
                {
                    var trk = tracked ? MakeWoodButton("Suivie", 12, 95, 34) : MakeGoldButton("Suivre", 12, 95, 34);
                    trk.Disabled = tracked;
                    trk.Pressed += () => { _engine.TrackQuest(capId); _renderedModalKey = ""; };
                    h.AddChild(trk);
                }
                _modalBody.AddChild(card);
            }
        }
        else
        {
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 10);
            grid.AddThemeConstantOverride("v_separation", 8);
            _modalBody.AddChild(grid);

            foreach (var e in _engine.Db.Enemies.Values.OrderBy(x => x.Level))
            {
                _engine.State.Bestiary.TryGetValue(e.TypeId, out var prog);
                bool unlocked = prog != null && prog.Unlocked;
                var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                card.AddThemeStyleboxOverride("panel", MakeParchmentBox(10, 9, unlocked ? ColParchBase : ColParchDark, e.IsBoss ? "#b91c1c" : ColWoodBase, 2));
                var v = new VBoxContainer();
                v.AddChild(MakeInkLabel(unlocked ? $"{(e.IsBoss ? "👑 " : "")}{e.Name} (Niv. {e.Level})" : "??? — Créature inconnue", 14, e.IsBoss ? "#991b1b" : ColInk));
                v.AddChild(MakeInkLabel(unlocked ? $"PV : {e.MaxHp}  •  ATQ : {e.Atk}  •  Vaincus : {prog!.DefeatedCount}" : "Explorez Félingard et l'Archipel pour découvrir cette créature.", 11, ColInkSoft));
                card.AddChild(v);
                grid.AddChild(card);
            }
        }
    }

    private void BuildMapModal()
    {
        _modalTitle.Text = "🗺  Carte de l'Archipel de Félingard";
        _worldMapControl.Visible = true;
        _modalBody.AddChild(_worldMapControl);

        var legend = MakeInkLabel("🟢 Vous   •   🟤 Navire   •   🟣/🟠 Donjons   •   🟡 Coffres & Objectif de Quête   •   Appuyez sur [M] ou [Échap] pour fermer", 12, ColInkSoft);
        legend.HorizontalAlignment = HorizontalAlignment.Center;
        _modalBody.AddChild(legend);
    }

    private void BuildPauseOptionsModal()
    {
        _modalTitle.Text = "⚙  Pause & Options";

        // Audio Sliders Card
        var audioCard = new PanelContainer();
        audioCard.AddThemeStyleboxOverride("panel", MakeParchmentBox(12, 12, ColParchBase, ColWoodBase, 2));
        var av = new VBoxContainer();
        av.AddThemeConstantOverride("separation", 8);
        av.AddChild(MakeInkLabel("Audio", 16, ColWoodBase));

        av.AddChild(MakeSliderRow("Volume Général", _audio.MasterVolume, v => _audio.SetVolumes(v, _audio.MusicVolume, _audio.SfxVolume, _audio.Muted)));
        av.AddChild(MakeSliderRow("Musique", _audio.MusicVolume, v => _audio.SetVolumes(_audio.MasterVolume, v, _audio.SfxVolume, _audio.Muted)));
        av.AddChild(MakeSliderRow("Effets Sonores", _audio.SfxVolume, v => _audio.SetVolumes(_audio.MasterVolume, _audio.MusicVolume, v, _audio.Muted)));
        audioCard.AddChild(av);
        _modalBody.AddChild(audioCard);

        // World, Weather & Gameplay Options Card
        var optCard = new PanelContainer();
        optCard.AddThemeStyleboxOverride("panel", MakeParchmentBox(12, 12, ColParchBase, ColWoodBase, 2));
        var ov = new VBoxContainer();
        ov.AddThemeConstantOverride("separation", 10);
        ov.AddChild(MakeInkLabel("Monde & Gameplay", 16, ColWoodBase));

        // Weather Selector
        var wRow = new HBoxContainer();
        wRow.AddThemeConstantOverride("separation", 6);
        wRow.AddChild(MakeInkLabel("Météo :", 14, ColInk));
        foreach (var (code, label) in new[] { ("auto", "Auto"), ("clear", "Beau temps"), ("fog", "Brouillard"), ("storm", "Tempête") })
        {
            string c = code;
            var b = _options.WeatherOverride == c ? MakeGoldButton(label, 12, 95, 30) : MakeWoodButton(label, 12, 95, 30);
            b.Pressed += () => { _options.WeatherOverride = c; _renderedModalKey = ""; };
            wRow.AddChild(b);
        }
        ov.AddChild(wRow);

        // Wildlife Density Selector
        var wlRow = new HBoxContainer();
        wlRow.AddThemeConstantOverride("separation", 6);
        wlRow.AddChild(MakeInkLabel("Densité de faune :", 14, ColInk));
        foreach (var (code, label) in new[] { ("low", "Faible"), ("normal", "Normale"), ("high", "Élevée") })
        {
            string c = code;
            var b = _options.WildlifeDensity == c ? MakeGoldButton(label, 12, 90, 30) : MakeWoodButton(label, 12, 90, 30);
            b.Pressed += () => { _options.WildlifeDensity = c; _renderedModalKey = ""; };
            wlRow.AddChild(b);
        }
        ov.AddChild(wlRow);

        // Screen Shake + Damage Numbers
        ov.AddChild(MakeSliderRow("Tremblements Caméra", _options.CameraShakeScale / 1.5f, v => _options.CameraShakeScale = v * 1.5f));

        var dmgBtn = _options.ShowDamageNumbers
            ? MakeGoldButton("Chiffres de dégâts : ACTIVÉS", 13, 240, 34)
            : MakeWoodButton("Chiffres de dégâts : DÉSACTIVÉS", 13, 240, 34);
        dmgBtn.Pressed += () => { _options.ShowDamageNumbers = !_options.ShowDamageNumbers; _renderedModalKey = ""; };
        ov.AddChild(dmgBtn);

        optCard.AddChild(ov);
        _modalBody.AddChild(optCard);

        // Action Buttons Row
        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        actions.AddThemeConstantOverride("separation", 12);

        var resume = MakeGoldButton("▶  Reprendre", 15, 145, 40);
        resume.Pressed += () => _engine.ToggleModal("pause");
        actions.AddChild(resume);

        var save = MakeWoodButton("💾  Sauvegarder", 14, 145, 40);
        save.Pressed += () => _engine.SaveGame();
        actions.AddChild(save);

        var title = MakeWoodButton("Retour au Titre", 14, 150, 40);
        title.Pressed += () => _engine.ReturnToTitle();
        actions.AddChild(title);

        var quit = MakeWoodButton("Quitter", 14, 110, 40);
        quit.Pressed += () => GetTree().Quit();
        actions.AddChild(quit);

        _modalBody.AddChild(actions);
    }

    private static HBoxContainer MakeSliderRow(string label, float initialVal, Action<float> onChanged)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        var l = MakeInkLabel(label, 13, ColInk);
        l.CustomMinimumSize = new Vector2(180, 0);
        row.AddChild(l);

        var sl = new HSlider { MinValue = 0, MaxValue = 100, Value = initialVal * 100f, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var valLbl = MakeInkLabel($"{(int)(initialVal * 100)}%", 13, ColWoodBase);
        valLbl.CustomMinimumSize = new Vector2(44, 0);
        sl.ValueChanged += v =>
        {
            valLbl.Text = $"{(int)v}%";
            onChanged((float)(v / 100.0));
        };
        row.AddChild(sl);
        row.AddChild(valLbl);
        return row;
    }

    private void BuildDefeatScreen()
    {
        _modalTitle.Text = "💀  Chat-astrophe !";
        _modalBody.AddChild(MakeInkLabel("Vous avez été terrassé au combat... mais les héros de Félingard retombent toujours sur leurs pattes !", 16, ColInk));
        var btn = MakeGoldButton("🐾  Ressusciter à Miaou-bourg", 16, 280, 46);
        btn.Pressed += () => _engine.RespawnAtVillage();
        _modalBody.AddChild(btn);
    }

    private void BuildVictoryScreen()
    {
        var st = _engine.State.RunStats;
        _modalTitle.Text = "👑  Légende de Félingard !";
        _modalBody.AddChild(MakeInkLabel("Félicitations ! Vous avez vaincu Griffe-Dragon et sauvé tout l'Archipel de Félingard !", 16, ColInk));

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 10);
        int mins = (int)(st.PlayTimeSec / 60);
        int secs = (int)(st.PlayTimeSec % 60);
        grid.AddChild(MakeStatCard("⏱ Temps de jeu", $"{mins}m {secs:00}s"));
        grid.AddChild(MakeStatCard("⚔ Ennemis vaincus", st.EnemiesDefeated.ToString()));
        grid.AddChild(MakeStatCard("🎁 Coffres ouverts", st.ChestsOpened.ToString()));
        grid.AddChild(MakeStatCard("⭐ Niveau final", $"Niv. {_engine.State.Player.Level}"));
        _modalBody.AddChild(grid);

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 14);
        var cont = MakeGoldButton("Continuer l'Exploration", 15, 210, 42);
        cont.Pressed += () => { _engine.State.ScreenMode = "playing"; _engine.State.ActiveModal = "none"; };
        var title = MakeWoodButton("Retour au Titre", 15, 175, 42);
        title.Pressed += () => _engine.ReturnToTitle();
        row.AddChild(cont);
        row.AddChild(title);
        _modalBody.AddChild(row);
    }

    private static PanelContainer MakeStatCard(string title, string value)
    {
        var c = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        c.AddThemeStyleboxOverride("panel", MakeParchmentBox(10, 12, ColParchBase, ColGoldDeep, 2));
        var v = new VBoxContainer();
        v.AddChild(MakeInkLabel(title, 12, ColInkSoft));
        v.AddChild(MakeInkLabel(value, 22, ColWoodBase));
        c.AddChild(v);
        return c;
    }

    private static Texture2D? ResolveEquipIconTexture(string itemId, string slot)
    {
        string exact = $"res://assets/icons/equip/{itemId}.png";
        if (ResourceLoader.Exists(exact)) return GlbHelper.LoadTexture(exact);
        string fallback = slot switch
        {
            "weapon" => "res://assets/icons/equip/sword_steel.png",
            "shield" => "res://assets/icons/equip/shield_knight.png",
            "helmet" => "res://assets/icons/equip/helm_bandana.png",
            "armor" => "res://assets/icons/equip/armor_tunic.png",
            "cape" => "res://assets/icons/equip/cape_traveler.png",
            _ => "res://assets/icons/equip/sword_wood.png",
        };
        return GlbHelper.LoadTexture(fallback);
    }

    // =========================================================================
    // FLOATING OUTLINED COMBAT TEXT
    // =========================================================================

    private void SpawnFloatingNumbers(List<GameEvent> events)
    {
        foreach (var ev in events)
        {
            string? text = null;
            string hex = "#ffffff";
            int size = 18;

            switch (ev.Type)
            {
                case "damage_enemy":
                    text = ev.IsCrit ? $"{(int)ev.Value}!" : $"{(int)ev.Value}";
                    hex = ev.IsCrit ? "#ffe066" : "#ffffff";
                    size = ev.IsCrit ? 26 : 19;
                    break;
                case "damage_player":
                    text = $"-{(int)ev.Value}";
                    hex = "#ff4d4d";
                    size = 22;
                    break;
                case "heal":
                    text = $"+{(int)ev.Value} PV";
                    hex = "#4ade80";
                    size = 19;
                    break;
                case "level_up":
                    text = $"★ NIVEAU {(int)ev.Value} !";
                    hex = "#ffe58a";
                    size = 26;
                    break;
                case "xp_gain":
                    text = $"+{(int)ev.Value} XP";
                    hex = "#67e8f9";
                    size = 15;
                    break;
                case "gold_gain":
                    text = $"+{(int)ev.Value} Or";
                    hex = "#facc15";
                    size = 15;
                    break;
            }

            if (text == null) continue;

            var lbl = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
            lbl.AddThemeColorOverride("font_color", Hex(hex));
            lbl.AddThemeColorOverride("font_outline_color", Hex("#1e120a"));
            lbl.AddThemeConstantOverride("outline_size", 5);
            lbl.AddThemeFontSizeOverride("font_size", size);
            _floatingLayer.AddChild(lbl);

            _floatingTexts.Add(new FloatingText
            {
                Node = lbl,
                WorldPos = new Vector3((float)ev.X + (float)GD.RandRange(-0.4, 0.4), 2.15f, (float)ev.Z),
            });
        }
    }

    private void UpdateFloatingNumbers(float dt)
    {
        for (int i = _floatingTexts.Count - 1; i >= 0; i--)
        {
            var ft = _floatingTexts[i];
            ft.Elapsed += dt;
            if (ft.Elapsed >= ft.Duration)
            {
                ft.Node.QueueFree();
                _floatingTexts.RemoveAt(i);
                continue;
            }
            ft.WorldPos += new Vector3(0f, 1.45f * dt, 0f);
            if (_camera.IsPositionBehind(ft.WorldPos))
            {
                ft.Node.Visible = false;
                continue;
            }
            ft.Node.Visible = true;
            ft.Node.Position = _camera.UnprojectPosition(ft.WorldPos) - new Vector2(28f, 12f);
            ft.Node.Modulate = new Color(1f, 1f, 1f, Mathf.Clamp(1f - ft.Elapsed / ft.Duration, 0f, 1f));
        }
    }
}
