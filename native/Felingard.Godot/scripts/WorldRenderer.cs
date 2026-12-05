using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

public partial class WorldRenderer : Node3D
{
    private Node3D _overworldRoot = null!;
    private Node3D _dungeonRoot = null!;
    private Node3D _dynamicPropsRoot = null!;
    private MeshInstance3D _questBeacon = null!;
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
        BuildVillagePlazaAndRoads(db);
        BuildFelingardLandmarks(db, shoreline);
        BuildNewIslandProps(db, shoreline);
        BuildQuestBeacon();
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
            int idx = 0;
            foreach (string id in GameConstants.AllIslandIds)
            {
                if (idx >= 8) break;
                if (db.IslandsFile.CoastProfiles.TryGetValue(id, out var p))
                {
                    _oceanMat.SetShaderParameter(
                        $"u_island_{idx}",
                        new Vector4((float)p.CenterX, (float)p.CenterZ, (float)p.BaseRadius, id == "felingard" ? 1f : 0f));
                    idx++;
                }
            }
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
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                },
            };
            _overworldRoot.AddChild(inst);
        }
    }

    private static ArrayMesh BuildIslandMesh(string islandId, string biome, ShorelineNavigation shoreline)
    {
        int rings = islandId == "felingard" ? 24 : 14;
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

    private void BuildVillagePlazaAndRoads(GameDatabase db)
    {
        var roadMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#d2b48c"),
            Roughness = 0.95f,
        };

        var plaza = new MeshInstance3D
        {
            Name = "VillagePlaza",
            Mesh = new CylinderMesh { TopRadius = 11.5f, BottomRadius = 11.5f, Height = 0.06f },
            Position = new Vector3(0f, 0.02f, 23.5f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#cbb799"),
                Roughness = 0.92f,
            },
        };
        _overworldRoot.AddChild(plaza);

        foreach (var road in db.OverworldFile.Roads)
        {
            for (int i = 0; i + 1 < road.Count; i++)
            {
                var a = road[i];
                var b = road[i + 1];
                double dx = b.X - a.X;
                double dz = b.Z - a.Z;
                float len = (float)System.Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.2f) continue;

                var seg = new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(len + 0.8f, 0.05f, 2.6f) },
                    Position = new Vector3((float)((a.X + b.X) * 0.5), 0.02f, (float)((a.Z + b.Z) * 0.5)),
                    Rotation = new Vector3(0f, -(float)System.Math.Atan2(dz, dx), 0f),
                    MaterialOverride = roadMat,
                };
                _overworldRoot.AddChild(seg);
            }
        }
    }

    private void BuildFelingardLandmarks(GameDatabase db, ShorelineNavigation shoreline)
    {
        foreach (var b in db.Overworld.Buildings)
        {
            (string? glb, float targetH) = b.Kind switch
            {
                "inn" => ("res://assets/models/buildings/inn.glb", 5.4f),
                "forge" => ("res://assets/models/buildings/forge.glb", 4.6f),
                "quest_board" => ("res://assets/models/props/quest_poster_1.glb", 2.3f),
                "well" => ("res://assets/models/buildings/well.glb", 2.2f),
                "tower" => ("res://assets/models/buildings/tower.glb", 7.2f),
                "mill" => ("res://assets/models/buildings/mill.glb", 6.4f),
                _ => ("res://assets/models/buildings/house_1.glb", 4.4f),
            };

            var norm = glb != null ? GlbHelper.InstantiateNormalized(glb, targetH) : null;
            Node3D node = norm?.Wrapper ?? BuildFallbackBuilding(b);
            node.Name = $"Bldg_{b.Id}";
            float y = (float)shoreline.GetIslandTerrainHeight("felingard", b.X, b.Z);
            node.Position = new Vector3((float)b.X, y, (float)b.Z);

            if (!string.IsNullOrEmpty(b.Name))
            {
                var sign = new Label3D
                {
                    Text = b.Name,
                    Position = new Vector3(0f, targetH + 0.65f, 0f),
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    FontSize = 42,
                    Modulate = Color.FromHtml("#fef08a"),
                    OutlineSize = 8,
                };
                node.AddChild(sign);
            }

            _overworldRoot.AddChild(node);
        }

        foreach (var portal in db.Overworld.DungeonPortals)
        {
            float y = (float)shoreline.GetIslandTerrainHeight("felingard", portal.X, portal.Z);
            _overworldRoot.AddChild(BuildPortalNode(portal.Id, portal.ShortLabel, (float)portal.X, y, (float)portal.Z, portal.RequiresRunicKey));
        }

        int propCount = 0;
        foreach (var prop in db.Overworld.Props)
        {
            if (propCount++ > 180) break;
            float y = (float)shoreline.GetIslandTerrainHeight("felingard", prop.X, prop.Z);
            _overworldRoot.AddChild(BuildPropNode(prop, y));
        }
    }

    private void BuildNewIslandProps(GameDatabase db, ShorelineNavigation shoreline)
    {
        foreach (var kv in db.IslandsFile.NewIslands)
        {
            string islandId = kv.Key;
            int c = 0;
            foreach (var prop in kv.Value.Props)
            {
                if (c++ > 45) break;
                float y = (float)shoreline.GetIslandTerrainHeight(islandId, prop.X, prop.Z);
                _overworldRoot.AddChild(BuildPropNode(prop, y));
            }
            if (kv.Value.DungeonPortals != null)
            {
                foreach (var portal in kv.Value.DungeonPortals)
                {
                    float y = (float)shoreline.GetIslandTerrainHeight(islandId, portal.X, portal.Z);
                    _overworldRoot.AddChild(BuildPortalNode(portal.Id, portal.ShortLabel, (float)portal.X, y, (float)portal.Z, portal.RequiresRunicKey));
                }
            }
        }
    }

    private static Node3D BuildPropNode(WorldPropDef prop, float terrainY)
    {
        var root = new Node3D { Position = new Vector3((float)prop.X, terrainY, (float)prop.Z) };
        float s = (float)System.Math.Clamp(prop.Scale, 0.5, 2.2);

        if (prop.Kind.Contains("cactus"))
        {
            var glb = GlbHelper.InstantiateNormalized("res://assets/models/nature/cactus.glb", 2.2f * s);
            if (glb != null) { root.AddChild(glb.Wrapper); return root; }
        }
        else if (prop.Kind.Contains("bush"))
        {
            var glb = GlbHelper.InstantiateNormalized("res://assets/models/nature/bush.glb", 1.1f * s);
            if (glb != null) { root.AddChild(glb.Wrapper); return root; }
        }

        if (prop.Kind.Contains("tree") || prop.Kind.Contains("pine") || prop.Kind.Contains("palm"))
        {
            var trunk = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.16f * s, BottomRadius = 0.24f * s, Height = 1.6f * s },
                Position = new Vector3(0, 0.8f * s, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#6b4628"), Roughness = 0.9f },
            };
            Mesh canopyMesh = prop.Kind.Contains("pine")
                ? new CylinderMesh { TopRadius = 0.05f, BottomRadius = 1.15f * s, Height = 2.4f * s }
                : new SphereMesh { Radius = 1.1f * s, Height = 1.9f * s };
            var canopy = new MeshInstance3D
            {
                Mesh = canopyMesh,
                Position = new Vector3(0, 2.15f * s, 0),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = prop.Kind.Contains("pine") ? Color.FromHtml("#2b6e4b")
                        : prop.Kind.Contains("palm") ? Color.FromHtml("#59b847")
                        : Color.FromHtml("#3d9444"),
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
                Mesh = new SphereMesh { Radius = 0.65f * s, Height = 0.95f * s },
                Position = new Vector3(0, 0.35f * s, 0),
                Scale = new Vector3(1.1f, 0.72f, 0.95f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#7f848c"), Roughness = 0.92f },
            };
            root.AddChild(rock);
        }
        return root;
    }

    private static Node3D BuildFallbackBuilding(BuildingDef b)
    {
        var root = new Node3D();
        if (b.Kind == "quest_board")
        {
            var post = new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(1.8f, 1.3f, 0.18f) },
                Position = new Vector3(0, 1.45f, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#8a5a32"), Roughness = 0.85f },
            };
            var legL = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.09f, BottomRadius = 0.11f, Height = 1.4f },
                Position = new Vector3(-0.7f, 0.7f, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#5c3a1e") },
            };
            var legR = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.09f, BottomRadius = 0.11f, Height = 1.4f },
                Position = new Vector3(0.7f, 0.7f, 0),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#5c3a1e") },
            };
            root.AddChild(post); root.AddChild(legL); root.AddChild(legR);
            return root;
        }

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

    private static Node3D BuildPortalNode(string id, string label, float x, float y, float z, bool sealedGate)
    {
        var root = new Node3D { Name = $"Portal_{id}", Position = new Vector3(x, y, z) };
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

        if (!string.IsNullOrEmpty(label))
        {
            var sign = new Label3D
            {
                Text = label,
                Position = new Vector3(0f, 3.3f, 0f),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FontSize = 38,
                Modulate = sealedGate ? Color.FromHtml("#fdba74") : Color.FromHtml("#7dd3fc"),
                OutlineSize = 8,
            };
            root.AddChild(sign);
        }
        return root;
    }

    private void BuildQuestBeacon()
    {
        _questBeacon = new MeshInstance3D
        {
            Name = "QuestBeacon",
            Mesh = new CylinderMesh { TopRadius = 0.14f, BottomRadius = 0.35f, Height = 8.0f },
            Visible = false,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.85f, 0.25f, 0.35f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#ffd166"),
                EmissionEnergyMultiplier = 1.6f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            },
        };
        AddChild(_questBeacon);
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

        if (state.QuestMarker != null && state.QuestMarker.ZoneId == state.ZoneId)
        {
            _questBeacon.Visible = true;
            _questBeacon.Position = new Vector3((float)state.QuestMarker.X, 4.0f, (float)state.QuestMarker.Z);
        }
        else
        {
            _questBeacon.Visible = false;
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

        foreach (var ch in state.Chests)
        {
            string chestGlb = ch.Tier == "gold"
                ? "res://assets/models/dungeon/chest_gold.glb"
                : "res://assets/models/dungeon/chest_closed.glb";
            var norm = GlbHelper.InstantiateNormalized(chestGlb, 0.95f);
            Node3D node;
            if (norm != null)
            {
                node = norm.Wrapper;
                node.Position = new Vector3((float)ch.X, 0f, (float)ch.Z);
            }
            else
            {
                Color col = ch.Tier == "gold" ? Color.FromHtml("#f4c430")
                    : ch.Tier == "iron" ? Color.FromHtml("#94a3b8")
                    : Color.FromHtml("#9c6b3b");
                node = new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(0.95f, 0.72f, 0.72f) },
                    Position = new Vector3((float)ch.X, 0.36f, (float)ch.Z),
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = col, Metallic = ch.Tier == "gold" ? 0.65f : 0.2f, Roughness = 0.45f },
                };
            }
            _dynamicPropsRoot.AddChild(node);
            _chestNodes[ch.Id] = node;
        }

        foreach (var cr in state.HealingCrystals)
        {
            var norm = GlbHelper.InstantiateNormalized("res://assets/models/dungeon/crystal.glb", 1.65f);
            Node3D node;
            if (norm != null)
            {
                node = norm.Wrapper;
                node.Position = new Vector3((float)cr.X, 0f, (float)cr.Z);
            }
            else
            {
                node = new MeshInstance3D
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
            }
            _dynamicPropsRoot.AddChild(node);
            _crystalNodes[cr.Id] = node;
        }
    }

    private void BuildDungeonGeometry(DungeonDef dDef, double pillarRadius)
    {
        double minX = -20, maxX = 20, minZ = -26, maxZ = 26;
        if (dDef.Walls.Count > 0)
        {
            minX = dDef.Walls.Min(w => w.MinX);
            maxX = dDef.Walls.Max(w => w.MaxX);
            minZ = dDef.Walls.Min(w => w.MinZ);
            maxZ = dDef.Walls.Max(w => w.MaxZ);
        }

        float floorW = (float)(maxX - minX + 10.0);
        float floorD = (float)(maxZ - minZ + 10.0);
        var floor = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(floorW, floorD) },
            Position = new Vector3((float)((minX + maxX) * 0.5), 0f, (float)((minZ + maxZ) * 0.5)),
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
            if (lightCount++ >= 10) break;
            var omni = new OmniLight3D
            {
                Position = new Vector3((float)t.X, 2.5f, (float)t.Z),
                LightColor = Color.FromHtml("#ff9b42"),
                LightEnergy = 3.2f,
                OmniRange = 16f,
            };
            _dungeonRoot.AddChild(omni);
        }

        _dungeonRoot.AddChild(BuildPortalNode(dDef.ExitPortal.Id, "Sortie", (float)dDef.ExitPortal.X, 0f, (float)dDef.ExitPortal.Z, false));
    }
}
