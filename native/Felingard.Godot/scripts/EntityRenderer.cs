using Felingard.Core.Data;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

public partial class EntityRenderer : Node3D
{
    private Node3D _heroRoot = null!;
    private MeshInstance3D _heroQuad = null!;
    private ShaderMaterial? _heroMat;
    private MeshInstance3D _heroShieldBubble = null!;
    private Node3D _companionNode = null!;

    private Texture2D? _texIdle;
    private Texture2D? _texWalk1;
    private Texture2D? _texWalk2;
    private Texture2D? _texAttack;
    private Texture2D? _texRoll;

    private readonly Dictionary<string, EnemyVisual> _enemyVisuals = new();
    private readonly List<Node3D> _npcVisuals = new();
    private StandardMaterial3D _hitFlashOverlay = null!;
    private string _syncedZoneId = "";
    private string _syncedIslandId = "";

    private sealed class EnemyVisual
    {
        public required Node3D Root { get; init; }
        public required Node3D ModelPivot { get; init; }
        public required MeshInstance3D HpBarFill { get; init; }
        public ShaderMaterial? SpriteMat { get; init; }
        public StandardMaterial3D? FallbackMat { get; init; }
        public AnimationPlayer? AnimPlayer { get; init; }
        public List<MeshInstance3D> GlbMeshes { get; init; } = new();
        public Color BaseColor { get; init; }
        public bool Is3DModel { get; init; }
    }

    public void Initialize(GameDatabase db)
    {
        _hitFlashOverlay = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.92f, 0.85f, 0.8f),
            EmissionEnabled = true,
            Emission = Colors.White,
            EmissionEnergyMultiplier = 1.6f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };

        _texIdle = LoadTex("res://assets/characters/hero_base_idle.png");
        _texWalk1 = LoadTex("res://assets/characters/hero_base_walk1.png");
        _texWalk2 = LoadTex("res://assets/characters/hero_base_walk2.png");
        _texAttack = LoadTex("res://assets/characters/hero_base_attack.png");
        _texRoll = LoadTex("res://assets/characters/hero_base_roll.png");

        BuildHero();
        BuildCompanion();
        RebuildNpcs(db);
    }

    private void BuildHero()
    {
        _heroRoot = new Node3D { Name = "Hero" };
        AddChild(_heroRoot);

        var shadow = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.55f, BottomRadius = 0.55f, Height = 0.04f },
            Position = new Vector3(0, 0.03f, 0),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0f, 0f, 0f, 0.35f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
        };
        _heroRoot.AddChild(shadow);

        _heroQuad = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(2.05f, 2.05f) },
            Position = new Vector3(0, 1.05f, 0),
            RotationDegrees = new Vector3(-40f, 0, 0),
        };

        var shader = ResourceLoader.Load<Shader>("res://shaders/hero_lit_sprite.gdshader");
        if (shader != null && _texIdle != null)
        {
            _heroMat = new ShaderMaterial { Shader = shader };
            _heroMat.SetShaderParameter("u_albedo_tex", _texIdle);
            _heroQuad.MaterialOverride = _heroMat;
        }
        else
        {
            _heroQuad.Mesh = new CapsuleMesh { Radius = 0.38f, Height = 1.15f };
            _heroQuad.Position = new Vector3(0, 0.72f, 0);
            _heroQuad.RotationDegrees = Vector3.Zero;
            _heroQuad.MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#f59e0b") };
        }
        _heroRoot.AddChild(_heroQuad);

        _heroShieldBubble = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 1.05f, Height = 2.1f },
            Position = new Vector3(0, 0.95f, 0),
            Visible = false,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.85f, 0.35f, 0.25f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#ffd166"),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
        };
        _heroRoot.AddChild(_heroShieldBubble);
    }

    private void BuildCompanion()
    {
        _companionNode = new Node3D { Name = "MiaouSprit" };
        var spriteTex = LoadTex("res://assets/characters/miaou_sprit.png");
        if (spriteTex != null)
        {
            var quad = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(1.0f, 1.0f) },
                RotationDegrees = new Vector3(-40f, 0, 0),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoTexture = spriteTex,
                    Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#7be3ff"),
                    EmissionEnergyMultiplier = 0.35f,
                },
            };
            _companionNode.AddChild(quad);
        }
        else
        {
            var orb = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.26f, Height = 0.52f },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Color.FromHtml("#7be3ff"),
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#5edbff"),
                    EmissionEnergyMultiplier = 1.5f,
                },
            };
            _companionNode.AddChild(orb);
        }
        AddChild(_companionNode);
    }

    private void RebuildNpcs(GameDatabase db)
    {
        foreach (var n in _npcVisuals) n.QueueFree();
        _npcVisuals.Clear();

        foreach (var npc in db.Overworld.Npcs)
        {
            string texPath = $"res://assets/characters/{npc.Id}.png";
            Texture2D? tex = LoadTex(texPath);
            Node3D node;

            if (tex != null)
            {
                node = new Node3D();
                var quad = new MeshInstance3D
                {
                    Mesh = new QuadMesh { Size = new Vector2(1.85f, 1.85f) },
                    Position = new Vector3(0, 0.95f, 0),
                    RotationDegrees = new Vector3(-40f, 0, 0),
                    MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoTexture = tex,
                        Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    },
                };
                node.AddChild(quad);
            }
            else
            {
                string glb = npc.Id.Contains("mayor") ? "res://assets/models/characters/npc_mayor.glb"
                    : npc.Id.Contains("forge") ? "res://assets/models/characters/npc_forge.glb"
                    : "res://assets/models/characters/npc_innkeeper.glb";
                var norm = GlbHelper.InstantiateNormalized(glb, 1.75f);
                node = norm?.Wrapper ?? BuildNpcFallback();
            }

            var nameTag = new Label3D
            {
                Text = npc.Name,
                Position = new Vector3(0f, 2.25f, 0f),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FontSize = 36,
                Modulate = Color.FromHtml("#fde68a"),
                OutlineSize = 8,
            };
            node.AddChild(nameTag);
            node.Position = new Vector3((float)npc.X, 0f, (float)npc.Z);
            AddChild(node);
            _npcVisuals.Add(node);
        }
    }

    private static Node3D BuildNpcFallback()
    {
        var root = new Node3D();
        var body = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.38f, Height = 1.25f },
            Position = new Vector3(0, 0.72f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#38bdf8") },
        };
        root.AddChild(body);
        return root;
    }

    public void Sync(GameState state, GameDatabase db)
    {
        bool showNpcs = state.ZoneId == "overworld" && state.IslandId == "felingard";
        foreach (var n in _npcVisuals) n.Visible = showNpcs;

        var p = state.Player;
        bool moving = p.Vx * p.Vx + p.Vz * p.Vz > 0.25 && !p.OnShipDeck;
        float heroHop = moving ? Mathf.Abs(Mathf.Sin((float)state.ElapsedTime * 11f)) * 0.14f : 0f;
        _heroRoot.Position = new Vector3((float)p.X, (float)p.ElevationY + heroHop, (float)p.Z);
        _heroShieldBubble.Visible = p.ShieldHp > 0 && p.ShieldTimer > 0;

        if (_heroMat != null)
        {
            Texture2D? activeTex = _texIdle;
            if (p.DodgeTimer > 0 && _texRoll != null) activeTex = _texRoll;
            else if (p.AttackAnimTimer > 0 && _texAttack != null) activeTex = _texAttack;
            else if (moving)
            {
                bool stepA = ((int)(state.ElapsedTime * 8.0) % 2) == 0;
                activeTex = stepA ? (_texWalk1 ?? _texIdle) : (_texWalk2 ?? _texIdle);
            }
            if (activeTex != null) _heroMat.SetShaderParameter("u_albedo_tex", activeTex);
            _heroMat.SetShaderParameter("u_flip_h", p.FacingX < 0);
            _heroMat.SetShaderParameter("u_hit_flash", p.HitFlashTimer > 0 ? 0.85f : 0f);
        }

        var c = state.Companion;
        _companionNode.Position = new Vector3((float)c.X, (float)c.Y, (float)c.Z);

        if (_syncedZoneId != state.ZoneId || _syncedIslandId != state.IslandId)
        {
            _syncedZoneId = state.ZoneId;
            _syncedIslandId = state.IslandId;
            foreach (var v in _enemyVisuals.Values) v.Root.QueueFree();
            _enemyVisuals.Clear();
        }

        foreach (var e in state.Enemies)
        {
            if (!_enemyVisuals.TryGetValue(e.Id, out var vis))
            {
                vis = CreateEnemyVisual(e, db);
                _enemyVisuals[e.Id] = vis;
                AddChild(vis.Root);
            }

            if (e.State == "dead")
            {
                if (vis.AnimPlayer != null) GlbHelper.PlayBestAnimation(vis.AnimPlayer, "death");
                vis.Root.Visible = e.DeathTimer < e.DeathDuration;
                float shrink = (float)System.Math.Max(0.05, 1.0 - e.DeathTimer / System.Math.Max(0.1, e.DeathDuration));
                vis.Root.Scale = Vector3.One * shrink;
                continue;
            }

            vis.Root.Visible = true;
            vis.Root.Scale = Vector3.One;
            float bob = vis.Is3DModel ? 0f : (float)System.Math.Sin(state.ElapsedTime * 4.5 + e.SeedPhase) * 0.06f;
            vis.Root.Position = new Vector3((float)e.X, bob, (float)e.Z);

            // Rotate 3D enemies smoothly toward movement or player
            if (vis.Is3DModel)
            {
                double dx = e.State == "windup" || e.Aggroed ? (p.X - e.X) : e.Vx;
                double dz = e.State == "windup" || e.Aggroed ? (p.Z - e.Z) : e.Vz;
                if (dx * dx + dz * dz > 0.02)
                {
                    float targetYaw = (float)System.Math.Atan2(dx, dz);
                    vis.ModelPivot.Rotation = new Vector3(0f, targetYaw, 0f);
                }

                if (vis.AnimPlayer != null)
                {
                    string clip = e.State switch
                    {
                        "windup" => "attack",
                        "chase" => "walk",
                        _ => "idle",
                    };
                    GlbHelper.PlayBestAnimation(vis.AnimPlayer, clip);
                }

                bool flash = e.HitFlashTimer > 0;
                foreach (var m in vis.GlbMeshes)
                    m.MaterialOverlay = flash ? _hitFlashOverlay : null;
            }

            float hpFrac = (float)System.Math.Clamp(e.Hp / (double)System.Math.Max(1, e.MaxHp), 0.0, 1.0);
            vis.HpBarFill.Scale = new Vector3(Mathf.Max(0.01f, hpFrac), 1f, 1f);

            if (vis.SpriteMat != null)
            {
                vis.SpriteMat.SetShaderParameter("u_flip_h", e.FacingX < 0);
                vis.SpriteMat.SetShaderParameter("u_hit_flash", e.HitFlashTimer > 0 ? 0.9f : 0f);
            }
            else if (vis.FallbackMat != null)
            {
                vis.FallbackMat.AlbedoColor = e.HitFlashTimer > 0 ? Colors.White : vis.BaseColor;
            }
        }
    }

    private EnemyVisual CreateEnemyVisual(EnemyInstance e, GameDatabase db)
    {
        var def = db.Enemies.GetValueOrDefault(e.TypeId);
        float scale = (float)(def?.SpriteScale ?? (e.IsBoss ? 1.85 : 1.0));
        float targetHeight = e.IsBoss ? Mathf.Max(2.8f, 1.8f * scale) : Mathf.Clamp(1.45f * scale, 1.15f, 2.4f);
        Color baseCol = Color.FromHtml(def?.PrimaryColor ?? "#ef4444");

        var root = new Node3D { Name = $"Enemy_{e.Id}" };
        var modelPivot = new Node3D { Name = "ModelPivot" };
        root.AddChild(modelPivot);

        ShaderMaterial? spriteMat = null;
        StandardMaterial3D? fallbackMat = null;
        AnimationPlayer? animPlayer = null;
        var glbMeshes = new List<MeshInstance3D>();
        bool is3D = false;

        string? glbPath = ResolveEnemyGlb(e.TypeId);
        var norm = glbPath != null ? GlbHelper.InstantiateNormalized(glbPath, targetHeight) : null;
        Texture2D? spriteTex = LoadTex($"res://assets/characters/{e.TypeId}.png");

        if (norm != null)
        {
            modelPivot.AddChild(norm.Wrapper);
            animPlayer = norm.AnimPlayer;
            glbMeshes = norm.Meshes;
            is3D = true;
        }
        else if (spriteTex != null)
        {
            var shader = ResourceLoader.Load<Shader>("res://shaders/hero_lit_sprite.gdshader");
            if (shader != null)
            {
                spriteMat = new ShaderMaterial { Shader = shader };
                spriteMat.SetShaderParameter("u_albedo_tex", spriteTex);
            }
            var quad = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(targetHeight * 1.1f, targetHeight * 1.1f) },
                Position = new Vector3(0, targetHeight * 0.55f, 0),
                RotationDegrees = new Vector3(-40f, 0, 0),
                MaterialOverride = (Material?)spriteMat ?? new StandardMaterial3D
                {
                    AlbedoTexture = spriteTex,
                    Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                },
            };
            modelPivot.AddChild(quad);
        }
        else
        {
            fallbackMat = new StandardMaterial3D { AlbedoColor = baseCol, Roughness = 0.65f };
            var mesh = new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = (float)e.Radius * 0.72f, Height = targetHeight },
                Position = new Vector3(0, targetHeight * 0.5f, 0),
                MaterialOverride = fallbackMat,
            };
            modelPivot.AddChild(mesh);
        }

        // Ground shadow disc
        var shadow = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = (float)e.Radius * 0.9f, BottomRadius = (float)e.Radius * 0.9f, Height = 0.03f },
            Position = new Vector3(0, 0.02f, 0),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0f, 0f, 0f, 0.32f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
        };
        root.AddChild(shadow);

        // Overhead HP bar (billboarded)
        float barW = e.IsBoss ? 2.6f : 1.25f;
        var hpFill = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(barW, 0.16f) },
            Position = new Vector3(0, targetHeight + 0.45f, 0),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = e.IsBoss ? Color.FromHtml("#f97316") : Color.FromHtml("#ef4444"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        root.AddChild(hpFill);

        return new EnemyVisual
        {
            Root = root,
            ModelPivot = modelPivot,
            HpBarFill = hpFill,
            SpriteMat = spriteMat,
            FallbackMat = fallbackMat,
            AnimPlayer = animPlayer,
            GlbMeshes = glbMeshes,
            BaseColor = baseCol,
            Is3DModel = is3D,
        };
    }

    private static string? ResolveEnemyGlb(string typeId) => typeId switch
    {
        "boss_dragon_claw" => "res://assets/models/characters/boss_dragon.glb",
        "slime_yarn" => "res://assets/models/characters/enemy_slime_frog.glb",
        "mouse_goblin" => "res://assets/models/characters/enemy_goblin_rat.glb",
        "thorn_wolf" => "res://assets/models/characters/enemy_wolf.glb",
        "fishbone_skeleton" => "res://assets/models/characters/enemy_skeleton_crossbow.glb",
        "frost_golem" => "res://assets/models/characters/enemy_knight.glb",
        "sand_crab" or "coral_crab" => "res://assets/models/characters/enemy_crab.glb",
        "reef_shark" => "res://assets/models/characters/enemy_shark.glb",
        "dune_viper" => "res://assets/models/characters/enemy_snake.glb",
        "crypt_spider" => "res://assets/models/characters/enemy_spider.glb",
        _ => null,
    };

    private static Texture2D? LoadTex(string path) =>
        ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
}
