using Felingard.Core.Data;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

public sealed partial class EntityRenderer : Node3D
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
    private string _syncedZoneId = "";
    private string _syncedIslandId = "";

    private sealed class EnemyVisual
    {
        public required Node3D Root { get; init; }
        public required MeshInstance3D HpBarFill { get; init; }
        public ShaderMaterial? SpriteMat { get; init; }
        public StandardMaterial3D? FallbackMat { get; init; }
        public Color BaseColor { get; init; }
    }

    public void Initialize(GameDatabase db)
    {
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
            Mesh = new QuadMesh { Size = new Vector2(1.9f, 1.9f) },
            Position = new Vector3(0, 0.98f, 0),
            RotationDegrees = new Vector3(-28f, 0, 0),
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
                Mesh = new QuadMesh { Size = new Vector2(0.95f, 0.95f) },
                RotationDegrees = new Vector3(-28f, 0, 0),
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
            string? glb = npc.Id.Contains("mayor") ? "res://assets/models/characters/npc_mayor.glb"
                : npc.Id.Contains("forge") ? "res://assets/models/characters/npc_forge.glb"
                : "res://assets/models/characters/npc_innkeeper.glb";

            Node3D node = WorldRenderer.TryInstantiateGlb(glb, 1.0f) ?? BuildNpcSpriteFallback(npc);
            node.Position = new Vector3((float)npc.X, 0f, (float)npc.Z);
            AddChild(node);
            _npcVisuals.Add(node);
        }
    }

    private static Node3D BuildNpcSpriteFallback(NpcDef npc)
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
        // Sync NPC visibility (Felingard village only)
        bool showNpcs = state.ZoneId == "overworld" && state.IslandId == "felingard";
        foreach (var n in _npcVisuals) n.Visible = showNpcs;

        // Sync Hero
        var p = state.Player;
        _heroRoot.Position = new Vector3((float)p.X, (float)p.ElevationY, (float)p.Z);
        _heroShieldBubble.Visible = p.ShieldHp > 0 && p.ShieldTimer > 0;

        if (_heroMat != null)
        {
            Texture2D? activeTex = _texIdle;
            if (p.DodgeTimer > 0 && _texRoll != null) activeTex = _texRoll;
            else if (p.AttackAnimTimer > 0 && _texAttack != null) activeTex = _texAttack;
            else if (p.Vx * p.Vx + p.Vz * p.Vz > 0.2)
            {
                bool stepA = ((int)(state.ElapsedTime * 8.0) % 2) == 0;
                activeTex = stepA ? (_texWalk1 ?? _texIdle) : (_texWalk2 ?? _texIdle);
            }
            if (activeTex != null) _heroMat.SetShaderParameter("u_albedo_tex", activeTex);
            _heroMat.SetShaderParameter("u_flip_h", p.FacingX < 0);
            _heroMat.SetShaderParameter("u_hit_flash", p.HitFlashTimer > 0 ? 0.85f : 0f);
        }

        // Sync Companion
        var c = state.Companion;
        _companionNode.Position = new Vector3((float)c.X, (float)c.Y, (float)c.Z);

        // Rebuild enemy visuals on zone/island change
        if (_syncedZoneId != state.ZoneId || _syncedIslandId != state.IslandId)
        {
            _syncedZoneId = state.ZoneId;
            _syncedIslandId = state.IslandId;
            foreach (var v in _enemyVisuals.Values) v.Root.QueueFree();
            _enemyVisuals.Clear();
        }

        // Sync active enemies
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
                vis.Root.Visible = e.DeathTimer < e.DeathDuration;
                float shrink = (float)System.Math.Max(0.05, 1.0 - e.DeathTimer / System.Math.Max(0.1, e.DeathDuration));
                vis.Root.Scale = Vector3.One * shrink;
                continue;
            }

            vis.Root.Visible = true;
            vis.Root.Scale = Vector3.One;
            float bob = (float)System.Math.Sin(state.ElapsedTime * 4.5 + e.SeedPhase) * 0.06f;
            vis.Root.Position = new Vector3((float)e.X, bob, (float)e.Z);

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
        Color baseCol = Color.FromHtml(def?.PrimaryColor ?? "#ef4444");

        var root = new Node3D { Name = $"Enemy_{e.Id}" };
        ShaderMaterial? spriteMat = null;
        StandardMaterial3D? fallbackMat = null;

        string? glbPath = ResolveEnemyGlb(e.TypeId);
        Node3D? glbNode = glbPath != null ? WorldRenderer.TryInstantiateGlb(glbPath, scale * 0.9f) : null;
        Texture2D? spriteTex = LoadTex($"res://assets/characters/{e.TypeId}.png");

        if (glbNode != null)
        {
            root.AddChild(glbNode);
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
                Mesh = new QuadMesh { Size = new Vector2(1.7f * scale, 1.7f * scale) },
                Position = new Vector3(0, 0.85f * scale, 0),
                RotationDegrees = new Vector3(-28f, 0, 0),
                MaterialOverride = (Material?)spriteMat ?? new StandardMaterial3D
                {
                    AlbedoTexture = spriteTex,
                    Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                },
            };
            root.AddChild(quad);
        }
        else
        {
            fallbackMat = new StandardMaterial3D { AlbedoColor = baseCol, Roughness = 0.65f };
            var mesh = new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = (float)e.Radius * 0.72f, Height = 1.2f * scale },
                Position = new Vector3(0, 0.75f * scale, 0),
                MaterialOverride = fallbackMat,
            };
            root.AddChild(mesh);
        }

        // Overhead HP bar
        float barW = e.IsBoss ? 2.4f : 1.15f;
        var hpFill = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(barW, 0.14f) },
            Position = new Vector3(0, 1.85f * scale, 0),
            RotationDegrees = new Vector3(-28f, 0, 0),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = e.IsBoss ? Color.FromHtml("#f97316") : Color.FromHtml("#ef4444"),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        root.AddChild(hpFill);

        return new EnemyVisual
        {
            Root = root,
            HpBarFill = hpFill,
            SpriteMat = spriteMat,
            FallbackMat = fallbackMat,
            BaseColor = baseCol,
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
        _ => null,
    };

    private static Texture2D? LoadTex(string path) =>
        ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
}
