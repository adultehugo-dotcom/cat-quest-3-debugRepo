using Felingard.Core.Data;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Renders Hero (exact 2.5D tilted paper-doll cutout with animated spritesheets + layered equipment overlays +
/// billowing cape + belt lantern + Regen/Aegis rings), Miaou-sprit companion (animated spirit + golden halo +
/// sparkles), and ALL 17 3D Enemy & Boss GLB models with exact heights, tints, animations, HP bars, status pips,
/// Rat King orbiting mouse swarm, and Dragon Phase 2 aura!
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
    private Sprite3D _equipCape = null!;
    private Sprite3D _equipArmor = null!;
    private Sprite3D _equipHelmet = null!;
    private Sprite3D _equipShield = null!;
    private Sprite3D _equipWeapon = null!;
    private Node3D _weaponPivot = null!;
    private OmniLight3D _heroLantern = null!;
    private MeshInstance3D _regenRing = null!;
    private MeshInstance3D _aegisDome = null!;

    private Texture2D? _texHeroIdle;
    private Texture2D? _texHeroWalk;
    private Texture2D? _texHeroAttack;
    private Texture2D? _texHeroRoll;
    private string _currentHeroAnim = "";
    private float _heroAnimTimer;
    private string _lastEquippedSig = "";
    private float _heroFlipSmooth = 1f;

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
        public required MeshInstance3D HpBarFill { get; init; }
        public required Node3D HpBarRoot { get; init; }
        public required MeshInstance3D[] StatusPips { get; init; }
        public Node3D? Phase2Aura { get; set; }
        public Node3D? RatSwarm { get; set; }
        public float TargetHeight { get; init; }
        public float BaseScale { get; init; }
        public string LastAnim { get; set; } = "";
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

        _heroBody = new Sprite3D
        {
            Name = "HeroBody",
            Texture = _texHeroIdle,
            Hframes = 6,
            Vframes = 5,
            PixelSize = HeroPixelSize,
            Centered = true,
            Position = new Vector3(0f, HeroHeightMeters * 0.46f, 0f),
            AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
            Shaded = false,
            DoubleSided = true,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };
        _heroTiltPivot.AddChild(_heroBody);

        // Layered Equipment Cutout Sprites (256x256 sprites -> crisp alignment over 512px hero)
        float eqPx = HeroHeightMeters * 0.48f / 256f;

        _equipCape = MakeEquipSprite("EquipCape", eqPx * 1.15f, new Vector3(-0.18f, 1.08f, -0.07f));
        _heroTiltPivot.AddChild(_equipCape);

        _equipArmor = MakeEquipSprite("EquipArmor", eqPx * 0.96f, new Vector3(0f, 1.02f, 0.04f));
        _heroTiltPivot.AddChild(_equipArmor);

        _equipHelmet = MakeEquipSprite("EquipHelmet", eqPx * 0.92f, new Vector3(0f, 1.72f, 0.06f));
        _heroTiltPivot.AddChild(_equipHelmet);

        _equipShield = MakeEquipSprite("EquipShield", eqPx * 0.85f, new Vector3(-0.56f, 1.04f, 0.08f));
        _heroTiltPivot.AddChild(_equipShield);

        _weaponPivot = new Node3D { Name = "WeaponPivot", Position = new Vector3(0.56f, 1.05f, 0.10f) };
        _heroTiltPivot.AddChild(_weaponPivot);
        _equipWeapon = MakeEquipSprite("EquipWeapon", eqPx * 1.08f, new Vector3(0.24f, 0.22f, 0f));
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
                EmissionEnergyMultiplier = 2.0f,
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
                EmissionEnergyMultiplier = 0.85f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _heroRoot.AddChild(_aegisDome);
    }

    private static Sprite3D MakeEquipSprite(string name, float pixelSize, Vector3 pos) => new()
    {
        Name = name,
        PixelSize = pixelSize,
        Centered = true,
        Position = pos,
        AlphaCut = SpriteBase3D.AlphaCutMode.Discard,
        Shaded = false,
        DoubleSided = true,
        Visible = false,
    };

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
                EmissionEnergyMultiplier = 2.0f,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _companionRoot.AddChild(_companionHalo);

        _companionRoot.AddChild(new OmniLight3D
        {
            Position = new Vector3(0f, 0.2f, 0.3f),
            LightColor = Color.FromHtml("#78e8ff"),
            LightEnergy = 1.15f,
            OmniRange = 5.5f,
        });

        // Orbiting sparkle trail
        var spMesh = new SphereMesh { Radius = 0.055f, RadialSegments = 6, Rings = 4 };
        spMesh.Material = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#bae6fd"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#38bdf8"),
            EmissionEnergyMultiplier = 2.4f,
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
        _heroRoot.Position = new Vector3((float)p.X, (float)p.ElevationY, (float)p.Z);

        // Determine Hero animation clip
        float speed = Mathf.Sqrt((float)(p.Vx * p.Vx + p.Vz * p.Vz));
        string anim = p.DodgeTimer > 0.01
            ? "roll"
            : (p.AttackAnimTimer > 0.01 ? "attack" : (speed > 0.45f ? "walk" : "idle"));

        if (anim != _currentHeroAnim)
        {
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
            "attack" => Mathf.Clamp((int)(_heroAnimTimer * 42f), 0, totalFrames - 1),
            "walk" => (int)(_heroAnimTimer * 30f) % totalFrames,
            _ => (int)(_heroAnimTimer * 24f) % totalFrames,
        };
        _heroBody.Frame = frame;

        // Smooth paper-flip overshoot when changing left/right facing
        float targetFlip = p.FacingX < -0.05 ? -1f : 1f;
        _heroFlipSmooth = Mathf.Lerp(_heroFlipSmooth, targetFlip, 1f - Mathf.Exp(-18f * dt));
        float squashX = Mathf.Max(0.18f, Mathf.Abs(_heroFlipSmooth)) * (_heroFlipSmooth >= 0f ? 1f : -1f);
        float walkBob = anim == "walk" ? Mathf.Abs(Mathf.Sin(_time * 13f)) * 0.08f : 0f;
        _heroTiltPivot.Scale = new Vector3(squashX, 1f, 1f);
        _heroTiltPivot.Position = new Vector3(0f, walkBob, 0f);

        // Hit-flash / dodge blink modulation
        if (p.HitFlashTimer > 0.01)
            _heroBody.Modulate = new Color(1.0f, 0.45f, 0.45f, 1f);
        else if (p.InvulnTimer > 0.01 && ((int)(_time * 22f) & 1) == 0)
            _heroBody.Modulate = new Color(1f, 1f, 1f, 0.58f);
        else
            _heroBody.Modulate = Colors.White;

        // Sync layered equipment textures when equipped gear changes
        SyncHeroEquipmentOverlays(p, weather, anim);

        // Weapon swing animation
        if (p.AttackAnimTimer > 0.01)
        {
            float swingT = 1f - Mathf.Clamp((float)(p.AttackAnimTimer / 0.28), 0f, 1f);
            float swingZ = Mathf.Lerp(1.1f, -1.6f, swingT) * ((p.ComboStep % 2 == 0) ? 1f : -1f);
            _weaponPivot.Rotation = new Vector3(0f, 0f, swingZ);
        }
        else
        {
            float idleSway = Mathf.Sin(_time * 3.2f) * 0.07f;
            _weaponPivot.Rotation = new Vector3(0f, 0f, idleSway);
        }

        // Belt lantern turns on automatically at night / in storm / inside dungeons
        bool isDungeon = state.ZoneId != "overworld";
        float lanternStrength = isDungeon ? 1.45f : weather.LanternBoost * 1.35f;
        _heroLantern.Visible = lanternStrength > 0.12f;
        _heroLantern.LightEnergy = lanternStrength;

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

    private void SyncHeroEquipmentOverlays(PlayerState p, WeatherController weather, string anim)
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
            ApplyEquipSprite(_equipWeapon, ResolveEquipmentSpritePath(wId, "weapon"));
            ApplyEquipSprite(_equipShield, ResolveEquipmentSpritePath(sId, "shield"));
            ApplyEquipSprite(_equipHelmet, ResolveEquipmentSpritePath(hId, "helmet"));
            ApplyEquipSprite(_equipArmor, ResolveEquipmentSpritePath(aId, "armor"));
            ApplyEquipSprite(_equipCape, ResolveEquipmentSpritePath(cId, "cape"));
        }

        // Hide gear cleanly during tuck-roll so silhouette stays crisp
        bool rolling = anim == "roll";
        if (rolling)
        {
            _equipWeapon.Visible = false;
            _equipShield.Visible = false;
        }
        else
        {
            _equipWeapon.Visible = _equipWeapon.Texture != null;
            _equipShield.Visible = _equipShield.Texture != null;
        }

        // Subtle wind billow on equipped cape
        if (_equipCape.Visible)
        {
            float flutter = Mathf.Sin(_time * (5.2f + weather.WindIntensity * 4.5f)) * (0.06f + weather.WindIntensity * 0.09f);
            _equipCape.Rotation = new Vector3(0f, 0f, flutter);
        }
    }

    private static void ApplyEquipSprite(Sprite3D sprite, string? resPath)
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
    }

    private static string? ResolveEquipmentSpritePath(string? itemId, string slot)
    {
        if (string.IsNullOrEmpty(itemId)) return null;
        string exact = $"res://assets/equipment/{itemId}.png";
        if (ResourceLoader.Exists(exact)) return exact;

        // Smart semantic mapping for items that share base art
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
    // ENEMIES & BOSSES (ALL 17 TYPES WITH REAL GLB MODELS)
    // =========================================================================

    private void SyncEnemies(GameState state, GameDatabase db, float dt)
    {
        var aliveIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in state.Enemies)
        {
            if (e.State == "dead" && e.DeathTimer <= 0.01) continue;
            aliveIds.Add(e.Id);

            if (!_enemies.TryGetValue(e.Id, out var vis))
            {
                vis = SpawnEnemyVisual(e, db);
                _enemies[e.Id] = vis;
            }

            UpdateEnemyVisual(vis, e, dt);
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

        var glb = GlbHelper.InstantiateNormalized(spec.Path, spec.TargetHeight);
        if (glb != null)
        {
            GlbHelper.ApplyTintAndEmission(glb.Meshes, spec.Tint, spec.TintStrength, spec.Glow, spec.GlowEnergy);
            root.AddChild(glb.Wrapper);
        }

        // Rat King: golden crown + orbiting 3D mouse swarm!
        Node3D? ratSwarm = null;
        if (e.TypeId == "boss_rat_king")
        {
            var crown = GlbHelper.InstantiateNormalized("res://assets/models/items/crown.glb", 0.72f);
            if (crown != null)
            {
                crown.Wrapper.Position = new Vector3(0f, spec.TargetHeight * 0.92f, 0f);
                root.AddChild(crown.Wrapper);
            }

            ratSwarm = new Node3D { Name = "RatSwarm" };
            for (int m = 0; m < 7; m++)
            {
                float ang = (m / 7f) * Mathf.Tau;
                var mouse = GlbHelper.InstantiateNormalized("res://assets/models/characters/mouse_1.glb", 0.55f, yawOffsetDeg: Mathf.RadToDeg(-ang));
                if (mouse != null)
                {
                    mouse.Wrapper.Position = new Vector3(Mathf.Cos(ang) * 2.25f, 0f, Mathf.Sin(ang) * 2.25f);
                    ratSwarm.AddChild(mouse.Wrapper);
                }
            }
            root.AddChild(ratSwarm);
        }

        // Dragon Claw Phase 2 crimson fire aura (shown in Phase 2!)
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
                    EmissionEnergyMultiplier = 2.4f,
                },
            });
            phase2Aura.AddChild(new OmniLight3D
            {
                Position = new Vector3(0f, 1.8f, 0f),
                LightColor = Color.FromHtml("#ff4500"),
                LightEnergy = 2.5f,
                OmniRange = 10f,
            });
            root.AddChild(phase2Aura);
        }

        // World-space HP Bar & 4 Status Pips
        float barW = e.IsBoss ? 2.4f : 1.45f;
        var hpRoot = new Node3D { Position = new Vector3(0f, spec.TargetHeight + 0.55f, 0f) };
        root.AddChild(hpRoot);

        hpRoot.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(barW + 0.08f, 0.22f) },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#2b1e16"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        var fillMat = new StandardMaterial3D
        {
            AlbedoColor = e.IsBoss ? Color.FromHtml("#dc2626") : Color.FromHtml("#ef4444"),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
        };
        var hpFill = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(barW, 0.14f) },
            Position = new Vector3(0f, 0f, 0.02f),
            MaterialOverride = fillMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        hpRoot.AddChild(hpFill);

        var pips = new MeshInstance3D[4];
        for (int i = 0; i < 4; i++)
        {
            pips[i] = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.09f, RadialSegments = 8, Rings = 6 },
                Position = new Vector3((i - 1.5f) * 0.28f, 0.28f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Colors.White,
                    EmissionEnabled = true,
                    Emission = Colors.White,
                    EmissionEnergyMultiplier = 1.6f,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                },
                Visible = false,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            hpRoot.AddChild(pips[i]);
        }

        return new EnemyVisual
        {
            Root = root,
            Model = glb,
            HpBarRoot = hpRoot,
            HpBarFill = hpFill,
            StatusPips = pips,
            Phase2Aura = phase2Aura,
            RatSwarm = ratSwarm,
            TargetHeight = spec.TargetHeight,
            BaseScale = baseScale,
        };
    }

    private void UpdateEnemyVisual(EnemyVisual vis, EnemyInstance e, float dt)
    {
        float hopY = 0f;
        float speed = Mathf.Sqrt((float)(e.Vx * e.Vx + e.Vz * e.Vz));

        if (e.State == "dead")
        {
            float frac = Mathf.Clamp((float)(e.DeathTimer / System.Math.Max(0.05, e.DeathDuration)), 0f, 1f);
            vis.Root.Scale = Vector3.One * Mathf.Max(0.05f, frac);
            vis.HpBarRoot.Visible = false;
            if (vis.Model?.AnimPlayer != null && vis.LastAnim != "death")
            {
                vis.LastAnim = "death";
                GlbHelper.PlayBestAnimation(vis.Model.AnimPlayer, "death");
            }
            return;
        }

        vis.Root.Scale = Vector3.One;
        if (speed > 0.35f)
            hopY = Mathf.Abs(Mathf.Sin(_time * 8.5f + (float)e.SeedPhase)) * 0.16f;
        else if (e.State == "windup")
            hopY = Mathf.Sin(_time * 22f) * 0.06f;

        vis.Root.Position = new Vector3((float)e.X, hopY, (float)e.Z);

        // Smooth orientation toward movement or facing
        if (vis.Model != null)
        {
            float yaw = speed > 0.25f
                ? Mathf.Atan2((float)e.Vx, (float)e.Vz)
                : (e.FacingX >= 0 ? Mathf.Pi * 0.42f : -Mathf.Pi * 0.42f);
            vis.Model.Wrapper.Rotation = new Vector3(0f, Mathf.LerpAngle(vis.Model.Wrapper.Rotation.Y, yaw, 1f - Mathf.Exp(-10f * dt)), 0f);

            // Switch animation clip cleanly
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

            GlbHelper.SetHitFlash(vis.Model.Meshes, (float)e.HitFlashTimer > 0.01f ? 1f : 0f);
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

        // HP bar
        float hpRatio = e.MaxHp > 0 ? Mathf.Clamp((float)e.Hp / e.MaxHp, 0f, 1f) : 0f;
        vis.HpBarRoot.Visible = !e.IsBoss && (hpRatio < 0.999f || e.Aggroed);
        if (vis.HpBarRoot.Visible)
            vis.HpBarFill.Scale = new Vector3(Mathf.Max(0.001f, hpRatio), 1f, 1f);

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

    private readonly record struct EnemyModelInfo(string Path, float TargetHeight, Color? Tint = null, float TintStrength = 0f, Color? Glow = null, float GlowEnergy = 0f);

    private static EnemyModelInfo ResolveEnemySpec(string typeId, float s) => typeId switch
    {
        "slime_yarn" => new("res://assets/models/external/enemy_slime_new.glb", Mathf.Max(1.32f, s * 0.72f)),
        "mouse_goblin" => new("res://assets/models/external/enemy_goblin_new.glb", Mathf.Max(1.55f, s * 0.78f)),
        "thorn_wolf" => new("res://assets/models/external/enemy_wolf_new.glb", Mathf.Max(1.62f, s * 0.74f), Color.FromHtml("#5c7c60"), 0.14f),
        "fishbone_skeleton" => new("res://assets/models/characters/enemy_skeleton_crossbow.glb", Mathf.Max(2.15f, s * 0.84f), Color.FromHtml("#d6c8ff"), 0.16f, Color.FromHtml("#8e72ff"), 0.45f),
        "frost_golem" => new("res://assets/models/external/enemy_ice_golem.glb", Mathf.Max(2.9f, s * 0.92f), Color.FromHtml("#7dd3fc"), 0.14f, Color.FromHtml("#42ccff"), 0.55f),
        "mimic" => new("res://assets/models/external/enemy_mimic.glb", Mathf.Max(1.32f, s * 0.82f)),
        "corsair_crab" => new("res://assets/models/characters/enemy_crab.glb", Mathf.Max(1.48f, s * 0.70f), Color.FromHtml("#e64833"), 0.34f),
        "swamp_toad" => new("res://assets/models/characters/enemy_slime_frog.glb", Mathf.Max(1.68f, s * 0.74f), Color.FromHtml("#3eb85d"), 0.46f),
        "dune_viper" => new("res://assets/models/characters/enemy_snake.glb", Mathf.Max(1.58f, s * 0.74f), Color.FromHtml("#d9a438"), 0.36f),
        "obsidian_spider" => new("res://assets/models/characters/enemy_spider.glb", Mathf.Max(1.64f, s * 0.74f), Color.FromHtml("#3b2c4a"), 0.46f),
        "lava_knight" => new("res://assets/models/characters/enemy_knight.glb", Mathf.Max(2.45f, s * 0.84f), Color.FromHtml("#4d2222"), 0.56f, Color.FromHtml("#ff5a1f"), 0.75f),
        "boss_rat_king" => new("res://assets/models/external/boss_rat_king_new.glb", Mathf.Max(3.45f, s * 0.90f), Color.FromHtml("#9f7aea"), 0.10f, Color.FromHtml("#9e66ff"), 0.45f),
        "boss_corsair_captain" => new("res://assets/models/characters/enemy_shark.glb", Mathf.Max(3.35f, s * 0.90f), Color.FromHtml("#2b6cb0"), 0.25f),
        "boss_swamp_hydra" => new("res://assets/models/characters/enemy_snake.glb", Mathf.Max(3.65f, s * 0.94f), Color.FromHtml("#2f855a"), 0.38f, Color.FromHtml("#4ade80"), 0.55f),
        "boss_sand_sphinx" => new("res://assets/models/external/enemy_wolf_new.glb", Mathf.Max(3.55f, s * 0.92f), Color.FromHtml("#e0a938"), 0.35f, Color.FromHtml("#f5b942"), 0.55f),
        "boss_frost_colossus" => new("res://assets/models/external/enemy_ice_golem.glb", Mathf.Max(4.15f, s * 0.96f), Color.FromHtml("#93c5fd"), 0.22f, Color.FromHtml("#42ccff"), 0.75f),
        "boss_dragon_claw" => new("res://assets/models/external/boss_dragon_new.glb", Mathf.Max(4.85f, s * 1.02f), null, 0f, Color.FromHtml("#ff5a28"), 0.65f),
        _ => new("res://assets/models/external/enemy_slime_new.glb", Mathf.Max(1.45f, s * 0.75f)),
    };
}
