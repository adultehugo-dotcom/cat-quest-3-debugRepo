using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

public sealed partial class WorldRenderer : Node3D
{
    private Node3D _overworldRoot = null!;
    private Node3D _dungeonRoot = null!;
    private Node3D _dynamicPropsRoot = null!;
    private ShaderMaterial? _oceanMat;
    private readonly Dictionary<string, Node3D> _chestNodes = new();
    private readonly Dictionary<string, Node3D> _crystalNodes = new();
    private string _loadedZoneId = "";
    private string _loadedIslandId = "";

    public void Initialize(GameDatabase db, ShorelineNavigation shoreline)
    {
        _overworldRoot = new Node3D { Name = "OverworldRoot" };
        _dungeonRoot = new Node3D { Name = "DungeonRoot" };
        _dynamicPropsRoot = new Node3D { Name = "DynamicZoneRoot" };
        AddChild(_overworldRoot);
        AddChild(_dungeonRoot);
        AddChild(_dynamicPropsRoot);

        BuildOcean(db);
        BuildAllIslands(db, shoreline);
        BuildFelingardLandmarks(db);
        BuildNewIslandProps(db);
    }

    private void BuildOcean(GameDatabase db)
    {
        var plane = new PlaneMesh
        {
            Size = new Vector2(360f, 360f),
            SubdivideWidth = 140,
            SubdivideDepth = 140,
        };

        var oceanMesh = new MeshInstance3D
        {
            Name = "OceanWater",
            Mesh = plane,
            Position = new Vector3(0f, (float)ShorelineNavigation.WaterLevelY, 0f),
        };

        var shader = ResourceLoader.Load<Shader>("res://shaders/ocean_water.gdshader");
        if (shader != null)
        {
            _oceanMat = new ShaderMaterial { Shader = shader };
            var islandArr = new global::Godot.Collections.Array<Vector4>();
            foreach (string id in GameConstants.AllIslandIds)
            {
                if (db.IslandsFile.CoastProfiles.TryGetValue(id, out var p))
                    islandArr.Add(new Vector4((float)p.CenterX, (float)p.CenterZ, (float)p.BaseRadius, id == "felingard" ? 1f : 0f));
            }
            _oceanMat.SetShaderParameter("u_islands", islandArr);
            _oceanMat.SetShaderParameter("u_island_count", islandArr.Count);
            oceanMesh.MaterialOverride = _oceanMat;
        }
        else
        {
            oceanMesh.MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.08f, 0.44f, 0.68f),
                Roughness = 0.2f,
            };
        }

        _overworldRoot.AddChild(oceanMesh);
    }

    private void BuildAllIslands(GameDatabase db, ShorelineNavigation shoreline)
    {
        foreach (string id in GameConstants.AllIslandIds)
        {
            if (!db.IslandsFile.CoastProfiles.TryGetValue(id, out var profile)) continue;
            string biome = id == "felingard"
                ? "plains"
                : db.IslandsFile.NewIslands.TryGetValue(id, out var isl) ? isl.Biome : "plains";

            var mesh = BuildIslandMesh(id, biome, shoreline);
            var inst = new MeshInstance3D
            {
                Name = $"Island_{id}",
                Mesh = mesh,
                Position = new Vector3((float)profile.CenterX, 0f, (float)profile.CenterZ),
                MaterialOverride = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true,
                    Roughness = 0.88f,
                },
            };
            _overworldRoot.AddChild(inst);
        }
    }

    private static ArrayMesh BuildIslandMesh(string islandId, string biome, ShorelineNavigation shoreline)
    {
        int rings = islandId == "felingard" ? 20 : 12;
        int sectors = islandId == "felingard" ? 72 : 44;

        Color grassCol = biome switch
        {
            "desert" => Color.FromHtml("#e2c278"),
            "volcanic" => Color.FromHtml("#4b4349"),
            "mountain" => Color.FromHtml("#9bb7c9"),
            "mystic" => Color.FromHtml("#5d6ab0"),
            "tropical" => Color.FromHtml("#4eb85c"),
            "wild" => Color.FromHtml("#3e7d47"),
            "archipelago" => Color.FromHtml("#5eb568"),
            _ => Color.FromHtml("#68b853"),
        };
        Color sandCol = biome == "volcanic" ? Color.FromHtml("#5c5150") : Color.FromHtml("#ecd494");
        Color cliffCol = biome == "volcanic" ? Color.FromHtml("#372f34") : Color.FromHtml("#7a736b");

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        Vector3 SampleVertex(int ring, int sec, out Color col)
        {
            if (ring == 0)
            {
                col = grassCol;
                return new Vector3(0f, (float)shoreline.GetIslandTerrainHeightLocal(islandId, 0, 0), 0f);
            }

            double ang = (sec % sectors) / (double)sectors * (System.Math.PI * 2.0);
            double coastR = shoreline.GetIslandCoastRadius(islandId, ang);
            double maxR = coastR + ShorelineNavigation.TerrainSlopeWidth + 1.0;
            double frac = ring / (double)rings;
            double r = maxR * frac;
            double lx = System.Math.Cos(ang) * r;
            double lz = System.Math.Sin(ang) * r;
            double y = shoreline.GetIslandTerrainHeightLocal(islandId, lx, lz);

            if (y > 0.35) col = cliffCol;
            else if (r > coastR - 2.6) col = sandCol;
            else if (islandId == "felingard" && lz < -18.0) col = Color.FromHtml("#b7d2e4");
            else col = grassCol;

            return new Vector3((float)lx, (float)y, (float)lz);
        }

        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < sectors; s++)
            {
                int sNext = (s + 1) % sectors;
                var v00 = SampleVertex(r, s, out var c00);
                var v10 = SampleVertex(r + 1, s, out var c10);
                var v11 = SampleVertex(r + 1, sNext, out var c11);
                var v01 = SampleVertex(r, sNext, out var c01);

                st.SetColor(c00); st.AddVertex(v00);
                st.SetColor(c10); st.AddVertex(v10);
                st.SetColor(c11); st.AddVertex(v11);

                if (r > 0)
                {
                    st.SetColor(c00); st.AddVertex(v00);
                    st.SetColor(c11); st.AddVertex(v11);
                    st.SetColor(c01); st.AddVertex(v01);
                }
            }
        }

        st.GenerateNormals();
        return st.Commit();
    }

    private void BuildFelingardLandmarks(GameDatabase db)
    {
        foreach (var b in db.Overworld.Buildings)
        {
            string? glb = b.Kind switch
            {
                "inn" => "res://assets/models/buildings/inn.glb",
                "forge" => "res://assets/models/buildings/forge.glb",
                "well" => "res://assets/models/buildings/well.glb",
                "tower" => "res://assets/models/buildings/tower.glb",
                "mill" => "res://assets/models/buildings/mill.glb",
                _ => "res://assets/models/buildings/house_1.glb",
            };

            Node3D node = TryInstantiateGlb(glb, 2.2f) ?? BuildFallbackBuilding(b);
            node.Name = $"Bldg_{b.Id}";
            node.Position = new Vector3((float)b.X, 0f, (float)b.Z);
            _overworldRoot.AddChild(node);
        }

        foreach (var portal in db.Overworld.DungeonPortals)
            _overworldRoot.AddChild(BuildPortalNode(portal.Id, (float)portal.X, (float)portal.Z, portal.RequiresRunicKey));

        int propCount = 0;
        foreach (var prop in db.Overworld.Props)
        {
            if (propCount++ > 180) break;
            _overworldRoot.AddChild(BuildPropNode(prop));
        }
    }

    private void BuildNewIslandProps(GameDatabase db)
    {
        foreach (var kv in db.IslandsFile.NewIslands)
        {
            int c = 0;
            foreach (var prop in kv.Value.Props)
            {
                if (c++ > 45) break;
                _overworldRoot.AddChild(BuildPropNode(prop));
            }
            if (kv.Value.DungeonPortals != null)
            {
                foreach (var portal in kv.Value.DungeonPortals)
                    _overworldRoot.AddChild(BuildPortalNode(portal.Id, (float)portal.X, (float)portal.Z, portal.RequiresRunicKey));
            }
        }
    }

    private static Node3D BuildPropNode(WorldPropDef prop)
    {
        var root = new Node3D { Position = new Vector3((float)prop.X, 0f, (float)prop.Z) };
        float s = (float)System.Math.Clamp(prop.Scale, 0.5, 2.5);

        if (prop.Kind.Contains("tree") || prop.Kind.Contains("pine") || prop.Kind.Contains("palm"))
        {
            var trunk = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.16f * s, BottomRadius = 0.24f * s, Height = 1.5f * s },
                Position = new Vector3(0, 0.75f * s, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#6b4628"), Roughness = 0.9f },
            };
            var canopy = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 1.05f * s, Height = 1.8f * s },
                Position = new Vector3(0, 2.0f * s, 0),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = prop.Kind.Contains("pine") ? Color.FromHtml("#2b6e4b") : Color.FromHtml("#3d9444"),
                    Roughness = 0.85f,
                },
            };
            root.AddChild(trunk);
            root.AddChild(canopy);
        }
        else
        {
            var rock = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.95f * s, 0.72f * s, 0.85f * s) },
                Position = new Vector3(0, 0.35f * s, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#7f848c"), Roughness = 0.92f },
            };
            root.AddChild(rock);
        }
        return root;
    }

    private static Node3D BuildFallbackBuilding(BuildingDef b)
    {
        var root = new Node3D();
        float r = (float)System.Math.Max(1.6, b.ColliderRadius);
        var body = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(r * 1.6f, 2.6f, r * 1.4f) },
            Position = new Vector3(0, 1.3f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#e6d5b8"), Roughness = 0.85f },
        };
        var roof = new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(r * 1.85f, 1.4f, r * 1.6f) },
            Position = new Vector3(0, 3.3f, 0),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = b.Kind == "forge" ? Color.FromHtml("#8a3425") : Color.FromHtml("#b34538"),
                Roughness = 0.8f,
            },
        };
        root.AddChild(body);
        root.AddChild(roof);
        return root;
    }

    private static Node3D BuildPortalNode(string id, float x, float z, bool sealedGate)
    {
        var root = new Node3D { Name = $"Portal_{id}", Position = new Vector3(x, 0f, z) };
        var arch = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 1.05f, OuterRadius = 1.45f },
            Position = new Vector3(0, 1.45f, 0),
            RotationDegrees = new Vector3(90, 0, 0),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = sealedGate ? Color.FromHtml("#ff6b2b") : Color.FromHtml("#5edbff"),
                EmissionEnabled = true,
                Emission = sealedGate ? Color.FromHtml("#ff4500") : Color.FromHtml("#38bdf8"),
                EmissionEnergyMultiplier = 1.8f,
            },
        };
        root.AddChild(arch);
        return root;
    }

    public void SyncZone(GameState state, GameDatabase db)
    {
        if (_oceanMat != null && state.ZoneId == "overworld")
        {
            var fwd = ShipPhysics.GetShipForward(state.Ship.Angle);
            _oceanMat.SetShaderParameter("u_ship_pos", new Vector2((float)state.Ship.X, (float)state.Ship.Z));
            _oceanMat.SetShaderParameter("u_ship_forward", new Vector2((float)fwd.X, (float)fwd.Z));
            _oceanMat.SetShaderParameter("u_ship_speed", (float)state.Ship.WakeIntensity);
        }

        if (_loadedZoneId != state.ZoneId || _loadedIslandId != state.IslandId)
        {
            _loadedZoneId = state.ZoneId;
            _loadedIslandId = state.IslandId;
            RebuildZoneDynamicGeometry(state, db);
        }

        // Update chest opened visuals
        foreach (var ch in state.Chests)
        {
            if (_chestNodes.TryGetValue(ch.Id, out var node))
                node.Scale = ch.Opened ? new Vector3(1f, 0.55f, 1f) : Vector3.One;
        }
        foreach (var cr in state.HealingCrystals)
        {
            if (_crystalNodes.TryGetValue(cr.Id, out var node))
                node.Visible = !cr.Used;
        }
    }

    private void RebuildZoneDynamicGeometry(GameState state, GameDatabase db)
    {
        foreach (Node child in _dungeonRoot.GetChildren()) child.QueueFree();
        foreach (Node child in _dynamicPropsRoot.GetChildren()) child.QueueFree();
        _chestNodes.Clear();
        _crystalNodes.Clear();

        bool isOverworld = state.ZoneId == "overworld";
        _overworldRoot.Visible = isOverworld;
        _dungeonRoot.Visible = !isOverworld;

        if (!isOverworld && db.DungeonsFile.Dungeons.TryGetValue(state.ZoneId, out var dDef))
            BuildDungeonGeometry(dDef, db.DungeonsFile.PillarRadius);

        // Chests
        foreach (var ch in state.Chests)
        {
            Color col = ch.Tier == "gold" ? Color.FromHtml("#f4c430")
                : ch.Tier == "iron" ? Color.FromHtml("#94a3b8")
                : Color.FromHtml("#9c6b3b");
            var box = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.95f, 0.72f, 0.72f) },
                Position = new Vector3((float)ch.X, 0.36f, (float)ch.Z),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = col, Metallic = ch.Tier == "gold" ? 0.65f : 0.2f, Roughness = 0.45f },
            };
            _dynamicPropsRoot.AddChild(box);
            _chestNodes[ch.Id] = box;
        }

        // Healing crystals
        foreach (var cr in state.HealingCrystals)
        {
            var crystal = new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.8f, 1.55f, 0.8f) },
                Position = new Vector3((float)cr.X, 0.85f, (float)cr.Z),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Color.FromHtml("#5ce67a"),
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#4ade80"),
                    EmissionEnergyMultiplier = 2.0f,
                },
            };
            _dynamicPropsRoot.AddChild(crystal);
            _crystalNodes[cr.Id] = crystal;
        }
    }

    private void BuildDungeonGeometry(DungeonDef dDef, double pillarRadius)
    {
        var floor = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2((float)dDef.Width + 16f, (float)dDef.Depth + 16f) },
            Position = new Vector3(0f, 0f, -(float)(dDef.Depth * 0.25)),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml(dDef.FloorColor), Roughness = 0.92f },
        };
        _dungeonRoot.AddChild(floor);

        var wallMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml(dDef.WallColor), Roughness = 0.9f };
        foreach (var w in dDef.Walls)
        {
            float sx = (float)System.Math.Max(0.5, w.MaxX - w.MinX);
            float sz = (float)System.Math.Max(0.5, w.MaxZ - w.MinZ);
            float h = (float)(w.Height ?? 3.6);
            var wallMesh = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(sx, h, sz) },
                Position = new Vector3((float)((w.MinX + w.MaxX) * 0.5), h * 0.5f, (float)((w.MinZ + w.MaxZ) * 0.5)),
                MaterialOverride = wallMat,
            };
            _dungeonRoot.AddChild(wallMesh);
        }

        foreach (var pil in dDef.Pillars)
        {
            var pMesh = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = (float)pillarRadius, BottomRadius = (float)pillarRadius * 1.1f, Height = 3.8f },
                Position = new Vector3((float)pil.X, 1.9f, (float)pil.Z),
                MaterialOverride = wallMat,
            };
            _dungeonRoot.AddChild(pMesh);
        }

        int lightCount = 0;
        foreach (var t in dDef.Torches)
        {
            if (lightCount++ >= 8) break;
            var omni = new OmniLight3D
            {
                Position = new Vector3((float)t.X, 2.4f, (float)t.Z),
                LightColor = Color.FromHtml("#ff9b42"),
                LightEnergy = 2.6f,
                OmniRange = 13f,
            };
            _dungeonRoot.AddChild(omni);
        }

        _dungeonRoot.AddChild(BuildPortalNode(dDef.ExitPortal.Id, (float)dDef.ExitPortal.X, (float)dDef.ExitPortal.Z, false));
    }

    public static Node3D? TryInstantiateGlb(string resPath, float uniformScale = 1.0f)
    {
        if (!ResourceLoader.Exists(resPath)) return null;
        var scene = ResourceLoader.Load<PackedScene>(resPath);
        if (scene == null) return null;
        var inst = scene.Instantiate<Node3D>();
        inst.Scale = Vector3.One * uniformScale;
        return inst;
    }
}
