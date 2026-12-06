using Felingard.Core.Data;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Renders Hero (exact 2.5D tilted paper-doll cutout with animated spritesheets + dynamically sized
/// and body-calibrated equipment overlays + weapon-style-aware combo swing animation + billowing cape +
/// belt lantern + Regen/Aegis rings), Miaou-sprit companion, and ALL 17 3D Enemy & Boss GLB models
/// with hardened visibility, exact proportions, camera-aligned draining HP + Stagger bars, and death fade!
/// </summary>
public partial class EntityRenderer : Node3D
{
    private const float SpriteTiltX = -0.48f; // Exact Cat Quest paper-cutout lean
    private const float HeroHeightMeters = 3.18f;
    private const float HeroPixelSize = HeroHeightMeters / 512f; // 512px per frame

    private GameDatabase _db = null!;
    private float _time;

    // --- Hero 2.5D Paper-Doll ---
    private Node3D _heroRoot = null!;
    private Node3D _heroTiltPivot = null!;
    private Sprite3D _heroBody = null!;
    private Node3D _capePivot = null!;
    private Sprite3D _equipCape = null!;
    private Sprite3D _equipArmor = null!;
    private Sprite3D _equipHelmet = null!;
    private Sprite3D _equipShield = null!;
    private Sprite3D _equipWeapon = null!;
    private Node3D _weaponPivot = null!;
    private OmniLight3D _heroLantern = null!;
    private MeshInstance3D _regenRing = null!;
    private MeshInstance3D _aegisDome = null!;
    private MeshInstance3D _spellCastHalo = null!;

    // Translucent AAA dodge-roll afterimage ghosts
    private sealed class AfterimageGhost
    {
        public required Sprite3D Sprite { get; init; }
        public float Life { get; set; }
        public float MaxLife { get; set; } = 0.26f;
        public Color BaseColor { get; set; } = Color.FromHtml("#7dd3fc");
    }
    private readonly AfterimageGhost[] _afterimages = new AfterimageGhost[6];
    private int _afterimageIdx;
    private float _afterimageCooldown;

    private Texture2D? _texHeroIdle;
    private Texture2D? _texHeroWalk;
    private Texture2D? _texHeroAttack;
    private Texture2D? _texHeroRoll;
    private string _currentHeroAnim = "";
    private float _heroAnimTimer;
    private string _lastEquippedSig = "";
    private float _heroFlipSmooth = 1f;
    private float _activeAttackDuration = 0.26f;
    private double _lastTrackedAttackTimer;
    private float _heroLandingSquash;

    // Dynamic rest anchors auto-calibrated at runtime from the actual cat sprite's alpha silhouette!
    private Vector3 _capePivotRestPos = new(-0.08f, 0.96f, -0.055f);
    private Vector3 _armorRestPos = new(0.0f, 0.72f, 0.035f);
    private Vector3 _helmetRestPos = new(0.0f, 1.38f, 0.055f);
    private Vector3 _shieldRestPos = new(-0.36f, 0.78f, 0.068f);
    private Vector3 _weaponPivotRestPos = new(0.35f, 0.80f, 0.088f);
    private float _heroVisibleHeight = 1.92f;
    private float _heroVisibleWidth = 1.18f;

    // Per-clip center delta so clothes stay locked on the cat across idle, walk, and attack spritesheets
    private Vector2 _walkClipShift = Vector2.Zero;
    private Vector2 _attackClipShift = Vector2.Zero;

    // --- Companion Miaou-sprit ---
    private Node3D _companionRoot = null!;
    private Sprite3D _companionSprite = null!;
    private MeshInstance3D _companionHalo = null!;
    private MultiMeshInstance3D _companionSparkles = null!;
    private MultiMesh _sparkleMm = null!;
    private const int SparkleCount = 12;
    private float _companionAnimTime;

    // --- Enemies & Bosses ---
    private readonly Dictionary<string, EnemyVisual> _enemies = new(StringComparer.Ordinal);

    private sealed class EnemyVisual
    {
        public required Node3D Root { get; init; }
        public required GlbHelper.NormalizedGlb? Model { get; init; }
        public required Node3D HpBarRoot { get; init; }
        public required MeshInstance3D HpBarFill { get; init; }
        public required MeshInstance3D StaggerBarFill { get; init; }
        public required float BarWidth { get; init; }
        public required MeshInstance3D[] StatusPips { get; init; }
        public Node3D? Phase2Aura { get; set; }
        public Node3D? RatSwarm { get; set; }
        public MeshInstance3D? StaggerHalo { get; set; }
        public float TargetHeight { get; init; }
        public float BaseScale { get; init; }
        public string LastAnim { get; set; } = "";
        public float RecoilImpulse { get; set; }
        public double LastHitFlash { get; set; }
    }

    private static readonly Dictionary<string, Color> StatusColors = new()
    {
        ["burn"] = Color.FromHtml("#ff6b2b"),
        ["chill"] = Color.FromHtml("#38bdf8"),
        ["poison"] = Color.FromHtml("#4ade80"),
        ["bleed"] = Color.FromHtml("#f43f5e"),
        ["stun"] = Color.FromHtml("#facc15"),
        ["shock"] = Color.FromHtml("#fde047"),
        ["curse"] = Color.FromHtml("#a855f7"),
    };

    public void Initialize(GameDatabase db)
    {
        _db = db;
        BuildHero();
        BuildCompanion();
    }

    private void BuildHero()
    {
        _texHeroIdle = GlbHelper.LoadTexture("res://assets/characters/hero_base_idle_sheet.png");
        _texHeroWalk = GlbHelper.LoadTexture("res://assets/characters/hero_base_walk_sheet.png");
        _texHeroAttack = GlbHelper.LoadTexture("res://assets/characters/hero_base_attack_sheet.png");
        _texHeroRoll = GlbHelper.LoadTexture("res://assets/characters/hero_base_roll_sheet.png");

        _heroRoot = new Node3D { Name = "HeroRoot" };
        AddChild(_heroRoot);

        // Ground contact shadow
        _heroRoot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.72f, BottomRadius = 0.72f, Height = 0.02f, RadialSegments = 18 },
            Position = new Vector3(0f, 0.03f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.05f, 0.04f, 0.06f, 0.42f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        _heroTiltPivot = new Node3D
        {
            Name = "HeroTiltPivot",
            Rotation = new Vector3(SpriteTiltX, 0f, 0f),
        };
        _heroRoot.AddChild(_heroTiltPivot);

        // Measure exact opaque pixel bounds of hero sprites so feet touch Y=0 and all clothing
        // anchors (forehead below ears, snug torso, shoulder cape collar, paws) fit with surgical precision!
        Vector3 heroBodyPos = CalibrateHeroAnchorsFromSprite(_texHeroIdle, _texHeroWalk, _texHeroAttack);

        _heroBody = new Sprite3D
        {
            Name = "HeroBody",
            Texture = _texHeroIdle,
            Hframes = 6,
            Vframes = 5,
            PixelSize = HeroPixelSize,
            Centered = true,
            Position = heroBodyPos,
            AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
            Shaded = false,
            DoubleSided = true,
            RenderPriority = 1,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };
        _heroTiltPivot.AddChild(_heroBody);

        // Shoulder-anchored flowing cape pivot so the cape swings & billows naturally behind the shoulders!
        _capePivot = new Node3D { Name = "CapePivot", Position = _capePivotRestPos };
        _heroTiltPivot.AddChild(_capePivot);
        _equipCape = MakeEquipSprite("EquipCape", Vector3.Zero, renderPriority: 0);
        _capePivot.AddChild(_equipCape);

        // Snug torso armor, forehead-fitted helmet (leaving cat ears clearly visible!), off-hand shield & paw weapon
        _equipArmor = MakeEquipSprite("EquipArmor", _armorRestPos, renderPriority: 2);
        _heroTiltPivot.AddChild(_equipArmor);

        _equipHelmet = MakeEquipSprite("EquipHelmet", _helmetRestPos, renderPriority: 3);
        _heroTiltPivot.AddChild(_equipHelmet);

        _equipShield = MakeEquipSprite("EquipShield", _shieldRestPos, renderPriority: 4);
        _heroTiltPivot.AddChild(_equipShield);

        _weaponPivot = new Node3D { Name = "WeaponPivot", Position = _weaponPivotRestPos };
        _heroTiltPivot.AddChild(_weaponPivot);
        _equipWeapon = MakeEquipSprite("EquipWeapon", new Vector3(0.24f, 0.26f, 0f), renderPriority: 5);
        _weaponPivot.AddChild(_equipWeapon);

        // Warm belt lantern (illuminates hero at night & inside dark dungeons)
        _heroLantern = new OmniLight3D
        {
            Name = "HeroLantern",
            Position = new Vector3(0f, 1.45f, 0.65f),
            LightColor = Color.FromHtml("#ffcf7d"),
            LightEnergy = 0f,
            OmniRange = 9.5f,
            Visible = false,
        };
        _heroRoot.AddChild(_heroLantern);

        // Regen green aura ring
        _regenRing = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.95f, OuterRadius = 1.12f, Rings = 24, RingSegments = 8 },
            Position = new Vector3(0f, 0.14f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#4ade80"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#22c55e"),
                EmissionEnergyMultiplier = 1.6f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
            Visible = false,
        };
        _heroRoot.AddChild(_regenRing);

        // Aegis Purr translucent golden-cyan shield dome
        _aegisDome = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 1.38f, RadialSegments = 20, Rings = 12 },
            Position = new Vector3(0f, 1.15f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.45f, 0.88f, 1.0f, 0.24f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#fde047"),
                EmissionEnergyMultiplier = 0.75f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _heroRoot.AddChild(_aegisDome);

        // Heroic spell-casting arcane channeling halo under paws
        _spellCastHalo = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.82f, OuterRadius = 1.24f, Rings = 28, RingSegments = 8 },
            Position = new Vector3(0f, 0.18f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.55f, 0.88f, 1.0f, 0.85f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#60a5fa"),
                EmissionEnergyMultiplier = 2.4f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _heroRoot.AddChild(_spellCastHalo);

        // Pool of 6 translucent AAA dodge-roll afterimage ghosts in world space
        for (int i = 0; i < _afterimages.Length; i++)
        {
            var ghost = new Sprite3D
            {
                Name = $"HeroAfterimage_{i}",
                Texture = _texHeroRoll ?? _texHeroIdle,
                Hframes = 5,
                Vframes = 3,
                PixelSize = HeroPixelSize,
                Centered = true,
                Rotation = new Vector3(SpriteTiltX, 0f, 0f),
                AlphaCut = SpriteBase3D.AlphaCutMode.Disabled,
                Shaded = false,
                DoubleSided = true,
                RenderPriority = 0,
                Visible = false,
            };
            AddChild(ghost);
            _afterimages[i] = new AfterimageGhost { Sprite = ghost };
        }
    }

    private static Sprite3D MakeEquipSprite(string name, Vector3 pos, int renderPriority) => new()
    {
        Name = name,
        PixelSize = 0.004f,
        Centered = true,
        Position = pos,
        AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
        Shaded = false,
        DoubleSided = true,
        RenderPriority = renderPriority,
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        Visible = false,
    };

    private Vector3 CalibrateHeroAnchorsFromSprite(Texture2D? idleSheet, Texture2D? walkSheet, Texture2D? attackSheet)
    {
        // Exact fallback from assets_manifest.json: groundLineRatio = 0.87109375 (446/512)
        float feetRatioY = 0.87109375f;
        float topRatioY = 0.24f;
        float centerRatioX = 0.50f;
        float widthRatio = 0.38f;
        float idleMidY = (feetRatioY + topRatioY) * 0.5f;

        if (idleSheet != null && TryMeasureOpaqueRegion(idleSheet, 6, 5, out var box))
        {
            feetRatioY = box.MaxY;
            topRatioY = box.MinY;
            centerRatioX = (box.MinX + box.MaxX) * 0.5f;
            widthRatio = Mathf.Clamp(box.MaxX - box.MinX, 0.24f, 0.72f);
            idleMidY = (box.MinY + box.MaxY) * 0.5f;
        }

        // Measure posture offsets between idle, walk, and attack spritesheets so gear never drifts!
        if (walkSheet != null && TryMeasureOpaqueRegion(walkSheet, 6, 5, out var wBox))
        {
            float wCx = (wBox.MinX + wBox.MaxX) * 0.5f;
            float wMidY = (wBox.MinY + wBox.MaxY) * 0.5f;
            _walkClipShift = new Vector2(
                Mathf.Clamp((wCx - centerRatioX) * HeroHeightMeters, -0.18f, 0.18f),
                Mathf.Clamp(-(wMidY - idleMidY) * HeroHeightMeters, -0.14f, 0.14f));
        }
        if (attackSheet != null && TryMeasureOpaqueRegion(attackSheet, 5, 3, out var aBox))
        {
            float aCx = (aBox.MinX + aBox.MaxX) * 0.5f;
            float aMidY = (aBox.MinY + aBox.MaxY) * 0.5f;
            _attackClipShift = new Vector2(
                Mathf.Clamp((aCx - centerRatioX) * HeroHeightMeters, -0.22f, 0.22f),
                Mathf.Clamp(-(aMidY - idleMidY) * HeroHeightMeters, -0.16f, 0.16f));
        }

        // Place Sprite3D so the bottom of the cat's paws (feetRatioY) rests cleanly on Y = 0.0
        float bodyY = (feetRatioY - 0.5f) * HeroHeightMeters;
        float bodyX = -(centerRatioX - 0.5f) * HeroHeightMeters;

        _heroVisibleHeight = Mathf.Clamp((feetRatioY - topRatioY) * HeroHeightMeters, 1.35f, 2.75f);
        _heroVisibleWidth = Mathf.Clamp(widthRatio * HeroHeightMeters, 0.85f, 1.85f);

        // Precise anatomical Cat Quest proportions:
        // - Helmet sits cleanly on the brow/crown (0.712) so pointed cat ears remain unmistakably visible!
        // - Armor hugs the torso core (0.365) without floating past the shoulders.
        // - Cape pivots right at the shoulder collar (0.505) behind the cat's back.
        // - Shield & weapon lock tightly to off-hand and main-hand paws.
        float torsoY = _heroVisibleHeight * 0.365f;
        float shoulderCollarY = _heroVisibleHeight * 0.505f;
        float headBrowY = _heroVisibleHeight * 0.712f;
        float handY = _heroVisibleHeight * 0.395f;

        _capePivotRestPos = new Vector3(-_heroVisibleWidth * 0.06f, shoulderCollarY, -0.055f);
        _armorRestPos = new Vector3(0.0f, torsoY, 0.036f);
        _helmetRestPos = new Vector3(0.0f, headBrowY, 0.056f);
        _shieldRestPos = new Vector3(-_heroVisibleWidth * 0.31f, handY, 0.068f);
        _weaponPivotRestPos = new Vector3(_heroVisibleWidth * 0.30f, handY + 0.015f, 0.088f);

        return new Vector3(bodyX, bodyY, 0f);
    }

    private readonly record struct OpaqueRegion(float MinX, float MinY, float MaxX, float MaxY, bool BottomLeftHeavy);

    private static bool TryMeasureOpaqueRegion(Texture2D tex, int hframes, int vframes, out OpaqueRegion region)
    {
        region = default;
        try
        {
            Image? img = tex.GetImage();
            if (img == null) return false;
            if (img.IsCompressed()) img.Decompress();

            int cellW = Mathf.Max(1, img.GetWidth() / Mathf.Max(1, hframes));
            int cellH = Mathf.Max(1, img.GetHeight() / Mathf.Max(1, vframes));
            int step = Mathf.Max(1, Mathf.Min(cellW, cellH) / 128);

            int minX = cellW, minY = cellH, maxX = -1, maxY = -1;
            int blPixels = 0, bcPixels = 0;

            for (int y = 0; y < cellH; y += step)
            {
                for (int x = 0; x < cellW; x += step)
                {
                    if (img.GetPixel(x, y).A > 0.18f)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            if (maxX <= minX || maxY <= minY) return false;

            // Detect diagonal bottom-left hilt vs vertical bottom-center hilt for weapons
            int ow = maxX - minX;
            int oh = maxY - minY;
            int botStart = minY + (int)(oh * 0.72f);
            int leftEnd = minX + (int)(ow * 0.38f);
            int midStart = minX + (int)(ow * 0.38f);
            int midEnd = minX + (int)(ow * 0.62f);

            for (int y = botStart; y <= maxY; y += step)
            {
                for (int x = minX; x <= maxX; x += step)
                {
                    if (img.GetPixel(x, y).A > 0.18f)
                    {
                        if (x < leftEnd) blPixels++;
                        else if (x >= midStart && x <= midEnd) bcPixels++;
                    }
                }
            }

            region = new OpaqueRegion(
                minX / (float)cellW,
                minY / (float)cellH,
                maxX / (float)cellW,
                maxY / (float)cellH,
                blPixels > bcPixels * 1.15f);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void BuildCompanion()
    {
        _companionRoot = new Node3D { Name = "MiaouSprit" };
        AddChild(_companionRoot);

        var sheet = GlbHelper.LoadTexture("res://assets/characters/miaou_sprit_sheet.png");
        _companionSprite = new Sprite3D
        {
            Texture = sheet,
            Hframes = 6,
            Vframes = 5,
            PixelSize = 1.55f / 512f,
            Centered = true,
            Rotation = new Vector3(SpriteTiltX, 0f, 0f),
            AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
            Shaded = false,
            DoubleSided = true,
        };
        _companionRoot.AddChild(_companionSprite);

        // Golden glowing halo above Miaou-sprit
        _companionHalo = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.26f, OuterRadius = 0.34f, Rings = 18, RingSegments = 8 },
            Position = new Vector3(0f, 0.82f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#ffe066"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#facc15"),
                EmissionEnergyMultiplier = 1.6f,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _companionRoot.AddChild(_companionHalo);

        _companionRoot.AddChild(new OmniLight3D
        {
            Position = new Vector3(0f, 0.2f, 0.3f),
            LightColor = Color.FromHtml("#78e8ff"),
            LightEnergy = 0.85f,
            OmniRange = 5.0f,
        });

        // Orbiting sparkle trail
        var spMesh = new SphereMesh { Radius = 0.055f, RadialSegments = 6, Rings = 4 };
        spMesh.Material = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#bae6fd"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#38bdf8"),
            EmissionEnergyMultiplier = 1.9f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        _sparkleMm = new MultiMesh { Mesh = spMesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = SparkleCount };
        _companionSparkles = new MultiMeshInstance3D { Multimesh = _sparkleMm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _companionRoot.AddChild(_companionSparkles);
    }

    public void Sync(GameState state, GameDatabase db, WeatherController weather, float dt)
    {
        _time += dt;
        SyncHero(state, weather, dt);
        SyncCompanion(state, dt);
        SyncEnemies(state, db, dt);
    }

    private void SyncHero(GameState state, WeatherController weather, float dt)
    {
        var p = state.Player;
        var dtState = state.DungeonTransition;
        bool inTransition = dtState != null;
        float transitionYOffset = 0f;
        float transitionScaleMult = 1f;
        float transitionAlpha = 1f;
        if (dtState != null)
        {
            float tr = Mathf.Clamp((float)(dtState.Elapsed / System.Math.Max(0.05, dtState.Duration)), 0f, 1f);
            if (dtState.Phase == "entering")
            {
                // Heroic stride descending gradually into the swirling runic mist
                transitionYOffset = -tr * tr * 0.58f;
                transitionScaleMult = Mathf.Lerp(1.0f, 0.82f, tr * tr);
                transitionAlpha = Mathf.Clamp(1.0f - Mathf.Max(0f, tr - 0.52f) / 0.48f, 0.05f, 1f);
            }
            else
            {
                // Dramatic heroic emergence rising out of the arcane mist
                float emerge = 1f - Mathf.Pow(1f - tr, 3f);
                transitionYOffset = -(1f - emerge) * 0.55f;
                transitionScaleMult = Mathf.Lerp(0.84f, 1.0f, emerge);
                transitionAlpha = Mathf.Clamp(tr * 2.1f, 0.08f, 1f);
            }
        }

        _heroRoot.Position = new Vector3((float)p.X, (float)p.ElevationY + transitionYOffset, (float)p.Z);

        // Detect new attack start to capture exact duration & trigger snappy squash/stretch punch
        if (p.AttackAnimTimer > _lastTrackedAttackTimer + 0.02)
        {
            _activeAttackDuration = Mathf.Max(0.16f, (float)p.AttackAnimTimer);
            _heroLandingSquash = 1.0f;
        }
        _lastTrackedAttackTimer = p.AttackAnimTimer;
        _heroLandingSquash = Mathf.Max(0f, _heroLandingSquash - dt * 5.5f);

        // Determine Hero animation clip
        float speed = Mathf.Sqrt((float)(p.Vx * p.Vx + p.Vz * p.Vz));
        bool isCasting = p.SpellCastAnimTimer > 0.01 && p.DodgeTimer <= 0.01;
        string anim = inTransition
            ? "walk"
            : (p.DodgeTimer > 0.01
                ? "roll"
                : (p.AttackAnimTimer > 0.01 ? "attack" : (speed > 0.45f ? "walk" : "idle")));

        if (anim != _currentHeroAnim)
        {
            if (_currentHeroAnim == "roll" && anim != "roll")
                _heroLandingSquash = 0.85f;
            _currentHeroAnim = anim;
            _heroAnimTimer = 0f;
            switch (anim)
            {
                case "roll":
                    _heroBody.Texture = _texHeroRoll;
                    _heroBody.Hframes = 5;
                    _heroBody.Vframes = 3;
                    break;
                case "attack":
                    _heroBody.Texture = _texHeroAttack;
                    _heroBody.Hframes = 5;
                    _heroBody.Vframes = 3;
                    break;
                case "walk":
                    _heroBody.Texture = _texHeroWalk;
                    _heroBody.Hframes = 6;
                    _heroBody.Vframes = 5;
                    break;
                default:
                    _heroBody.Texture = _texHeroIdle;
                    _heroBody.Hframes = 6;
                    _heroBody.Vframes = 5;
                    break;
            }
        }

        _heroAnimTimer += dt;
        int totalFrames = _heroBody.Hframes * _heroBody.Vframes;
        int frame = anim switch
        {
            "roll" => Mathf.Clamp((int)((1.0 - p.DodgeTimer / GameConstants.DodgeDuration) * totalFrames), 0, totalFrames - 1),
            "attack" => Mathf.Clamp((int)((1.0 - p.AttackAnimTimer / System.Math.Max(0.05, _activeAttackDuration)) * totalFrames), 0, totalFrames - 1),
            "walk" => (int)(_heroAnimTimer * (inTransition ? 24f : 32f)) % totalFrames,
            _ => (int)(_heroAnimTimer * 24f) % totalFrames,
        };
        _heroBody.Frame = frame;

        // Smooth paper-flip when changing left/right facing
        float targetFlip = p.FacingX < -0.05 ? -1f : 1f;
        _heroFlipSmooth = Mathf.Lerp(_heroFlipSmooth, targetFlip, 1f - Mathf.Exp(-22f * dt));
        float squashX = Mathf.Max(0.22f, Mathf.Abs(_heroFlipSmooth)) * (_heroFlipSmooth >= 0f ? 1f : -1f);
        float walkBob = anim == "walk" ? Mathf.Abs(Mathf.Sin(_time * 13.5f)) * 0.095f : 0f;
        float breathY = anim == "idle" ? Mathf.Sin(_time * 3.2f) * 0.024f : 0f;

        // Expressive AAA squash/stretch & heroic combat/casting posture!
        float bodyStretchY = 1.0f;
        float bodyStretchX = 1.0f;
        float attackLeanZ = 0f;
        float castLiftY = 0f;

        if (p.AttackAnimTimer > 0.01)
        {
            float st = 1f - Mathf.Clamp((float)(p.AttackAnimTimer / System.Math.Max(0.05f, _activeAttackDuration)), 0f, 1f);
            float punch = Mathf.Sin(st * Mathf.Pi);
            bool isFinisher = ((p.ComboStep + 2) % 3) == 2;
            attackLeanZ = (isFinisher ? -0.22f : -0.15f) * punch;
            bodyStretchX = 1.0f + punch * (isFinisher ? 0.12f : 0.07f);
            bodyStretchY = 1.0f - punch * (isFinisher ? 0.08f : 0.045f);
        }
        else if (isCasting)
        {
            float ct = 1f - Mathf.Clamp((float)(p.SpellCastAnimTimer / 0.44), 0f, 1f);
            float lift = Mathf.Sin(ct * Mathf.Pi);
            castLiftY = lift * 0.24f;
            attackLeanZ = 0.14f * lift;
            bodyStretchY = 1.0f + lift * 0.09f;
            bodyStretchX = 1.0f - lift * 0.04f;
        }
        else if (_heroLandingSquash > 0.01f)
        {
            float sq = _heroLandingSquash * 0.09f;
            bodyStretchY = 1.0f - sq;
            bodyStretchX = 1.0f + sq * 0.8f;
        }
        else if (anim == "walk")
        {
            attackLeanZ = -0.055f * Mathf.Clamp(speed / 7.5f, 0f, 1f);
        }

        _heroTiltPivot.Scale = new Vector3(squashX * bodyStretchX * transitionScaleMult, bodyStretchY * transitionScaleMult, transitionScaleMult);
        _heroTiltPivot.Position = new Vector3(0f, walkBob + castLiftY, 0f);
        _heroTiltPivot.Rotation = new Vector3(SpriteTiltX, 0f, attackLeanZ);

        // Hit-flash / arcane cast rim / dodge blink / dungeon mist dissolve modulation
        Color tint = Colors.White;
        if (p.HitFlashTimer > 0.01)
            tint = new Color(1.0f, 0.36f, 0.36f, 1f);
        else if (isCasting)
            tint = new Color(1.12f, 1.08f, 1.25f, 1f);
        else if (p.InvulnTimer > 0.01 && ((int)(_time * 24f) & 1) == 0)
            tint = new Color(0.82f, 0.96f, 1.0f, 0.62f);
        if (inTransition)
            tint = new Color(tint.R * 0.88f + 0.18f, tint.G * 0.94f + 0.12f, 1.15f, transitionAlpha);

        _heroBody.Modulate = tint;
        _equipArmor.Modulate = tint;
        _equipHelmet.Modulate = tint;
        _equipCape.Modulate = tint;
        _equipShield.Modulate = tint;
        _equipWeapon.Modulate = tint;

        // Spawn & update translucent AAA dodge-roll afterimage trails!
        UpdateHeroAfterimages(p, speed, dt);

        // Sync layered equipment textures & body-tracked breathing/walk/sail motion
        SyncHeroEquipmentOverlays(state, p, weather, anim, breathY, speed, isCasting, dt);

        // Smooth, weighty weapon-style-aware AAA combo swing & spell channeling animation!
        AnimateHeroWeapon(p, anim, breathY, isCasting);

        // Belt lantern turns on automatically at night / in storm / inside dungeons / during transition
        bool isDungeon = state.ZoneId != "overworld";
        float lanternStrength = inTransition ? 2.1f : (isDungeon ? 1.45f : weather.LanternBoost * 1.25f);
        _heroLantern.Visible = lanternStrength > 0.12f;
        _heroLantern.LightEnergy = lanternStrength;

        // Heroic arcane spell-casting halo
        _spellCastHalo.Visible = isCasting;
        if (isCasting && _spellCastHalo.MaterialOverride is StandardMaterial3D cMat)
        {
            float ct = 1f - Mathf.Clamp((float)(p.SpellCastAnimTimer / 0.44), 0f, 1f);
            Color castCol = p.LastSpellCastId switch
            {
                "flamepurr" => Color.FromHtml("#ff7a1a"),
                "lightnyan" => Color.FromHtml("#fde047"),
                "freezepaw" => Color.FromHtml("#38bdf8"),
                "healing_paw" => Color.FromHtml("#4ade80"),
                "meteor_paw" => Color.FromHtml("#c95bff"),
                _ => Color.FromHtml("#7dd3fc"),
            };
            cMat.AlbedoColor = new Color(castCol.R, castCol.G, castCol.B, (1f - ct) * 0.88f);
            cMat.Emission = castCol;
            _spellCastHalo.Scale = Vector3.One * (0.65f + ct * 1.15f);
            _spellCastHalo.Rotation = new Vector3(0f, _time * 6.5f, 0f);
        }

        // Regen & Aegis visual rings
        _regenRing.Visible = p.RegenTimer > 0.05;
        if (_regenRing.Visible)
            _regenRing.Rotation = new Vector3(0f, _time * 2.4f, 0f);

        _aegisDome.Visible = p.ShieldHp > 0.5 && p.ShieldTimer > 0.05;
        if (_aegisDome.Visible)
        {
            float pulse = 1.0f + Mathf.Sin(_time * 4.5f) * 0.04f;
            _aegisDome.Scale = Vector3.One * pulse;
        }
    }

    private void UpdateHeroAfterimages(PlayerState p, float speed, float dt)
    {
        _afterimageCooldown -= dt;
        bool shouldEmit = (p.DodgeTimer > 0.02 || speed > 12.5f) && _afterimageCooldown <= 0f;
        if (shouldEmit)
        {
            _afterimageCooldown = 0.042f;
            var slot = _afterimages[_afterimageIdx];
            _afterimageIdx = (_afterimageIdx + 1) % _afterimages.Length;

            slot.Sprite.Texture = _heroBody.Texture;
            slot.Sprite.Hframes = _heroBody.Hframes;
            slot.Sprite.Vframes = _heroBody.Vframes;
            slot.Sprite.Frame = _heroBody.Frame;
            slot.Sprite.GlobalTransform = _heroBody.GlobalTransform;
            slot.BaseColor = p.InvulnTimer > 0.05 ? Color.FromHtml("#fde047") : Color.FromHtml("#67e8f9");
            slot.MaxLife = 0.25f;
            slot.Life = slot.MaxLife;
            slot.Sprite.Visible = true;
        }

        for (int i = 0; i < _afterimages.Length; i++)
        {
            var g = _afterimages[i];
            if (g.Life <= 0f) continue;
            g.Life -= dt;
            if (g.Life <= 0f)
            {
                g.Sprite.Visible = false;
                continue;
            }
            float a = Mathf.Clamp(g.Life / g.MaxLife, 0f, 1f);
            g.Sprite.Modulate = new Color(g.BaseColor.R, g.BaseColor.G, g.BaseColor.B, a * 0.56f);
        }
    }

    private void AnimateHeroWeapon(PlayerState p, string anim, float breathY, bool isCasting)
    {
        string weaponId = p.Equipped.GetValueOrDefault("weapon", "sword_wood");
        var profile = _db.GetWeaponProfile(weaponId);

        if (isCasting && p.AttackAnimTimer <= 0.01)
        {
            float ct = 1f - Mathf.Clamp((float)(p.SpellCastAnimTimer / 0.44), 0f, 1f);
            float raise = Mathf.Sin(ct * Mathf.Pi);
            _weaponPivot.Position = _weaponPivotRestPos + new Vector3(0.18f * raise, 0.34f * raise, 0.04f);
            _weaponPivot.Rotation = new Vector3(0f, 0f, Mathf.Lerp(0.65f, -0.55f, ct));
            _weaponPivot.Scale = Vector3.One * (1f + raise * 0.22f);
            return;
        }

        if (p.AttackAnimTimer > 0.01)
        {
            float t = 1f - Mathf.Clamp((float)(p.AttackAnimTimer / System.Math.Max(0.05f, _activeAttackDuration)), 0f, 1f);
            // Expressive AAA 3-stage swing curve: snappy anticipation (0..0.16), explosive slash (0.16..0.58), dramatic follow-through (0.58..1.0)
            float swingEase;
            if (t < 0.16f)
                swingEase = -0.24f * Mathf.Sin((t / 0.16f) * Mathf.Pi * 0.5f);
            else if (t < 0.58f)
            {
                float u = (t - 0.16f) / 0.42f;
                swingEase = Mathf.Lerp(-0.24f, 1.12f, 1f - Mathf.Pow(1f - u, 3.2f));
            }
            else
            {
                float u = (t - 0.58f) / 0.42f;
                swingEase = Mathf.Lerp(1.12f, 0.90f, u);
            }

            int prevStep = (p.ComboStep + 2) % 3; // 0 = first hit, 1 = second hit, 2 = finisher
            bool isFinisher = prevStep == 2;

            if (profile.AttackShape is "thrust" or "thrust_line")
            {
                // Crisp spear/halberd forward thrust lunge
                float thrust = Mathf.Sin(Mathf.Clamp(t * 1.15f, 0f, 1f) * Mathf.Pi);
                float reachBoost = isFinisher ? 0.82f : 0.56f;
                _weaponPivot.Position = _weaponPivotRestPos + new Vector3(thrust * reachBoost, 0.07f * thrust, 0.04f);
                _weaponPivot.Rotation = new Vector3(0f, 0f, -0.78f - thrust * 0.34f);
                _weaponPivot.Scale = Vector3.One * (1f + thrust * (isFinisher ? 0.28f : 0.14f));
            }
            else if (profile.WeaponFamily == "bow_crossbow")
            {
                // Steady bow draw & crisp release kickback
                float recoil = Mathf.Sin(t * Mathf.Pi);
                _weaponPivot.Position = _weaponPivotRestPos + new Vector3(-recoil * 0.18f, 0.06f, 0.04f);
                _weaponPivot.Rotation = new Vector3(0f, 0f, -0.18f + recoil * 0.18f);
                _weaponPivot.Scale = Vector3.One * (1f + recoil * 0.12f);
            }
            else if (profile.WeaponFamily == "staff")
            {
                // Arcane staff raise & forward cast sweep
                float castWave = Mathf.Sin(t * Mathf.Pi);
                _weaponPivot.Position = _weaponPivotRestPos + new Vector3(castWave * 0.26f, castWave * 0.28f, 0.04f);
                _weaponPivot.Rotation = new Vector3(0f, 0f, Mathf.Lerp(0.55f, -1.08f, swingEase));
                _weaponPivot.Scale = Vector3.One * (1f + castWave * 0.20f);
            }
            else
            {
                // Heroic sword/axe/dagger combo: overhead chop -> backhand cleave -> 240° finisher cleave!
                float startAng, endAng;
                if (isFinisher)
                {
                    startAng = 1.85f;
                    endAng = -2.55f;
                }
                else if (prevStep == 1)
                {
                    startAng = -1.68f;
                    endAng = 1.52f;
                }
                else
                {
                    startAng = 1.48f;
                    endAng = -2.02f;
                }

                float angZ = Mathf.Lerp(startAng, endAng, swingEase);
                float reachOut = Mathf.Sin(Mathf.Clamp(t, 0f, 1f) * Mathf.Pi) * (isFinisher ? 0.42f : 0.26f);
                _weaponPivot.Position = _weaponPivotRestPos + new Vector3(reachOut, Mathf.Sin(t * Mathf.Pi) * 0.16f, 0.04f);
                _weaponPivot.Rotation = new Vector3(0f, 0f, angZ);
                _weaponPivot.Scale = Vector3.One * (1f + Mathf.Sin(t * Mathf.Pi) * (isFinisher ? 0.30f : 0.16f));
            }
        }
        else
        {
            float idleSway = anim == "walk"
                ? Mathf.Sin(_time * 13.5f) * 0.18f - 0.14f
                : Mathf.Sin(_time * 3.0f) * 0.06f - 0.16f;
            _weaponPivot.Position = _weaponPivotRestPos + new Vector3(0f, breathY, 0f);
            _weaponPivot.Rotation = new Vector3(0f, 0f, idleSway);
            _weaponPivot.Scale = Vector3.One;
        }
    }

    private Vector3 _armorOpaqueOffset = Vector3.Zero;
    private Vector3 _helmetOpaqueOffset = Vector3.Zero;
    private Vector3 _shieldOpaqueOffset = Vector3.Zero;
    private float _capeSwingSmooth;

    private void SyncHeroEquipmentOverlays(GameState state, PlayerState p, WeatherController weather, string anim, float breathY, float speed, bool isCasting, float dt)
    {
        p.Equipped.TryGetValue("weapon", out string? wId);
        p.Equipped.TryGetValue("shield", out string? sId);
        p.Equipped.TryGetValue("helmet", out string? hId);
        p.Equipped.TryGetValue("armor", out string? aId);
        p.Equipped.TryGetValue("cape", out string? cId);

        string sig = $"{wId}|{sId}|{hId}|{aId}|{cId}";
        if (sig != _lastEquippedSig)
        {
            _lastEquippedSig = sig;
            ApplyWeaponSprite(_equipWeapon, ResolveEquipmentSpritePath(wId, "weapon"), _heroVisibleHeight * 0.62f);
            _shieldOpaqueOffset = ApplyEquipSprite(_equipShield, ResolveEquipmentSpritePath(sId, "shield"), _heroVisibleHeight * 0.34f);
            // Snug forehead/crown fit (0.68x width) so the cat's ears poke out clearly above and beside!
            _helmetOpaqueOffset = ApplyEquipSprite(_equipHelmet, ResolveEquipmentSpritePath(hId, "helmet"), _heroVisibleWidth * 0.68f);
            // Tight torso contour fit (0.37x height)
            _armorOpaqueOffset = ApplyEquipSprite(_equipArmor, ResolveEquipmentSpritePath(aId, "armor"), _heroVisibleHeight * 0.37f);
            // Shoulder-collar anchored flowing cape (0.58x height)
            ApplyCapeSprite(_equipCape, ResolveEquipmentSpritePath(cId, "cape"), _heroVisibleHeight * 0.58f);
        }

        // Hide gear cleanly during tuck-roll so rolling silhouette stays crisp
        bool rolling = anim == "roll";
        _equipWeapon.Visible = !rolling && _equipWeapon.Texture != null;
        _equipShield.Visible = !rolling && _equipShield.Texture != null;
        _equipHelmet.Visible = !rolling && _equipHelmet.Texture != null;
        _equipArmor.Visible = !rolling && _equipArmor.Texture != null;
        _equipCape.Visible = !rolling && _equipCape.Texture != null;

        // Per-clip posture tracking so clothes stay locked on the cat across idle, walk, and attack clips!
        Vector2 clipShift = anim switch
        {
            "walk" => _walkClipShift,
            "attack" => _attackClipShift,
            _ => Vector2.Zero,
        };

        float walkSway = anim == "walk" ? Mathf.Sin(_time * 13.5f) * 0.024f : 0f;
        float walkBobEquip = anim == "walk" ? Mathf.Sin(_time * 27.0f) * 0.012f : 0f;
        float shieldGuard = (p.AttackAnimTimer > 0.01 || isCasting) ? 0.06f : 0f;

        _equipHelmet.Position = _helmetRestPos + _helmetOpaqueOffset + new Vector3(clipShift.X * 0.7f + walkSway * 0.4f, clipShift.Y * 0.7f + breathY * 1.1f + walkBobEquip, 0f);
        _equipArmor.Position = _armorRestPos + _armorOpaqueOffset + new Vector3(clipShift.X * 0.85f, clipShift.Y * 0.85f + breathY * 0.75f, 0f);
        _equipArmor.Scale = new Vector3(1.0f + breathY * 0.55f, 1.0f - breathY * 0.35f, 1f);
        _equipShield.Position = _shieldRestPos + _shieldOpaqueOffset + new Vector3(clipShift.X * 0.6f - walkSway - shieldGuard, clipShift.Y * 0.6f + breathY + shieldGuard * 0.8f, 0f);
        _capePivot.Position = _capePivotRestPos + new Vector3(clipShift.X * 0.75f - walkSway * 0.35f, clipShift.Y * 0.75f + breathY * 0.65f, 0f);

        // Rich multi-frequency billowing physics on the shoulder-anchored flowing cape!
        if (_equipCape.Visible)
        {
            float windForce = weather.WindIntensity + (state.Ship.IsSailing ? (float)state.Ship.WindStrength * 0.85f : 0f);
            float runDrag = Mathf.Clamp(speed / 7.5f, 0f, 1.35f) * 0.32f;
            float transitionGust = state.DungeonTransition != null ? 0.42f : 0f;
            float castGust = isCasting ? 0.24f : 0f;
            float targetSwing = 0.08f + runDrag + windForce * 0.22f + transitionGust + castGust;
            _capeSwingSmooth = Mathf.Lerp(_capeSwingSmooth, targetSwing, 1f - Mathf.Exp(-10f * dt));

            float wave1 = Mathf.Sin(_time * (5.6f + windForce * 4.5f + speed * 0.6f)) * (0.06f + windForce * 0.07f + runDrag * 0.16f);
            float wave2 = Mathf.Sin(_time * 11.4f + 1.3f) * (0.025f + windForce * 0.03f);
            _capePivot.Rotation = new Vector3(0.06f * _capeSwingSmooth, 0f, -(_capeSwingSmooth + wave1 + wave2));
            _capePivot.Scale = new Vector3(1.0f + _capeSwingSmooth * 0.18f + wave1 * 0.12f, 1.0f - _capeSwingSmooth * 0.05f, 1f);
        }
    }

    /// <summary>
    /// Anchors the TOP collar pixel of the cape sprite directly onto CapePivot (0,0,0) so the cape
    /// hangs downward from the cat's shoulders and flows naturally behind the hero!
    /// </summary>
    private static void ApplyCapeSprite(Sprite3D sprite, string? resPath, float desiredOpaqueMeters)
    {
        if (string.IsNullOrEmpty(resPath))
        {
            sprite.Texture = null;
            sprite.Visible = false;
            return;
        }
        var tex = GlbHelper.LoadTexture(resPath);
        sprite.Texture = tex;
        sprite.Visible = tex != null;
        if (tex == null) return;

        float w = Mathf.Max(1f, tex.GetWidth());
        float h = Mathf.Max(1f, tex.GetHeight());
        if (TryMeasureOpaqueRegion(tex, 1, 1, out var box))
        {
            float opaquePx = Mathf.Max(16f, Mathf.Max((box.MaxX - box.MinX) * w, (box.MaxY - box.MinY) * h));
            float pxSize = desiredOpaqueMeters / opaquePx;
            sprite.PixelSize = pxSize;

            float cx = ((box.MinX + box.MaxX) * 0.5f - 0.5f) * w * pxSize;
            // Pin top-collar (MinY + 8% of height) right to the shoulder pivot!
            float collarRatioY = box.MinY + (box.MaxY - box.MinY) * 0.08f;
            float collarY = -(collarRatioY - 0.5f) * h * pxSize;
            sprite.Position = new Vector3(-cx, -collarY, 0f);
        }
        else
        {
            sprite.PixelSize = desiredOpaqueMeters / Mathf.Max(w, h);
            sprite.Position = new Vector3(0f, -desiredOpaqueMeters * 0.42f, 0f);
        }
    }

    /// <summary>
    /// Sizes an equipment PNG by its ACTUAL opaque painted pixel dimensions (ignoring arbitrary transparent borders)
    /// and returns the local offset that places the opaque artwork dead-center on its target anchor!
    /// </summary>
    private static Vector3 ApplyEquipSprite(Sprite3D sprite, string? resPath, float desiredOpaqueMeters)
    {
        if (string.IsNullOrEmpty(resPath))
        {
            sprite.Texture = null;
            sprite.Visible = false;
            return Vector3.Zero;
        }
        var tex = GlbHelper.LoadTexture(resPath);
        sprite.Texture = tex;
        sprite.Visible = tex != null;
        if (tex == null) return Vector3.Zero;

        float w = Mathf.Max(1f, tex.GetWidth());
        float h = Mathf.Max(1f, tex.GetHeight());
        if (TryMeasureOpaqueRegion(tex, 1, 1, out var box))
        {
            float opaquePx = Mathf.Max(16f, Mathf.Max((box.MaxX - box.MinX) * w, (box.MaxY - box.MinY) * h));
            float pxSize = desiredOpaqueMeters / opaquePx;
            sprite.PixelSize = pxSize;
            float cx = ((box.MinX + box.MaxX) * 0.5f - 0.5f) * w * pxSize;
            float cy = -((box.MinY + box.MaxY) * 0.5f - 0.5f) * h * pxSize;
            return new Vector3(-cx, -cy, 0f);
        }

        sprite.PixelSize = desiredOpaqueMeters / Mathf.Max(w, h);
        return Vector3.Zero;
    }

    /// <summary>
    /// Anchors the weapon's detected HILT pixel squarely at (0,0,0) of _weaponPivot so sword swings
    /// pivot naturally around the cat's paw instead of floating or spinning around the middle of the blade!
    /// </summary>
    private static void ApplyWeaponSprite(Sprite3D sprite, string? resPath, float desiredOpaqueMeters)
    {
        if (string.IsNullOrEmpty(resPath))
        {
            sprite.Texture = null;
            sprite.Visible = false;
            return;
        }
        var tex = GlbHelper.LoadTexture(resPath);
        sprite.Texture = tex;
        sprite.Visible = tex != null;
        if (tex == null) return;

        float w = Mathf.Max(1f, tex.GetWidth());
        float h = Mathf.Max(1f, tex.GetHeight());
        if (TryMeasureOpaqueRegion(tex, 1, 1, out var box))
        {
            float ow = (box.MaxX - box.MinX) * w;
            float oh = (box.MaxY - box.MinY) * h;
            float opaquePx = Mathf.Max(16f, Mathf.Max(ow, oh));
            float pxSize = desiredOpaqueMeters / opaquePx;
            sprite.PixelSize = pxSize;

            float hiltRatioX = box.BottomLeftHeavy
                ? box.MinX + (box.MaxX - box.MinX) * 0.20f
                : (box.MinX + box.MaxX) * 0.5f;
            float hiltRatioY = box.MaxY - (box.MaxY - box.MinY) * 0.14f;

            float hx = (hiltRatioX - 0.5f) * w * pxSize;
            float hy = -(hiltRatioY - 0.5f) * h * pxSize;
            sprite.Position = new Vector3(-hx, -hy, 0f);
        }
        else
        {
            sprite.PixelSize = desiredOpaqueMeters / Mathf.Max(w, h);
            sprite.Position = new Vector3(0.24f, 0.28f, 0f);
        }
    }

    private static string? ResolveEquipmentSpritePath(string? itemId, string slot)
    {
        if (string.IsNullOrEmpty(itemId)) return null;
        string exact = $"res://assets/equipment/{itemId}.png";
        if (ResourceLoader.Exists(exact)) return exact;

        string lower = itemId.ToLowerInvariant();
        if (slot == "weapon")
        {
            if (lower.Contains("dragon")) return "res://assets/equipment/blade_dragon.png";
            if (lower.Contains("staff") || lower.Contains("wand") || lower.Contains("arcane")) return "res://assets/equipment/staff_arcane.png";
            if (lower.Contains("wood")) return "res://assets/equipment/sword_wood.png";
            return "res://assets/equipment/sword_steel.png";
        }
        if (slot == "shield")
            return lower.Contains("wood") ? "res://assets/equipment/shield_wood.png" : "res://assets/equipment/shield_knight.png";
        if (slot == "helmet")
        {
            if (lower.Contains("dragon")) return "res://assets/equipment/helm_dragon.png";
            if (lower.Contains("mage") || lower.Contains("hat") || lower.Contains("wizard")) return "res://assets/equipment/helm_mage.png";
            if (lower.Contains("knight") || lower.Contains("iron") || lower.Contains("steel")) return "res://assets/equipment/helm_knight.png";
            return "res://assets/equipment/helm_bandana.png";
        }
        if (slot == "armor")
        {
            if (lower.Contains("dragon")) return "res://assets/equipment/armor_dragon.png";
            if (lower.Contains("robe") || lower.Contains("mage")) return "res://assets/equipment/armor_robe.png";
            if (lower.Contains("mail") || lower.Contains("knight") || lower.Contains("plate")) return "res://assets/equipment/armor_mail.png";
            return "res://assets/equipment/armor_tunic.png";
        }
        if (slot == "cape")
        {
            if (lower.Contains("dragon")) return "res://assets/equipment/cape_dragon.png";
            if (lower.Contains("star") || lower.Contains("arcane")) return "res://assets/equipment/cape_starlight.png";
            if (lower.Contains("knight") || lower.Contains("royal")) return "res://assets/equipment/cape_knight.png";
            return "res://assets/equipment/cape_traveler.png";
        }
        return null;
    }

    private void SyncCompanion(GameState state, float dt)
    {
        var c = state.Companion;
        _companionAnimTime += dt;
        float bob = Mathf.Sin(_time * 3.4f) * 0.16f;
        _companionRoot.Position = new Vector3((float)c.X, (float)c.Y + bob, (float)c.Z);
        _companionSprite.Frame = (int)(_companionAnimTime * 24f) % 30;
        _companionSprite.FlipH = state.Player.FacingX < -0.05;
        _companionHalo.Rotation = new Vector3(0.25f, _time * 2.2f, 0f);

        for (int i = 0; i < SparkleCount; i++)
        {
            float ang = _time * 2.1f + i * (Mathf.Tau / SparkleCount);
            float r = 0.52f + Mathf.Sin(_time * 3.2f + i) * 0.14f;
            float sy = Mathf.Sin(_time * 2.7f + i * 1.4f) * 0.42f;
            float sc = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(_time * 4f + i));
            _sparkleMm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * sc), new Vector3(Mathf.Cos(ang) * r, sy, Mathf.Sin(ang) * r)));
        }
    }

    // =========================================================================
    // ENEMIES & BOSSES (ALL 17 TYPES WITH HARDENED VISIBILITY & CAMERA HP BARS)
    // =========================================================================

    private void SyncEnemies(GameState state, GameDatabase db, float dt)
    {
        Camera3D? cam = GetViewport()?.GetCamera3D();
        var aliveIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in state.Enemies)
        {
            // Keep dead enemies briefly during their death shrink animation (0..DeathDuration), then remove!
            if (e.State == "dead" && e.DeathTimer >= e.DeathDuration) continue;
            aliveIds.Add(e.Id);

            if (!_enemies.TryGetValue(e.Id, out var vis))
            {
                vis = SpawnEnemyVisual(e, db);
                _enemies[e.Id] = vis;
            }

            UpdateEnemyVisual(vis, e, cam, dt);
        }

        foreach (var id in _enemies.Keys.ToList())
        {
            if (!aliveIds.Contains(id))
            {
                if (GodotObject.IsInstanceValid(_enemies[id].Root))
                    _enemies[id].Root.QueueFree();
                _enemies.Remove(id);
            }
        }
    }

    private EnemyVisual SpawnEnemyVisual(EnemyInstance e, GameDatabase db)
    {
        float baseScale = db.Enemies.TryGetValue(e.TypeId, out var def) ? (float)def.SpriteScale : 1.0f;
        var spec = ResolveEnemySpec(e.TypeId, baseScale);

        var root = new Node3D { Name = $"Enemy_{e.Id}" };
        AddChild(root);

        // Contact shadow
        float shadowR = Mathf.Max(0.55f, (float)e.Radius * 1.15f);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = shadowR, BottomRadius = shadowR, Height = 0.02f, RadialSegments = 16 },
            Position = new Vector3(0f, 0.03f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.05f, 0.03f, 0.07f, 0.44f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // Hardened GLB instantiation: prevents frustum-cull invisibility, backface-cull invisibility, and gigantic Mimic/Golem scale!
        var glb = GlbHelper.InstantiateNormalized(
            spec.Path,
            spec.TargetHeight,
            maxHorizontalSpan: spec.MaxSpan,
            hardenVisibility: true);

        if (glb != null && glb.Meshes.Count > 0)
        {
            GlbHelper.ApplyTintAndEmission(glb.Meshes, spec.Tint, spec.TintStrength, spec.Glow, spec.GlowEnergy);
            root.AddChild(glb.Wrapper);
        }
        else
        {
            // Guaranteed visible fallback mesh if an asset file is ever missing
            Color fallbackCol = db.Enemies.TryGetValue(e.TypeId, out var d) ? Color.FromHtml(d.PrimaryColor) : Color.FromHtml("#e74c3c");
            root.AddChild(new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = (float)e.Radius * 0.72f, Height = spec.TargetHeight },
                Position = new Vector3(0f, spec.TargetHeight * 0.5f, 0f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = fallbackCol, Roughness = 0.65f },
            });
        }

        // Rat King: golden crown + orbiting 3D mouse swarm!
        Node3D? ratSwarm = null;
        if (e.TypeId == "boss_rat_king")
        {
            var crown = GlbHelper.InstantiateNormalized("res://assets/models/items/crown.glb", 0.68f, hardenVisibility: true);
            if (crown != null)
            {
                crown.Wrapper.Position = new Vector3(0f, spec.TargetHeight * 0.92f, 0f);
                root.AddChild(crown.Wrapper);
            }

            ratSwarm = new Node3D { Name = "RatSwarm" };
            for (int m = 0; m < 7; m++)
            {
                float ang = (m / 7f) * Mathf.Tau;
                var mouse = GlbHelper.InstantiateNormalized("res://assets/models/characters/mouse_1.glb", 0.52f, yawOffsetDeg: Mathf.RadToDeg(-ang), hardenVisibility: true);
                if (mouse != null)
                {
                    mouse.Wrapper.Position = new Vector3(Mathf.Cos(ang) * 2.15f, 0f, Mathf.Sin(ang) * 2.15f);
                    ratSwarm.AddChild(mouse.Wrapper);
                }
            }
            root.AddChild(ratSwarm);
        }

        // Boss Phase 2 crimson fire aura (shown in Phase 2!)
        Node3D? phase2Aura = null;
        if (e.IsBoss)
        {
            phase2Aura = new Node3D { Name = "BossPhase2Aura", Visible = false };
            phase2Aura.AddChild(new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = (float)e.Radius * 1.45f, OuterRadius = (float)e.Radius * 1.75f, Rings = 28, RingSegments = 10 },
                Position = new Vector3(0f, 0.16f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Color.FromHtml("#ff5a1f"),
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#ef4444"),
                    EmissionEnergyMultiplier = 2.1f,
                },
            });
            phase2Aura.AddChild(new OmniLight3D
            {
                Position = new Vector3(0f, 1.8f, 0f),
                LightColor = Color.FromHtml("#ff4500"),
                LightEnergy = 2.0f,
                OmniRange = 9.5f,
            });
            root.AddChild(phase2Aura);
        }

        // Camera-facing World-Space HP Bar + Stagger Sub-Bar (NO per-child billboard so Scale.X & left-anchoring work 100%!)
        float barW = e.IsBoss ? 2.4f : 1.50f;
        var hpRoot = new Node3D { Name = "HpBarRoot", Position = new Vector3(0f, spec.TargetHeight + 0.58f, 0f) };
        root.AddChild(hpRoot);

        // Dark oak frame
        hpRoot.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(barW + 0.10f, 0.25f) },
            Position = new Vector3(0f, 0f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#211610"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                NoDepthTest = false,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // Empty track
        hpRoot.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(barW, 0.15f) },
            Position = new Vector3(0f, 0.02f, 0.01f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#4a2525"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // Red HP fill (left-anchored & scaled dynamically every frame!)
        var hpFill = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(barW, 0.15f) },
            Position = new Vector3(0f, 0.02f, 0.02f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = e.IsBoss ? Color.FromHtml("#dc2626") : Color.FromHtml("#ef4444"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        hpRoot.AddChild(hpFill);

        // Golden-yellow Stagger bar underneath HP
        var staggerFill = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(barW, 0.045f) },
            Position = new Vector3(0f, -0.09f, 0.02f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#facc15"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        hpRoot.AddChild(staggerFill);

        var pips = new MeshInstance3D[4];
        for (int i = 0; i < 4; i++)
        {
            pips[i] = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.085f, RadialSegments = 8, Rings = 6 },
                Position = new Vector3((i - 1.5f) * 0.28f, 0.26f, 0.02f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Colors.White,
                    EmissionEnabled = true,
                    Emission = Colors.White,
                    EmissionEnergyMultiplier = 1.5f,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                },
                Visible = false,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            hpRoot.AddChild(pips[i]);
        }

        // Golden dizzy halo shown above staggered enemies
        var staggerHalo = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = Mathf.Max(0.45f, (float)e.Radius * 0.55f), OuterRadius = Mathf.Max(0.58f, (float)e.Radius * 0.72f), Rings = 20, RingSegments = 6 },
            Position = new Vector3(0f, spec.TargetHeight + 0.16f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#fde047"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#facc15"),
                EmissionEnergyMultiplier = 2.1f,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(staggerHalo);

        return new EnemyVisual
        {
            Root = root,
            Model = glb,
            HpBarRoot = hpRoot,
            HpBarFill = hpFill,
            StaggerBarFill = staggerFill,
            BarWidth = barW,
            StatusPips = pips,
            Phase2Aura = phase2Aura,
            RatSwarm = ratSwarm,
            StaggerHalo = staggerHalo,
            TargetHeight = spec.TargetHeight,
            BaseScale = baseScale,
        };
    }

    private void UpdateEnemyVisual(EnemyVisual vis, EnemyInstance e, Camera3D? cam, float dt)
    {
        float hopY = 0f;
        float speed = Mathf.Sqrt((float)(e.Vx * e.Vx + e.Vz * e.Vz));

        if (e.State == "dead")
        {
            // Dramatic AAA topple collapse & dissolve shrink!
            float t = Mathf.Clamp((float)(e.DeathTimer / System.Math.Max(0.05, e.DeathDuration)), 0f, 1f);
            float shrink = 1f - Mathf.Pow(t, 1.8f);
            vis.Root.Scale = new Vector3(
                Mathf.Max(0.05f, shrink * (1f + t * 0.25f)),
                Mathf.Max(0.04f, shrink * (1f - t * 0.35f)),
                Mathf.Max(0.05f, shrink * (1f + t * 0.25f)));
            vis.Root.Position = new Vector3((float)e.X, -t * 0.18f, (float)e.Z);
            if (vis.Model != null)
                vis.Model.Wrapper.Rotation = new Vector3(t * 1.15f, vis.Model.Wrapper.Rotation.Y, t * 0.45f);
            vis.HpBarRoot.Visible = false;
            if (vis.StaggerHalo != null) vis.StaggerHalo.Visible = false;
            if (vis.Model?.AnimPlayer != null && vis.LastAnim != "death")
            {
                vis.LastAnim = "death";
                GlbHelper.PlayBestAnimation(vis.Model.AnimPlayer, "death");
            }
            return;
        }

        // Detect fresh hit to fire punchy AAA impact recoil squash/tilt!
        if (e.HitFlashTimer > vis.LastHitFlash + 0.02)
            vis.RecoilImpulse = 1.0f;
        vis.LastHitFlash = e.HitFlashTimer;
        vis.RecoilImpulse = Mathf.Max(0f, vis.RecoilImpulse - dt * 6.8f);

        float scaleX = 1.0f;
        float scaleY = 1.0f;
        float scaleZ = 1.0f;
        float pitchX = 0f;
        float rollZ = 0f;

        if (e.State == "staggered")
        {
            // Dizzy wobble + hunched posture
            rollZ = Mathf.Sin(_time * 13.5f + (float)e.SeedPhase) * 0.22f;
            pitchX = 0.16f + Mathf.Cos(_time * 11f) * 0.08f;
            scaleY = 0.88f;
            scaleX = 1.08f;
            scaleZ = 1.08f;
        }
        else if (e.State == "windup")
        {
            // Dramatic coiled anticipation crouch + intense vibration before striking!
            float vibrate = Mathf.Sin(_time * 32f) * 0.055f;
            hopY = Mathf.Abs(vibrate);
            scaleY = 0.84f + vibrate * 0.6f;
            scaleX = 1.14f - vibrate * 0.4f;
            scaleZ = 1.14f - vibrate * 0.4f;
            pitchX = -0.22f;
        }
        else if (e.State == "recover")
        {
            // Expressive follow-through lunge
            pitchX = 0.24f;
            scaleY = 1.09f;
            scaleX = 0.94f;
            scaleZ = 1.08f;
        }
        else if (speed > 0.35f)
        {
            float stride = Mathf.Sin(_time * 9.5f + (float)e.SeedPhase);
            hopY = Mathf.Abs(stride) * 0.19f;
            rollZ = stride * 0.08f;
            scaleY = 1.0f + Mathf.Abs(stride) * 0.06f;
            scaleX = 1.0f - Mathf.Abs(stride) * 0.03f;
        }
        else
        {
            // Subtle idle breathing pulse
            float breathe = Mathf.Sin(_time * 2.8f + (float)e.SeedPhase);
            scaleY = 1.0f + breathe * 0.025f;
            scaleX = 1.0f - breathe * 0.015f;
            scaleZ = 1.0f - breathe * 0.015f;
        }

        // Layer crisp impact recoil squash & knockback tilt on top!
        if (vis.RecoilImpulse > 0.01f)
        {
            float imp = vis.RecoilImpulse;
            scaleY *= 1.0f - imp * 0.18f;
            scaleX *= 1.0f + imp * 0.20f;
            scaleZ *= 1.0f + imp * 0.14f;
            pitchX -= imp * 0.32f;
            rollZ += imp * (e.FacingX >= 0 ? -0.18f : 0.18f);
        }

        vis.Root.Scale = new Vector3(scaleX, scaleY, scaleZ);
        vis.Root.Position = new Vector3((float)e.X, hopY, (float)e.Z);

        // Smooth orientation toward movement or facing + AAA pitch/roll lean
        if (vis.Model != null)
        {
            float yaw = speed > 0.25f
                ? Mathf.Atan2((float)e.Vx, (float)e.Vz)
                : (e.FacingX >= 0 ? Mathf.Pi * 0.42f : -Mathf.Pi * 0.42f);
            float smoothedYaw = Mathf.LerpAngle(vis.Model.Wrapper.Rotation.Y, yaw, 1f - Mathf.Exp(-11f * dt));
            vis.Model.Wrapper.Rotation = new Vector3(pitchX, smoothedYaw, rollZ);

            string desiredAnim = e.State switch
            {
                "windup" => "attack",
                "chase" => "walk",
                _ => "idle",
            };
            if (vis.Model.AnimPlayer != null && vis.LastAnim != desiredAnim)
            {
                vis.LastAnim = desiredAnim;
                GlbHelper.PlayBestAnimation(vis.Model.AnimPlayer, desiredAnim);
            }

            // Crisp hit-flash OR subtle crimson anticipation pulse during windup!
            float flashVal = (float)e.HitFlashTimer > 0.01f
                ? 1.0f
                : (e.State == "windup" ? 0.24f + 0.18f * Mathf.Abs(Mathf.Sin(_time * 18f)) : 0f);
            GlbHelper.SetHitFlash(vis.Model.Meshes, flashVal);
        }

        if (vis.StaggerHalo != null)
        {
            vis.StaggerHalo.Visible = e.State == "staggered";
            if (vis.StaggerHalo.Visible)
                vis.StaggerHalo.Rotation = new Vector3(0.25f, _time * 6.0f, Mathf.Sin(_time * 8f) * 0.22f);
        }

        // Boss Phase 2 aura & Rat King orbiting swarm
        if (vis.Phase2Aura != null)
        {
            vis.Phase2Aura.Visible = e.Phase >= 2;
            if (vis.Phase2Aura.Visible)
                vis.Phase2Aura.Rotation = new Vector3(0f, _time * 2.2f, 0f);
        }
        if (vis.RatSwarm != null)
            vis.RatSwarm.Rotation = new Vector3(0f, _time * 1.35f, 0f);

        // Camera-aligned HP bar draining smoothly left-to-right!
        float hpRatio = e.MaxHp > 0 ? Mathf.Clamp((float)e.Hp / e.MaxHp, 0f, 1f) : 0f;
        vis.HpBarRoot.Visible = !e.IsBoss && (hpRatio < 0.999f || e.Aggroed);
        if (vis.HpBarRoot.Visible)
        {
            if (cam != null)
                vis.HpBarRoot.GlobalBasis = cam.GlobalBasis;

            float fillScale = Mathf.Max(0.001f, hpRatio);
            vis.HpBarFill.Scale = new Vector3(fillScale, 1f, 1f);
            vis.HpBarFill.Position = new Vector3(-vis.BarWidth * 0.5f * (1f - fillScale), 0.02f, 0.02f);

            float stagRatio = e.MaxStagger > 0 ? Mathf.Clamp((float)(e.Stagger / e.MaxStagger), 0f, 1f) : 0f;
            vis.StaggerBarFill.Visible = stagRatio > 0.02f || e.State == "staggered";
            if (vis.StaggerBarFill.Visible)
            {
                float sFill = e.State == "staggered" ? 1f : Mathf.Max(0.01f, stagRatio);
                vis.StaggerBarFill.Scale = new Vector3(sFill, 1f, 1f);
                vis.StaggerBarFill.Position = new Vector3(-vis.BarWidth * 0.5f * (1f - sFill), -0.09f, 0.02f);
            }
        }

        // Status pips
        int count = System.Math.Min(4, e.ActiveStatuses.Count);
        for (int i = 0; i < 4; i++)
        {
            bool show = i < count;
            vis.StatusPips[i].Visible = show;
            if (show && vis.StatusPips[i].MaterialOverride is StandardMaterial3D sm)
            {
                Color c = StatusColors.TryGetValue(e.ActiveStatuses[i].Id, out var sc) ? sc : Colors.White;
                sm.AlbedoColor = c;
                sm.Emission = c;
            }
        }
    }

    private readonly record struct EnemyModelInfo(
        string Path,
        float TargetHeight,
        float MaxSpan,
        Color? Tint = null,
        float TintStrength = 0f,
        Color? Glow = null,
        float GlowEnergy = 0f);

    private static EnemyModelInfo ResolveEnemySpec(string typeId, float s) => typeId switch
    {
        "slime_yarn" => new("res://assets/models/external/enemy_slime_new.glb", 1.25f, 1.65f),
        "mouse_goblin" => new("res://assets/models/external/enemy_goblin_new.glb", 1.50f, 1.85f),
        "thorn_wolf" => new("res://assets/models/external/enemy_wolf_new.glb", 1.52f, 2.20f, Color.FromHtml("#5c7c60"), 0.14f),
        "fishbone_skeleton" => new("res://assets/models/characters/enemy_skeleton_crossbow.glb", 2.00f, 2.10f, Color.FromHtml("#d6c8ff"), 0.16f, Color.FromHtml("#8e72ff"), 0.35f),
        "frost_golem" => new("res://assets/models/external/enemy_ice_golem.glb", 2.35f, 2.65f, Color.FromHtml("#8be0ff"), 0.28f, Color.FromHtml("#38bdf8"), 0.45f),
        // Exact visual parity with closed treasure chest (WorldRenderer.BuildChest: h=1.24..1.36, span=1.92..2.11)!
        "mimic" => new("res://assets/models/external/enemy_mimic.glb", 1.34f, 2.08f),
        "corsair_crab" => new("res://assets/models/characters/enemy_crab.glb", 1.32f, 1.95f, Color.FromHtml("#e64833"), 0.34f),
        "swamp_toad" => new("res://assets/models/characters/enemy_slime_frog.glb", 1.50f, 1.95f, Color.FromHtml("#3eb85d"), 0.42f),
        "dune_viper" => new("res://assets/models/characters/enemy_snake.glb", 1.48f, 2.15f, Color.FromHtml("#d9a438"), 0.36f),
        "obsidian_spider" => new("res://assets/models/characters/enemy_spider.glb", 1.45f, 2.25f, Color.FromHtml("#3b2c4a"), 0.44f),
        "lava_knight" => new("res://assets/models/characters/enemy_knight.glb", 2.25f, 2.40f, Color.FromHtml("#4d2222"), 0.52f, Color.FromHtml("#ff5a1f"), 0.65f),
        "boss_rat_king" => new("res://assets/models/external/boss_rat_king_new.glb", 3.10f, 3.60f, Color.FromHtml("#9f7aea"), 0.10f, Color.FromHtml("#9e66ff"), 0.40f),
        "boss_corsair_captain" => new("res://assets/models/characters/enemy_shark.glb", 3.05f, 3.80f, Color.FromHtml("#2b6cb0"), 0.25f),
        "boss_swamp_hydra" => new("res://assets/models/characters/enemy_snake.glb", 3.25f, 4.00f, Color.FromHtml("#2f855a"), 0.36f, Color.FromHtml("#4ade80"), 0.48f),
        "boss_sand_sphinx" => new("res://assets/models/external/enemy_wolf_new.glb", 3.15f, 4.00f, Color.FromHtml("#e0a938"), 0.34f, Color.FromHtml("#f5b942"), 0.48f),
        "boss_frost_colossus" => new("res://assets/models/external/enemy_ice_golem.glb", 3.25f, 3.65f, Color.FromHtml("#93c5fd"), 0.30f, Color.FromHtml("#38bdf8"), 0.62f),
        "boss_dragon_claw" => new("res://assets/models/external/boss_dragon_new.glb", 4.15f, 5.20f, null, 0f, Color.FromHtml("#ff5a28"), 0.55f),
        _ => new("res://assets/models/external/enemy_slime_new.glb", Mathf.Clamp(s * 0.72f, 1.25f, 2.2f), 2.10f),
    };
}
