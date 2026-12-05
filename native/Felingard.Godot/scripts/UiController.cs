using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

public partial class UiController : CanvasLayer
{
    private GameEngine _engine = null!;
    private Camera3D _camera = null!;

    // Pending spell queued by clicking a spell hotbar button (consumed cleanly in Main._Process)
    private string? _pendingSpellId;

    // Root overlays
    private Control _root = null!;
    private PanelContainer _titleOverlay = null!;
    private Button _continueBtn = null!;
    private Control _hudRoot = null!;

    // HUD widgets
    private Label _heroHeaderLabel = null!;
    private ProgressBar _hpBar = null!;
    private Label _hpLabel = null!;
    private ProgressBar _mpBar = null!;
    private Label _mpLabel = null!;
    private ProgressBar _xpBar = null!;
    private Label _zoneLabel = null!;
    private Label _questTitleLabel = null!;
    private Label _questDescLabel = null!;
    private Label _compassLabel = null!;
    private PanelContainer _bossPanel = null!;
    private Label _bossNameLabel = null!;
    private ProgressBar _bossHpBar = null!;
    private PanelContainer _interactPanel = null!;
    private Label _interactLabel = null!;
    private PanelContainer _toastPanel = null!;
    private Label _toastLabel = null!;
    private PanelContainer _dialoguePanel = null!;
    private Label _dialogueSpeaker = null!;
    private Label _dialogueBody = null!;

    private readonly Dictionary<string, (Button Btn, Label CdLabel)> _spellButtons = new();

    // Dynamic modal / end-screen overlay
    private PanelContainer _modalOverlay = null!;
    private Label _modalTitle = null!;
    private VBoxContainer _modalBody = null!;
    private string _renderedModalKey = "";

    // Floating combat numbers
    private Control _floatingLayer = null!;
    private readonly List<FloatingText> _floatingTexts = new();

    private sealed class FloatingText
    {
        public required Label Node { get; init; }
        public Vector3 WorldPos { get; set; }
        public float Elapsed { get; set; }
        public float Duration { get; init; } = 0.85f;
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

    public void Initialize(GameEngine engine, Camera3D camera)
    {
        _engine = engine;
        _camera = camera;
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

    private static Color WithAlpha(string hex, float alpha)
    {
        Color c = Color.FromHtml(hex);
        return new Color(c.R, c.G, c.B, alpha);
    }

    private static StyleBoxFlat MakeBox(string bgHex, string borderHex, int radius = 8, int pad = 10, float alpha = 0.92f)
    {
        var sb = new StyleBoxFlat
        {
            BgColor = WithAlpha(bgHex, alpha),
            BorderColor = Color.FromHtml(borderHex),
        };
        sb.SetBorderWidthAll(2);
        sb.SetCornerRadiusAll(radius);
        sb.SetContentMarginAll(pad);
        return sb;
    }

    private static ProgressBar MakeBar(string fillHex, float height = 16f)
    {
        var bar = new ProgressBar
        {
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(180f, height),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        bar.AddThemeStyleboxOverride("background", MakeBox("#141923", "#2d3748", 5, 0, 0.95f));
        var fill = new StyleBoxFlat { BgColor = Color.FromHtml(fillHex) };
        fill.SetCornerRadiusAll(4);
        bar.AddThemeStyleboxOverride("fill", fill);
        return bar;
    }

    private void BuildTitleScreen()
    {
        _titleOverlay = new PanelContainer { Name = "TitleScreen" };
        _titleOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _titleOverlay.AddThemeStyleboxOverride("panel", MakeBox("#0c1322", "#d9a441", 0, 32, 0.88f));

        var center = new CenterContainer();
        _titleOverlay.AddChild(center);

        var card = new PanelContainer { CustomMinimumSize = new Vector2(480f, 380f) };
        card.AddThemeStyleboxOverride("panel", MakeBox("#141d30", "#e5b85c", 14, 28, 0.96f));
        center.AddChild(card);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 14);
        card.AddChild(vbox);

        var title = new Label
        {
            Text = "LES CHRONIQUES DE FÉLINGARD",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        title.AddThemeFontSizeOverride("font_size", 28);
        title.AddThemeColorOverride("font_color", Color.FromHtml("#ffd166"));
        vbox.AddChild(title);

        var sub = new Label
        {
            Text = "Édition Native Godot 4 (.NET)\nAction-RPG Félin & Maritime",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        sub.AddThemeFontSizeOverride("font_size", 15);
        sub.AddThemeColorOverride("font_color", Color.FromHtml("#cbd5e1"));
        vbox.AddChild(sub);

        _continueBtn = MakeActionButton("Continuer la partie", "#2a6f4e", () => _engine.LoadSavedGame());
        vbox.AddChild(_continueBtn);

        var newBtn = MakeActionButton("Nouvelle Aventure", "#b45309", () => _engine.StartNewGame());
        vbox.AddChild(newBtn);

        var quitBtn = MakeActionButton("Quitter", "#475569", () => GetTree().Quit());
        vbox.AddChild(quitBtn);

        var controlsHint = new Label
        {
            Text = "ZQSD/Flèches : Déplacer / Naviguer   |   Clic / J : Attaquer\nEspace : Esquive   |   1-7 : Sorts   |   E : Interagir / Navire\nI : Inventaire   |   M : Carte   |   Échap : Pause",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        controlsHint.AddThemeFontSizeOverride("font_size", 12);
        controlsHint.AddThemeColorOverride("font_color", Color.FromHtml("#94a3b8"));
        vbox.AddChild(controlsHint);

        _root.AddChild(_titleOverlay);
    }

    private void BuildHud()
    {
        _hudRoot = new Control { Name = "HudRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
        _hudRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_hudRoot);

        // Top-left hero stats panel (non-interactive, click-through)
        var statsPanel = new PanelContainer
        {
            Position = new Vector2(16, 16),
            CustomMinimumSize = new Vector2(275, 0),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        statsPanel.AddThemeStyleboxOverride("panel", MakeBox("#101827", "#c49a45", 10, 12));
        _hudRoot.AddChild(statsPanel);

        var sv = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        sv.AddThemeConstantOverride("separation", 5);
        statsPanel.AddChild(sv);

        _heroHeaderLabel = new Label { Text = "Niv. 1  |  50 Or", MouseFilter = Control.MouseFilterEnum.Ignore };
        _heroHeaderLabel.AddThemeFontSizeOverride("font_size", 15);
        _heroHeaderLabel.AddThemeColorOverride("font_color", Color.FromHtml("#ffd166"));
        sv.AddChild(_heroHeaderLabel);

        _hpBar = MakeBar("#ef4444", 16f);
        sv.AddChild(_hpBar);
        _hpLabel = new Label { Text = "PV 100 / 100", MouseFilter = Control.MouseFilterEnum.Ignore };
        _hpLabel.AddThemeFontSizeOverride("font_size", 12);
        sv.AddChild(_hpLabel);

        _mpBar = MakeBar("#3b82f6", 13f);
        sv.AddChild(_mpBar);
        _mpLabel = new Label { Text = "PM 100 / 100", MouseFilter = Control.MouseFilterEnum.Ignore };
        _mpLabel.AddThemeFontSizeOverride("font_size", 12);
        sv.AddChild(_mpLabel);

        _xpBar = MakeBar("#a855f7", 8f);
        sv.AddChild(_xpBar);

        _zoneLabel = new Label { Text = "Île de Félingard", MouseFilter = Control.MouseFilterEnum.Ignore };
        _zoneLabel.AddThemeFontSizeOverride("font_size", 12);
        _zoneLabel.AddThemeColorOverride("font_color", Color.FromHtml("#93c5fd"));
        sv.AddChild(_zoneLabel);

        // Top-right quest & quick menu bar
        var rightVbox = new VBoxContainer
        {
            AnchorLeft = 1f, AnchorRight = 1f, OffsetLeft = -356f, OffsetRight = -16f, OffsetTop = 16f,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        rightVbox.AddThemeConstantOverride("separation", 8);
        _hudRoot.AddChild(rightVbox);

        var btnRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        btnRow.AddThemeConstantOverride("separation", 6);
        btnRow.AddChild(MakeHudButton("Inv [I]", () => _engine.ToggleModal("inventory")));
        btnRow.AddChild(MakeHudButton("Quêtes", () => _engine.ToggleModal("quests")));
        btnRow.AddChild(MakeHudButton("Forge", () => _engine.ToggleModal("forge")));
        btnRow.AddChild(MakeHudButton("Carte [M]", () => _engine.ToggleModal("map")));
        btnRow.AddChild(MakeHudButton("Pause", () => _engine.ToggleModal("pause")));
        rightVbox.AddChild(btnRow);

        var questPanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        questPanel.AddThemeStyleboxOverride("panel", MakeBox("#101827", "#64748b", 8, 10, 0.85f));
        var qv = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        qv.AddThemeConstantOverride("separation", 4);
        _questTitleLabel = new Label { Text = "Quête", MouseFilter = Control.MouseFilterEnum.Ignore };
        _questTitleLabel.AddThemeFontSizeOverride("font_size", 13);
        _questTitleLabel.AddThemeColorOverride("font_color", Color.FromHtml("#fcd34d"));
        _questDescLabel = new Label
        {
            Text = "",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _questDescLabel.AddThemeFontSizeOverride("font_size", 12);
        _compassLabel = new Label
        {
            Text = "",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _compassLabel.AddThemeFontSizeOverride("font_size", 11);
        _compassLabel.AddThemeColorOverride("font_color", Color.FromHtml("#38bdf8"));
        qv.AddChild(_questTitleLabel);
        qv.AddChild(_questDescLabel);
        qv.AddChild(_compassLabel);
        questPanel.AddChild(qv);
        rightVbox.AddChild(questPanel);

        // Top-center Boss HP bar (click-through)
        _bossPanel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, OffsetLeft = -220f, OffsetRight = 220f, OffsetTop = 16f,
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _bossPanel.AddThemeStyleboxOverride("panel", MakeBox("#1e1014", "#f97316", 10, 10));
        var bv = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _bossNameLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _bossNameLabel.AddThemeFontSizeOverride("font_size", 16);
        _bossNameLabel.AddThemeColorOverride("font_color", Color.FromHtml("#fdba74"));
        _bossHpBar = MakeBar("#ea580c", 18f);
        bv.AddChild(_bossNameLabel);
        bv.AddChild(_bossHpBar);
        _bossPanel.AddChild(bv);
        _hudRoot.AddChild(_bossPanel);

        // Interact badge (click-through so it never blocks clicking enemies nearby)
        _interactPanel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
            OffsetLeft = -190f, OffsetRight = 190f, OffsetTop = -142f, OffsetBottom = -102f,
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _interactPanel.AddThemeStyleboxOverride("panel", MakeBox("#172554", "#60a5fa", 8, 8));
        _interactLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _interactLabel.AddThemeFontSizeOverride("font_size", 14);
        _interactPanel.AddChild(_interactLabel);
        _hudRoot.AddChild(_interactPanel);

        // Toast banner (click-through)
        _toastPanel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, OffsetLeft = -220f, OffsetRight = 220f, OffsetTop = 92f,
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _toastPanel.AddThemeStyleboxOverride("panel", MakeBox("#142238", "#ffd166", 8, 8));
        _toastLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _toastLabel.AddThemeFontSizeOverride("font_size", 14);
        _toastLabel.AddThemeColorOverride("font_color", Color.FromHtml("#fef08a"));
        _toastPanel.AddChild(_toastLabel);
        _hudRoot.AddChild(_toastPanel);

        // Bottom-center 7-spell hotbar (buttons never hold keyboard focus!)
        var hotbarPanel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
            OffsetLeft = -345f, OffsetRight = 345f, OffsetTop = -84f, OffsetBottom = -14f,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        hotbarPanel.AddThemeStyleboxOverride("panel", MakeBox("#0f172a", "#c49a45", 10, 8, 0.9f));
        var hbox = new HBoxContainer();
        hbox.AddThemeConstantOverride("separation", 6);
        hotbarPanel.AddChild(hbox);

        int idx = 1;
        foreach (var sp in _engine.Db.SpellList)
        {
            string sId = sp.Id;
            var cell = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            var btn = new Button
            {
                Text = $"[{idx}] {sp.Name.Split('-')[0]}",
                CustomMinimumSize = new Vector2(88f, 38f),
                TooltipText = $"{sp.Name} ({sp.MpCost} PM) - {sp.ShortDesc}",
                FocusMode = Control.FocusModeEnum.None,
            };
            btn.AddThemeFontSizeOverride("font_size", 11);
            btn.Pressed += () => _pendingSpellId = sId;

            var cd = new Label
            {
                Text = $"{sp.MpCost} PM",
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            cd.AddThemeFontSizeOverride("font_size", 10);
            cd.AddThemeColorOverride("font_color", Color.FromHtml("#93c5fd"));
            cell.AddChild(btn);
            cell.AddChild(cd);
            hbox.AddChild(cell);
            _spellButtons[sId] = (btn, cd);
            idx++;
        }
        _hudRoot.AddChild(hotbarPanel);
    }

    private void BuildDialogueBox()
    {
        _dialoguePanel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
            OffsetLeft = -380f, OffsetRight = 380f, OffsetTop = -215f, OffsetBottom = -28f,
            Visible = false,
        };
        _dialoguePanel.AddThemeStyleboxOverride("panel", MakeBox("#131c2e", "#e5b85c", 12, 18, 0.96f));
        var dv = new VBoxContainer();
        dv.AddThemeConstantOverride("separation", 8);
        _dialogueSpeaker = new Label();
        _dialogueSpeaker.AddThemeFontSizeOverride("font_size", 18);
        _dialogueSpeaker.AddThemeColorOverride("font_color", Color.FromHtml("#ffd166"));
        _dialogueBody = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(0, 74f) };
        _dialogueBody.AddThemeFontSizeOverride("font_size", 15);
        var nextBtn = MakeHudButton("Continuer [E / Espace]", () => _engine.AdvanceDialogue());
        dv.AddChild(_dialogueSpeaker);
        dv.AddChild(_dialogueBody);
        dv.AddChild(nextBtn);
        _dialoguePanel.AddChild(dv);
        _root.AddChild(_dialoguePanel);
    }

    private void BuildModalOverlay()
    {
        _modalOverlay = new PanelContainer { Name = "ModalOverlay", Visible = false };
        _modalOverlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _modalOverlay.AddThemeStyleboxOverride("panel", MakeBox("#090d16", "#334155", 0, 32, 0.78f));

        var center = new CenterContainer();
        _modalOverlay.AddChild(center);

        var card = new PanelContainer { CustomMinimumSize = new Vector2(700f, 480f) };
        card.AddThemeStyleboxOverride("panel", MakeBox("#111a2c", "#d9a441", 12, 18, 0.97f));
        center.AddChild(card);

        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 10);
        card.AddChild(outer);

        var header = new HBoxContainer();
        _modalTitle = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _modalTitle.AddThemeFontSizeOverride("font_size", 22);
        _modalTitle.AddThemeColorOverride("font_color", Color.FromHtml("#ffd166"));
        var closeBtn = MakeHudButton("Fermer [Échap]", () =>
        {
            if (_engine.State.ScreenMode == "paused") _engine.ToggleModal("pause");
            else _engine.State.ActiveModal = "none";
        });
        header.AddChild(_modalTitle);
        header.AddChild(closeBtn);
        outer.AddChild(header);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 390f) };
        _modalBody = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _modalBody.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_modalBody);
        outer.AddChild(scroll);

        _root.AddChild(_modalOverlay);
    }

    public void Sync(float dt, List<GameEvent> events)
    {
        var s = _engine.State;
        _titleOverlay.Visible = s.ScreenMode == "title";
        _continueBtn.Visible = s.HasSaveFile;
        _hudRoot.Visible = s.ScreenMode != "title";

        // Spawn floating damage/heal texts
        foreach (var ev in events)
        {
            if (ev.Type is "damage_enemy" or "damage_player" or "player_heal" or "pickup_gold" or "level_up" or "perfect_dodge" or "enemy_staggered" && !string.IsNullOrEmpty(ev.Text))
            {
                Color col = ev.Type switch
                {
                    "damage_player" => Color.FromHtml("#ff4d4d"),
                    "player_heal" => Color.FromHtml("#4ade80"),
                    "pickup_gold" or "level_up" => Color.FromHtml("#ffd166"),
                    "perfect_dodge" => Color.FromHtml("#38bdf8"),
                    _ => ev.IsCrit ? Color.FromHtml("#facc15") : Colors.White,
                };
                SpawnFloatingText(ev.Text, new Vector3((float)ev.X, 1.8f, (float)ev.Z), col, ev.IsCrit ? 22 : 16);
            }
        }
        UpdateFloatingTexts(dt);

        if (s.ScreenMode == "title") return;

        // Update HUD stats
        var p = s.Player;
        string keyTag = p.HasRunicKey ? "  |  Clé Runique" : "";
        _heroHeaderLabel.Text = $"Niv. {p.Level}  |  {p.Gold} Or  |  ATQ {p.Stats.Atk}  MAG {p.Stats.Mag}{keyTag}";
        _hpBar.MaxValue = p.MaxHp; _hpBar.Value = p.Hp;
        _hpLabel.Text = p.ShieldHp > 0 ? $"PV {p.Hp} / {p.MaxHp} (+{(int)p.ShieldHp} Bouclier)" : $"PV {p.Hp} / {p.MaxHp}";
        _mpBar.MaxValue = p.MaxMp; _mpBar.Value = p.Mp;
        _mpLabel.Text = $"PM {p.Mp} / {p.MaxMp}";
        _xpBar.MaxValue = p.XpToNext; _xpBar.Value = p.Xp;

        string locName = s.ZoneId == "overworld"
            ? (s.Ship.IsSailing ? "En mer — Archipel de Félingard" : _engine.Shoreline.GetProfile(s.IslandId).Name)
            : (_engine.Db.DungeonsFile.Dungeons.TryGetValue(s.ZoneId, out var dd) ? dd.Name : s.ZoneId);
        _zoneLabel.Text = locName;

        // Active quest tracker + live directional compass
        if (!string.IsNullOrEmpty(s.TrackedQuestId)
            && s.Quests.TryGetValue(s.TrackedQuestId, out var qp)
            && _engine.Db.Quests.TryGetValue(s.TrackedQuestId, out var qd)
            && qp.Status == "active" && qp.StepIndex < qd.Steps.Count)
        {
            var step = qd.Steps[qp.StepIndex];
            _questTitleLabel.Text = qd.Title;
            _questDescLabel.Text = $"{step.Description} ({qp.Counter}/{step.RequiredCount})";
        }
        else
        {
            _questTitleLabel.Text = "Aventure Libre";
            _questDescLabel.Text = "Explorez les 8 îles de Félingard !";
        }

        double refX = s.Ship.IsSailing ? s.Ship.X : p.X;
        double refZ = s.Ship.IsSailing ? s.Ship.Z : p.Z;
        var compassParts = new List<string>();
        if (s.QuestMarker != null && s.QuestMarker.ZoneId == s.ZoneId)
        {
            string dir = FormatDirection(refX, refZ, s.QuestMarker.X, s.QuestMarker.Z, out double dist);
            compassParts.Add($"Objectif : {dir} ({dist:F0}m)");
        }
        if (s.ZoneId == "overworld" && !s.Ship.IsSailing)
        {
            string sDir = FormatDirection(refX, refZ, s.Ship.X, s.Ship.Z, out double sDist);
            compassParts.Add($"Navire : {sDir} ({sDist:F0}m)");
        }
        _compassLabel.Text = string.Join("  |  ", compassParts);
        _compassLabel.Visible = compassParts.Count > 0;

        // Boss bar
        var boss = s.Enemies.FirstOrDefault(e => e.IsBoss && e.State != "dead" && e.Aggroed);
        _bossPanel.Visible = boss != null;
        if (boss != null)
        {
            _bossNameLabel.Text = boss.Phase >= 2 ? $"{boss.Name} (Phase 2)" : boss.Name;
            _bossHpBar.MaxValue = boss.MaxHp;
            _bossHpBar.Value = boss.Hp;
        }

        // Spell hotbar cooldowns
        foreach (var sp in _engine.Db.SpellList)
        {
            if (!_spellButtons.TryGetValue(sp.Id, out var pair)) continue;
            double cd = p.SpellCooldowns.GetValueOrDefault(sp.Id, 0);
            pair.Btn.Disabled = cd > 0 || p.Mp < sp.MpCost || s.Ship.IsSailing;
            pair.CdLabel.Text = cd > 0 ? $"{cd:F1}s" : $"{sp.MpCost} PM";
        }

        // Interact prompt & toast
        _interactPanel.Visible = s.NearbyInteractable != null && !s.Dialogue.Active && s.ActiveModal == "none";
        if (s.NearbyInteractable != null) _interactLabel.Text = s.NearbyInteractable.Label;

        _toastPanel.Visible = !string.IsNullOrEmpty(s.LastToastText) && s.LastToastTimer > 0;
        if (s.LastToastText != null) _toastLabel.Text = s.LastToastText;

        // Dialogue box
        _dialoguePanel.Visible = s.Dialogue.Active && s.Dialogue.CurrentIndex < s.Dialogue.Lines.Count;
        if (_dialoguePanel.Visible)
        {
            var line = s.Dialogue.Lines[s.Dialogue.CurrentIndex];
            _dialogueSpeaker.Text = line.Speaker;
            _dialogueBody.Text = line.Text;
        }

        // Modals & end screens
        string modalKey = s.ScreenMode is "defeat" or "victory" ? s.ScreenMode : s.ActiveModal;
        _modalOverlay.Visible = modalKey != "none";
        if (_modalOverlay.Visible)
        {
            string stateSig = $"{modalKey}_{p.Gold}_{p.Inventory.Count}_{s.Quests.Values.Count(q => q.Status == "active")}_{string.Join(",", p.Equipped.Values)}";
            if (_renderedModalKey != stateSig)
            {
                _renderedModalKey = stateSig;
                PopulateModal(modalKey);
            }
        }
        else
        {
            _renderedModalKey = "";
        }
    }

    private static string FormatDirection(double fromX, double fromZ, double toX, double toZ, out double dist)
    {
        double dx = toX - fromX;
        double dz = toZ - fromZ;
        dist = Math.Sqrt(dx * dx + dz * dz);
        if (dist < 2.5) return "Ici";
        // -Z is North, +Z is South, +X is East, -X is West
        double deg = Math.Atan2(dx, -dz) * (180.0 / Math.PI);
        if (deg < 0) deg += 360.0;
        int sector = (int)Math.Round(deg / 45.0) % 8;
        return sector switch
        {
            0 => "Nord",
            1 => "Nord-Est",
            2 => "Est",
            3 => "Sud-Est",
            4 => "Sud",
            5 => "Sud-Ouest",
            6 => "Ouest",
            _ => "Nord-Ouest",
        };
    }

    private void PopulateModal(string key)
    {
        foreach (Node child in _modalBody.GetChildren()) child.QueueFree();
        var s = _engine.State;
        var p = s.Player;

        switch (key)
        {
            case "inventory":
                _modalTitle.Text = "Inventaire & Sorts";
                AddSectionLabel($"Statistiques : ATQ {p.Stats.Atk} | MAG {p.Stats.Mag} | DÉF {p.Stats.Def} | CRIT {(int)(p.Stats.CritChance * 100)}%");
                foreach (var kv in p.Inventory)
                {
                    if (!_engine.Db.Equipment.TryGetValue(kv.Key, out var def)) continue;
                    bool equipped = p.Equipped.TryGetValue(def.Slot, out var eqId) && eqId == kv.Key;
                    string idCopy = kv.Key;
                    AddRow(
                        $"{def.Name} (Niv.{kv.Value.Level} +{kv.Value.UpgradeLevel}) [{def.Slot}]",
                        equipped ? "Équipé" : "Équiper",
                        equipped,
                        () => { _engine.EquipItem(idCopy); _renderedModalKey = ""; });
                }
                AddSectionLabel("--- Améliorer les Sorts ---");
                foreach (var sp in _engine.Db.SpellList)
                {
                    int lv = p.SpellLevels.GetValueOrDefault(sp.Id, 1);
                    int cost = _engine.Db.GetSpellUpgradeCost(sp.Id, lv);
                    string sId = sp.Id;
                    AddRow(
                        $"{sp.Name} (Niv. {lv}/{sp.MaxLevel})",
                        lv >= sp.MaxLevel ? "MAX" : $"Améliorer ({cost} or)",
                        lv >= sp.MaxLevel || p.Gold < cost,
                        () => { _engine.UpgradeSpell(sId); _renderedModalKey = ""; });
                }
                break;

            case "forge":
                _modalTitle.Text = $"Forge de Kit-Chat ({p.Gold} Or)";
                AddRow("Coffre Mystère de Kit-Chat (objet aléatoire)", $"Ouvrir ({GameConstants.MysteryChestCost} or)",
                    p.Gold < GameConstants.MysteryChestCost,
                    () => { _engine.OpenMysteryChest(); _renderedModalKey = ""; });
                AddSectionLabel("--- Forger l'Équipement Possédé ---");
                foreach (var kv in p.Inventory)
                {
                    if (!_engine.Db.Equipment.TryGetValue(kv.Key, out var def)) continue;
                    int cost = ProgressionSystem.GetForgeUpgradeCost(def, kv.Value.UpgradeLevel);
                    bool max = kv.Value.UpgradeLevel >= GameConstants.MaxForgeUpgradeLevel;
                    string idCopy = kv.Key;
                    AddRow(
                        $"{def.Name} (+{kv.Value.UpgradeLevel}/{GameConstants.MaxForgeUpgradeLevel})",
                        max ? "MAX" : $"Forger ({cost} or)",
                        max || p.Gold < cost,
                        () => { _engine.ForgeUpgrade(idCopy); _renderedModalKey = ""; });
                }
                break;

            case "quests":
                _modalTitle.Text = "Journal des Quêtes";
                foreach (var q in _engine.Db.QuestList)
                {
                    if (!s.Quests.TryGetValue(q.Id, out var qp)) continue;
                    string qId = q.Id;
                    string btnText = qp.Status == "available" ? "Accepter"
                        : qp.Status == "completed" ? "Terminée"
                        : s.TrackedQuestId == q.Id ? "Suivie" : "Suivre";
                    AddRow(
                        $"{q.Title} [{qp.Status}] - {q.Summary}",
                        btnText,
                        qp.Status == "completed" || s.TrackedQuestId == q.Id,
                        () =>
                        {
                            if (qp.Status == "available") _engine.AcceptQuest(qId);
                            else _engine.TrackQuest(qId);
                            _renderedModalKey = "";
                        });
                }
                break;

            case "map":
                _modalTitle.Text = "Carte de l'Archipel de Félingard (8 Îles)";
                double rx = s.Ship.IsSailing ? s.Ship.X : p.X;
                double rz = s.Ship.IsSailing ? s.Ship.Z : p.Z;
                AddSectionLabel($"Position : ({rx:F0}, {rz:F0})  |  Navire : ({s.Ship.X:F0}, {s.Ship.Z:F0})");
                foreach (string islId in GameConstants.AllIslandIds)
                {
                    var prof = _engine.Shoreline.GetProfile(islId);
                    bool current = s.IslandId == islId && s.ZoneId == "overworld" && !s.Ship.IsSailing;
                    string dir = FormatDirection(rx, rz, prof.CenterX, prof.CenterZ, out double dist);
                    AddSectionLabel($"{(current ? "★ " : "• ")}{prof.Name} — {dir} ({dist:F0}m)");
                }
                break;

            case "pause":
                _modalTitle.Text = "Pause";
                _modalBody.AddChild(MakeActionButton("Reprendre", "#2563eb", () => _engine.ToggleModal("pause")));
                _modalBody.AddChild(MakeActionButton("Sauvegarder la partie", "#15803d", () => _engine.SaveGame()));
                _modalBody.AddChild(MakeActionButton("Retour au Menu Principal", "#b45309", () => _engine.ReturnToTitle()));
                _modalBody.AddChild(MakeActionButton("Quitter le jeu", "#991b1b", () => GetTree().Quit()));
                break;

            case "defeat":
                _modalTitle.Text = "Vous êtes tombé au combat...";
                AddSectionLabel("Miaou-sprit peut vous ramener sain et sauf à Miaou-bourg !");
                _modalBody.AddChild(MakeActionButton("Renaître à Miaou-bourg", "#15803d", () => _engine.RespawnAtVillage()));
                _modalBody.AddChild(MakeActionButton("Retour au Titre", "#475569", () => _engine.ReturnToTitle()));
                break;

            case "victory":
                _modalTitle.Text = "VICTOIRE ! Félingard est sauvé !";
                AddSectionLabel($"Temps de jeu : {(int)s.RunStats.PlayTimeSec}s | Ennemis vaincus : {s.RunStats.EnemiesDefeated} | Coffres : {s.RunStats.ChestsOpened}");
                _modalBody.AddChild(MakeActionButton("Continuer l'exploration", "#2563eb", () => { s.ScreenMode = "playing"; }));
                _modalBody.AddChild(MakeActionButton("Retour au Titre", "#b45309", () => _engine.ReturnToTitle()));
                break;
        }
    }

    private void AddSectionLabel(string text)
    {
        var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        l.AddThemeFontSizeOverride("font_size", 14);
        l.AddThemeColorOverride("font_color", Color.FromHtml("#e2e8f0"));
        _modalBody.AddChild(l);
    }

    private void AddRow(string text, string actionLabel, bool disabled, Action onClick)
    {
        var row = new HBoxContainer();
        var lbl = new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        lbl.AddThemeFontSizeOverride("font_size", 13);
        var btn = MakeHudButton(actionLabel, onClick);
        btn.Disabled = disabled;
        row.AddChild(lbl);
        row.AddChild(btn);
        _modalBody.AddChild(row);
    }

    private static Button MakeActionButton(string text, string bgHex, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(0, 42f),
            FocusMode = Control.FocusModeEnum.None,
        };
        btn.AddThemeFontSizeOverride("font_size", 16);
        btn.AddThemeStyleboxOverride("normal", MakeBox(bgHex, "#fde68a", 8, 10));
        btn.Pressed += onClick;
        return btn;
    }

    private static Button MakeHudButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(64f, 30f),
            FocusMode = Control.FocusModeEnum.None,
        };
        btn.AddThemeFontSizeOverride("font_size", 12);
        btn.Pressed += onClick;
        return btn;
    }

    private void SpawnFloatingText(string text, Vector3 worldPos, Color color, int fontSize)
    {
        var lbl = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        lbl.AddThemeFontSizeOverride("font_size", fontSize);
        lbl.AddThemeColorOverride("font_color", color);
        _floatingLayer.AddChild(lbl);
        _floatingTexts.Add(new FloatingText { Node = lbl, WorldPos = worldPos });
    }

    private void UpdateFloatingTexts(float dt)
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
            ft.WorldPos += new Vector3(0, 1.35f * dt, 0);
            if (_camera.IsPositionBehind(ft.WorldPos))
            {
                ft.Node.Visible = false;
            }
            else
            {
                ft.Node.Visible = true;
                ft.Node.Position = _camera.UnprojectPosition(ft.WorldPos) - new Vector2(20, 10);
                ft.Node.Modulate = new Color(1, 1, 1, 1f - ft.Elapsed / ft.Duration);
            }
        }
    }
}
