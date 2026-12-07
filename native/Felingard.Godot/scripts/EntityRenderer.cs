using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Physics;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Renders Hero (exact 2.5D tilted paper-doll cutout with animated spritesheets + dynamically sized
/// and body-calibrated equipment overlays + weapon-style-aware combo swing animation + real 3D Verlet
/// physical cloth cape + true directional geometric shadows + belt lantern + Regen/Aegis rings),
/// Miaou-sprit companion, and ALL 17 3D Enemy & Boss models with hardened visibility, articulated
/// Dragon/Wolf/Mimic rigs, exact grounding, camera-aligned HP + Stagger bars, and bespoke boss deaths!
/// </summary>
public partial class EntityRenderer : Node3D
{
    private const float SpriteTiltX = -0.48f; // Exact Cat Quest paper-cutout lean
    private const float HeroHeightMeters = 3.18f;
    private const float HeroPixelSize = HeroHeightMeters / 512f; // 512px per frame

    private GameDatabase _db = null!;
    private float _time;

    // --- Hero 2.5D Paper-Doll + 3D Physical Verlet Cape ---
    private Node3D _heroRoot = null!;
    private Node3D _heroTiltPivot = null!;
    private Sprite3D _heroBody = null!;
    private Node3D _capePivot = null!;
    private Sprite3D _equipCape = null!;
    private ClothMeshNode3D _heroCapeCloth = null!;
    private StandardMaterial3D _heroCapeMaterial = null!;
    private Vector3 _lastHeroWorldPos;
    private Vector3 _lastHeroWorldVel;
    private bool _heroClothInitialized;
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
    private Vector3 _capePivotRestPos = new(-0.08f, 0.96f, -0.065f);
    private Vector3 _armorRestPos = new(0.0f, 0.72f, 0.035f);
    private Vector3 _helmetRestPos = new(0.0f, 1.38f, 0.055f);
    private Vector3 _shieldRestPos = new(-0.36f, 0.78f, 0.068f);
    private Vector3 _weaponPivotRestPos = new(0.52f, 0.82f, 0.095f);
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

    private sealed class ArticulatedDragonRig
    {
        public required Node3D Root { get; init; }
        public required Node3D LeftWingPivot { get; init; }
        public required Node3D RightWingPivot { get; init; }
        public required Node3D HeadPivot { get; init; }
        public required Node3D JawPivot { get; init; }
        public required Node3D[] TailSegments { get; init; }
        public required Node3D[] LegPivots { get; init; }
        public required MeshInstance3D CoreGem { get; init; }
        public required List<MeshInstance3D> AllMeshes { get; init; }
    }

    private sealed class ArticulatedQuadrupedRig
    {
        public required Node3D SpinePivot { get; init; }
        public required Node3D HeadPivot { get; init; }
        public required Node3D JawPivot { get; init; }
        public required Node3D TailPivot { get; init; }
        public required Node3D[] LegPivots { get; init; }
        public required List<MeshInstance3D> AllMeshes { get; init; }
    }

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
        public Node3D? DisguisedChestNode { get; set; }
        public ArticulatedDragonRig? DragonRig { get; set; }
        public ArticulatedQuadrupedRig? QuadrupedRig { get; set; }
        public float TargetHeight { get; init; }
        public float BaseScale { get; init; }
        public float GroundYOffset { get; init; }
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

        // No artificial circular shadow disc: the hero casts a true geometric 3D directional/omni shadow!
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
            AlphaScissorThreshold = 0.35f,
            Shaded = true,
            DoubleSided = true,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided,
            RenderPriority = 1,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };
        _heroTiltPivot.AddChild(_heroBody);

        // Shoulder-anchored 3D Verlet physical cloth cape!
        _capePivot = new Node3D { Name = "CapePivot", Position = _capePivotRestPos };
        _heroTiltPivot.AddChild(_capePivot);
        _equipCape = MakeEquipSprite("EquipCape", Vector3.Zero, renderPriority: 0);
        _equipCape.Visible = false;
        _capePivot.AddChild(_equipCape);

        _heroCapeMaterial = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#b91c1c"),
            Roughness = 0.76f,
            Metallic = 0.06f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RimEnabled = true,
            Rim = 0.28f,
            RimTint = 0.35f,
        };
        _heroCapeCloth = new ClothMeshNode3D { Name = "HeroVerletCape" };
        var capeSolver = ClothVerletCore.CreateHeroCapePreset();
        // Configure torso capsule collider in local cape space so the cloth never clips through the cat's body
        capeSolver.AddOrUpdateCollider(
            0,
            new System.Numerics.Vector3(0f, -0.18f, 0.14f),
            new System.Numerics.Vector3(0f, -0.78f, 0.18f),
            0.24f);
        _heroCapeCloth.InitializeWithSolver(capeSolver, _heroCapeMaterial);
        // Offset légèrement en arrière (-Z) pour que les épaules de la cape s'attachent au col du héros
        _heroCapeCloth.Position = new Vector3(0f, 0.04f, -0.06f);
        _capePivot.AddChild(_heroCapeCloth);

        // Snug torso armor, forehead-fitted helmet (leaving cat ears clearly visible!), off-hand shield & paw weapon
        _equipArmor = MakeEquipSprite("EquipArmor", _armorRestPos, renderPriority: 2);
        _heroTiltPivot.AddChild(_equipArmor);

        _equipHelmet = MakeEquipSprite("EquipHelmet", _helmetRestPos, renderPriority: 3);
        _heroTiltPivot.AddChild(_equipHelmet);

        _equipShield = MakeEquipSprite("EquipShield", _shieldRestPos, renderPriority: 4);
        _heroTiltPivot.AddChild(_equipShield);

        _weaponPivot = new Node3D { Name = "WeaponPivot", Position = _weaponPivotRestPos };
        _heroTiltPivot.AddChild(_weaponPivot);
        _equipWeapon = MakeEquipSprite("EquipWeapon", new Vector3(0.32f, 0.30f, 0f), renderPriority: 5);
        _weaponPivot.AddChild(_equipWeapon);

        // Warm belt lantern (illuminates hero at night & inside dark dungeons with Forward+ omni shadows)
        _heroLantern = new OmniLight3D
        {
            Name = "HeroLantern",
            Position = new Vector3(0f, 1.45f, 0.65f),
            LightColor = Color.FromHtml("#ffcf7d"),
            LightEnergy = 0f,
            OmniRange = 10.5f,
            ShadowEnabled = true,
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
        AlphaScissorThreshold = 0.35f,
        Shaded = true,
        DoubleSided = true,
        CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided,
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
        // - Weapon pivot is shifted cleanly outward (0.44x width, Z=0.095) so the sword is held in the paw clear of the torso!
        float torsoY = _heroVisibleHeight * 0.365f;
        float shoulderCollarY = _heroVisibleHeight * 0.505f;
        float headBrowY = _heroVisibleHeight * 0.712f;
        float handY = _heroVisibleHeight * 0.395f;

        _capePivotRestPos = new Vector3(-_heroVisibleWidth * 0.04f, shoulderCollarY, -0.065f);
        _armorRestPos = new Vector3(0.0f, torsoY, 0.036f);
        _helmetRestPos = new Vector3(0.0f, headBrowY, 0.056f);
        _shieldRestPos = new Vector3(-_heroVisibleWidth * 0.34f, handY, 0.068f);
        _weaponPivotRestPos = new Vector3(_heroVisibleWidth * 0.44f, handY + 0.030f, 0.095f);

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
        bool onShip = state.Ship.IsSailing || p.OnShipDeck;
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

        Vector3 newHeroPos = new((float)p.X, (float)p.ElevationY + transitionYOffset, (float)p.Z);
        _heroRoot.Position = newHeroPos;

        // When on the ship deck, inherit the ship's exact 3D pitch and roll so the Captain stands naturally on the tilting quarterdeck!
        if (onShip)
        {
            _heroRoot.Rotation = new Vector3((float)state.Ship.Pitch, 0f, (float)state.Ship.Roll);
        }
        else
        {
            _heroRoot.Rotation = Vector3.Zero;
        }

        // Detect new attack start to capture exact duration & trigger snappy squash/stretch punch
        if (p.AttackAnimTimer > _lastTrackedAttackTimer + 0.02)
        {
            _activeAttackDuration = Mathf.Max(0.16f, (float)p.AttackAnimTimer);
            _heroLandingSquash = 1.0f;
        }
        _lastTrackedAttackTimer = p.AttackAnimTimer;
        _heroLandingSquash = Mathf.Max(0f, _heroLandingSquash - dt * 5.5f);

        // Determine Hero animation clip:
        // CRITICAL: While sailing or standing on the ship deck (onShip), NEVER play the walking animation!
        // The hero holds the helm in a steady captain "idle" posture.
        float speed = onShip ? 0f : Mathf.Sqrt((float)(p.Vx * p.Vx + p.Vz * p.Vz));
        bool isCasting = p.SpellCastAnimTimer > 0.01 && p.DodgeTimer <= 0.01;
        string anim = inTransition
            ? "walk"
            : (onShip
                ? (p.AttackAnimTimer > 0.01 ? "attack" : "idle")
                : (p.DodgeTimer > 0.01
                    ? "roll"
                    : (p.AttackAnimTimer > 0.01 ? "attack" : (speed > 0.45f ? "walk" : "idle"))));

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
        float walkBob = (anim == "walk" && !onShip) ? Mathf.Abs(Mathf.Sin(_time * 13.5f)) * 0.095f : 0f;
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
        else if (anim == "walk" && !onShip)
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

        // Sync layered equipment textures & real 3D physical Verlet cape simulation
        SyncHeroEquipmentOverlays(state, p, weather, anim, breathY, speed, isCasting, onShip, newHeroPos, dt);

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
                : Mathf.Sin(_time * 3.0f) * 0.06f - 0.22f;
            _weaponPivot.Position = _weaponPivotRestPos + new Vector3(0f, breathY, 0f);
            _weaponPivot.Rotation = new Vector3(0f, 0f, idleSway);
            _weaponPivot.Scale = Vector3.One;
        }
    }

    private Vector3 _armorOpaqueOffset = Vector3.Zero;
    private Vector3 _helmetOpaqueOffset = Vector3.Zero;
    private Vector3 _shieldOpaqueOffset = Vector3.Zero;

    private void SyncHeroEquipmentOverlays(
        GameState state,
        PlayerState p,
        WeatherController weather,
        string anim,
        float breathY,
        float speed,
        bool isCasting,
        bool onShip,
        Vector3 currentHeroPos,
        float dt)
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
            _helmetOpaqueOffset = ApplyEquipSprite(_equipHelmet, ResolveEquipmentSpritePath(hId, "helmet"), _heroVisibleWidth * 0.68f);
            _armorOpaqueOffset = ApplyEquipSprite(_equipArmor, ResolveEquipmentSpritePath(aId, "armor"), _heroVisibleHeight * 0.37f);
            ApplyVerletCapeStyle(cId);
        }

        // Hide gear cleanly during tuck-roll so rolling silhouette stays crisp
        bool rolling = anim == "roll";
        _equipWeapon.Visible = !rolling && _equipWeapon.Texture != null;
        _equipShield.Visible = !rolling && _equipShield.Texture != null;
        _equipHelmet.Visible = !rolling && _equipHelmet.Texture != null;
        _equipArmor.Visible = !rolling && _equipArmor.Texture != null;
        _equipCape.Visible = false; // Replaced by 3D physical Verlet cloth cape
        _heroCapeCloth.Visible = !rolling && !string.IsNullOrEmpty(cId);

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

        // Step the 140-particle / 722-constraint Verlet physical cloth solver on the Hero's cape!
        if (_heroCapeCloth.Visible && dt > 0.0001f)
        {
            if (!_heroClothInitialized || (currentHeroPos - _lastHeroWorldPos).LengthSquared() > 25f)
            {
                _lastHeroWorldPos = currentHeroPos;
                _lastHeroWorldVel = Vector3.Zero;
                _heroClothInitialized = true;
            }

            Vector3 worldVel = (currentHeroPos - _lastHeroWorldPos) / Mathf.Max(0.004f, dt);
            Vector3 worldAccel = (worldVel - _lastHeroWorldVel) / Mathf.Max(0.004f, dt);
            _lastHeroWorldPos = currentHeroPos;
            _lastHeroWorldVel = worldVel;

            float flipSign = _heroFlipSmooth >= 0f ? 1f : -1f;
            float envWindStrength = 1.6f + weather.WindIntensity * 4.8f + (onShip ? (float)state.Ship.WindStrength * 4.2f : 0f);
            float windAngle = onShip ? (float)state.Ship.WindAngle : _time * 0.25f;
            Vector3 ambientWind = new(
                Mathf.Cos(windAngle) * envWindStrength,
                0.35f + weather.WindIntensity * 0.45f,
                Mathf.Sin(windAngle) * envWindStrength - 1.15f);

            // Transform apparent wind & inertial acceleration into the cape's local space (accounting for paper-flip)
            Vector3 localApparentWind = new(
                (ambientWind.X - worldVel.X * 0.82f) * flipSign,
                ambientWind.Y - worldVel.Y * 0.45f + (isCasting ? 2.4f : 0f),
                ambientWind.Z - Mathf.Abs(worldVel.X) * 0.65f - worldVel.Z * 0.75f - 1.45f);

            Vector3 localInertialAccel = new(
                Mathf.Clamp(-worldAccel.X * 0.14f * flipSign, -8.5f, 8.5f),
                Mathf.Clamp(-worldAccel.Y * 0.12f, -6.0f, 6.0f),
                Mathf.Clamp(-worldAccel.Z * 0.14f - (p.AttackAnimTimer > 0.01 ? 3.2f : 0f), -9.5f, 4.0f));

            var solver = _heroCapeCloth.Solver;
            solver.SetExternalForces(
                new System.Numerics.Vector3(localApparentWind.X, localApparentWind.Y, localApparentWind.Z),
                new System.Numerics.Vector3(localInertialAccel.X, localInertialAccel.Y, localInertialAccel.Z),
                turbulenceAmplitude: 1.35f + weather.WindIntensity * 1.85f);

            _heroCapeCloth.StepAndUpload(dt);
        }
    }

    private void ApplyVerletCapeStyle(string? capeId)
    {
        if (string.IsNullOrEmpty(capeId)) return;
        string lower = capeId.ToLowerInvariant();
        if (lower.Contains("dragon"))
        {
            _heroCapeMaterial.AlbedoColor = Color.FromHtml("#8c1b1b");
            _heroCapeMaterial.EmissionEnabled = true;
            _heroCapeMaterial.Emission = Color.FromHtml("#ea580c");
            _heroCapeMaterial.EmissionEnergyMultiplier = 0.18f;
            _heroCapeMaterial.Backlight = new Color(0.38f, 0.12f, 0.05f);
            _heroCapeMaterial.Roughness = 0.72f;
        }
        else if (lower.Contains("star") || lower.Contains("arcane"))
        {
            _heroCapeMaterial.AlbedoColor = Color.FromHtml("#2b2973");
            _heroCapeMaterial.EmissionEnabled = true;
            _heroCapeMaterial.Emission = Color.FromHtml("#38bdf8");
            _heroCapeMaterial.EmissionEnergyMultiplier = 0.22f;
            _heroCapeMaterial.Backlight = new Color(0.10f, 0.22f, 0.38f);
            _heroCapeMaterial.Roughness = 0.68f;
        }
        else if (lower.Contains("knight") || lower.Contains("royal"))
        {
            _heroCapeMaterial.AlbedoColor = Color.FromHtml("#1e3a8a");
            _heroCapeMaterial.EmissionEnabled = false;
            _heroCapeMaterial.Backlight = new Color(0.08f, 0.16f, 0.34f);
            _heroCapeMaterial.Roughness = 0.76f;
        }
        else
        {
            _heroCapeMaterial.AlbedoColor = Color.FromHtml("#a82020");
            _heroCapeMaterial.EmissionEnabled = false;
            _heroCapeMaterial.Backlight = new Color(0.32f, 0.08f, 0.06f);
            _heroCapeMaterial.Roughness = 0.80f;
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
    /// Anchors the weapon's detected HILT pixel squarely at the paw pivot with a clean outward blade offset
    /// so the sword never clips through the hero's face or torso!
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
                ? box.MinX + (box.MaxX - box.MinX) * 0.14f
                : (box.MinX + box.MaxX) * 0.42f;
            float hiltRatioY = box.MaxY - (box.MaxY - box.MinY) * 0.10f;

            float hx = (hiltRatioX - 0.5f) * w * pxSize;
            float hy = -(hiltRatioY - 0.5f) * h * pxSize;
            // Additional +0.08m outward X offset keeps the guard & blade clear of the body
            sprite.Position = new Vector3(-hx + 0.08f, -hy + 0.04f, 0f);
        }
        else
        {
            sprite.PixelSize = desiredOpaqueMeters / Mathf.Max(w, h);
            sprite.Position = new Vector3(0.32f, 0.32f, 0f);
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
    // ENEMIES & BOSSES (ALL 17 TYPES WITH TRUE GEOMETRIC SHADOWS & ARTICULATED RIGS)
    // =========================================================================

    private void SyncEnemies(GameState state, GameDatabase db, float dt)
    {
        Camera3D? cam = GetViewport()?.GetCamera3D();
        var aliveIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in state.Enemies)
        {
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

        // No fake circular shadow cylinder: 3D enemy meshes cast true geometric directional & omni shadows!
        GlbHelper.NormalizedGlb? glb = null;
        ArticulatedDragonRig? dragonRig = null;
        ArticulatedQuadrupedRig? quadrupedRig = null;
        Node3D? disguisedChestNode = null;

        if (e.TypeId == "boss_dragon_claw")
        {
            glb = GlbHelper.InstantiateNormalized(
                spec.Path,
                spec.TargetHeight,
                yOffset: spec.YOffset,
                maxHorizontalSpan: spec.MaxSpan,
                hardenVisibility: true);

            if (glb != null && glb.Meshes.Count > 0)
            {
                GlbHelper.ApplyTintAndEmission(glb.Meshes, spec.Tint, spec.TintStrength, spec.Glow, spec.GlowEnergy);
                root.AddChild(glb.Wrapper);
            }
            else
            {
                dragonRig = BuildArticulatedDragonBossRig(spec.TargetHeight);
                root.AddChild(dragonRig.Root);
                glb = new GlbHelper.NormalizedGlb
                {
                    Wrapper = dragonRig.Root,
                    Pivot = dragonRig.Root,
                    AnimPlayer = null,
                    Meshes = dragonRig.AllMeshes,
                };
            }
        }
        else if (e.TypeId is "thorn_wolf" or "boss_sand_sphinx")
        {
            glb = GlbHelper.InstantiateNormalized(
                spec.Path,
                spec.TargetHeight,
                yOffset: spec.YOffset,
                maxHorizontalSpan: spec.MaxSpan,
                hardenVisibility: true);

            if (glb != null && glb.Meshes.Count > 0)
            {
                GlbHelper.ApplyTintAndEmission(glb.Meshes, spec.Tint, spec.TintStrength, spec.Glow, spec.GlowEnergy);
                root.AddChild(glb.Wrapper);
            }
            else
            {
                bool isSphinx = e.TypeId == "boss_sand_sphinx";
                quadrupedRig = BuildArticulatedQuadrupedRig(spec.TargetHeight, isSphinx);
                root.AddChild(quadrupedRig.SpinePivot);
                glb = new GlbHelper.NormalizedGlb
                {
                    Wrapper = quadrupedRig.SpinePivot,
                    Pivot = quadrupedRig.SpinePivot,
                    AnimPlayer = null,
                    Meshes = quadrupedRig.AllMeshes,
                };
            }
        }
        else
        {
            glb = GlbHelper.InstantiateNormalized(
                spec.Path,
                spec.TargetHeight,
                yOffset: spec.YOffset,
                maxHorizontalSpan: spec.MaxSpan,
                hardenVisibility: true);

            if (glb != null && glb.Meshes.Count > 0)
            {
                // Subtle per-instance organic variation for non-boss enemies so groups never look cloned
                float instanceTintJitter = e.IsBoss ? 0f : Mathf.Sin((float)e.SeedPhase * 3.7f) * 0.05f;
                Color? variedTint = spec.Tint.HasValue
                    ? spec.Tint.Value.Lightened(instanceTintJitter)
                    : null;
                GlbHelper.ApplyTintAndEmission(glb.Meshes, variedTint, spec.TintStrength, spec.Glow, spec.GlowEnergy);
                root.AddChild(glb.Wrapper);
            }
            else
            {
                Color fallbackCol = db.Enemies.TryGetValue(e.TypeId, out var d) ? Color.FromHtml(d.PrimaryColor) : Color.FromHtml("#e74c3c");
                root.AddChild(new MeshInstance3D
                {
                    Mesh = new CapsuleMesh { Radius = (float)e.Radius * 0.72f, Height = spec.TargetHeight },
                    Position = new Vector3(0f, spec.TargetHeight * 0.5f, 0f),
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = fallbackCol, Roughness = 0.65f },
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                });
            }
        }

        // MIMIC DISGUISE FIX: When the Mimic is out of combat (!e.Aggroed), display a closed treasure chest
        // so its tongue and teeth NEVER appear outside of combat!
        if (e.TypeId == "mimic")
        {
            disguisedChestNode = BuildClosedTreasureChestDisguise(spec.TargetHeight);
            root.AddChild(disguisedChestNode);
            bool inCombat = e.Aggroed || (e.State != "idle" && e.State != "disguised");
            disguisedChestNode.Visible = !inCombat;
            if (glb != null)
                glb.Wrapper.Visible = inCombat;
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

        // Camera-facing World-Space HP Bar + Stagger Sub-Bar
        float barW = e.IsBoss ? 2.4f : 1.50f;
        var hpRoot = new Node3D { Name = "HpBarRoot", Position = new Vector3(0f, spec.TargetHeight + 0.58f, 0f) };
        root.AddChild(hpRoot);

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
            DisguisedChestNode = disguisedChestNode,
            DragonRig = dragonRig,
            QuadrupedRig = quadrupedRig,
            TargetHeight = spec.TargetHeight,
            BaseScale = baseScale,
            GroundYOffset = spec.YOffset,
        };
    }

    private void UpdateEnemyVisual(EnemyVisual vis, EnemyInstance e, Camera3D? cam, float dt)
    {
        float hopY = 0f;
        float speed = Mathf.Sqrt((float)(e.Vx * e.Vx + e.Vz * e.Vz));
        float baseElevationY = (float)e.ElevationY;

        if (e.State == "dead")
        {
            float t = Mathf.Clamp((float)(e.DeathTimer / System.Math.Max(0.05, e.DeathDuration)), 0f, 1f);
            vis.HpBarRoot.Visible = false;
            if (vis.StaggerHalo != null) vis.StaggerHalo.Visible = false;

            if (e.IsBoss)
            {
                // Spectacular 3-stage Boss Death Cinematic (2.4s duration):
                // Stage 1 (0..0.42): Elemental convulsions & thrashing agony
                // Stage 2 (0.42..0.75): Skyward final roar & incandescent core overload
                // Stage 3 (0.75..1.0): Ground-shaking collapse & ash/crystal disintegration
                float bossPitch, bossRoll, bossScaleY, bossScaleXZ, liftY;
                if (t < 0.42f)
                {
                    float u = t / 0.42f;
                    float thrash = Mathf.Sin(u * Mathf.Pi * 7f) * (0.28f + u * 0.25f);
                    bossPitch = -0.25f * u + Mathf.Cos(u * 18f) * 0.14f;
                    bossRoll = thrash;
                    bossScaleY = 1.0f + Mathf.Sin(u * 22f) * 0.08f;
                    bossScaleXZ = 1.0f - Mathf.Sin(u * 22f) * 0.06f;
                    liftY = Mathf.Abs(thrash) * 0.35f;
                    if (vis.Model != null)
                        GlbHelper.SetHitFlash(vis.Model.Meshes, 0.35f + 0.45f * Mathf.Abs(Mathf.Sin(u * 24f)));
                }
                else if (t < 0.75f)
                {
                    float u = (t - 0.42f) / 0.33f;
                    bossPitch = Mathf.Lerp(-0.25f, -0.68f, u); // Rears head back toward the heavens
                    bossRoll = Mathf.Sin(u * 35f) * 0.12f;
                    bossScaleY = Mathf.Lerp(1.05f, 1.24f, u);
                    bossScaleXZ = Mathf.Lerp(1.02f, 1.18f, u);
                    liftY = Mathf.Sin(u * Mathf.Pi) * 0.55f;
                    if (vis.Model != null)
                        GlbHelper.SetHitFlash(vis.Model.Meshes, 0.75f + 0.25f * u);
                }
                else
                {
                    float u = (t - 0.75f) / 0.25f;
                    float collapse = 1f - Mathf.Pow(u, 1.6f);
                    bossPitch = Mathf.Lerp(-0.68f, 1.35f, u);
                    bossRoll = Mathf.Lerp(0f, 0.55f, u);
                    bossScaleY = Mathf.Max(0.05f, collapse * (1f - u * 0.45f));
                    bossScaleXZ = Mathf.Max(0.06f, collapse * (1f + u * 0.35f));
                    liftY = -u * 0.32f;
                    if (vis.Model != null)
                        GlbHelper.SetHitFlash(vis.Model.Meshes, 1.0f - u * 0.5f);
                }

                vis.Root.Scale = new Vector3(bossScaleXZ, bossScaleY, bossScaleXZ);
                vis.Root.Position = new Vector3((float)e.X, baseElevationY + liftY, (float)e.Z);
                if (vis.Model != null)
                    vis.Model.Wrapper.Rotation = new Vector3(bossPitch, vis.Model.Wrapper.Rotation.Y + dt * 1.4f, bossRoll);
                if (vis.DragonRig != null)
                    AnimateDragonBossRig(vis.DragonRig, e, speed, _time, isDying: true, deathProgress: t);
            }
            else
            {
                // Standard enemy topple collapse & dissolve shrink
                float shrink = 1f - Mathf.Pow(t, 1.8f);
                vis.Root.Scale = new Vector3(
                    Mathf.Max(0.05f, shrink * (1f + t * 0.25f)),
                    Mathf.Max(0.04f, shrink * (1f - t * 0.35f)),
                    Mathf.Max(0.05f, shrink * (1f + t * 0.25f)));
                vis.Root.Position = new Vector3((float)e.X, baseElevationY - t * 0.18f, (float)e.Z);
                if (vis.Model != null)
                    vis.Model.Wrapper.Rotation = new Vector3(t * 1.15f, vis.Model.Wrapper.Rotation.Y, t * 0.45f);
            }

            if (vis.Model?.AnimPlayer != null && vis.LastAnim != "death")
            {
                vis.LastAnim = "death";
                GlbHelper.PlayBestAnimation(vis.Model.AnimPlayer, "death");
            }
            return;
        }

        // Toggle Mimic closed-chest disguise vs open toothed jaw model:
        // Tongue and fangs are ONLY visible when the Mimic is aggroed/in combat!
        if (vis.DisguisedChestNode != null && vis.Model != null)
        {
            bool inCombat = e.Aggroed || (e.State != "idle" && e.State != "disguised");
            vis.DisguisedChestNode.Visible = !inCombat;
            vis.Model.Wrapper.Visible = inCombat;
            if (!inCombat)
            {
                vis.Root.Position = new Vector3((float)e.X, baseElevationY, (float)e.Z);
                vis.Root.Scale = Vector3.One;
                vis.HpBarRoot.Visible = false;
                return;
            }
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
            rollZ = Mathf.Sin(_time * 13.5f + (float)e.SeedPhase) * 0.22f;
            pitchX = 0.16f + Mathf.Cos(_time * 11f) * 0.08f;
            scaleY = 0.88f;
            scaleX = 1.08f;
            scaleZ = 1.08f;
        }
        else if (e.State == "windup")
        {
            float vibrate = Mathf.Sin(_time * 32f) * 0.055f;
            hopY = Mathf.Abs(vibrate);
            scaleY = 0.84f + vibrate * 0.6f;
            scaleX = 1.14f - vibrate * 0.4f;
            scaleZ = 1.14f - vibrate * 0.4f;
            pitchX = -0.22f;
        }
        else if (e.State == "recover")
        {
            pitchX = 0.24f;
            scaleY = 1.09f;
            scaleX = 0.94f;
            scaleZ = 1.08f;
        }
        else if (speed > 0.35f)
        {
            float stride = Mathf.Sin(_time * 9.5f + (float)e.SeedPhase);
            hopY = Mathf.Abs(stride) * (vis.QuadrupedRig != null ? 0.12f : 0.19f);
            rollZ = stride * 0.08f;
            scaleY = 1.0f + Mathf.Abs(stride) * 0.06f;
            scaleX = 1.0f - Mathf.Abs(stride) * 0.03f;
        }
        else
        {
            float breathe = Mathf.Sin(_time * 2.8f + (float)e.SeedPhase);
            scaleY = 1.0f + breathe * 0.025f;
            scaleX = 1.0f - breathe * 0.015f;
            scaleZ = 1.0f - breathe * 0.015f;
        }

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
        vis.Root.Position = new Vector3((float)e.X, baseElevationY + hopY, (float)e.Z);

        // Animate bespoke articulated rigs (Drak-Miaou Dragon Boss & Thorn Wolf / Sand Sphinx Quadrupeds)
        if (vis.DragonRig != null)
        {
            AnimateDragonBossRig(vis.DragonRig, e, speed, _time, isDying: false, deathProgress: 0f);
        }
        if (vis.QuadrupedRig != null)
        {
            AnimateQuadrupedRig(vis.QuadrupedRig, e, speed, _time);
        }

        // Smooth orientation toward movement or facing + AAA pitch/roll lean
        if (vis.Model != null)
        {
            float yaw = speed > 0.25f
                ? Mathf.Atan2((float)e.Vx, (float)e.Vz)
                : (Mathf.Abs((float)e.FacingAngle) > 0.001f
                    ? (float)e.FacingAngle
                    : (e.FacingX >= 0 ? Mathf.Pi * 0.42f : -Mathf.Pi * 0.42f));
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

    // =========================================================================
    // BESPOKE 3D ARTICULATED RIGS (MIMIC CHEST DISGUISE, QUADRUPED WOLF, DRAGON BOSS)
    // =========================================================================

    private static Node3D BuildClosedTreasureChestDisguise(float targetHeight)
    {
        var glb = GlbHelper.InstantiateNormalized(
            "res://assets/models/props/chest_closed.glb",
            targetHeight,
            maxHorizontalSpan: 2.08f,
            hardenVisibility: true);
        if (glb != null && glb.Meshes.Count > 0)
            return glb.Wrapper;

        var chest = new Node3D { Name = "MimicDisguisedChest" };
        var woodMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#7c4722"), Roughness = 0.72f };
        var goldMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#eab308"), Metallic = 0.65f, Roughness = 0.32f };

        chest.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(1.55f, 0.78f, 1.05f) },
            Position = new Vector3(0f, 0.39f, 0f),
            MaterialOverride = woodMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
        chest.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.52f, BottomRadius = 0.52f, Height = 1.56f, RadialSegments = 14 },
            Position = new Vector3(0f, 0.78f, 0f),
            Rotation = new Vector3(0f, 0f, Mathf.Pi * 0.5f),
            MaterialOverride = woodMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
        chest.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.24f, 0.34f, 1.12f) },
            Position = new Vector3(0f, 0.62f, 0f),
            MaterialOverride = goldMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
        return chest;
    }

    private static ArticulatedQuadrupedRig BuildArticulatedQuadrupedRig(float targetHeight, bool isSphinx)
    {
        float sc = targetHeight / 1.55f;
        var meshes = new List<MeshInstance3D>();
        var spine = new Node3D { Name = isSphinx ? "SphinxRig" : "ThornWolfRig" };

        Color furCol = isSphinx ? Color.FromHtml("#d49b35") : Color.FromHtml("#475842");
        Color maneCol = isSphinx ? Color.FromHtml("#1e3a8a") : Color.FromHtml("#2d3a2a");
        Color thornCol = isSphinx ? Color.FromHtml("#38bdf8") : Color.FromHtml("#9d3464");
        Color eyeCol = isSphinx ? Color.FromHtml("#38bdf8") : Color.FromHtml("#ff3b30");

        var furMat = new StandardMaterial3D { AlbedoColor = furCol, Roughness = 0.75f };
        var maneMat = new StandardMaterial3D { AlbedoColor = maneCol, Roughness = 0.65f, Metallic = isSphinx ? 0.25f : 0.05f };
        var thornMat = new StandardMaterial3D
        {
            AlbedoColor = thornCol,
            EmissionEnabled = true,
            Emission = thornCol,
            EmissionEnergyMultiplier = isSphinx ? 0.85f : 0.45f,
            Roughness = 0.45f,
        };
        var eyeMat = new StandardMaterial3D
        {
            AlbedoColor = eyeCol,
            EmissionEnabled = true,
            Emission = eyeCol,
            EmissionEnergyMultiplier = 2.4f,
        };

        MeshInstance3D AddPart(Node3D parent, Mesh mesh, Vector3 pos, Vector3 rot, Material mat)
        {
            var mi = new MeshInstance3D
            {
                Mesh = mesh,
                Position = pos,
                Rotation = rot,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            parent.AddChild(mi);
            meshes.Add(mi);
            return mi;
        }

        // Muscular quadruped chest & hindquarters
        AddPart(spine, new CapsuleMesh { Radius = 0.36f * sc, Height = 1.48f * sc }, new Vector3(0f, 0.78f * sc, 0f), new Vector3(Mathf.Pi * 0.5f, 0f, 0f), furMat);
        AddPart(spine, new SphereMesh { Radius = 0.42f * sc }, new Vector3(0f, 0.86f * sc, 0.38f * sc), Vector3.Zero, maneMat);

        // Dorsal thorns / royal ridge spikes along the spine
        for (int i = 0; i < 4; i++)
        {
            float z = (0.38f - i * 0.26f) * sc;
            AddPart(spine, new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.09f * sc, Height = 0.36f * sc },
                new Vector3(0f, 1.18f * sc, z), new Vector3(-0.35f, 0f, 0f), thornMat);
        }

        // Articulated Head & Snapping Jaw
        var headPivot = new Node3D { Name = "HeadPivot", Position = new Vector3(0f, 1.04f * sc, 0.72f * sc) };
        spine.AddChild(headPivot);
        AddPart(headPivot, new BoxMesh { Size = new Vector3(0.52f * sc, 0.44f * sc, 0.56f * sc) }, new Vector3(0f, 0.06f * sc, 0.14f * sc), Vector3.Zero, furMat);
        // Snout
        AddPart(headPivot, new BoxMesh { Size = new Vector3(0.32f * sc, 0.22f * sc, 0.42f * sc) }, new Vector3(0f, 0.02f * sc, 0.46f * sc), Vector3.Zero, furMat);
        // Pointed ears
        AddPart(headPivot, new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.11f * sc, Height = 0.32f * sc }, new Vector3(-0.18f * sc, 0.36f * sc, 0.04f * sc), new Vector3(0.15f, 0f, 0.2f), maneMat);
        AddPart(headPivot, new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.11f * sc, Height = 0.32f * sc }, new Vector3(0.18f * sc, 0.36f * sc, 0.04f * sc), new Vector3(0.15f, 0f, -0.2f), maneMat);
        // Glowing predator eyes
        AddPart(headPivot, new SphereMesh { Radius = 0.065f * sc }, new Vector3(-0.15f * sc, 0.12f * sc, 0.38f * sc), Vector3.Zero, eyeMat);
        AddPart(headPivot, new SphereMesh { Radius = 0.065f * sc }, new Vector3(0.15f * sc, 0.12f * sc, 0.38f * sc), Vector3.Zero, eyeMat);

        var jawPivot = new Node3D { Name = "JawPivot", Position = new Vector3(0f, -0.08f * sc, 0.22f * sc) };
        headPivot.AddChild(jawPivot);
        AddPart(jawPivot, new BoxMesh { Size = new Vector3(0.28f * sc, 0.12f * sc, 0.40f * sc) }, new Vector3(0f, -0.04f * sc, 0.20f * sc), Vector3.Zero, maneMat);

        // Articulated Tail
        var tailPivot = new Node3D { Name = "TailPivot", Position = new Vector3(0f, 0.84f * sc, -0.68f * sc) };
        spine.AddChild(tailPivot);
        AddPart(tailPivot, new CapsuleMesh { Radius = 0.11f * sc, Height = 0.78f * sc }, new Vector3(0f, 0.06f * sc, -0.32f * sc), new Vector3(-1.1f, 0f, 0f), maneMat);

        // 4 Articulated Legs (Front-Left, Front-Right, Back-Left, Back-Right)
        var legs = new Node3D[4];
        Vector3[] legAnchors =
        [
            new(-0.24f * sc, 0.64f * sc, 0.44f * sc),
            new(0.24f * sc, 0.64f * sc, 0.44f * sc),
            new(-0.26f * sc, 0.64f * sc, -0.44f * sc),
            new(0.26f * sc, 0.64f * sc, -0.44f * sc),
        ];
        for (int i = 0; i < 4; i++)
        {
            var lp = new Node3D { Name = $"Leg_{i}", Position = legAnchors[i] };
            spine.AddChild(lp);
            AddPart(lp, new CapsuleMesh { Radius = 0.11f * sc, Height = 0.68f * sc }, new Vector3(0f, -0.30f * sc, 0f), Vector3.Zero, furMat);
            AddPart(lp, new BoxMesh { Size = new Vector3(0.18f * sc, 0.12f * sc, 0.26f * sc) }, new Vector3(0f, -0.58f * sc, 0.06f * sc), Vector3.Zero, maneMat);
            legs[i] = lp;
        }

        return new ArticulatedQuadrupedRig
        {
            SpinePivot = spine,
            HeadPivot = headPivot,
            JawPivot = jawPivot,
            TailPivot = tailPivot,
            LegPivots = legs,
            AllMeshes = meshes,
        };
    }

    private static void AnimateQuadrupedRig(ArticulatedQuadrupedRig rig, EnemyInstance e, float speed, float time)
    {
        float phase = time * 11.5f + (float)e.SeedPhase;
        bool running = speed > 0.35f;
        bool windup = e.State == "windup";
        bool recover = e.State == "recover";

        if (windup)
        {
            // Coiled predator snarl before lunging!
            rig.HeadPivot.Rotation = new Vector3(-0.28f + Mathf.Sin(time * 28f) * 0.06f, 0f, 0f);
            rig.JawPivot.Rotation = new Vector3(0.52f + Mathf.Sin(time * 24f) * 0.12f, 0f, 0f);
            rig.TailPivot.Rotation = new Vector3(0.45f, Mathf.Sin(time * 18f) * 0.35f, 0f);
            rig.LegPivots[0].Rotation = new Vector3(-0.45f, 0f, 0f);
            rig.LegPivots[1].Rotation = new Vector3(-0.45f, 0f, 0f);
            rig.LegPivots[2].Rotation = new Vector3(0.42f, 0f, 0f);
            rig.LegPivots[3].Rotation = new Vector3(0.42f, 0f, 0f);
        }
        else if (recover)
        {
            // Ferocious bite snap follow-through!
            rig.HeadPivot.Rotation = new Vector3(0.22f, 0f, 0f);
            rig.JawPivot.Rotation = new Vector3(0.08f, 0f, 0f);
            rig.LegPivots[0].Rotation = new Vector3(0.55f, 0f, 0f);
            rig.LegPivots[1].Rotation = new Vector3(0.55f, 0f, 0f);
            rig.LegPivots[2].Rotation = new Vector3(-0.48f, 0f, 0f);
            rig.LegPivots[3].Rotation = new Vector3(-0.48f, 0f, 0f);
        }
        else if (running)
        {
            // Rotary quadruped gallop stride: front and hind pairs bound in counter-phase!
            float g1 = Mathf.Sin(phase) * 0.68f;
            float g2 = Mathf.Sin(phase + 0.55f) * 0.68f;
            float h1 = Mathf.Sin(phase + Mathf.Pi) * 0.64f;
            float h2 = Mathf.Sin(phase + Mathf.Pi + 0.55f) * 0.64f;

            rig.LegPivots[0].Rotation = new Vector3(g1, 0f, 0f);
            rig.LegPivots[1].Rotation = new Vector3(g2, 0f, 0f);
            rig.LegPivots[2].Rotation = new Vector3(h1, 0f, 0f);
            rig.LegPivots[3].Rotation = new Vector3(h2, 0f, 0f);

            rig.HeadPivot.Rotation = new Vector3(Mathf.Cos(phase) * 0.14f, 0f, 0f);
            rig.JawPivot.Rotation = new Vector3(0.18f + Mathf.Abs(Mathf.Sin(phase * 0.5f)) * 0.16f, 0f, 0f);
            rig.TailPivot.Rotation = new Vector3(Mathf.Sin(phase) * 0.25f, Mathf.Cos(phase * 0.7f) * 0.28f, 0f);
        }
        else
        {
            // Alert prowling breath
            float idle = Mathf.Sin(time * 2.8f + (float)e.SeedPhase);
            for (int i = 0; i < 4; i++)
                rig.LegPivots[i].Rotation = Vector3.Zero;
            rig.HeadPivot.Rotation = new Vector3(idle * 0.06f, Mathf.Sin(time * 1.4f) * 0.12f, 0f);
            rig.JawPivot.Rotation = new Vector3(0.08f + Mathf.Max(0f, idle) * 0.10f, 0f, 0f);
            rig.TailPivot.Rotation = new Vector3(0f, Mathf.Sin(time * 2.2f) * 0.26f, 0f);
        }
    }

    /// <summary>
    /// Builds an imposing, multi-jointed 3D articulated PBR Drak-Miaou Dragon-Griffe boss rig
    /// with crimson-obsidian dragon scales, incandescent molten chest core, horned cat-dragon head,
    /// snapping jaws, huge articulated leathery wings, 4 clawed legs, and a 5-segment spiked tail!
    /// </summary>
    private static ArticulatedDragonRig BuildArticulatedDragonBossRig(float targetHeight)
    {
        float sc = targetHeight / 4.15f;
        var meshes = new List<MeshInstance3D>();
        var root = new Node3D { Name = "DrakMiaouArticulatedRig" };

        var scaleMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#991b1b"),
            Metallic = 0.28f,
            Roughness = 0.46f,
            RimEnabled = true,
            Rim = 0.35f,
            RimTint = 0.4f,
        };
        var bellyGoldMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#d97706"),
            Metallic = 0.52f,
            Roughness = 0.34f,
        };
        var wingMembraneMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#7f1d1d"),
            Roughness = 0.62f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            EmissionEnabled = true,
            Emission = Color.FromHtml("#ea580c"),
            EmissionEnergyMultiplier = 0.28f,
        };
        var hornObsidianMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#1f161b"),
            Metallic = 0.45f,
            Roughness = 0.32f,
        };
        var magmaCoreMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#fb923c"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#ff5a1f"),
            EmissionEnergyMultiplier = 2.6f,
            Roughness = 0.2f,
        };

        MeshInstance3D AddPart(Node3D parent, Mesh mesh, Vector3 pos, Vector3 rot, Material mat)
        {
            var mi = new MeshInstance3D
            {
                Mesh = mesh,
                Position = pos,
                Rotation = rot,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            parent.AddChild(mi);
            meshes.Add(mi);
            return mi;
        }

        // Armored Dragon Torso & Golden Chest Plates
        AddPart(root, new CapsuleMesh { Radius = 0.92f * sc, Height = 2.85f * sc }, new Vector3(0f, 1.65f * sc, 0f), new Vector3(0.65f, 0f, 0f), scaleMat);
        AddPart(root, new SphereMesh { Radius = 0.86f * sc }, new Vector3(0f, 1.85f * sc, 0.52f * sc), Vector3.Zero, bellyGoldMat);
        var coreGem = AddPart(root, new SphereMesh { Radius = 0.38f * sc }, new Vector3(0f, 1.92f * sc, 1.18f * sc), Vector3.Zero, magmaCoreMat);

        // Dorsal spines along back
        for (int i = 0; i < 5; i++)
        {
            float t = i / 4f;
            AddPart(root, new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.16f * sc, Height = 0.62f * sc },
                new Vector3(0f, (2.55f - t * 0.72f) * sc, (0.35f - t * 1.35f) * sc),
                new Vector3(-0.55f, 0f, 0f), hornObsidianMat);
        }

        // Horned Feline-Dragon Head & Articulated Fire-Breathing Jaws
        var headPivot = new Node3D { Name = "DragonHeadPivot", Position = new Vector3(0f, 2.75f * sc, 1.12f * sc) };
        root.AddChild(headPivot);
        AddPart(headPivot, new BoxMesh { Size = new Vector3(1.12f * sc, 0.92f * sc, 1.18f * sc) }, new Vector3(0f, 0.18f * sc, 0.32f * sc), Vector3.Zero, scaleMat);
        AddPart(headPivot, new BoxMesh { Size = new Vector3(0.76f * sc, 0.48f * sc, 0.82f * sc) }, new Vector3(0f, 0.08f * sc, 0.95f * sc), Vector3.Zero, scaleMat);

        // Twin curved obsidian dragon horns + feline dragon ears
        AddPart(headPivot, new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.18f * sc, Height = 1.15f * sc }, new Vector3(-0.42f * sc, 0.85f * sc, -0.08f * sc), new Vector3(-0.62f, 0f, 0.32f), hornObsidianMat);
        AddPart(headPivot, new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.18f * sc, Height = 1.15f * sc }, new Vector3(0.42f * sc, 0.85f * sc, -0.08f * sc), new Vector3(-0.62f, 0f, -0.32f), hornObsidianMat);
        AddPart(headPivot, new PrismMesh { Size = new Vector3(0.36f * sc, 0.52f * sc, 0.24f * sc) }, new Vector3(-0.46f * sc, 0.66f * sc, 0.26f * sc), new Vector3(0f, 0f, 0.24f), scaleMat);
        AddPart(headPivot, new PrismMesh { Size = new Vector3(0.36f * sc, 0.52f * sc, 0.24f * sc) }, new Vector3(0.46f * sc, 0.66f * sc, 0.26f * sc), new Vector3(0f, 0f, -0.24f), scaleMat);

        // Blazing molten dragon eyes
        AddPart(headPivot, new SphereMesh { Radius = 0.14f * sc }, new Vector3(-0.34f * sc, 0.28f * sc, 0.78f * sc), Vector3.Zero, magmaCoreMat);
        AddPart(headPivot, new SphereMesh { Radius = 0.14f * sc }, new Vector3(0.34f * sc, 0.28f * sc, 0.78f * sc), Vector3.Zero, magmaCoreMat);

        // Lower jaw with fangs & inner throat glow
        var jawPivot = new Node3D { Name = "DragonJawPivot", Position = new Vector3(0f, -0.14f * sc, 0.42f * sc) };
        headPivot.AddChild(jawPivot);
        AddPart(jawPivot, new BoxMesh { Size = new Vector3(0.68f * sc, 0.26f * sc, 0.84f * sc) }, new Vector3(0f, -0.08f * sc, 0.42f * sc), Vector3.Zero, bellyGoldMat);
        AddPart(jawPivot, new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.08f * sc, Height = 0.32f * sc }, new Vector3(-0.24f * sc, 0.12f * sc, 0.72f * sc), Vector3.Zero, hornObsidianMat);
        AddPart(jawPivot, new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.08f * sc, Height = 0.32f * sc }, new Vector3(0.24f * sc, 0.12f * sc, 0.72f * sc), Vector3.Zero, hornObsidianMat);

        // Articulated Left & Right Dragon Wings
        Node3D BuildWing(string name, float sideSign)
        {
            var pivot = new Node3D { Name = name, Position = new Vector3(sideSign * 0.78f * sc, 2.35f * sc, 0.18f * sc) };
            root.AddChild(pivot);
            // Leading wing bone spar
            AddPart(pivot, new CapsuleMesh { Radius = 0.14f * sc, Height = 2.65f * sc },
                new Vector3(sideSign * 1.25f * sc, 0.55f * sc, -0.12f * sc),
                new Vector3(0f, 0f, -sideSign * 1.15f), scaleMat);
            // Outer wing bone spar
            AddPart(pivot, new CapsuleMesh { Radius = 0.10f * sc, Height = 2.15f * sc },
                new Vector3(sideSign * 2.55f * sc, 0.42f * sc, -0.35f * sc),
                new Vector3(0f, 0f, -sideSign * 1.48f), hornObsidianMat);
            // Inner & outer leathery wing membranes
            AddPart(pivot, new PrismMesh { Size = new Vector3(1.85f * sc, 0.08f * sc, 1.95f * sc) },
                new Vector3(sideSign * 1.25f * sc, 0.15f * sc, -0.58f * sc),
                new Vector3(0.18f, sideSign * 0.22f, sideSign * 0.25f), wingMembraneMat);
            AddPart(pivot, new PrismMesh { Size = new Vector3(1.95f * sc, 0.07f * sc, 1.75f * sc) },
                new Vector3(sideSign * 2.55f * sc, 0.08f * sc, -0.74f * sc),
                new Vector3(0.22f, sideSign * 0.38f, sideSign * 0.12f), wingMembraneMat);
            return pivot;
        }

        var leftWing = BuildWing("LeftWingPivot", -1f);
        var rightWing = BuildWing("RightWingPivot", 1f);

        // 4 Muscular Clawed Dragon Limbs
        var legs = new Node3D[4];
        Vector3[] legPositions =
        [
            new(-0.78f * sc, 1.12f * sc, 0.68f * sc),
            new(0.78f * sc, 1.12f * sc, 0.68f * sc),
            new(-0.84f * sc, 1.18f * sc, -0.58f * sc),
            new(0.84f * sc, 1.18f * sc, -0.58f * sc),
        ];
        for (int i = 0; i < 4; i++)
        {
            var lp = new Node3D { Name = $"DragonLeg_{i}", Position = legPositions[i] };
            root.AddChild(lp);
            AddPart(lp, new CapsuleMesh { Radius = 0.28f * sc, Height = 1.28f * sc }, new Vector3(0f, -0.52f * sc, 0f), Vector3.Zero, scaleMat);
            AddPart(lp, new BoxMesh { Size = new Vector3(0.54f * sc, 0.26f * sc, 0.68f * sc) }, new Vector3(0f, -1.02f * sc, 0.16f * sc), Vector3.Zero, hornObsidianMat);
            legs[i] = lp;
        }

        // 4-Segment Articulated Spiked Tail
        var tailSegs = new Node3D[4];
        Node3D parentTail = root;
        for (int s = 0; s < 4; s++)
        {
            var seg = new Node3D
            {
                Name = $"TailSeg_{s}",
                Position = s == 0 ? new Vector3(0f, 1.18f * sc, -1.05f * sc) : new Vector3(0f, -0.08f * sc, -0.78f * sc),
            };
            parentTail.AddChild(seg);
            float rad = (0.42f - s * 0.08f) * sc;
            AddPart(seg, new CapsuleMesh { Radius = rad, Height = 0.95f * sc }, new Vector3(0f, 0f, -0.38f * sc), new Vector3(Mathf.Pi * 0.5f, 0f, 0f), scaleMat);
            if (s == 3)
            {
                AddPart(seg, new PrismMesh { Size = new Vector3(0.68f * sc, 0.24f * sc, 0.72f * sc) }, new Vector3(0f, 0.08f * sc, -0.78f * sc), new Vector3(-Mathf.Pi * 0.5f, 0f, 0f), magmaCoreMat);
            }
            tailSegs[s] = seg;
            parentTail = seg;
        }

        return new ArticulatedDragonRig
        {
            Root = root,
            LeftWingPivot = leftWing,
            RightWingPivot = rightWing,
            HeadPivot = headPivot,
            JawPivot = jawPivot,
            TailSegments = tailSegs,
            LegPivots = legs,
            CoreGem = coreGem,
            AllMeshes = meshes,
        };
    }

    private static void AnimateDragonBossRig(
        ArticulatedDragonRig rig,
        EnemyInstance e,
        float speed,
        float time,
        bool isDying,
        float deathProgress)
    {
        float flapSpeed = isDying ? 14.0f : (e.Phase >= 2 ? 6.4f : (e.State == "windup" ? 8.5f : 3.8f));
        float flapAmp = isDying ? 0.75f : (e.State == "windup" ? 0.68f : 0.48f);
        float flap = Mathf.Sin(time * flapSpeed);

        // Powerful articulated 3D wing strokes
        rig.LeftWingPivot.Rotation = new Vector3(0.12f * flap, -0.18f * flap, flap * flapAmp);
        rig.RightWingPivot.Rotation = new Vector3(0.12f * flap, 0.18f * flap, -flap * flapAmp);

        // Serpentine 4-segment tail whip
        for (int s = 0; s < rig.TailSegments.Length; s++)
        {
            float tailWave = Mathf.Sin(time * (e.Phase >= 2 ? 5.2f : 3.4f) - s * 0.75f);
            rig.TailSegments[s].Rotation = new Vector3(0.08f * Mathf.Cos(time * 2.5f + s), tailWave * (0.24f + s * 0.08f), 0f);
        }

        // Head & fire-breathing jaw articulation
        if (isDying)
        {
            rig.HeadPivot.Rotation = new Vector3(-0.65f * deathProgress, Mathf.Sin(time * 16f) * 0.35f, 0f);
            rig.JawPivot.Rotation = new Vector3(0.72f, 0f, 0f);
        }
        else if (e.State == "windup")
        {
            rig.HeadPivot.Rotation = new Vector3(-0.28f, Mathf.Sin(time * 18f) * 0.14f, 0f);
            rig.JawPivot.Rotation = new Vector3(0.58f + Mathf.Sin(time * 22f) * 0.12f, 0f, 0f);
        }
        else if (e.State == "recover")
        {
            rig.HeadPivot.Rotation = new Vector3(0.18f, Mathf.Sin(time * 7f) * 0.32f, 0f);
            rig.JawPivot.Rotation = new Vector3(0.64f, 0f, 0f);
        }
        else
        {
            rig.HeadPivot.Rotation = new Vector3(Mathf.Sin(time * 2.4f) * 0.08f, Mathf.Sin(time * 1.6f) * 0.14f, 0f);
            rig.JawPivot.Rotation = new Vector3(0.14f + Mathf.Max(0f, Mathf.Sin(time * 2.4f)) * 0.16f, 0f, 0f);
        }

        // Heavy clawed stride when chasing
        if (speed > 0.35f && !isDying)
        {
            float stride = time * 6.5f;
            rig.LegPivots[0].Rotation = new Vector3(Mathf.Sin(stride) * 0.38f, 0f, 0f);
            rig.LegPivots[1].Rotation = new Vector3(Mathf.Sin(stride + Mathf.Pi) * 0.38f, 0f, 0f);
            rig.LegPivots[2].Rotation = new Vector3(Mathf.Sin(stride + Mathf.Pi) * 0.34f, 0f, 0f);
            rig.LegPivots[3].Rotation = new Vector3(Mathf.Sin(stride) * 0.34f, 0f, 0f);
        }
        else
        {
            for (int i = 0; i < 4; i++)
                rig.LegPivots[i].Rotation = Vector3.Zero;
        }

        // Molten chest core pulse
        float pulse = 1.0f + Mathf.Sin(time * (e.Phase >= 2 ? 9.5f : 4.5f)) * 0.16f;
        rig.CoreGem.Scale = Vector3.One * pulse;
    }

    private readonly record struct EnemyModelInfo(
        string Path,
        float TargetHeight,
        float MaxSpan,
        Color? Tint = null,
        float TintStrength = 0f,
        Color? Glow = null,
        float GlowEnergy = 0f,
        float YOffset = 0f);

    private static EnemyModelInfo ResolveEnemySpec(string typeId, float s) => typeId switch
    {
        "slime_yarn" => new("res://assets/models/external/enemy_slime_new.glb", 1.25f, 1.65f),
        "mouse_goblin" => new("res://assets/models/external/enemy_goblin_new.glb", 1.50f, 1.85f),
        "thorn_wolf" => new("res://assets/models/characters/enemy_wolf.glb", 1.52f, 2.20f, Color.FromHtml("#5c7c60"), 0.14f),
        // Grounded skeleton with YOffset: -0.14f so feet rest squarely on Y=0
        "fishbone_skeleton" => new("res://assets/models/characters/enemy_skeleton_crossbow.glb", 2.00f, 2.10f, Color.FromHtml("#d6c8ff"), 0.16f, Color.FromHtml("#8e72ff"), 0.35f, YOffset: -0.14f),
        "frost_golem" => new("res://assets/models/external/enemy_ice_golem.glb", 2.35f, 2.65f, Color.FromHtml("#8be0ff"), 0.28f, Color.FromHtml("#38bdf8"), 0.45f),
        "mimic" => new("res://assets/models/external/enemy_mimic.glb", 1.34f, 2.08f),
        "corsair_crab" => new("res://assets/models/characters/enemy_crab.glb", 1.32f, 1.95f, Color.FromHtml("#e64833"), 0.24f),
        "swamp_toad" => new("res://assets/models/characters/enemy_slime_frog.glb", 1.50f, 1.95f, Color.FromHtml("#3eb85d"), 0.25f),
        "dune_viper" => new("res://assets/models/characters/enemy_snake.glb", 1.48f, 2.15f, Color.FromHtml("#d9a438"), 0.22f),
        "obsidian_spider" => new("res://assets/models/characters/enemy_spider.glb", 1.45f, 2.25f, Color.FromHtml("#3b2c4a"), 0.24f, Color.FromHtml("#ff5a1f"), 0.42f),
        "lava_knight" => new("res://assets/models/characters/enemy_knight.glb", 2.25f, 2.40f, Color.FromHtml("#4d2222"), 0.28f, Color.FromHtml("#ff5a1f"), 0.65f),
        "boss_rat_king" => new("res://assets/models/external/boss_rat_king_new.glb", 3.10f, 3.60f, Color.FromHtml("#9f7aea"), 0.10f, Color.FromHtml("#9e66ff"), 0.40f),
        "boss_corsair_captain" => new("res://assets/models/characters/boss_corsair_captain.glb", 3.05f, 3.80f, Color.FromHtml("#7f1d1d"), 0.16f, Color.FromHtml("#f59e0b"), 0.28f),
        "boss_swamp_hydra" => new("res://assets/models/characters/boss_swamp_hydra.glb", 3.35f, 4.35f, Color.FromHtml("#2f855a"), 0.22f, Color.FromHtml("#4ade80"), 0.48f),
        "boss_sand_sphinx" => new("res://assets/models/characters/boss_sand_sphinx.glb", 3.20f, 4.25f, Color.FromHtml("#e0a938"), 0.18f, Color.FromHtml("#f5b942"), 0.48f),
        "boss_frost_colossus" => new("res://assets/models/characters/boss_frost_colossus.glb", 3.45f, 3.90f, Color.FromHtml("#93c5fd"), 0.22f, Color.FromHtml("#38bdf8"), 0.62f),
        "boss_dragon_claw" => new("res://assets/models/external/boss_dragon_new.glb", 4.25f, 5.40f, null, 0f, Color.FromHtml("#ff5a28"), 0.55f),
        _ => new("res://assets/models/external/enemy_slime_new.glb", Mathf.Clamp(s * 0.72f, 1.25f, 2.2f), 2.10f),
    };
}
