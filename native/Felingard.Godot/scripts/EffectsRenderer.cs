using Felingard.Core.Data;
using Felingard.Core.Models;
using Godot;

namespace Felingard.Godot;

public partial class EffectsRenderer : Node3D
{
    private Shader? _telegraphShader;
    private Shader? _spellShader;
    private readonly Dictionary<string, MeshInstance3D> _telegraphNodes = new();
    private readonly Dictionary<string, MeshInstance3D> _spellNodes = new();
    private readonly Dictionary<string, MeshInstance3D> _projNodes = new();
    private readonly Dictionary<string, MeshInstance3D> _hazardNodes = new();
    private readonly Dictionary<string, MeshInstance3D> _lootNodes = new();
    private readonly List<SlashFx> _slashes = new();

    private sealed class SlashFx
    {
        public required MeshInstance3D Mesh { get; init; }
        public required StandardMaterial3D Mat { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; } = 0.2f;
        public float BaseYaw { get; init; }
        public float SweepDir { get; init; }
    }

    private static Color WithAlpha(Color c, float a) => new(c.R, c.G, c.B, a);

    public void Initialize()
    {
        _telegraphShader = ResourceLoader.Load<Shader>("res://shaders/telegraph_rune.gdshader");
        _spellShader = ResourceLoader.Load<Shader>("res://shaders/spell_vfx.gdshader");
    }

    public void SpawnEventVfx(List<GameEvent> events)
    {
        foreach (var ev in events)
        {
            if (ev.Type == "player_attack" && ev.Radius > 0.1)
            {
                Color col = Color.FromHtml(ev.Color ?? "#ffe0a3");
                float reach = (float)System.Math.Clamp(ev.Radius, 1.8, 4.5);
                var mat = new StandardMaterial3D
                {
                    AlbedoColor = WithAlpha(col, 0.85f),
                    EmissionEnabled = true,
                    Emission = col,
                    EmissionEnergyMultiplier = 2.0f,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                };
                var mesh = new MeshInstance3D
                {
                    Mesh = new TorusMesh { InnerRadius = reach * 0.55f, OuterRadius = reach * 0.88f },
                    Position = new Vector3((float)ev.X, 0.72f, (float)ev.Z),
                    Scale = new Vector3(1f, 0.08f, 0.65f),
                    MaterialOverride = mat,
                };
                AddChild(mesh);
                _slashes.Add(new SlashFx
                {
                    Mesh = mesh,
                    Mat = mat,
                    BaseYaw = -(float)ev.Angle,
                    SweepDir = (ev.ComboStep % 2 == 0) ? -1f : 1f,
                    Duration = ev.ComboStep == 3 ? 0.26f : 0.18f,
                });
            }
        }
    }

    public void Sync(GameState state, GameDatabase db, float dt)
    {
        SyncTelegraphs(state);
        SyncSpells(state, db);
        SyncProjectiles(state);
        SyncHazards(state);
        SyncLoot(state);
        UpdateSlashes(dt);
    }

    private void UpdateSlashes(float dt)
    {
        for (int i = _slashes.Count - 1; i >= 0; i--)
        {
            var s = _slashes[i];
            s.Elapsed += dt;
            float t = s.Elapsed / s.Duration;
            if (t >= 1f)
            {
                s.Mesh.QueueFree();
                _slashes.RemoveAt(i);
                continue;
            }
            float sweep = Mathf.Lerp(-0.9f, 0.9f, t) * s.SweepDir;
            s.Mesh.Rotation = new Vector3(0f, s.BaseYaw + sweep, 0f);
            s.Mat.AlbedoColor = WithAlpha(s.Mat.Emission, (1f - t) * 0.85f);
        }
    }

    private void SyncTelegraphs(GameState state)
    {
        var active = new HashSet<string>();
        foreach (var t in state.Telegraphs)
        {
            active.Add(t.Id);
            if (!_telegraphNodes.TryGetValue(t.Id, out var mesh))
            {
                var mat = _telegraphShader != null
                    ? (Material)new ShaderMaterial { Shader = _telegraphShader }
                    : new StandardMaterial3D
                    {
                        AlbedoColor = WithAlpha(Color.FromHtml(t.Color), 0.45f),
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    };

                mesh = new MeshInstance3D
                {
                    Mesh = new PlaneMesh { Size = new Vector2(1f, 1f) },
                    MaterialOverride = mat,
                };
                AddChild(mesh);
                _telegraphNodes[t.Id] = mesh;
            }

            float progress = (float)System.Math.Clamp(t.Elapsed / System.Math.Max(0.05, t.Duration), 0.0, 1.0);
            if (t.Shape == "line")
            {
                float halfLen = (float)(t.Radius * 0.5);
                mesh.Position = new Vector3(
                    (float)(t.X + System.Math.Cos(t.Angle) * halfLen),
                    0.09f,
                    (float)(t.Z + System.Math.Sin(t.Angle) * halfLen));
                mesh.Rotation = new Vector3(0, -(float)t.Angle, 0);
                mesh.Scale = new Vector3((float)t.Radius, 1f, (float)t.Width);
            }
            else
            {
                mesh.Position = new Vector3((float)t.X, 0.09f, (float)t.Z);
                mesh.Rotation = new Vector3(0, -(float)t.Angle, 0);
                float diam = (float)(t.Radius * 2.0);
                mesh.Scale = new Vector3(diam, 1f, diam);
            }

            if (mesh.MaterialOverride is ShaderMaterial sm)
            {
                int shapeCode = t.Shape switch { "cone" => 1, "line" => 2, "ring" => 3, _ => 0 };
                sm.SetShaderParameter("u_shape", shapeCode);
                sm.SetShaderParameter("u_progress", progress);
                sm.SetShaderParameter("u_inner_ratio", (float)(t.Radius > 0.01 ? t.InnerRadius / t.Radius : 0.4));
                sm.SetShaderParameter("u_half_arc", (float)(t.ArcAngle * 0.5));
                sm.SetShaderParameter("u_color", Color.FromHtml(t.Color));
            }
        }

        PruneMissing(_telegraphNodes, active);
    }

    private void SyncSpells(GameState state, GameDatabase db)
    {
        var active = new HashSet<string>();
        foreach (var s in state.ActiveSpellEffects)
        {
            active.Add(s.Id);
            var def = db.Spells.GetValueOrDefault(s.SpellId);
            if (!_spellNodes.TryGetValue(s.Id, out var mesh))
            {
                var mat = _spellShader != null
                    ? (Material)new ShaderMaterial { Shader = _spellShader }
                    : new StandardMaterial3D
                    {
                        AlbedoColor = WithAlpha(Color.FromHtml(def?.Color ?? "#ff6b2b"), 0.6f),
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    };

                mesh = new MeshInstance3D
                {
                    Mesh = new PlaneMesh { Size = new Vector2(1f, 1f) },
                    MaterialOverride = mat,
                };
                AddChild(mesh);
                _spellNodes[s.Id] = mesh;
            }

            float progress = (float)System.Math.Clamp(s.Elapsed / System.Math.Max(0.05, s.Duration), 0.0, 1.0);
            bool isBeam = s.SpellId == "lightnyan";
            if (isBeam)
            {
                float halfLen = (float)(s.Radius * 0.5);
                mesh.Position = new Vector3(
                    (float)(s.X + System.Math.Cos(s.Angle) * halfLen),
                    0.55f,
                    (float)(s.Z + System.Math.Sin(s.Angle) * halfLen));
                mesh.Rotation = new Vector3(0, -(float)s.Angle, 0);
                mesh.Scale = new Vector3((float)s.Radius, 1f, (float)System.Math.Max(1.8, s.Width));
            }
            else
            {
                mesh.Position = new Vector3((float)s.X, 0.25f, (float)s.Z);
                float diam = (float)(s.Radius * 2.0);
                mesh.Scale = new Vector3(diam, 1f, diam);
            }

            if (mesh.MaterialOverride is ShaderMaterial sm)
            {
                int mode = isBeam ? 1 : (s.SpellId is "healing_paw" or "aegis_purr" ? 2 : 0);
                sm.SetShaderParameter("u_mode", mode);
                sm.SetShaderParameter("u_progress", progress);
                sm.SetShaderParameter("u_primary_color", Color.FromHtml(def?.Color ?? "#ff6b2b"));
                sm.SetShaderParameter("u_secondary_color", Color.FromHtml(def?.SecondaryColor ?? "#ffd166"));
            }
        }

        PruneMissing(_spellNodes, active);
    }

    private void SyncProjectiles(GameState state)
    {
        var active = new HashSet<string>();

        void SyncOne(string id, double x, double z, double r, string hex)
        {
            active.Add(id);
            if (!_projNodes.TryGetValue(id, out var mesh))
            {
                mesh = new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = (float)System.Math.Max(0.22, r * 0.75), Height = (float)System.Math.Max(0.44, r * 1.5) },
                    MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoColor = Color.FromHtml(hex),
                        EmissionEnabled = true,
                        Emission = Color.FromHtml(hex),
                        EmissionEnergyMultiplier = 2.0f,
                    },
                };
                AddChild(mesh);
                _projNodes[id] = mesh;
            }
            mesh.Position = new Vector3((float)x, 0.7f, (float)z);
        }

        foreach (var p in state.PlayerProjectiles) SyncOne(p.Id, p.X, p.Z, p.Radius, p.Color);
        foreach (var e in state.EnemyProjectiles) SyncOne(e.Id, e.X, e.Z, e.Radius, e.Color);
        PruneMissing(_projNodes, active);
    }

    private void SyncHazards(GameState state)
    {
        var active = new HashSet<string>();
        foreach (var hz in state.HazardZones)
        {
            active.Add(hz.Id);
            if (!_hazardNodes.TryGetValue(hz.Id, out var mesh))
            {
                mesh = new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = (float)hz.Radius, BottomRadius = (float)hz.Radius, Height = 0.06f },
                    MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoColor = WithAlpha(Color.FromHtml(hz.Color), 0.45f),
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        EmissionEnabled = true,
                        Emission = Color.FromHtml(hz.Color),
                        EmissionEnergyMultiplier = 0.6f,
                    },
                };
                AddChild(mesh);
                _hazardNodes[hz.Id] = mesh;
            }
            mesh.Position = new Vector3((float)hz.X, 0.06f, (float)hz.Z);
        }
        PruneMissing(_hazardNodes, active);
    }

    private void SyncLoot(GameState state)
    {
        var active = new HashSet<string>();
        foreach (var drop in state.LootDrops)
        {
            active.Add(drop.Id);
            if (!_lootNodes.TryGetValue(drop.Id, out var mesh))
            {
                Color col = drop.Kind == "gold" ? Color.FromHtml("#ffd166") : Color.FromHtml("#60a5fa");
                mesh = new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 0.22f, Height = 0.44f },
                    MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoColor = col,
                        EmissionEnabled = true,
                        Emission = col,
                        EmissionEnergyMultiplier = 1.6f,
                    },
                };
                AddChild(mesh);
                _lootNodes[drop.Id] = mesh;
            }
            mesh.Position = new Vector3((float)drop.X, (float)drop.Y + 0.24f, (float)drop.Z);
        }
        PruneMissing(_lootNodes, active);
    }

    private static void PruneMissing(Dictionary<string, MeshInstance3D> map, HashSet<string> active)
    {
        var toRemove = new List<string>();
        foreach (var kv in map)
        {
            if (!active.Contains(kv.Key))
            {
                kv.Value.QueueFree();
                toRemove.Add(kv.Key);
            }
        }
        foreach (string k in toRemove) map.Remove(k);
    }
}
