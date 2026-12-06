using Felingard.Core.Data;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Full VFX renderer with pixel-accurate geometry matching Felingard.Core simulation:
/// - Directional sweeping melee slash arcs on every player_attack combo swing
/// - Exact 4-shape enemy telegraphs (circle, hollow ring, directional cone, forward-growing line)
/// - Piercing 3D jagged forked lightning bolt + arcs for lightnyan
/// - Sky-falling 3D blazing meteors + cosmic sigil + craters for multi-wave meteor_paw
/// - Golden chest-opening celebration bursts, flipbooks, decals, loot drops, and accurately oriented 3D Quest Arrow!
/// </summary>
public partial class EffectsRenderer : Node3D
{
    private float _time;
    private float _dungeonFxCooldown;
    private Shader? _runicShader;

    private readonly List<TransientFx> _transients = new();
    private readonly List<FallingMeteorFx> _fallingMeteors = new();
    private readonly Dictionary<string, TelegraphVisual> _telegraphs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node3D> _hazards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node3D> _projectiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node3D> _lootNodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node3D> _activeSpellNodes = new(StringComparer.Ordinal);

    private Node3D _questArrow = null!;

    private sealed class TelegraphVisual
    {
        public required Node3D Root { get; init; }
        public required Node3D InnerFillPivot { get; init; }
        public StandardMaterial3D? FillMat { get; init; }
        public ShaderMaterial? RunicShaderMat { get; init; }
        public MeshInstance3D? RingWave { get; init; }
        public required string Shape { get; init; }
        public float InnerRadius { get; init; }
        public float OuterRadius { get; init; }
    }

    private sealed class TransientFx
    {
        public required Node3D Node { get; init; }
        public Sprite3D? Flipbook { get; init; }
        public int TotalFrames { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; } = 0.45f;
        public float StartScale { get; init; } = 1f;
        public float EndScale { get; init; } = 1.4f;
        public float SpinY { get; init; }
        public float RiseY { get; init; }
        public bool FadeAlpha { get; init; } = true;
        public float BaseAlpha { get; init; } = 0.85f;
        public bool Flicker { get; init; }
    }

    private sealed class FallingMeteorFx
    {
        public required Node3D Node { get; init; }
        public Node3D? CrustCluster { get; init; }
        public Vector3 StartPos { get; init; }
        public Vector3 TargetPos { get; init; }
        public float Radius { get; init; }
        public float Elapsed { get; set; }
        public float TrailAccum { get; set; }
        public float Duration { get; init; } = 0.34f;
    }

    public void Initialize()
    {
        _runicShader = GlbHelper.LoadShader("res://shaders/runic_telegraph.gdshader");
        BuildQuestArrow();
    }

    private void BuildQuestArrow()
    {
        _questArrow = new Node3D { Name = "QuestArrow", Visible = false };
        var goldMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#ffe066"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#f5b027"),
            EmissionEnergyMultiplier = 1.55f,
            Roughness = 0.25f,
            Metallic = 0.35f,
        };
        var rimMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#92400e"),
            Roughness = 0.55f,
        };

        // Arrow shaft pointing along +Z
        _questArrow.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.22f, 0.14f, 0.62f) },
            Position = new Vector3(0f, 0f, -0.26f),
            MaterialOverride = goldMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // Arrowhead PrismMesh: tip defaults to +Y; rotating +90 deg around +X aligns tip cleanly along +Z!
        // Then Y-rotation Atan2(nx, nz) rotates +Z directly onto world direction (nx, 0, nz)!
        _questArrow.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(0.66f, 0.78f, 0.18f) },
            Position = new Vector3(0f, 0f, 0.32f),
            RotationDegrees = new Vector3(90f, 0f, 0f),
            MaterialOverride = goldMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // Dark oak trim collar at base of arrowhead for crisp contrast over bright grass/sand
        _questArrow.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.32f, 0.16f, 0.10f) },
            Position = new Vector3(0f, 0f, -0.02f),
            MaterialOverride = rimMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        AddChild(_questArrow);
    }

    public void SpawnEventVfx(List<GameEvent> events)
    {
        foreach (var ev in events)
        {
            Vector3 pos = new((float)ev.X, 0.25f, (float)ev.Z);
            switch (ev.Type)
            {
                case "player_attack":
                case "melee_swing":
                    SpawnMeleeSlash(pos, (float)ev.Angle, (float)System.Math.Max(2.2, ev.Radius), ev.Color ?? "#ffe98a", ev.ComboStep);
                    if (ev.ComboStep >= 3)
                        SpawnImpactShockwave(pos, Color.FromHtml(ev.Color ?? "#ffe066"), 2.9f, 0.34f);
                    break;

                case "damage_enemy":
                    SpawnFlipbook(pos + Vector3.Up * 0.95f, "res://assets/vfx/sparks_flipbook.png", 8, 8, ev.IsCrit ? 2.75f : 1.55f, ev.IsCrit ? 0.40f : 0.32f, ev.IsCrit ? Color.FromHtml("#ffd700") : Color.FromHtml("#fff3c4"));
                    SpawnSparkBurst(pos + Vector3.Up * 0.95f, ev.IsCrit ? Color.FromHtml("#ffe066") : Color.FromHtml("#fff6d6"), ev.IsCrit ? 12 : 6, ev.IsCrit ? 1.55f : 0.95f);
                    if (ev.IsCrit)
                        SpawnImpactShockwave(pos, Color.FromHtml("#ffd700"), 2.85f, 0.36f);
                    break;

                case "enemy_staggered":
                    SpawnImpactShockwave(pos, Color.FromHtml("#facc15"), 3.6f, 0.48f);
                    SpawnSparkBurst(pos + Vector3.Up * 1.05f, Color.FromHtml("#fde047"), 14, 1.8f);
                    SpawnFlipbook(pos + Vector3.Up * 1.05f, "res://assets/vfx/electric_burst_flipbook.png", 8, 8, 2.8f, 0.48f, Color.FromHtml("#fde047"));
                    break;

                case "damage_player":
                    SpawnFlipbook(pos + Vector3.Up * 0.95f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 1.85f, 0.34f, Color.FromHtml("#ff4d4d"));
                    SpawnImpactShockwave(pos, Color.FromHtml("#ff4d4d"), 2.1f, 0.30f);
                    break;

                case "perfect_dodge":
                    SpawnFlipbook(pos + Vector3.Up * 0.95f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 2.5f, 0.45f, Color.FromHtml("#fde047"));
                    SpawnImpactShockwave(pos, Color.FromHtml("#67e8f9"), 2.8f, 0.42f);
                    SpawnSparkBurst(pos + Vector3.Up * 0.95f, Color.FromHtml("#fde047"), 10, 1.4f);
                    break;

                case "enemy_death":
                case "enemy_killed":
                    SpawnFlipbook(pos + Vector3.Up * 0.85f, "res://assets/vfx/smoke_flipbook.png", 8, 8, 2.8f, 0.62f, Color.FromHtml("#d8b4fe"));
                    SpawnFlipbook(pos + Vector3.Up * 0.95f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 2.4f, 0.46f, Color.FromHtml("#ffd166"));
                    SpawnImpactShockwave(pos, Color.FromHtml("#c084fc"), 3.1f, 0.45f);
                    SpawnSparkBurst(pos + Vector3.Up * 0.95f, Color.FromHtml("#ffd166"), 10, 1.45f);
                    break;

                case "boss_defeated":
                    SpawnBossDefeatedSupernova(pos, ev.EnemyTypeId ?? "boss_dragon_claw");
                    break;

                case "spell_cast":
                    SpawnSpellCastBurst(ev.SpellId ?? "flamepurr", pos, (float)ev.Angle, (float)System.Math.Max(2.8, ev.Radius));
                    break;

                case "meteor_impact":
                    SpawnFallingMeteor(pos, (float)System.Math.Max(2.2, ev.Radius));
                    break;

                case "telegraph_impact":
                    SpawnMonsterSignatureImpact(pos, (float)ev.Angle, (float)System.Math.Max(1.8, ev.Radius), ev.EnemyTypeId, ev.Color);
                    break;

                case "dungeon_transition_start":
                case "dungeon_transition_exit":
                    SpawnDungeonTransitionBurst(pos, ev.Color ?? "#8b5cf6", ev.Type == "dungeon_transition_start");
                    break;

                case "level_up":
                    SpawnLevelUpPillar(pos, "#ffe066", isGrandioseLevelUp: true);
                    SpawnImpactShockwave(pos, Color.FromHtml("#ffe066"), 5.6f, 0.85f);
                    SpawnImpactShockwave(pos, Color.FromHtml("#38bdf8"), 4.2f, 0.65f);
                    break;

                case "chest_opened":
                    SpawnChestOpenBurst(pos, ev.Color ?? "#ffd700");
                    break;

                case "loot_item":
                    SpawnLootItemCelebration(pos, ev.ItemId);
                    break;

                case "player_heal":
                case "heal":
                case "inn_rest":
                    SpawnFlipbook(pos + Vector3.Up * 1.0f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 2.2f, 0.55f, Color.FromHtml("#4ade80"));
                    SpawnImpactShockwave(pos, Color.FromHtml("#4ade80"), 2.4f, 0.45f);
                    break;
            }
        }
    }

    private void SpawnImpactShockwave(Vector3 pos, Color col, float endRadius, float duration)
    {
        var ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.76f, OuterRadius = 1.0f, Rings = 28, RingSegments = 8 },
            Position = new Vector3(pos.X, 0.22f, pos.Z),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(col.R, col.G, col.B, 0.90f),
                EmissionEnabled = true,
                Emission = col,
                EmissionEnergyMultiplier = 2.6f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(ring);
        _transients.Add(new TransientFx
        {
            Node = ring,
            Duration = duration,
            StartScale = 0.28f,
            EndScale = Mathf.Max(1.2f, endRadius),
            RiseY = 0.22f,
        });
    }

    private void SpawnSparkBurst(Vector3 pos, Color col, int shardCount, float spreadRadius)
    {
        var holder = new Node3D { Position = pos };
        AddChild(holder);
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.98f, 0.90f, 0.95f),
            EmissionEnabled = true,
            Emission = col,
            EmissionEnergyMultiplier = 3.0f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };

        for (int i = 0; i < shardCount; i++)
        {
            float ang = (i / (float)shardCount) * Mathf.Tau + (float)GD.RandRange(-0.22, 0.22);
            float elev = (float)GD.RandRange(-0.25, 0.75);
            float dist = spreadRadius * (float)GD.RandRange(0.45, 1.05);
            Vector3 dir = new Vector3(Mathf.Cos(ang), elev, Mathf.Sin(ang)).Normalized();
            var shard = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.06f, 0.06f, 0.42f) },
                Position = dir * dist * 0.55f,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            Vector3 refAx = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.92f ? Vector3.Right : Vector3.Up;
            Vector3 xa = refAx.Cross(dir).Normalized();
            Vector3 ya = dir.Cross(xa).Normalized();
            shard.Basis = new Basis(xa, ya, dir);
            holder.AddChild(shard);
        }

        _transients.Add(new TransientFx
        {
            Node = holder,
            Duration = 0.32f,
            StartScale = 0.35f,
            EndScale = 1.85f,
            SpinY = 2.4f,
            RiseY = 0.55f,
        });
    }

    /// <summary>
    /// Heroic Dungeon Descent & Exit Cinematic VFX:
    /// Blazing carved floor runic seal + swirling volumetric mist plumes + crackling 3D runic lightning!
    /// </summary>
    private void SpawnDungeonTransitionBurst(Vector3 pos, string accentHex, bool entering)
    {
        Color col = Color.FromHtml(accentHex);
        Color accent = Color.FromHtml("#7be3ff");

        // 1) Blazing carved runic floor seal under the portal!
        if (_runicShader != null)
        {
            var mat = new ShaderMaterial { Shader = _runicShader };
            mat.SetShaderParameter("u_color", col);
            mat.SetShaderParameter("u_accent_color", accent);
            mat.SetShaderParameter("u_shape", 0);
            mat.SetShaderParameter("u_progress", entering ? 0.92f : 0.78f);
            mat.SetShaderParameter("u_spin_speed", entering ? 1.85f : -1.55f);
            mat.SetShaderParameter("u_is_player_spell", 1.0f);

            var seal = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(8.6f, 8.6f) },
                Position = new Vector3(pos.X, 0.14f, pos.Z),
                RotationDegrees = new Vector3(-90f, 0f, 0f),
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(seal);
            _transients.Add(new TransientFx
            {
                Node = seal,
                Duration = entering ? 1.40f : 1.05f,
                StartScale = entering ? 0.65f : 1.18f,
                EndScale = entering ? 1.24f : 0.75f,
                FadeAlpha = false,
            });
        }

        // 2) Swirling volumetric arcane mist plumes rising from the dungeon threshold
        SpawnDungeonMistCluster(pos, col, 7);

        // 3) Multiple crackling 3D runic lightning bolts arcing into the mist!
        for (int b = 0; b < 3; b++)
            SpawnDungeonRunicLightning(pos, col, accent);

        SpawnImpactShockwave(pos, accent, 4.4f, 0.62f);
    }

    private void SpawnDungeonMistCluster(Vector3 center, Color tint, int puffCount)
    {
        var holder = new Node3D { Position = new Vector3(center.X, 0.45f, center.Z) };
        AddChild(holder);
        var mistMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(
                Mathf.Lerp(tint.R, 0.75f, 0.55f),
                Mathf.Lerp(tint.G, 0.85f, 0.55f),
                Mathf.Lerp(tint.B, 1.0f, 0.60f),
                0.42f),
            EmissionEnabled = true,
            Emission = tint,
            EmissionEnergyMultiplier = 0.75f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };

        for (int i = 0; i < puffCount; i++)
        {
            float a = (i / (float)puffCount) * Mathf.Tau + (float)GD.RandRange(-0.3, 0.3);
            float r = (float)GD.RandRange(0.7, 2.8);
            float sz = (float)GD.RandRange(0.85, 1.65);
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = sz, RadialSegments = 10, Rings = 7 },
                Position = new Vector3(Mathf.Cos(a) * r, (float)GD.RandRange(0.0, 1.15), Mathf.Sin(a) * r),
                Scale = new Vector3(1.45f, 0.58f, 1.45f),
                MaterialOverride = mistMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

        _transients.Add(new TransientFx
        {
            Node = holder,
            Duration = 0.95f,
            StartScale = 0.65f,
            EndScale = 1.68f,
            SpinY = 1.35f,
            RiseY = 1.15f,
            BaseAlpha = 0.44f,
        });
    }

    private void SpawnDungeonRunicLightning(Vector3 center, Color primaryCol, Color coreCol)
    {
        float ang = (float)GD.RandRange(0.0, Mathf.Tau);
        float rStart = (float)GD.RandRange(1.4, 3.6);
        Vector3 topPos = new(center.X + Mathf.Cos(ang) * rStart, 6.2f + (float)GD.RandRange(0.0, 2.4), center.Z + Mathf.Sin(ang) * rStart);
        Vector3 botPos = new(center.X + Mathf.Cos(ang + 0.6f) * (rStart * 0.45f), 0.15f, center.Z + Mathf.Sin(ang + 0.6f) * (rStart * 0.45f));

        var holder = new Node3D();
        AddChild(holder);

        var coreMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#f0f9ff"),
            EmissionEnabled = true,
            Emission = coreCol,
            EmissionEnergyMultiplier = 3.4f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        var glowMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(primaryCol.R, primaryCol.G, primaryCol.B, 0.72f),
            EmissionEnabled = true,
            Emission = primaryCol,
            EmissionEnergyMultiplier = 2.6f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };

        Vector3 prev = topPos;
        const int segs = 7;
        for (int i = 1; i <= segs; i++)
        {
            float f = i / (float)segs;
            Vector3 basePt = topPos.Lerp(botPos, f);
            if (i < segs)
                basePt += new Vector3((float)GD.RandRange(-0.75, 0.75), (float)GD.RandRange(-0.25, 0.25), (float)GD.RandRange(-0.75, 0.75));
            AddBoltSegment(holder, prev, basePt, 0.055f, coreMat);
            AddBoltSegment(holder, prev, basePt, 0.145f, glowMat);
            prev = basePt;
        }

        holder.AddChild(new OmniLight3D
        {
            Position = botPos + Vector3.Up * 1.4f,
            LightColor = coreCol,
            LightEnergy = 2.8f,
            OmniRange = 9.5f,
        });

        _transients.Add(new TransientFx
        {
            Node = holder,
            Duration = 0.30f,
            StartScale = 1.0f,
            EndScale = 1.02f,
            Flicker = true,
        });

        SpawnFlipbook(botPos + Vector3.Up * 0.45f, "res://assets/vfx/electric_burst_flipbook.png", 8, 8, 1.9f, 0.34f, coreCol);
    }

    /// <summary>Converts Math2D angle (cos, sin) into Godot Y-rotation so local +Z points along (cos(angle), 0, sin(angle)).</summary>
    private static float AngleToGodotYawPlusZ(float angleRad) =>
        Mathf.Atan2(Mathf.Cos(angleRad), Mathf.Sin(angleRad));

    private void SpawnMeleeSlash(Vector3 pos, float angle, float radius, string colorHex, int comboStep)
    {
        var tex = GlbHelper.LoadTexture("res://assets/vfx/melee_slash_trail.png");
        float yaw = AngleToGodotYawPlusZ(angle);
        bool reverseSweep = comboStep == 2;
        bool isFinisher = comboStep >= 3;

        var holder = new Node3D
        {
            Position = new Vector3(pos.X, 1.02f, pos.Z),
            Rotation = new Vector3(0f, yaw + (reverseSweep ? -0.45f : 0.45f), 0f),
        };
        AddChild(holder);

        Color col = Color.FromHtml(colorHex);
        float size = Mathf.Clamp(radius * 1.38f, 2.4f, 5.2f) * (isFinisher ? 1.28f : 1.0f);

        // Textured slash trail quad (only when texture actually exists — never render a solid untextured square!)
        if (tex != null)
        {
            var quad = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(size, size * 0.92f) },
                Position = new Vector3(0f, 0f, radius * 0.44f),
                RotationDegrees = new Vector3(-90f, 180f, reverseSweep ? 180f : 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoTexture = tex,
                    AlbedoColor = col,
                    EmissionEnabled = true,
                    Emission = col,
                    EmissionEnergyMultiplier = isFinisher ? 2.1f : 1.45f,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            holder.AddChild(quad);
        }

        // Crisp multi-layer tapered glowing crescent blade arc (always sharp & unmistakable!)
        float arcSpan = isFinisher ? 2.55f : 1.85f;
        float arcR = Mathf.Clamp(radius * 0.90f, 1.55f, 3.8f);
        holder.AddChild(new MeshInstance3D
        {
            Mesh = BuildTaperedCrescentMesh(arcR, arcSpan, isFinisher ? 0.68f : 0.48f, 22),
            Position = new Vector3(0f, -0.02f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(col.R, col.G, col.B, 0.72f),
                EmissionEnabled = true,
                Emission = col,
                EmissionEnergyMultiplier = isFinisher ? 2.2f : 1.55f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        holder.AddChild(new MeshInstance3D
        {
            Mesh = BuildTaperedCrescentMesh(arcR * 1.02f, arcSpan * 0.92f, isFinisher ? 0.22f : 0.16f, 22),
            Position = new Vector3(0f, 0.02f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, 0.98f, 0.90f, 0.92f),
                EmissionEnabled = true,
                Emission = Colors.White,
                EmissionEnergyMultiplier = isFinisher ? 2.6f : 1.9f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        _transients.Add(new TransientFx
        {
            Node = holder,
            Duration = isFinisher ? 0.28f : 0.21f,
            StartScale = 0.78f,
            EndScale = isFinisher ? 1.26f : 1.14f,
            SpinY = reverseSweep ? 5.6f : -5.6f,
        });
    }

    private static ArrayMesh BuildTaperedCrescentMesh(float outerR, float arcAngle, float maxThickness, int steps)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float half = arcAngle * 0.5f;
        for (int i = 0; i < steps; i++)
        {
            float f0 = i / (float)steps;
            float f1 = (i + 1) / (float)steps;
            float a0 = -half + f0 * arcAngle;
            float a1 = -half + f1 * arcAngle;
            // Smooth crescent taper: thin needle tips at both ends, thick glowing blade in the middle
            float t0 = Mathf.Sin(f0 * Mathf.Pi) * maxThickness;
            float t1 = Mathf.Sin(f1 * Mathf.Pi) * maxThickness;
            float rIn0 = Mathf.Max(0.1f, outerR - t0);
            float rIn1 = Mathf.Max(0.1f, outerR - t1);

            Vector3 i0 = new(Mathf.Sin(a0) * rIn0, 0f, Mathf.Cos(a0) * rIn0);
            Vector3 i1 = new(Mathf.Sin(a1) * rIn1, 0f, Mathf.Cos(a1) * rIn1);
            Vector3 o0 = new(Mathf.Sin(a0) * outerR, 0f, Mathf.Cos(a0) * outerR);
            Vector3 o1 = new(Mathf.Sin(a1) * outerR, 0f, Mathf.Cos(a1) * outerR);

            st.SetNormal(Vector3.Up); st.AddVertex(i0);
            st.SetNormal(Vector3.Up); st.AddVertex(o1);
            st.SetNormal(Vector3.Up); st.AddVertex(o0);
            st.SetNormal(Vector3.Up); st.AddVertex(i0);
            st.SetNormal(Vector3.Up); st.AddVertex(i1);
            st.SetNormal(Vector3.Up); st.AddVertex(o1);
        }
        return st.Commit();
    }

    private void SpawnSpellCastBurst(string spellId, Vector3 pos, float angle, float radius)
    {
        switch (spellId)
        {
            case "flamepurr":
                SpawnFlipbook(pos + Vector3.Up * 0.9f, "res://assets/vfx/flames_flipbook.png", 6, 5, radius * 1.55f, 0.65f, Color.FromHtml("#ff8c2b"));
                SpawnGroundDecal(pos, "res://assets/vfx/scorch_decal.png", radius * 1.85f, 4.2f, new Color(1f, 0.85f, 0.7f, 0.88f));
                break;

            case "lightnyan":
                SpawnLightningBolt(pos, angle, Mathf.Max(8.5f, radius));
                break;

            case "freezepaw":
                SpawnFlipbook(pos + Vector3.Up * 0.9f, "res://assets/vfx/ice_shards_flipbook.png", 8, 8, radius * 1.55f, 0.72f, Color.FromHtml("#7dd3fc"));
                SpawnIceSpikeRing(pos, radius * 0.75f);
                break;

            case "healing_paw":
                SpawnLevelUpPillar(pos, "#4ade80");
                break;

            case "aegis_purr":
                SpawnFlipbook(pos + Vector3.Up * 1.1f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 3.2f, 0.62f, Color.FromHtml("#fde047"));
                break;

            case "pounce_dash":
                SpawnFlipbook(pos + Vector3.Up * 0.8f, "res://assets/vfx/smoke_flipbook.png", 8, 8, 2.4f, 0.45f, Color.FromHtml("#fcd34d"));
                SpawnFlipbook(pos + new Vector3(Mathf.Cos(angle) * 2.5f, 0.9f, Mathf.Sin(angle) * 2.5f), "res://assets/vfx/sparks_flipbook.png", 8, 8, 2.4f, 0.38f, Color.FromHtml("#ffe066"));
                break;

            case "meteor_paw":
                // Initial cosmic summoning flash on the targeted zone; individual meteors rain down on meteor_impact!
                SpawnFlipbook(pos + Vector3.Up * 0.8f, "res://assets/vfx/sparks_flipbook.png", 8, 8, radius * 1.15f, 0.65f, Color.FromHtml("#c95bff"));
                break;
        }
    }

    /// <summary>
    /// Renders a piercing, jagged forked 3D lightning bolt + electric cyan outer halo +
    /// branching side arcs + electric sparks + brief illumination along the full cast line!
    /// </summary>
    private void SpawnLightningBolt(Vector3 origin, float angle, float length)
    {
        var holder = new Node3D { Position = new Vector3(origin.X, 1.12f, origin.Z) };
        AddChild(holder);

        Vector3 dir = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        Vector3 right = new(-dir.Z, 0f, dir.X);

        var coreMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#fffbe6"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#ffe44d"),
            EmissionEnergyMultiplier = 3.2f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        var outerMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.48f, 0.89f, 1.0f, 0.72f),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#38bdf8"),
            EmissionEnergyMultiplier = 2.6f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };

        // Build jagged main trunk (10 segments over full length)
        const int segs = 10;
        Vector3 prev = dir * 0.55f;
        for (int i = 1; i <= segs; i++)
        {
            float frac = i / (float)segs;
            float jitterSide = i == segs ? 0f : (float)GD.RandRange(-0.62, 0.62);
            float jitterY = i == segs ? 0f : (float)GD.RandRange(-0.28, 0.34);
            Vector3 next = dir * (0.55f + frac * (length - 0.55f)) + right * jitterSide + Vector3.Up * jitterY;

            AddBoltSegment(holder, prev, next, 0.085f, coreMat);
            AddBoltSegment(holder, prev, next, 0.21f, outerMat);

            // Spawn 3 forked secondary arcs branching off the main lightning bolt
            if (i is 3 or 6 or 8)
            {
                float sideSign = i == 6 ? -1f : 1f;
                Vector3 midFork = next + dir * 0.95f + right * (sideSign * (float)GD.RandRange(0.75, 1.35)) + Vector3.Up * (float)GD.RandRange(-0.25, 0.35);
                Vector3 tipFork = midFork + dir * 0.85f + right * (sideSign * (float)GD.RandRange(0.45, 0.95)) - Vector3.Up * 0.45f;
                AddBoltSegment(holder, next, midFork, 0.055f, coreMat);
                AddBoltSegment(holder, next, midFork, 0.13f, outerMat);
                AddBoltSegment(holder, midFork, tipFork, 0.04f, coreMat);
            }

            prev = next;
        }

        // Electric ground light flash midway along bolt
        holder.AddChild(new OmniLight3D
        {
            Position = dir * (length * 0.45f) + Vector3.Up * 0.5f,
            LightColor = Color.FromHtml("#7be3ff"),
            LightEnergy = 2.6f,
            OmniRange = 11f,
        });

        _transients.Add(new TransientFx
        {
            Node = holder,
            Duration = 0.42f,
            StartScale = 1.0f,
            EndScale = 1.04f,
            Flicker = true,
        });

        // Electric spark bursts at origin, midpoint, and tip
        for (int k = 0; k < 4; k++)
        {
            float d = 1.2f + k * (length * 0.26f);
            Vector3 bp = origin + dir * d + Vector3.Up * 0.85f;
            SpawnFlipbook(bp, "res://assets/vfx/electric_burst_flipbook.png", 8, 8, k == 0 ? 2.4f : 1.95f, 0.42f, k % 2 == 0 ? Color.FromHtml("#ffe44d") : Color.FromHtml("#7be3ff"));
        }
    }

    private static void AddBoltSegment(Node3D parent, Vector3 a, Vector3 b, float radius, Material mat)
    {
        Vector3 diff = b - a;
        float len = diff.Length();
        if (len < 0.01f) return;

        var seg = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = len, RadialSegments = 6, Rings = 1 },
            Position = (a + b) * 0.5f,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        Vector3 up = diff / len;
        Vector3 refAxis = Mathf.Abs(up.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up;
        Vector3 xAxis = refAxis.Cross(up).Normalized();
        Vector3 zAxis = xAxis.Cross(up).Normalized();
        seg.Basis = new Basis(xAxis, up, zAxis);
        parent.AddChild(seg);
    }

    /// <summary>
    /// Spawns a true 3D multi-layered celestial meteorite streaking from high in the sky:
    /// - Incandescent inner magma core sphere
    /// - Craggy rotating dark obsidian/basalt crust rock shards orbiting the core
    /// - Outer plasma corona shell + blazing multi-cone 3D plasma tail + dynamic OmniLight3D
    /// </summary>
    private void SpawnFallingMeteor(Vector3 impactPos, float radius)
    {
        Vector3 skyOffset = new((float)GD.RandRange(-6.2, -2.8), 18.5f, (float)GD.RandRange(-5.2, -2.4));
        Vector3 startPos = impactPos + skyOffset;

        var meteor = new Node3D { Position = startPos };
        AddChild(meteor);

        // 1) Incandescent inner magma core sphere
        meteor.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.66f, RadialSegments = 14, Rings = 10 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#fff3b0"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#ff8c1a"),
                EmissionEnergyMultiplier = 3.6f,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // 2) Craggy rotating obsidian/basalt rock crust fragments around the magma core
        var crustCluster = new Node3D { Name = "MeteorCrustCluster" };
        var crustMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#2a161c"),
            Roughness = 0.85f,
            Metallic = 0.15f,
            EmissionEnabled = true,
            Emission = Color.FromHtml("#e84a1b"),
            EmissionEnergyMultiplier = 1.15f,
        };
        for (int r = 0; r < 7; r++)
        {
            float phi = (r / 7f) * Mathf.Tau;
            float elev = (r % 2 == 0 ? 0.35f : -0.32f);
            Vector3 offset = new Vector3(Mathf.Cos(phi) * 0.54f, elev, Mathf.Sin(phi) * 0.54f);
            crustCluster.AddChild(new MeshInstance3D
            {
                Mesh = r % 2 == 0
                    ? new BoxMesh { Size = new Vector3(0.42f, 0.34f, 0.48f) }
                    : new PrismMesh { Size = new Vector3(0.46f, 0.44f, 0.38f) },
                Position = offset,
                Rotation = new Vector3(phi * 0.7f, phi, elev * 1.4f),
                MaterialOverride = crustMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            });
        }
        meteor.AddChild(crustCluster);

        // 3) Outer plasma corona shell
        meteor.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.94f, RadialSegments = 12, Rings = 8 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.48f, 0.18f, 0.44f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#c95bff"),
                EmissionEnergyMultiplier = 2.4f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // 4) Blazing dual-cone 3D plasma & cosmic comet tail aligned backward along travel direction
        Vector3 tailDir = (-skyOffset).Normalized();
        Vector3 up = -tailDir;
        Vector3 refAx = Mathf.Abs(up.Dot(Vector3.Right)) > 0.9f ? Vector3.Forward : Vector3.Right;
        Vector3 xa = refAx.Cross(up).Normalized();
        Vector3 za = xa.Cross(up).Normalized();
        Basis tailBasis = new(xa, up, za);

        var innerTail = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.46f, Height = 3.8f, RadialSegments = 10 },
            Position = -tailDir * 1.85f,
            Basis = tailBasis,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.78f, 0.32f, 0.88f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#ff7a1a"),
                EmissionEnergyMultiplier = 3.1f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        meteor.AddChild(innerTail);

        var outerTail = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.10f, BottomRadius = 0.78f, Height = 5.4f, RadialSegments = 10 },
            Position = -tailDir * 2.55f,
            Basis = tailBasis,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.79f, 0.36f, 1.0f, 0.65f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#c95bff"),
                EmissionEnergyMultiplier = 2.4f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        meteor.AddChild(outerTail);

        // 5) Dynamic OmniLight3D illuminating terrain and entities along the meteor's descent
        meteor.AddChild(new OmniLight3D
        {
            LightColor = Color.FromHtml("#ff9436"),
            LightEnergy = 3.8f,
            OmniRange = 14.0f,
        });

        _fallingMeteors.Add(new FallingMeteorFx
        {
            Node = meteor,
            CrustCluster = crustCluster,
            StartPos = startPos,
            TargetPos = impactPos,
            Radius = radius,
            Duration = 0.34f,
        });
    }

    /// <summary>
    /// Spawns a 3D raised volcanic impact crater rim + glowing magma pool + 8 ejected 3D molten rock boulders!
    /// </summary>
    private void SpawnMeteorImpactCrater3D(Vector3 pos, float radius)
    {
        var holder = new Node3D { Position = new Vector3(pos.X, 0.08f, pos.Z) };
        AddChild(holder);

        float craterR = Mathf.Clamp(radius * 0.68f, 1.35f, 3.2f);
        // 3D raised scorched basalt crater rim
        holder.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = craterR * 0.72f, OuterRadius = craterR, Rings = 28, RingSegments = 10 },
            Position = new Vector3(0f, 0.06f, 0f),
            Scale = new Vector3(1f, 0.45f, 1f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#2b181e"),
                Roughness = 0.88f,
                EmissionEnabled = true,
                Emission = Color.FromHtml("#ff551a"),
                EmissionEnergyMultiplier = 1.35f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        // Glowing molten magma heart inside the crater
        holder.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = craterR * 0.74f, BottomRadius = craterR * 0.74f, Height = 0.04f, RadialSegments = 24 },
            Position = new Vector3(0f, 0.02f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.46f, 0.12f, 0.88f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#ff7a1a"),
                EmissionEnergyMultiplier = 2.6f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        _transients.Add(new TransientFx
        {
            Node = holder,
            Duration = 3.2f,
            StartScale = 0.82f,
            EndScale = 1.04f,
            BaseAlpha = 0.90f,
        });

        // 8 ejected 3D molten rock boulders bursting outward from the impact
        var ejectaHolder = new Node3D { Position = new Vector3(pos.X, 0.35f, pos.Z) };
        AddChild(ejectaHolder);
        var rockMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#3d1e24"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#ff6b1a"),
            EmissionEnergyMultiplier = 2.2f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        for (int i = 0; i < 8; i++)
        {
            float ang = (i / 8f) * Mathf.Tau + (float)GD.RandRange(-0.2, 0.2);
            float dist = craterR * (float)GD.RandRange(0.45, 0.95);
            ejectaHolder.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.26f, 0.22f, 0.30f) },
                Position = new Vector3(Mathf.Cos(ang) * dist, (float)GD.RandRange(0.15, 0.65), Mathf.Sin(ang) * dist),
                Rotation = new Vector3(ang, ang * 1.3f, 0.4f),
                MaterialOverride = rockMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        _transients.Add(new TransientFx
        {
            Node = ejectaHolder,
            Duration = 0.58f,
            StartScale = 0.45f,
            EndScale = 1.75f,
            RiseY = 1.15f,
            SpinY = 2.6f,
        });
    }

    /// <summary>
    /// Signature per-monster 3D geometric impact VFX so every monster family has a unique, unmistakable visual identity!
    /// </summary>
    private void SpawnMonsterSignatureImpact(Vector3 pos, float angle, float radius, string? enemyTypeId, string? colorHex)
    {
        Color col = Color.FromHtml(colorHex ?? "#ff6b2b");
        string type = enemyTypeId ?? "";

        switch (type)
        {
            case "frost_golem":
            case "boss_frost_colossus":
                // Erupting 3D jagged glacial crystal stalagmites + frost shockwave + ice shard burst
                SpawnIceSpikeRing(pos, Mathf.Clamp(radius * 0.72f, 1.1f, 3.6f), spikeCount: type == "boss_frost_colossus" ? 12 : 8);
                SpawnFlipbook(pos + Vector3.Up * 0.85f, "res://assets/vfx/ice_shards_flipbook.png", 8, 8, radius * 1.35f, 0.62f, Color.FromHtml("#7dd3fc"));
                SpawnImpactShockwave(pos, Color.FromHtml("#38bdf8"), radius * 1.18f, 0.48f);
                SpawnSparkBurst(pos + Vector3.Up * 0.85f, Color.FromHtml("#bae6fd"), 12, radius * 0.85f);
                break;

            case "thorn_wolf":
                // 3D bursting bramble thorn spikes + feral crimson claw slash arcs
                SpawnBrambleThornBurst(pos, radius, col);
                SpawnMeleeSlash(pos, angle, Mathf.Max(2.2f, radius), "#ff4d6d", 3);
                SpawnImpactShockwave(pos, col, radius * 1.08f, 0.36f);
                break;

            case "fishbone_skeleton":
                // Spinning bone-white rib/fishbone 3D shards + spectral shockwave
                SpawnBoneShardBurst(pos, radius);
                SpawnImpactShockwave(pos, Color.FromHtml("#fef3c7"), radius * 1.05f, 0.36f);
                break;

            case "slime_yarn":
            case "swamp_toad":
            case "boss_swamp_hydra":
                // 3D splashing toxic/gelatinous globules + emerald acid ring
                SpawnSlimeGlobuleSplash(pos, radius, col);
                SpawnImpactShockwave(pos, col, radius * 1.15f, 0.46f);
                break;

            case "boss_dragon_claw":
            case "lava_knight":
            case "obsidian_spider":
                // 3D erupting volcanic magma pillar + molten boulders + crater decal
                SpawnMeteorImpactCrater3D(pos, radius * 0.92f);
                SpawnFlipbook(pos + Vector3.Up * 0.9f, "res://assets/vfx/fireball_flipbook.png", 7, 4, radius * 1.35f, 0.56f, col);
                SpawnImpactShockwave(pos, col, radius * 1.22f, 0.48f);
                SpawnGroundDecal(pos, "res://assets/vfx/crater_fissure_decal.png", radius * 1.30f, 3.6f, Colors.White);
                break;

            case "boss_rat_king":
                // 3D spectral purple scythe crescent waves + cursed lightning sparks
                SpawnMeleeSlash(pos, angle, Mathf.Max(2.6f, radius * 1.15f), "#c084fc", 3);
                SpawnFlipbook(pos + Vector3.Up * 0.9f, "res://assets/vfx/electric_burst_flipbook.png", 8, 8, radius * 1.25f, 0.50f, Color.FromHtml("#c084fc"));
                SpawnImpactShockwave(pos, Color.FromHtml("#a855f7"), radius * 1.18f, 0.45f);
                break;

            case "boss_sand_sphinx":
            case "dune_viper":
                // 3D golden solar obelisk pillars + swirling sandstorm shockwave
                SpawnSolarObeliskBurst(pos, radius, col);
                SpawnImpactShockwave(pos, Color.FromHtml("#fbbf24"), radius * 1.20f, 0.48f);
                break;

            default:
                SpawnFlipbook(pos + Vector3.Up * 0.7f, "res://assets/vfx/fireball_flipbook.png", 7, 4, Mathf.Max(2.2f, radius * 1.05f), 0.50f, col);
                SpawnImpactShockwave(pos, col, Mathf.Max(2.4f, radius * 1.05f), 0.42f);
                SpawnGroundDecal(pos, "res://assets/vfx/crater_fissure_decal.png", Mathf.Max(1.8f, radius * 1.25f), 3.4f, Colors.White);
                break;
        }
    }

    private void SpawnBrambleThornBurst(Vector3 center, float radius, Color col)
    {
        var holder = new Node3D { Position = center };
        AddChild(holder);
        var mat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#4a1d24"),
            EmissionEnabled = true,
            Emission = col,
            EmissionEnergyMultiplier = 1.65f,
            Roughness = 0.45f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        int count = 7;
        for (int i = 0; i < count; i++)
        {
            float ang = (i / (float)count) * Mathf.Tau;
            float r = radius * 0.58f;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.22f, Height = 1.45f, RadialSegments = 5 },
                Position = new Vector3(Mathf.Cos(ang) * r, 0.62f, Mathf.Sin(ang) * r),
                Rotation = new Vector3(Mathf.Sin(ang) * 0.38f, 0f, -Mathf.Cos(ang) * 0.38f),
                MaterialOverride = mat,
            });
        }
        _transients.Add(new TransientFx { Node = holder, Duration = 0.52f, StartScale = 0.35f, EndScale = 1.18f });
    }

    private void SpawnBoneShardBurst(Vector3 center, float radius)
    {
        var holder = new Node3D { Position = center + Vector3.Up * 0.65f };
        AddChild(holder);
        var boneMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#fdf8ee"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#fde68a"),
            EmissionEnergyMultiplier = 1.4f,
            Roughness = 0.35f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        for (int i = 0; i < 8; i++)
        {
            float ang = (i / 8f) * Mathf.Tau;
            float r = radius * 0.52f;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.10f, 0.10f, 0.52f) },
                Position = new Vector3(Mathf.Cos(ang) * r, (i % 2) * 0.25f, Mathf.Sin(ang) * r),
                Rotation = new Vector3(0.4f, ang, 0.6f),
                MaterialOverride = boneMat,
            });
        }
        _transients.Add(new TransientFx { Node = holder, Duration = 0.46f, StartScale = 0.45f, EndScale = 1.55f, SpinY = 5.4f, RiseY = 0.45f });
    }

    private void SpawnSlimeGlobuleSplash(Vector3 center, float radius, Color col)
    {
        var holder = new Node3D { Position = center + Vector3.Up * 0.45f };
        AddChild(holder);
        var slimeMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(col.R, col.G, col.B, 0.86f),
            EmissionEnabled = true,
            Emission = col,
            EmissionEnergyMultiplier = 1.55f,
            Roughness = 0.12f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        for (int i = 0; i < 9; i++)
        {
            float ang = (i / 9f) * Mathf.Tau;
            float r = radius * (0.35f + (i % 3) * 0.22f);
            float sz = 0.18f + (i % 2) * 0.10f;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = sz, RadialSegments = 8, Rings = 6 },
                Position = new Vector3(Mathf.Cos(ang) * r, (i % 3) * 0.24f, Mathf.Sin(ang) * r),
                MaterialOverride = slimeMat,
            });
        }
        _transients.Add(new TransientFx { Node = holder, Duration = 0.55f, StartScale = 0.40f, EndScale = 1.48f, RiseY = 0.55f });
    }

    private void SpawnSolarObeliskBurst(Vector3 center, float radius, Color col)
    {
        var holder = new Node3D { Position = center };
        AddChild(holder);
        var goldMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#fde047"),
            EmissionEnabled = true,
            Emission = col,
            EmissionEnergyMultiplier = 2.0f,
            Metallic = 0.45f,
            Roughness = 0.22f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        for (int i = 0; i < 6; i++)
        {
            float ang = (i / 6f) * Mathf.Tau;
            float r = radius * 0.62f;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.36f, 1.75f, 0.36f) },
                Position = new Vector3(Mathf.Cos(ang) * r, 0.85f, Mathf.Sin(ang) * r),
                Rotation = new Vector3(0f, ang, 0f),
                MaterialOverride = goldMat,
            });
        }
        _transients.Add(new TransientFx { Node = holder, Duration = 0.68f, StartScale = 0.38f, EndScale = 1.22f, SpinY = 1.4f });
    }

    /// <summary>
    /// Spectacular 2.4-second Boss Defeated supernova: multi-ring shockwaves, 28 radial crystal/ember shards,
    /// ascending draconic light pillar, and dynamic illumination!
    /// </summary>
    private void SpawnBossDefeatedSupernova(Vector3 pos, string enemyTypeId)
    {
        Color primary = enemyTypeId switch
        {
            "boss_frost_colossus" => Color.FromHtml("#38bdf8"),
            "boss_rat_king" => Color.FromHtml("#c084fc"),
            "boss_swamp_hydra" => Color.FromHtml("#4ade80"),
            "boss_sand_sphinx" => Color.FromHtml("#fbbf24"),
            _ => Color.FromHtml("#ff6b1a"),
        };
        Color gold = Color.FromHtml("#ffe066");

        SpawnLevelUpPillar(pos, "#ffe066", isGrandioseLevelUp: true);
        SpawnImpactShockwave(pos, primary, 8.5f, 1.35f);
        SpawnImpactShockwave(pos, gold, 6.2f, 0.95f);
        SpawnSparkBurst(pos + Vector3.Up * 1.35f, primary, 28, 3.8f);
        SpawnSparkBurst(pos + Vector3.Up * 1.65f, gold, 20, 3.2f);
        SpawnMeteorImpactCrater3D(pos, 3.4f);
    }

    /// <summary>
    /// Celebratory 3D golden pedestal halo + star shards when obtaining a new piece of equipment!
    /// </summary>
    private void SpawnLootItemCelebration(Vector3 pos, string? itemId)
    {
        Color gold = Color.FromHtml("#ffd700");
        SpawnSparkBurst(pos + Vector3.Up * 1.35f, gold, 14, 1.85f);
        SpawnImpactShockwave(pos + Vector3.Up * 0.25f, gold, 2.8f, 0.55f);
    }

    private void SpawnChestOpenBurst(Vector3 pos, string colorHex)
    {
        Color col = Color.FromHtml(colorHex);
        SpawnFlipbook(pos + Vector3.Up * 1.15f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 3.0f, 0.72f, col);
        SpawnLevelUpPillar(pos, colorHex, isGrandioseLevelUp: false);

        // Expanding golden ground celebration ring
        var ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.65f, OuterRadius = 0.85f, Rings = 24, RingSegments = 8 },
            Position = new Vector3(pos.X, 0.22f, pos.Z),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = col,
                EmissionEnabled = true,
                Emission = col,
                EmissionEnergyMultiplier = 2.0f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(ring);
        _transients.Add(new TransientFx { Node = ring, Duration = 0.65f, StartScale = 0.5f, EndScale = 2.4f, RiseY = 0.45f });
    }

    private void SpawnIceSpikeRing(Vector3 center, float ringR, int spikeCount = 8)
    {
        var holder = new Node3D { Position = center };
        AddChild(holder);
        var iceMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#bae6fd"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#38bdf8"),
            EmissionEnergyMultiplier = 1.75f,
            Roughness = 0.12f,
            Metallic = 0.25f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        for (int i = 0; i < spikeCount; i++)
        {
            float ang = (i / (float)spikeCount) * Mathf.Tau;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.36f, Height = 2.25f, RadialSegments = 6 },
                Position = new Vector3(Mathf.Cos(ang) * ringR, 0.98f, Mathf.Sin(ang) * ringR),
                Rotation = new Vector3(Mathf.Sin(ang) * 0.28f, 0f, -Mathf.Cos(ang) * 0.28f),
                MaterialOverride = iceMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            });
        }
        _transients.Add(new TransientFx { Node = holder, Duration = 0.88f, StartScale = 0.35f, EndScale = 1.18f });
    }

    /// <summary>
    /// Grandiose Valkyrie Ascension Level-Up Pillar:
    /// - 9.5m dual concentric golden/cyan light columns
    /// - 3 ascending golden halo TorusMesh rings
    /// - 8 orbiting 3D golden star crystals
    /// - Carved runic floor sigil + OmniLight3D flash
    /// </summary>
    private void SpawnLevelUpPillar(Vector3 pos, string hex = "#ffe066", bool isGrandioseLevelUp = false)
    {
        var holder = new Node3D { Position = pos };
        AddChild(holder);
        Color col = Color.FromHtml(hex);
        Color coreCol = Color.FromHtml("#fffbeb");

        float height = isGrandioseLevelUp ? 9.5f : 5.8f;
        // Outer golden ascension column
        holder.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = isGrandioseLevelUp ? 1.55f : 1.25f, BottomRadius = isGrandioseLevelUp ? 1.95f : 1.55f, Height = height, RadialSegments = 24 },
            Position = new Vector3(0f, height * 0.5f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(col.R, col.G, col.B, 0.38f),
                EmissionEnabled = true,
                Emission = col,
                EmissionEnergyMultiplier = isGrandioseLevelUp ? 2.4f : 1.7f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        if (isGrandioseLevelUp)
        {
            // Brilliant white-gold inner core beam
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.62f, BottomRadius = 0.85f, Height = height * 1.08f, RadialSegments = 20 },
                Position = new Vector3(0f, height * 0.54f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(1f, 0.98f, 0.88f, 0.62f),
                    EmissionEnabled = true,
                    Emission = coreCol,
                    EmissionEnergyMultiplier = 3.2f,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });

            // 3 ascending golden halo rings
            var ringMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(col.R, col.G, col.B, 0.88f),
                EmissionEnabled = true,
                Emission = col,
                EmissionEnergyMultiplier = 2.8f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            };
            for (int r = 0; r < 3; r++)
            {
                float ringR = 1.85f - r * 0.25f;
                holder.AddChild(new MeshInstance3D
                {
                    Mesh = new TorusMesh { InnerRadius = ringR - 0.14f, OuterRadius = ringR, Rings = 28, RingSegments = 8 },
                    Position = new Vector3(0f, 0.65f + r * 1.55f, 0f),
                    MaterialOverride = ringMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            }

            // 8 orbiting 3D golden star crystals
            for (int s = 0; s < 8; s++)
            {
                float ang = (s / 8f) * Mathf.Tau;
                float orbitR = 1.95f;
                holder.AddChild(new MeshInstance3D
                {
                    Mesh = new PrismMesh { Size = new Vector3(0.32f, 0.58f, 0.32f) },
                    Position = new Vector3(Mathf.Cos(ang) * orbitR, 1.15f + (s % 3) * 0.95f, Mathf.Sin(ang) * orbitR),
                    Rotation = new Vector3(0.35f, ang, 0.35f),
                    MaterialOverride = ringMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            }

            // Carved runic floor seal under the hero
            if (_runicShader != null)
            {
                var sm = new ShaderMaterial { Shader = _runicShader };
                sm.SetShaderParameter("u_color", col);
                sm.SetShaderParameter("u_accent_color", Color.FromHtml("#38bdf8"));
                sm.SetShaderParameter("u_shape", 0);
                sm.SetShaderParameter("u_progress", 0.95f);
                sm.SetShaderParameter("u_spin_speed", 2.2f);
                sm.SetShaderParameter("u_is_player_spell", 1.0f);

                var seal = new MeshInstance3D
                {
                    Mesh = new QuadMesh { Size = new Vector2(5.6f, 5.6f) },
                    Position = new Vector3(pos.X, 0.14f, pos.Z),
                    RotationDegrees = new Vector3(-90f, 0f, 0f),
                    MaterialOverride = sm,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(seal);
                _transients.Add(new TransientFx { Node = seal, Duration = 1.45f, StartScale = 0.55f, EndScale = 1.35f, FadeAlpha = false });
            }

            holder.AddChild(new OmniLight3D
            {
                Position = new Vector3(0f, 2.2f, 0f),
                LightColor = col,
                LightEnergy = 4.2f,
                OmniRange = 12.0f,
            });
        }

        _transients.Add(new TransientFx
        {
            Node = holder,
            Duration = isGrandioseLevelUp ? 1.45f : 0.95f,
            StartScale = 0.65f,
            EndScale = isGrandioseLevelUp ? 1.42f : 1.25f,
            SpinY = isGrandioseLevelUp ? 2.4f : 0f,
            RiseY = isGrandioseLevelUp ? 0.85f : 0.55f,
        });
    }

    private void SpawnFlipbook(Vector3 pos, string texPath, int cols, int rows, float worldSize, float duration, Color tint)
    {
        var tex = GlbHelper.LoadTexture(texPath);
        if (tex == null)
        {
            // Crisp procedural 3D spark/burst fallback so VFX are ALWAYS vivid even without flipbook PNGs
            var burst = new Node3D { Position = pos };
            var mat = new StandardMaterial3D
            {
                AlbedoColor = new Color(tint.R, tint.G, tint.B, 0.88f),
                EmissionEnabled = true,
                Emission = tint,
                EmissionEnergyMultiplier = 2.0f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            };
            float rad = Mathf.Clamp(worldSize * 0.24f, 0.25f, 1.15f);
            for (int i = 0; i < 6; i++)
            {
                float a = (i / 6f) * Mathf.Tau;
                burst.AddChild(new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = rad * 0.42f, RadialSegments = 6, Rings = 4 },
                    Position = new Vector3(Mathf.Cos(a) * rad, (i % 2 == 0 ? 0.22f : -0.14f) * rad, Mathf.Sin(a) * rad),
                    MaterialOverride = mat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            }
            AddChild(burst);
            _transients.Add(new TransientFx { Node = burst, Duration = duration * 0.85f, StartScale = 0.45f, EndScale = 1.65f, SpinY = 3.2f, RiseY = 0.5f });
            return;
        }

        float framePx = tex.GetWidth() / (float)cols;
        var sp = new Sprite3D
        {
            Texture = tex,
            Hframes = cols,
            Vframes = rows,
            PixelSize = worldSize / Mathf.Max(1f, framePx),
            Position = pos,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = tint,
            Shaded = false,
            NoDepthTest = false,
        };
        AddChild(sp);

        _transients.Add(new TransientFx
        {
            Node = sp,
            Flipbook = sp,
            TotalFrames = cols * rows,
            Duration = duration,
            StartScale = 0.85f,
            EndScale = 1.18f,
        });
    }

    private void SpawnGroundDecal(Vector3 pos, string texPath, float size, float duration, Color tint)
    {
        var tex = GlbHelper.LoadTexture(texPath);
        if (tex == null) return;

        var quad = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(size, size) },
            Position = new Vector3(pos.X, 0.08f, pos.Z),
            RotationDegrees = new Vector3(-90f, (float)GD.RandRange(0.0, 360.0), 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoTexture = tex,
                AlbedoColor = tint,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(quad);

        _transients.Add(new TransientFx
        {
            Node = quad,
            Duration = duration,
            StartScale = 0.92f,
            EndScale = 1.05f,
        });
    }

    public void Sync(GameState state, GameDatabase db, float dt)
    {
        _time += dt;
        UpdateFallingMeteors(dt);
        UpdateTransients(dt);
        SyncDungeonTransitionVfx(state, dt);
        SyncTelegraphs(state);
        SyncHazards(state);
        SyncProjectiles(state);
        SyncLoot(state);
        SyncActiveSpellRings(state);
        SyncQuestArrow(state);
    }

    private void SyncDungeonTransitionVfx(GameState state, float dt)
    {
        var tr = state.DungeonTransition;
        if (tr == null)
        {
            _dungeonFxCooldown = 0f;
            return;
        }

        _dungeonFxCooldown -= dt;
        if (_dungeonFxCooldown <= 0f)
        {
            _dungeonFxCooldown = 0.20f;
            Vector3 pPos = new((float)tr.PortalX, 0.2f, (float)tr.PortalZ);
            Color primary = Color.FromHtml(tr.AccentColor);
            Color core = Color.FromHtml("#7be3ff");
            SpawnDungeonRunicLightning(pPos, primary, core);
            SpawnDungeonMistCluster(new Vector3((float)state.Player.X, 0.2f, (float)state.Player.Z), primary, 4);
        }
    }

    private void UpdateFallingMeteors(float dt)
    {
        for (int i = _fallingMeteors.Count - 1; i >= 0; i--)
        {
            var m = _fallingMeteors[i];
            m.Elapsed += dt;
            float t = Mathf.Clamp(m.Elapsed / Mathf.Max(0.01f, m.Duration), 0f, 1f);
            if (!GodotObject.IsInstanceValid(m.Node))
            {
                _fallingMeteors.RemoveAt(i);
                continue;
            }

            // Accelerating fall curve + tumbling craggy obsidian crust
            float ease = t * t;
            Vector3 curPos = m.StartPos.Lerp(m.TargetPos, ease);
            m.Node.Position = curPos;
            if (m.CrustCluster != null && GodotObject.IsInstanceValid(m.CrustCluster))
            {
                m.CrustCluster.RotateX(dt * 9.5f);
                m.CrustCluster.RotateY(dt * 12.2f);
            }

            // Spawn volumetric 3D fire & smoke trail puffs along the descent trajectory
            m.TrailAccum += dt;
            if (m.TrailAccum >= 0.025f)
            {
                m.TrailAccum = 0f;
                var puff = new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 0.42f, RadialSegments = 8, Rings = 6 },
                    Position = curPos + new Vector3((float)GD.RandRange(-0.22, 0.22), (float)GD.RandRange(-0.15, 0.25), (float)GD.RandRange(-0.22, 0.22)),
                    MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoColor = new Color(1.0f, 0.55f, 0.18f, 0.72f),
                        EmissionEnabled = true,
                        Emission = Color.FromHtml("#ff6b1a"),
                        EmissionEnergyMultiplier = 2.4f,
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    },
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(puff);
                _transients.Add(new TransientFx
                {
                    Node = puff,
                    Duration = 0.28f,
                    StartScale = 0.85f,
                    EndScale = 1.95f,
                    RiseY = 0.85f,
                });
            }

            if (t >= 1f)
            {
                // Detonate on impact with 3D volcanic crater rim, ejected magma boulders, dual shockwaves & fireball!
                SpawnMeteorImpactCrater3D(m.TargetPos, m.Radius);
                SpawnFlipbook(m.TargetPos + Vector3.Up * 1.15f, "res://assets/vfx/fireball_flipbook.png", 7, 4, m.Radius * 1.65f, 0.65f, Color.FromHtml("#ff7a1a"));
                SpawnFlipbook(m.TargetPos + Vector3.Up * 0.95f, "res://assets/vfx/sparks_flipbook.png", 8, 8, m.Radius * 1.45f, 0.54f, Color.FromHtml("#c95bff"));
                SpawnGroundDecal(m.TargetPos, "res://assets/vfx/crater_fissure_decal.png", m.Radius * 1.55f, 4.5f, new Color(0.95f, 0.78f, 1.0f, 0.92f));
                SpawnImpactShockwave(m.TargetPos, Color.FromHtml("#ffbe4d"), m.Radius * 1.25f, 0.46f);
                SpawnImpactShockwave(m.TargetPos, Color.FromHtml("#c95bff"), m.Radius * 1.55f, 0.58f);

                m.Node.QueueFree();
                _fallingMeteors.RemoveAt(i);
            }
        }
    }

    private void UpdateTransients(float dt)
    {
        for (int i = _transients.Count - 1; i >= 0; i--)
        {
            var fx = _transients[i];
            fx.Elapsed += dt;
            float t = Mathf.Clamp(fx.Elapsed / Mathf.Max(0.01f, fx.Duration), 0f, 1f);
            if (t >= 1f || !GodotObject.IsInstanceValid(fx.Node))
            {
                if (GodotObject.IsInstanceValid(fx.Node))
                    fx.Node.QueueFree();
                _transients.RemoveAt(i);
                continue;
            }

            float sc = Mathf.Lerp(fx.StartScale, fx.EndScale, t);
            fx.Node.Scale = Vector3.One * sc;
            if (Mathf.Abs(fx.SpinY) > 0.01f)
                fx.Node.RotateY(fx.SpinY * dt);
            if (Mathf.Abs(fx.RiseY) > 0.01f)
                fx.Node.Position += new Vector3(0f, fx.RiseY * dt, 0f);
            if (fx.Flicker)
                fx.Node.Visible = ((int)(fx.Elapsed * 42f) % 3) != 2;

            if (fx.Flipbook != null && fx.TotalFrames > 1)
            {
                fx.Flipbook.Frame = Mathf.Clamp((int)(t * fx.TotalFrames), 0, fx.TotalFrames - 1);
                if (fx.FadeAlpha && t > 0.65f)
                {
                    Color m = fx.Flipbook.Modulate;
                    m.A = 1f - (t - 0.65f) / 0.35f;
                    fx.Flipbook.Modulate = m;
                }
            }
            else if (fx.FadeAlpha)
            {
                float alpha = (1f - t) * fx.BaseAlpha;
                if (fx.Node is MeshInstance3D mi && mi.MaterialOverride is StandardMaterial3D sm)
                {
                    Color c = sm.AlbedoColor;
                    c.A = alpha;
                    sm.AlbedoColor = c;
                }
                else
                {
                    foreach (Node ch in fx.Node.GetChildren())
                    {
                        if (ch is MeshInstance3D cmi && cmi.MaterialOverride is StandardMaterial3D csm)
                        {
                            Color c = csm.AlbedoColor;
                            c.A = alpha;
                            csm.AlbedoColor = c;
                        }
                    }
                }
            }
        }
    }

    // =========================================================================
    // CARVED ANCIENT RUNIC ENEMY TELEGRAPHS (CIRCLE, RING, CONE, LINE)
    // =========================================================================

    private void SyncTelegraphs(GameState state)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tg in state.Telegraphs)
        {
            if (tg.Resolved) continue;
            active.Add(tg.Id);

            if (!_telegraphs.TryGetValue(tg.Id, out var vis))
            {
                vis = BuildTelegraphVisual(tg);
                AddChild(vis.Root);
                _telegraphs[tg.Id] = vis;
            }

            float prog = Mathf.Clamp((float)(tg.Elapsed / System.Math.Max(0.05, tg.Duration)), 0.04f, 1.0f);
            if (vis.RunicShaderMat != null)
            {
                vis.RunicShaderMat.SetShaderParameter("u_progress", prog);
                continue;
            }

            switch (vis.Shape)
            {
                case "line":
                    vis.InnerFillPivot.Scale = new Vector3(1f, 1f, prog);
                    break;
                case "ring":
                    if (vis.FillMat != null)
                    {
                        Color fc = vis.FillMat.AlbedoColor;
                        fc.A = Mathf.Lerp(0.14f, 0.56f, prog);
                        vis.FillMat.AlbedoColor = fc;
                        vis.FillMat.EmissionEnergyMultiplier = Mathf.Lerp(0.35f, 1.35f, prog);
                    }
                    if (vis.RingWave != null && GodotObject.IsInstanceValid(vis.RingWave))
                    {
                        float waveR = Mathf.Lerp(vis.InnerRadius, vis.OuterRadius, prog);
                        float waveScale = waveR / Mathf.Max(0.1f, vis.OuterRadius);
                        vis.RingWave.Scale = new Vector3(waveScale, 1f, waveScale);
                    }
                    break;
                default:
                    vis.InnerFillPivot.Scale = new Vector3(prog, 1f, prog);
                    break;
            }
        }

        foreach (var id in _telegraphs.Keys.ToList())
        {
            if (!active.Contains(id))
            {
                if (GodotObject.IsInstanceValid(_telegraphs[id].Root))
                    _telegraphs[id].Root.QueueFree();
                _telegraphs.Remove(id);
            }
        }
    }

    private TelegraphVisual BuildTelegraphVisual(TelegraphZone tg)
    {
        var root = new Node3D { Position = new Vector3((float)tg.X, 0.13f, (float)tg.Z) };
        Color col = Color.FromHtml(tg.Color);
        float r = Mathf.Max(0.6f, (float)tg.Radius);
        float innerR = Mathf.Clamp((float)tg.InnerRadius, 0f, r - 0.25f);
        var fillPivot = new Node3D { Name = "FillPivot" };

        // Primary carved ancient runic shader path for ultra-readable ground sigils across all 4 shapes!
        if (_runicShader != null)
        {
            Color accent = new Color(
                Mathf.Lerp(col.R, 1.0f, 0.72f),
                Mathf.Lerp(col.G, 0.94f, 0.72f),
                Mathf.Lerp(col.B, 0.58f, 0.55f),
                1.0f);

            var sm = new ShaderMaterial { Shader = _runicShader };
            sm.SetShaderParameter("u_color", col);
            sm.SetShaderParameter("u_accent_color", accent);
            sm.SetShaderParameter("u_progress", 0.05f);
            sm.SetShaderParameter("u_is_player_spell", 0.0f);

            MeshInstance3D quad;
            if (tg.Shape == "line")
            {
                float w = Mathf.Max(0.85f, (float)tg.Width);
                root.Rotation = new Vector3(0f, AngleToGodotYawPlusZ((float)tg.Angle), 0f);
                sm.SetShaderParameter("u_shape", 3);
                sm.SetShaderParameter("u_aspect", Mathf.Clamp(r / w, 0.5f, 14f));
                sm.SetShaderParameter("u_spin_speed", 0.65f);
                quad = new MeshInstance3D
                {
                    Mesh = new QuadMesh { Size = new Vector2(w, r) },
                    Position = new Vector3(0f, 0.01f, r * 0.5f),
                    RotationDegrees = new Vector3(-90f, 0f, 0f),
                    MaterialOverride = sm,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
            }
            else if (tg.Shape == "cone")
            {
                float arc = Mathf.Clamp((float)tg.ArcAngle, 0.25f, Mathf.Tau - 0.05f);
                root.Rotation = new Vector3(0f, AngleToGodotYawPlusZ((float)tg.Angle), 0f);
                sm.SetShaderParameter("u_shape", 2);
                sm.SetShaderParameter("u_arc_angle", arc);
                sm.SetShaderParameter("u_spin_speed", 0.40f);
                quad = new MeshInstance3D
                {
                    Mesh = new QuadMesh { Size = new Vector2(r * 2f, r * 2f) },
                    Position = new Vector3(0f, 0.01f, 0f),
                    RotationDegrees = new Vector3(-90f, 0f, 0f),
                    MaterialOverride = sm,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
            }
            else if (tg.Shape == "ring" && innerR > 0.2f)
            {
                sm.SetShaderParameter("u_shape", 1);
                sm.SetShaderParameter("u_inner_ratio", Mathf.Clamp(innerR / r, 0.15f, 0.88f));
                sm.SetShaderParameter("u_spin_speed", 0.52f);
                quad = new MeshInstance3D
                {
                    Mesh = new QuadMesh { Size = new Vector2(r * 2f, r * 2f) },
                    Position = new Vector3(0f, 0.01f, 0f),
                    RotationDegrees = new Vector3(-90f, 0f, 0f),
                    MaterialOverride = sm,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
            }
            else
            {
                sm.SetShaderParameter("u_shape", 0);
                sm.SetShaderParameter("u_spin_speed", 0.48f);
                quad = new MeshInstance3D
                {
                    Mesh = new QuadMesh { Size = new Vector2(r * 2f, r * 2f) },
                    Position = new Vector3(0f, 0.01f, 0f),
                    RotationDegrees = new Vector3(-90f, 0f, 0f),
                    MaterialOverride = sm,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
            }

            root.AddChild(quad);
            root.AddChild(fillPivot);
            return new TelegraphVisual
            {
                Root = root,
                InnerFillPivot = fillPivot,
                RunicShaderMat = sm,
                Shape = tg.Shape,
                InnerRadius = innerR,
                OuterRadius = r,
            };
        }

        // Fallback geometric telegraph if shader resource were ever unavailable
        var borderMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(col.R, col.G, col.B, 0.92f),
            EmissionEnabled = true,
            Emission = col,
            EmissionEnergyMultiplier = 1.45f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var fillMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(col.R, col.G, col.B, 0.34f),
            EmissionEnabled = true,
            Emission = col,
            EmissionEnergyMultiplier = 0.55f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var baseTintMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(col.R, col.G, col.B, 0.14f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };

        MeshInstance3D? ringWave = null;
        if (tg.Shape == "line")
        {
            float w = Mathf.Max(0.8f, (float)tg.Width);
            root.Rotation = new Vector3(0f, AngleToGodotYawPlusZ((float)tg.Angle), 0f);
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(w, 0.02f, r) }, Position = new Vector3(0f, 0f, r * 0.5f), MaterialOverride = baseTintMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            fillPivot.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(w * 0.92f, 0.03f, r) }, Position = new Vector3(0f, 0.015f, r * 0.5f), MaterialOverride = fillMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        else if (tg.Shape == "cone")
        {
            float arc = Mathf.Clamp((float)tg.ArcAngle, 0.25f, Mathf.Tau - 0.05f);
            root.Rotation = new Vector3(0f, AngleToGodotYawPlusZ((float)tg.Angle), 0f);
            root.AddChild(new MeshInstance3D { Mesh = BuildSectorMesh(r, arc, 24), MaterialOverride = baseTintMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            root.AddChild(new MeshInstance3D { Mesh = BuildSectorBorderMesh(r, arc, 0.14f, 24), Position = new Vector3(0f, 0.02f, 0f), MaterialOverride = borderMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            fillPivot.AddChild(new MeshInstance3D { Mesh = BuildSectorMesh(r, arc, 24), Position = new Vector3(0f, 0.015f, 0f), MaterialOverride = fillMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        else if (tg.Shape == "ring" && innerR > 0.2f)
        {
            root.AddChild(new MeshInstance3D { Mesh = BuildAnnulusMesh(innerR, r, 36), MaterialOverride = baseTintMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            fillPivot.AddChild(new MeshInstance3D { Mesh = BuildAnnulusMesh(innerR, r, 36), Position = new Vector3(0f, 0.015f, 0f), MaterialOverride = fillMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            ringWave = new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = Mathf.Max(0.1f, r - 0.18f), OuterRadius = r, Rings = 32, RingSegments = 8 }, Position = new Vector3(0f, 0.03f, 0f), MaterialOverride = borderMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            root.AddChild(ringWave);
        }
        else
        {
            root.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.015f, RadialSegments = 28 }, MaterialOverride = baseTintMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            root.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = Mathf.Max(0.1f, r - 0.14f), OuterRadius = r, Rings = 28, RingSegments = 8 }, Position = new Vector3(0f, 0.02f, 0f), MaterialOverride = borderMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            fillPivot.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.025f, RadialSegments = 28 }, Position = new Vector3(0f, 0.015f, 0f), MaterialOverride = fillMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        root.AddChild(fillPivot);
        return new TelegraphVisual
        {
            Root = root,
            InnerFillPivot = fillPivot,
            FillMat = fillMat,
            RingWave = ringWave,
            Shape = tg.Shape,
            InnerRadius = innerR,
            OuterRadius = r,
        };
    }

    private static ArrayMesh BuildSectorMesh(float radius, float arcAngle, int steps)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float half = arcAngle * 0.5f;
        Vector3 origin = Vector3.Zero;
        for (int i = 0; i < steps; i++)
        {
            float a0 = -half + (i / (float)steps) * arcAngle;
            float a1 = -half + ((i + 1) / (float)steps) * arcAngle;
            Vector3 p0 = new(Mathf.Sin(a0) * radius, 0f, Mathf.Cos(a0) * radius);
            Vector3 p1 = new(Mathf.Sin(a1) * radius, 0f, Mathf.Cos(a1) * radius);
            st.SetNormal(Vector3.Up); st.AddVertex(origin);
            st.SetNormal(Vector3.Up); st.AddVertex(p1);
            st.SetNormal(Vector3.Up); st.AddVertex(p0);
        }
        return st.Commit();
    }

    private static ArrayMesh BuildSectorBorderMesh(float radius, float arcAngle, float thickness, int steps)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float half = arcAngle * 0.5f;
        float rIn = Mathf.Max(0.05f, radius - thickness);
        for (int i = 0; i < steps; i++)
        {
            float a0 = -half + (i / (float)steps) * arcAngle;
            float a1 = -half + ((i + 1) / (float)steps) * arcAngle;
            Vector3 i0 = new(Mathf.Sin(a0) * rIn, 0f, Mathf.Cos(a0) * rIn);
            Vector3 i1 = new(Mathf.Sin(a1) * rIn, 0f, Mathf.Cos(a1) * rIn);
            Vector3 o0 = new(Mathf.Sin(a0) * radius, 0f, Mathf.Cos(a0) * radius);
            Vector3 o1 = new(Mathf.Sin(a1) * radius, 0f, Mathf.Cos(a1) * radius);
            st.SetNormal(Vector3.Up); st.AddVertex(i0);
            st.SetNormal(Vector3.Up); st.AddVertex(o1);
            st.SetNormal(Vector3.Up); st.AddVertex(o0);
            st.SetNormal(Vector3.Up); st.AddVertex(i0);
            st.SetNormal(Vector3.Up); st.AddVertex(i1);
            st.SetNormal(Vector3.Up); st.AddVertex(o1);
        }
        return st.Commit();
    }

    private static ArrayMesh BuildAnnulusMesh(float innerR, float outerR, int steps)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < steps; i++)
        {
            float a0 = (i / (float)steps) * Mathf.Tau;
            float a1 = ((i + 1) / (float)steps) * Mathf.Tau;
            Vector3 i0 = new(Mathf.Sin(a0) * innerR, 0f, Mathf.Cos(a0) * innerR);
            Vector3 i1 = new(Mathf.Sin(a1) * innerR, 0f, Mathf.Cos(a1) * innerR);
            Vector3 o0 = new(Mathf.Sin(a0) * outerR, 0f, Mathf.Cos(a0) * outerR);
            Vector3 o1 = new(Mathf.Sin(a1) * outerR, 0f, Mathf.Cos(a1) * outerR);
            st.SetNormal(Vector3.Up); st.AddVertex(i0);
            st.SetNormal(Vector3.Up); st.AddVertex(o1);
            st.SetNormal(Vector3.Up); st.AddVertex(o0);
            st.SetNormal(Vector3.Up); st.AddVertex(i0);
            st.SetNormal(Vector3.Up); st.AddVertex(i1);
            st.SetNormal(Vector3.Up); st.AddVertex(o1);
        }
        return st.Commit();
    }

    private void SyncHazards(GameState state)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hz in state.HazardZones)
        {
            active.Add(hz.Id);
            if (!_hazards.ContainsKey(hz.Id))
            {
                float r = Mathf.Max(0.8f, (float)hz.Radius);
                Color col = Color.FromHtml(hz.Color);
                var tex = GlbHelper.LoadTexture("res://assets/vfx/slime_splat_decal.png");
                Node3D hzNode;
                if (tex != null)
                {
                    hzNode = new MeshInstance3D
                    {
                        Mesh = new QuadMesh { Size = new Vector2(r * 2.1f, r * 2.1f) },
                        Position = new Vector3((float)hz.X, 0.09f, (float)hz.Z),
                        RotationDegrees = new Vector3(-90f, 0f, 0f),
                        MaterialOverride = new StandardMaterial3D
                        {
                            AlbedoTexture = tex,
                            AlbedoColor = new Color(col.R, col.G, col.B, 0.78f),
                            EmissionEnabled = true,
                            Emission = col,
                            EmissionEnergyMultiplier = 0.85f,
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        },
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    };
                }
                else
                {
                    // Circular glowing hazard pool fallback (never a flat square!)
                    var pool = new Node3D { Position = new Vector3((float)hz.X, 0.09f, (float)hz.Z) };
                    pool.AddChild(new MeshInstance3D
                    {
                        Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.02f, RadialSegments = 24 },
                        MaterialOverride = new StandardMaterial3D
                        {
                            AlbedoColor = new Color(col.R, col.G, col.B, 0.42f),
                            EmissionEnabled = true,
                            Emission = col,
                            EmissionEnergyMultiplier = 0.75f,
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        },
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                    pool.AddChild(new MeshInstance3D
                    {
                        Mesh = new TorusMesh { InnerRadius = Mathf.Max(0.1f, r - 0.12f), OuterRadius = r, Rings = 24, RingSegments = 8 },
                        Position = new Vector3(0f, 0.02f, 0f),
                        MaterialOverride = new StandardMaterial3D
                        {
                            AlbedoColor = new Color(col.R, col.G, col.B, 0.85f),
                            EmissionEnabled = true,
                            Emission = col,
                            EmissionEnergyMultiplier = 1.4f,
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        },
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                    hzNode = pool;
                }
                AddChild(hzNode);
                _hazards[hz.Id] = hzNode;
            }
        }

        foreach (var id in _hazards.Keys.ToList())
        {
            if (!active.Contains(id))
            {
                if (GodotObject.IsInstanceValid(_hazards[id]))
                    _hazards[id].QueueFree();
                _hazards.Remove(id);
            }
        }
    }

    private void SyncProjectiles(GameState state)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);

        void SyncOne(string id, float x, float z, float radius, string colorHex)
        {
            active.Add(id);
            if (!_projectiles.TryGetValue(id, out var node))
            {
                Color c = Color.FromHtml(colorHex);
                node = new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = Mathf.Max(0.24f, radius * 0.75f), RadialSegments = 10, Rings = 6 },
                    MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoColor = c,
                        EmissionEnabled = true,
                        Emission = c,
                        EmissionEnergyMultiplier = 2.0f,
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    },
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(node);
                _projectiles[id] = node;
            }
            node.Position = new Vector3(x, 1.05f, z);
        }

        foreach (var p in state.PlayerProjectiles)
            SyncOne($"p_{p.Id}", (float)p.X, (float)p.Z, (float)p.Radius, p.Color);
        foreach (var ep in state.EnemyProjectiles)
            SyncOne($"e_{ep.Id}", (float)ep.X, (float)ep.Z, (float)ep.Radius, ep.Color);

        foreach (var id in _projectiles.Keys.ToList())
        {
            if (!active.Contains(id))
            {
                if (GodotObject.IsInstanceValid(_projectiles[id]))
                    _projectiles[id].QueueFree();
                _projectiles.Remove(id);
            }
        }
    }

    private void SyncLoot(GameState state)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var drop in state.LootDrops)
        {
            active.Add(drop.Id);
            if (!_lootNodes.TryGetValue(drop.Id, out var node))
            {
                if (drop.Kind == "gold")
                {
                    var coin = GlbHelper.InstantiateNormalized("res://assets/models/items/coin.glb", 0.52f, castShadow: false, hardenVisibility: true);
                    node = coin?.Wrapper ?? new MeshInstance3D
                    {
                        Mesh = new CylinderMesh { TopRadius = 0.24f, BottomRadius = 0.24f, Height = 0.08f },
                        MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#ffd700"), EmissionEnabled = true, Emission = Color.FromHtml("#f5b027"), EmissionEnergyMultiplier = 1.2f },
                    };
                }
                else
                {
                    node = new MeshInstance3D
                    {
                        Mesh = new SphereMesh { Radius = 0.22f, RadialSegments = 6, Rings = 4 },
                        MaterialOverride = new StandardMaterial3D
                        {
                            AlbedoColor = Color.FromHtml("#67e8f9"),
                            EmissionEnabled = true,
                            Emission = Color.FromHtml("#22d3ee"),
                            EmissionEnergyMultiplier = 1.8f,
                        },
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    };
                }
                AddChild(node);
                _lootNodes[drop.Id] = node;
            }

            node.Position = new Vector3((float)drop.X, Mathf.Max(0.28f, (float)drop.Y + 0.28f), (float)drop.Z);
            node.Rotation = new Vector3(0f, _time * 3.8f + drop.Id.GetHashCode() * 0.1f, 0f);
        }

        foreach (var id in _lootNodes.Keys.ToList())
        {
            if (!active.Contains(id))
            {
                if (GodotObject.IsInstanceValid(_lootNodes[id]))
                    _lootNodes[id].QueueFree();
                _lootNodes.Remove(id);
            }
        }
    }

    private void SyncActiveSpellRings(GameState state)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sp in state.ActiveSpellEffects)
        {
            // Lightnyan & pounce_dash have dedicated line/dash VFX — never draw a circle seal for them!
            if (sp.SpellId is "lightnyan" or "pounce_dash") continue;

            active.Add(sp.Id);
            if (!_activeSpellNodes.TryGetValue(sp.Id, out var node))
            {
                float r = Mathf.Max(1.2f, (float)sp.Radius);
                Color primary = sp.SpellId switch
                {
                    "flamepurr" => Color.FromHtml("#ff6b1a"),
                    "freezepaw" => Color.FromHtml("#38bdf8"),
                    "healing_paw" => Color.FromHtml("#4ade80"),
                    "aegis_purr" => Color.FromHtml("#facc15"),
                    "meteor_paw" => Color.FromHtml("#c95bff"),
                    _ => Color.FromHtml("#facc15"),
                };
                Color accent = sp.SpellId switch
                {
                    "flamepurr" => Color.FromHtml("#ffe066"),
                    "freezepaw" => Color.FromHtml("#e0f2fe"),
                    "healing_paw" => Color.FromHtml("#dcfce7"),
                    "aegis_purr" => Color.FromHtml("#fef08a"),
                    "meteor_paw" => Color.FromHtml("#ffbe4d"),
                    _ => Color.FromHtml("#fffbeb"),
                };

                if (_runicShader != null)
                {
                    var sm = new ShaderMaterial { Shader = _runicShader };
                    sm.SetShaderParameter("u_color", primary);
                    sm.SetShaderParameter("u_accent_color", accent);
                    sm.SetShaderParameter("u_shape", 0);
                    sm.SetShaderParameter("u_progress", sp.SpellId == "meteor_paw" ? 0.85f : 0.65f);
                    sm.SetShaderParameter("u_spin_speed", sp.SpellId == "meteor_paw" ? 1.35f : 0.95f);
                    sm.SetShaderParameter("u_is_player_spell", 1.0f);

                    var seal = new MeshInstance3D
                    {
                        Mesh = new QuadMesh { Size = new Vector2(r * 2.05f, r * 2.05f) },
                        Position = new Vector3((float)sp.X, 0.15f, (float)sp.Z),
                        RotationDegrees = new Vector3(-90f, 0f, 0f),
                        MaterialOverride = sm,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    };
                    AddChild(seal);
                    node = seal;
                }
                else
                {
                    node = new MeshInstance3D
                    {
                        Mesh = new TorusMesh { InnerRadius = r * 0.85f, OuterRadius = r, Rings = 28, RingSegments = 8 },
                        Position = new Vector3((float)sp.X, 0.16f, (float)sp.Z),
                        MaterialOverride = new StandardMaterial3D
                        {
                            AlbedoColor = primary,
                            EmissionEnabled = true,
                            Emission = primary,
                            EmissionEnergyMultiplier = 1.85f,
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        },
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    };
                    AddChild(node);
                }
                _activeSpellNodes[sp.Id] = node;
            }

            float frac = Mathf.Clamp((float)(sp.Elapsed / System.Math.Max(0.05, sp.Duration)), 0f, 1f);
            if (node is MeshInstance3D mi && mi.MaterialOverride is ShaderMaterial spellMat)
                spellMat.SetShaderParameter("u_progress", sp.SpellId == "meteor_paw" ? 0.88f : Mathf.Clamp(0.25f + frac * 0.75f, 0f, 1f));

            if (sp.SpellId == "meteor_paw")
            {
                float pulse = 0.96f + Mathf.Sin(_time * 6.5f) * 0.04f;
                node.Scale = Vector3.One * pulse;
            }
            else
            {
                node.Scale = Vector3.One * (0.58f + Mathf.Sin(frac * Mathf.Pi * 0.5f) * 0.48f);
            }
        }

        foreach (var id in _activeSpellNodes.Keys.ToList())
        {
            if (!active.Contains(id))
            {
                if (GodotObject.IsInstanceValid(_activeSpellNodes[id]))
                    _activeSpellNodes[id].QueueFree();
                _activeSpellNodes.Remove(id);
            }
        }
    }

    private void SyncQuestArrow(GameState state)
    {
        var marker = state.QuestMarker;
        if (state.ScreenMode != "playing" || marker == null || marker.ZoneId != state.ZoneId)
        {
            _questArrow.Visible = false;
            return;
        }

        float px = state.Ship.IsSailing ? (float)state.Ship.X : (float)state.Player.X;
        float pz = state.Ship.IsSailing ? (float)state.Ship.Z : (float)state.Player.Z;
        float dx = (float)marker.X - px;
        float dz = (float)marker.Z - pz;
        float dist = Mathf.Sqrt(dx * dx + dz * dz);
        if (dist < 4.5f)
        {
            _questArrow.Visible = false;
            return;
        }

        float nx = dx / dist;
        float nz = dz / dist;
        float orbitDist = state.Ship.IsSailing ? 4.4f : 2.35f;
        float bob = Mathf.Sin(_time * 4.2f) * 0.14f;
        _questArrow.Visible = true;
        _questArrow.Position = new Vector3(px + nx * orbitDist, (float)state.Player.ElevationY + 0.58f + bob, pz + nz * orbitDist);
        // Arrowhead tip points along local +Z; rotating by Y = Atan2(nx, nz) points +Z directly at (marker.X, marker.Z)!
        _questArrow.Rotation = new Vector3(0f, Mathf.Atan2(nx, nz), 0f);
    }
}
