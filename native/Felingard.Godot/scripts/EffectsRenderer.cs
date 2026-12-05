using Felingard.Core.Data;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Full VFX renderer matching src/render/effectsRenderer.ts:
/// - Textured melee_slash_trail.png sweeping arcs on every sword combo swing
/// - Animated flipbook Sprite3D pool (flames, fireball, electric_burst, ice_shards, smoke, sparks, slime_splatter, abyssal_vortex)
/// - Ground decals (scorch_decal, crater_fissure_decal, slime_splat_decal)
/// - All 7 spell visuals, pulsing telegraphs (circle/ring/cone/line), hazard zones, projectiles,
///   3D spinning coin/XP loot drops, and floating golden Quest Direction Arrow!
/// </summary>
public partial class EffectsRenderer : Node3D
{
    private float _time;

    private readonly List<TransientFx> _transients = new();
    private readonly Dictionary<string, (Node3D Root, MeshInstance3D InnerFill)> _telegraphs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node3D> _hazards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node3D> _projectiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node3D> _lootNodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Node3D> _activeSpellNodes = new(StringComparer.Ordinal);

    private Node3D _questArrow = null!;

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
    }

    public void Initialize()
    {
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
            EmissionEnergyMultiplier = 1.75f,
            Roughness = 0.25f,
            Metallic = 0.4f,
        };
        _questArrow.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(0.58f, 0.92f, 0.22f) },
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            MaterialOverride = goldMat,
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
                case "melee_swing":
                    SpawnMeleeSlash(pos, (float)ev.Angle, (float)System.Math.Max(2.2, ev.Radius), ev.Color ?? "#ffe98a", ev.ComboStep);
                    break;

                case "damage_enemy":
                    SpawnFlipbook(pos + Vector3.Up * 0.9f, "res://assets/vfx/sparks_flipbook.png", 8, 8, ev.IsCrit ? 2.1f : 1.35f, 0.36f, ev.IsCrit ? Color.FromHtml("#ffd700") : Colors.White);
                    break;

                case "damage_player":
                    SpawnFlipbook(pos + Vector3.Up * 0.95f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 1.5f, 0.32f, Color.FromHtml("#ff4d4d"));
                    break;

                case "enemy_killed":
                    SpawnFlipbook(pos + Vector3.Up * 0.8f, "res://assets/vfx/smoke_flipbook.png", 8, 8, 2.4f, 0.62f, Color.FromHtml("#d8b4fe"));
                    SpawnFlipbook(pos + Vector3.Up * 0.9f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 1.9f, 0.45f, Color.FromHtml("#ffd166"));
                    break;

                case "spell_cast":
                    SpawnSpellCastBurst(ev.SpellId ?? "flamepurr", pos, (float)ev.Angle, (float)System.Math.Max(2.8, ev.Radius));
                    break;

                case "telegraph_impact":
                    SpawnFlipbook(pos + Vector3.Up * 0.7f, "res://assets/vfx/fireball_flipbook.png", 7, 4, (float)System.Math.Max(2.2, ev.Radius * 1.1), 0.52f, Color.FromHtml(ev.Color ?? "#ff6b2b"));
                    SpawnGroundDecal(pos, "res://assets/vfx/crater_fissure_decal.png", (float)System.Math.Max(2.0, ev.Radius * 1.4), 3.6f, Colors.White);
                    break;

                case "level_up":
                    SpawnLevelUpPillar(pos);
                    break;

                case "chest_opened":
                    SpawnFlipbook(pos + Vector3.Up * 1.1f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 2.6f, 0.65f, Color.FromHtml("#ffe066"));
                    break;

                case "heal":
                    SpawnFlipbook(pos + Vector3.Up * 1.0f, "res://assets/vfx/sparks_flipbook.png", 8, 8, 2.0f, 0.55f, Color.FromHtml("#4ade80"));
                    break;
            }
        }
    }

    private void SpawnMeleeSlash(Vector3 pos, float angle, float radius, string colorHex, int comboStep)
    {
        var tex = GlbHelper.LoadTexture("res://assets/vfx/melee_slash_trail.png");
        var holder = new Node3D
        {
            Position = new Vector3(pos.X, 1.05f, pos.Z),
            Rotation = new Vector3(0f, -angle + Mathf.Pi * 0.5f, 0f),
        };
        AddChild(holder);

        Color col = Color.FromHtml(colorHex);
        float size = Mathf.Clamp(radius * 1.45f, 2.4f, 5.2f) * (comboStep >= 2 ? 1.24f : 1.0f);

        var quad = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(size, size) },
            Position = new Vector3(0f, 0f, -radius * 0.42f),
            RotationDegrees = new Vector3(-90f, 0f, comboStep % 2 == 0 ? 0f : 180f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoTexture = tex,
                AlbedoColor = col,
                EmissionEnabled = true,
                Emission = col,
                EmissionEnergyMultiplier = comboStep >= 2 ? 2.4f : 1.6f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        holder.AddChild(quad);

        _transients.Add(new TransientFx
        {
            Node = holder,
            Duration = 0.24f,
            StartScale = 0.72f,
            EndScale = 1.28f,
            SpinY = comboStep % 2 == 0 ? -4.8f : 4.8f,
        });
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
                SpawnFlipbook(pos + Vector3.Up * 1.1f, "res://assets/vfx/electric_burst_flipbook.png", 8, 8, radius * 1.4f, 0.55f, Color.FromHtml("#7dd3fc"));
                for (int i = 1; i <= 3; i++)
                {
                    Vector3 bp = pos + new Vector3(Mathf.Cos(angle) * i * 2.4f, 1.0f, Mathf.Sin(angle) * i * 2.4f);
                    SpawnFlipbook(bp, "res://assets/vfx/electric_burst_flipbook.png", 8, 8, 2.2f, 0.48f, Color.FromHtml("#fde047"));
                }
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
                break;

            case "meteor_paw":
                SpawnFlipbook(pos + Vector3.Up * 1.4f, "res://assets/vfx/fireball_flipbook.png", 7, 4, radius * 1.8f, 0.85f, Color.FromHtml("#ff5e14"));
                SpawnGroundDecal(pos, "res://assets/vfx/crater_fissure_decal.png", radius * 2.0f, 5.0f, Colors.White);
                break;
        }
    }

    private void SpawnIceSpikeRing(Vector3 center, float ringR)
    {
        var holder = new Node3D { Position = center };
        AddChild(holder);
        var iceMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#bae6fd"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#38bdf8"),
            EmissionEnergyMultiplier = 1.45f,
            Roughness = 0.15f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        for (int i = 0; i < 8; i++)
        {
            float ang = (i / 8f) * Mathf.Tau;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.34f, Height = 1.95f, RadialSegments = 6 },
                Position = new Vector3(Mathf.Cos(ang) * ringR, 0.85f, Mathf.Sin(ang) * ringR),
                Rotation = new Vector3(Mathf.Sin(ang) * 0.25f, 0f, -Mathf.Cos(ang) * 0.25f),
                MaterialOverride = iceMat,
            });
        }
        _transients.Add(new TransientFx { Node = holder, Duration = 0.85f, StartScale = 0.35f, EndScale = 1.15f });
    }

    private void SpawnLevelUpPillar(Vector3 pos, string hex = "#ffe066")
    {
        var holder = new Node3D { Position = pos };
        AddChild(holder);
        Color col = Color.FromHtml(hex);
        holder.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 1.35f, BottomRadius = 1.65f, Height = 6.5f, RadialSegments = 20 },
            Position = new Vector3(0f, 3.25f, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(col.R, col.G, col.B, 0.38f),
                EmissionEnabled = true,
                Emission = col,
                EmissionEnergyMultiplier = 1.9f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        _transients.Add(new TransientFx { Node = holder, Duration = 1.05f, StartScale = 0.65f, EndScale = 1.25f, RiseY = 0.55f });
    }

    private void SpawnFlipbook(Vector3 pos, string texPath, int cols, int rows, float worldSize, float duration, Color tint)
    {
        var tex = GlbHelper.LoadTexture(texPath);
        if (tex == null) return;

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
        UpdateTransients(dt);
        SyncTelegraphs(state);
        SyncHazards(state);
        SyncProjectiles(state);
        SyncLoot(state);
        SyncActiveSpellRings(state);
        SyncQuestArrow(state);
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
            else if (fx.FadeAlpha && fx.Node is MeshInstance3D mi && mi.MaterialOverride is StandardMaterial3D sm)
            {
                Color c = sm.AlbedoColor;
                c.A = (1f - t) * 0.85f;
                sm.AlbedoColor = c;
            }
        }
    }

    private void SyncTelegraphs(GameState state)
    {
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tg in state.Telegraphs)
        {
            if (tg.Resolved) continue;
            active.Add(tg.Id);

            if (!_telegraphs.TryGetValue(tg.Id, out var pair))
            {
                var root = new Node3D { Position = new Vector3((float)tg.X, 0.11f, (float)tg.Z) };
                Color col = Color.FromHtml(tg.Color);
                float r = Mathf.Max(0.6f, (float)tg.Radius);

                var borderMat = new StandardMaterial3D
                {
                    AlbedoColor = new Color(col.R, col.G, col.B, 0.88f),
                    EmissionEnabled = true,
                    Emission = col,
                    EmissionEnergyMultiplier = 1.6f,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                };
                var fillMat = new StandardMaterial3D
                {
                    AlbedoColor = new Color(col.R, col.G, col.B, 0.32f),
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                };

                MeshInstance3D innerFill;
                if (tg.Shape == "line")
                {
                    float w = Mathf.Max(0.8f, (float)tg.Width);
                    root.Rotation = new Vector3(0f, -(float)tg.Angle + Mathf.Pi * 0.5f, 0f);
                    root.AddChild(new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = new Vector3(w, 0.03f, r) },
                        Position = new Vector3(0f, 0f, -r * 0.5f),
                        MaterialOverride = borderMat,
                    });
                    innerFill = new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = new Vector3(w * 0.9f, 0.05f, r) },
                        Position = new Vector3(0f, 0.02f, -r * 0.5f),
                        MaterialOverride = fillMat,
                    };
                }
                else
                {
                    root.AddChild(new MeshInstance3D
                    {
                        Mesh = new TorusMesh { InnerRadius = Mathf.Max(0.1f, r - 0.14f), OuterRadius = r, Rings = 28, RingSegments = 8 },
                        MaterialOverride = borderMat,
                    });
                    innerFill = new MeshInstance3D
                    {
                        Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = 0.02f, RadialSegments = 24 },
                        MaterialOverride = fillMat,
                    };
                }
                root.AddChild(innerFill);
                AddChild(root);
                pair = (root, innerFill);
                _telegraphs[tg.Id] = pair;
            }

            float prog = Mathf.Clamp((float)(tg.Elapsed / System.Math.Max(0.05, tg.Duration)), 0.05f, 1.0f);
            pair.InnerFill.Scale = tg.Shape == "line" ? new Vector3(1f, 1f, prog) : new Vector3(prog, 1f, prog);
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
                var mi = new MeshInstance3D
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
                        EmissionEnergyMultiplier = 0.9f,
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    },
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(mi);
                _hazards[hz.Id] = mi;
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
                        EmissionEnergyMultiplier = 2.2f,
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
                    var coin = GlbHelper.InstantiateNormalized("res://assets/models/items/coin.glb", 0.52f, castShadow: false);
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
                            EmissionEnergyMultiplier = 2.0f,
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
            active.Add(sp.Id);
            if (!_activeSpellNodes.TryGetValue(sp.Id, out var node))
            {
                Color c = sp.SpellId switch
                {
                    "flamepurr" => Color.FromHtml("#ff6b1a"),
                    "lightnyan" => Color.FromHtml("#fde047"),
                    "freezepaw" => Color.FromHtml("#38bdf8"),
                    "healing_paw" => Color.FromHtml("#4ade80"),
                    "aegis_purr" => Color.FromHtml("#ffe066"),
                    "meteor_paw" => Color.FromHtml("#ff4500"),
                    _ => Color.FromHtml("#facc15"),
                };
                float r = Mathf.Max(1.2f, (float)sp.Radius);
                node = new MeshInstance3D
                {
                    Mesh = new TorusMesh { InnerRadius = r * 0.85f, OuterRadius = r, Rings = 28, RingSegments = 8 },
                    Position = new Vector3((float)sp.X, 0.16f, (float)sp.Z),
                    MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoColor = c,
                        EmissionEnabled = true,
                        Emission = c,
                        EmissionEnergyMultiplier = 2.1f,
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    },
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(node);
                _activeSpellNodes[sp.Id] = node;
            }
            float frac = Mathf.Clamp((float)(sp.Elapsed / System.Math.Max(0.05, sp.Duration)), 0f, 1f);
            node.Scale = Vector3.One * (0.45f + frac * 0.72f);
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
        _questArrow.Position = new Vector3(px + nx * orbitDist, (float)state.Player.ElevationY + 0.55f + bob, pz + nz * orbitDist);
        _questArrow.Rotation = new Vector3(0f, Mathf.Atan2(nx, nz), 0f);
    }
}
