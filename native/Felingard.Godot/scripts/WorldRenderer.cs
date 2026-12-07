using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Renders the entire 3D world with 100% visual parity to src/render/worldRenderer.ts:
/// - Coastal-aware animated ocean shader with shallow turquoise gradients & foam rings
/// - PBR multi-biome splatted terrain for Félingard + 7 islands (grass/forest/snow/path + biome tints)
/// - Miaou-bourg buildings (inn, forge, houses, quest board with 5 3D posters & '!' beacon)
/// - 16 wrought-iron night lampposts, bonfires, Desert Oasis, Volcanic Caldera, wrecked Pirate Ship
/// - 3 real 3D NPCs, 6 real Dungeon Portals with swirling runic seals, ALL nature GLB props,
///   360 instanced grass tufts, 72 drifting wind petals
/// - Textured Dungeons with cutaway south walls, pillars, flickering torches, exit arch,
///   chests, healing crystals, and Ghost Cave Gothic Throne + 8 cheeses!
/// </summary>
public partial class WorldRenderer : Node3D
{
    private GameDatabase _db = null!;
    private ShorelineNavigation _shoreline = null!;

    private Node3D _overworldRoot = null!;
    private Node3D _dungeonRoot = null!;
    private string _activeZoneId = "";

    // Dynamic world materials & animated elements
    private ShaderMaterial? _oceanMat;
    private readonly List<ShaderMaterial> _terrainMaterials = new();
    private readonly List<ShaderMaterial> _grassMaterials = new();
    private readonly List<ShaderMaterial> _portalMaterials = new();
    private readonly List<(Node3D Node, float BaseY, float Phase)> _bobbingBeacons = new();
    private readonly List<(Node3D Root, string NpcId, Vector3 Pos)> _npcVisuals = new();
    private readonly List<(OmniLight3D Light, MeshInstance3D Bulb, float BaseEnergy)> _overworldLamps = new();
    private readonly List<(MeshInstance3D Flame, OmniLight3D? Light, float Phase, float BaseEnergy)> _animatedFlames = new();
    private readonly List<(Node3D Barrier, bool RequiresKey)> _portalBarriers = new();

    // Drifting wind petals
    private MultiMeshInstance3D? _petalsMesh;
    private MultiMesh? _petalsMm;
    private const int PetalCount = 72;
    private readonly Vector3[] _petalPos = new Vector3[PetalCount];
    private readonly float[] _petalPhase = new float[PetalCount];

    // Dynamic chests & crystals
    private readonly Dictionary<string, ChestVisual> _chests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CrystalVisual> _crystals = new(StringComparer.Ordinal);

    private float _time;

    private sealed class ChestVisual
    {
        public required Node3D Container { get; init; }
        public required Node3D ClosedNode { get; init; }
        public required Node3D OpenNode { get; init; }
        public MeshInstance3D? LockRing { get; init; }
        public OmniLight3D? GlowLight { get; init; }
        public MeshInstance3D? LightShaft { get; init; }
        public StandardMaterial3D? LightShaftMat { get; init; }
        public float BaseY { get; init; }
        public float BaseGlowEnergy { get; init; }
        public float Phase { get; init; }
        public bool WasOpened { get; set; }
        public bool HasSwappedToOpen { get; set; }
        public float OpenAnimTimer { get; set; }
    }

    private sealed class CrystalVisual
    {
        public required Node3D Wrapper { get; init; }
        public required List<MeshInstance3D> Meshes { get; init; }
        public OmniLight3D? Light { get; init; }
        public bool WasUsed { get; set; }
    }

    private static readonly (float X, float Z)[] OverworldLampCoords =
    {
        (2.4f, 21.0f), (-4.4f, 23.2f), (5.6f, 23.2f), (2.8f, 31.2f),
        (0.3f, 5.0f), (4.8f, -19.0f), (8.2f, -36.0f), (17.0f, 17.0f),
        (27.0f, 9.0f), (-18.0f, 10.0f), (-32.0f, -10.0f), (86.0f, 48.0f),
        (68.0f, -84.0f), (-79.0f, 58.0f), (-111.0f, -74.0f), (18.0f, -107.0f),
    };

    private static readonly Dictionary<string, (Color Tint, float Strength)> IslandTints = new()
    {
        ["felingard"] = (Colors.White, 0.0f),
        ["tropical"] = (Color.FromHtml("#c8b57c"), 0.42f),
        ["mountain"] = (Color.FromHtml("#b2ccd8"), 0.45f),
        ["mystic"] = (Color.FromHtml("#9aa694"), 0.48f),
        ["wild"] = (Color.FromHtml("#82aa68"), 0.36f),
        ["archipelago"] = (Color.FromHtml("#93bd83"), 0.35f),
        ["desert"] = (Color.FromHtml("#e6c16e"), 0.65f),
        ["volcanic"] = (Color.FromHtml("#523b3f"), 0.72f),
    };

    private static readonly Dictionary<string, (string PortalA, string PortalB, string FloorTex, string TorchHex)> DungeonVisualThemes = new()
    {
        ["ghost_cave"] = ("#66d9ff", "#9b66ff", "dungeon_ghost", "#ff9638"),
        ["corsair_cove"] = ("#2dd4bf", "#0ea5e9", "dungeon_ghost", "#ffb84d"),
        ["sunken_sanctum"] = ("#4ade80", "#14b8a6", "dungeon_ghost", "#68f59d"),
        ["sphinx_tomb"] = ("#f59e0b", "#fbbf24", "dungeon_dragon", "#ffbe55"),
        ["frost_forge"] = ("#38bdf8", "#818cf8", "dungeon_ghost", "#7dd3fc"),
        ["dragon_lair"] = ("#ff6224", "#dc2626", "dungeon_dragon", "#ff6629"),
    };

    public void Initialize(GameDatabase db, ShorelineNavigation shoreline)
    {
        _db = db;
        _shoreline = shoreline;

        _overworldRoot = new Node3D { Name = "OverworldRoot" };
        AddChild(_overworldRoot);

        _dungeonRoot = new Node3D { Name = "DungeonRoot" };
        AddChild(_dungeonRoot);

        BuildOverworld();
    }

    public void SyncZone(GameState state, GameDatabase db, WeatherController weather, ShipRenderer shipRenderer, float dt)
    {
        _time += dt;

        if (_activeZoneId != state.ZoneId)
        {
            _activeZoneId = state.ZoneId;
            bool isOverworld = state.ZoneId == "overworld";
            _overworldRoot.Visible = isOverworld;
            _dungeonRoot.Visible = !isOverworld;
            if (!isOverworld)
                RebuildDungeon(state.ZoneId);
        }

        // Update animated crystalline ocean uniforms from WeatherController + live galleon hull & trajectory wake state
        if (_oceanMat != null && _overworldRoot.Visible)
        {
            var s = state.Ship;
            // True physics-driven wake intensity: 0 when stationary, rises smoothly with speed
            float wakeState = Mathf.Clamp((float)s.WakeIntensity, 0f, 1f);
            _oceanMat.SetShaderParameter("u_time", _time);
            _oceanMat.SetShaderParameter("u_wave_amp", weather.WaveAmplitude);
            _oceanMat.SetShaderParameter("u_shallow_color", weather.WaterShallow);
            _oceanMat.SetShaderParameter("u_mid_color", weather.WaterMid);
            _oceanMat.SetShaderParameter("u_deep_color", weather.WaterDeep);
            _oceanMat.SetShaderParameter("u_foam_color", weather.WaterFoam);
            _oceanMat.SetShaderParameter("u_sky_reflect_color", weather.SkyHorizonColor);
            _oceanMat.SetShaderParameter("u_sun_color", weather.SunColor);
            _oceanMat.SetShaderParameter("u_sun_dir", weather.SunDirection);
            _oceanMat.SetShaderParameter("u_ship_state", new Vector4((float)s.X, (float)s.Z, (float)s.Angle, wakeState));
            _oceanMat.SetShaderParameter("u_ship_vel", new Vector2((float)s.Vx, (float)s.Vz));
            _oceanMat.SetShaderParameter("u_wake_node_count", shipRenderer.ActiveWakeNodeCount);
            _oceanMat.SetShaderParameter("u_wake_nodes", shipRenderer.ShaderWakeArray);
        }

        // Update progressive rain ground wetness on all island terrain meshes
        if (_overworldRoot.Visible)
        {
            foreach (var tm in _terrainMaterials)
                tm.SetShaderParameter("u_wetness", weather.Wetness);

            Vector3 heroPos = new((float)state.Player.X, (float)state.Player.ElevationY, (float)state.Player.Z);
            float windStr = 0.16f + weather.WindIntensity * 0.34f;
            float windSpd = 1.65f + weather.WindIntensity * 1.45f;
            foreach (var gm in _grassMaterials)
            {
                gm.SetShaderParameter("u_wind_dir", weather.WindDir);
                gm.SetShaderParameter("u_wind_strength", windStr);
                gm.SetShaderParameter("u_wind_speed", windSpd);
                gm.SetShaderParameter("u_wetness", weather.Wetness);
                gm.SetShaderParameter("u_hero_pos", heroPos);
            }
        }

        // Swirling runic portal seals
        foreach (var pm in _portalMaterials)
            pm.SetShaderParameter("u_time", _time);

        // Sealed portal barriers visibility
        foreach (var (barrier, reqKey) in _portalBarriers)
        {
            if (GodotObject.IsInstanceValid(barrier))
                barrier.Visible = reqKey && !state.Player.HasRunicKey;
        }

        // Bobbing quest beacons
        foreach (var (node, baseY, phase) in _bobbingBeacons)
        {
            if (!GodotObject.IsInstanceValid(node)) continue;
            Vector3 p = node.Position;
            p.Y = baseY + Mathf.Sin(_time * 3.1f + phase) * 0.22f;
            node.Position = p;
            node.Rotation = new Vector3(0f, _time * 1.6f + phase, 0f);
        }

        // NPC subtle breathing & turning softly toward nearby player
        Vector3 playerPos = new((float)state.Player.X, (float)state.Player.ElevationY, (float)state.Player.Z);
        foreach (var (npcRoot, _, npcPos) in _npcVisuals)
        {
            if (!GodotObject.IsInstanceValid(npcRoot)) continue;
            float breath = 1f + Mathf.Sin(_time * 2.2f + npcPos.X) * 0.018f;
            npcRoot.Scale = new Vector3(1f, breath, 1f);
            float distSq = npcPos.DistanceSquaredTo(playerPos);
            if (distSq < 64f && distSq > 0.25f)
            {
                float targetYaw = Mathf.Atan2(playerPos.X - npcPos.X, playerPos.Z - npcPos.Z);
                npcRoot.Rotation = new Vector3(0f, Mathf.LerpAngle(npcRoot.Rotation.Y, targetYaw, dt * 3.5f), 0f);
            }
        }

        // Overworld lampposts glow warmly at dusk/night/fog/storm
        float lampFactor = weather.LanternBoost;
        foreach (var (light, bulb, baseEnergy) in _overworldLamps)
        {
            if (!GodotObject.IsInstanceValid(light)) continue;
            float flicker = 0.94f + 0.06f * Mathf.Sin(_time * 7.5f + light.Position.X * 1.7f);
            light.Visible = lampFactor > 0.08f;
            light.LightEnergy = baseEnergy * lampFactor * flicker;
            if (bulb.MaterialOverride is StandardMaterial3D bm)
                bm.EmissionEnergyMultiplier = 0.6f + lampFactor * 2.8f;
        }

        // Flickering bonfire & dungeon torch flames
        foreach (var (flame, light, phase, baseEnergy) in _animatedFlames)
        {
            if (!GodotObject.IsInstanceValid(flame)) continue;
            float pulse = 0.85f + 0.18f * Mathf.Sin(_time * 11.0f + phase) + 0.09f * Mathf.Cos(_time * 17.3f + phase * 1.9f);
            flame.Scale = new Vector3(0.92f + 0.1f * pulse, pulse * 1.15f, 0.92f + 0.1f * pulse);
            if (light != null && GodotObject.IsInstanceValid(light))
                light.LightEnergy = baseEnergy * pulse;
        }

        // Drifting wind petals in overworld
        if (_petalsMesh != null && _petalsMm != null && _overworldRoot.Visible)
        {
            Vector2 wd = weather.WindDir * (1.2f + weather.WindIntensity * 1.8f);
            for (int i = 0; i < PetalCount; i++)
            {
                Vector3 p = _petalPos[i];
                float ph = _petalPhase[i];
                p.X += (wd.X + Mathf.Sin(_time * 1.1f + ph) * 0.4f) * dt;
                p.Z += (wd.Y + Mathf.Cos(_time * 0.9f + ph) * 0.4f) * dt;
                p.Y = 0.65f + Mathf.Abs(Mathf.Sin(_time * 0.85f + ph)) * 3.4f;
                if (p.X > 48f) p.X = -48f;
                if (p.X < -48f) p.X = 48f;
                if (p.Z > 48f) p.Z = -48f;
                if (p.Z < -48f) p.Z = 48f;
                _petalPos[i] = p;
                Basis rot = Basis.FromEuler(new Vector3(_time * 1.4f + ph, _time * 1.9f + ph, _time * 0.9f));
                _petalsMm.SetInstanceTransform(i, new Transform3D(rot, p));
            }
        }

        SyncChestsAndCrystals(state, dt);
    }

    private void SyncChestsAndCrystals(GameState state, float dt)
    {
        foreach (var ch in state.Chests)
        {
            if (!_chests.TryGetValue(ch.Id, out var vis)) continue;
            if (!GodotObject.IsInstanceValid(vis.ClosedNode) || !GodotObject.IsInstanceValid(vis.Container)) continue;

            if (ch.Opened != vis.WasOpened)
            {
                vis.WasOpened = ch.Opened;
                if (ch.Opened)
                {
                    if (_time < 0.25f)
                    {
                        // Restoring already-opened chest from save/zone load: skip fanfare animation
                        vis.ClosedNode.Visible = false;
                        vis.OpenNode.Visible = true;
                        vis.HasSwappedToOpen = true;
                        vis.OpenAnimTimer = 0f;
                        if (vis.GlowLight != null && GodotObject.IsInstanceValid(vis.GlowLight))
                            vis.GlowLight.Visible = false;
                        if (vis.LightShaft != null && GodotObject.IsInstanceValid(vis.LightShaft))
                            vis.LightShaft.Visible = false;
                    }
                    else
                    {
                        // Trigger 0.68s rattle -> pop-open bounce -> golden light shaft animation
                        vis.OpenAnimTimer = 0.0001f;
                        vis.HasSwappedToOpen = false;
                    }
                }
                else
                {
                    vis.ClosedNode.Visible = true;
                    vis.ClosedNode.Scale = Vector3.One;
                    vis.ClosedNode.Rotation = Vector3.Zero;
                    vis.OpenNode.Visible = false;
                    vis.OpenNode.Scale = Vector3.One;
                    vis.HasSwappedToOpen = false;
                    vis.OpenAnimTimer = 0f;
                    Vector3 cp = vis.Container.Position;
                    cp.Y = vis.BaseY;
                    vis.Container.Position = cp;
                    if (vis.GlowLight != null && GodotObject.IsInstanceValid(vis.GlowLight))
                    {
                        vis.GlowLight.Visible = true;
                        vis.GlowLight.LightEnergy = vis.BaseGlowEnergy;
                    }
                    if (vis.LightShaft != null && GodotObject.IsInstanceValid(vis.LightShaft))
                        vis.LightShaft.Visible = false;
                }
            }

            if (vis.OpenAnimTimer > 0f)
            {
                vis.OpenAnimTimer += dt;
                float t = vis.OpenAnimTimer;
                const float rattleEnd = 0.16f;
                const float totalDur = 0.68f;

                if (t < rattleEnd)
                {
                    // Phase 1: anticipation rattle + squash before lid bursts open
                    float p = t / rattleEnd;
                    vis.ClosedNode.Rotation = new Vector3(0f, 0f, Mathf.Sin(t * 95f) * 0.14f);
                    vis.ClosedNode.Scale = new Vector3(1f + 0.12f * p, 1f - 0.15f * p, 1f + 0.12f * p);
                    if (vis.GlowLight != null && GodotObject.IsInstanceValid(vis.GlowLight))
                    {
                        vis.GlowLight.Visible = true;
                        vis.GlowLight.LightEnergy = vis.BaseGlowEnergy + p * 2.4f;
                    }
                }
                else if (t < totalDur)
                {
                    // Phase 2: swap to open chest, elastic pop-open bounce + golden light pillar
                    if (!vis.HasSwappedToOpen)
                    {
                        vis.HasSwappedToOpen = true;
                        vis.ClosedNode.Visible = false;
                        vis.ClosedNode.Rotation = Vector3.Zero;
                        vis.ClosedNode.Scale = Vector3.One;
                        vis.OpenNode.Visible = true;
                        if (vis.LightShaft != null && GodotObject.IsInstanceValid(vis.LightShaft))
                            vis.LightShaft.Visible = true;
                    }

                    float u = (t - rattleEnd) / (totalDur - rattleEnd);
                    float hop = Mathf.Sin(u * Mathf.Pi) * 0.28f;
                    Vector3 cp = vis.Container.Position;
                    cp.Y = vis.BaseY + hop;
                    vis.Container.Position = cp;

                    float bounce = 1f + Mathf.Sin(u * Mathf.Pi * 2.4f) * Mathf.Exp(-u * 4.2f) * 0.30f;
                    float stretchY = 1f + Mathf.Sin(u * Mathf.Pi * 2.0f) * Mathf.Exp(-u * 3.8f) * 0.34f;
                    vis.OpenNode.Scale = new Vector3(bounce, stretchY, bounce);

                    if (vis.GlowLight != null && GodotObject.IsInstanceValid(vis.GlowLight))
                    {
                        vis.GlowLight.Visible = true;
                        vis.GlowLight.LightEnergy = Mathf.Max(0f, 4.2f * (1f - u) * (1f - u));
                    }

                    if (vis.LightShaft != null && GodotObject.IsInstanceValid(vis.LightShaft))
                    {
                        float beamRadius = 0.65f + u * 0.95f;
                        float beamHeight = 0.45f + Mathf.Sin(Mathf.Min(1f, u * 1.4f) * Mathf.Pi * 0.5f) * 1.15f;
                        vis.LightShaft.Scale = new Vector3(beamRadius, beamHeight, beamRadius);
                        if (vis.LightShaftMat != null)
                        {
                            float alpha = Mathf.Clamp((1f - u) * 0.72f, 0f, 0.72f);
                            vis.LightShaftMat.AlbedoColor = new Color(1.0f, 0.88f, 0.42f, alpha);
                            vis.LightShaftMat.EmissionEnergyMultiplier = 2.6f * (1f - u);
                        }
                    }
                }
                else
                {
                    // Settle cleanly in opened state
                    vis.OpenAnimTimer = 0f;
                    vis.OpenNode.Scale = Vector3.One;
                    Vector3 cp = vis.Container.Position;
                    cp.Y = vis.BaseY;
                    vis.Container.Position = cp;
                    if (vis.GlowLight != null && GodotObject.IsInstanceValid(vis.GlowLight))
                        vis.GlowLight.Visible = false;
                    if (vis.LightShaft != null && GodotObject.IsInstanceValid(vis.LightShaft))
                        vis.LightShaft.Visible = false;
                }
            }
            else if (!ch.Opened)
            {
                // Subtle breathing shimmer on unopened chests
                float shimmer = 0.84f + 0.24f * Mathf.Sin(_time * 3.0f + vis.Phase);
                if (vis.GlowLight != null && GodotObject.IsInstanceValid(vis.GlowLight))
                {
                    vis.GlowLight.Visible = true;
                    vis.GlowLight.LightEnergy = vis.BaseGlowEnergy * shimmer;
                }
                float breatheY = 1f + 0.022f * Mathf.Sin(_time * 2.6f + vis.Phase);
                vis.ClosedNode.Scale = new Vector3(1f, breatheY, 1f);
            }

            if (vis.LockRing != null && GodotObject.IsInstanceValid(vis.LockRing))
            {
                bool showLock = ch.Locked && !ch.Opened;
                vis.LockRing.Visible = showLock;
                if (showLock)
                {
                    float ls = 1f + 0.06f * Mathf.Sin(_time * 4.2f + vis.Phase);
                    vis.LockRing.Scale = new Vector3(ls, 1f, ls);
                    vis.LockRing.Rotation = new Vector3(0f, _time * 1.1f, 0f);
                }
            }
        }

        foreach (var cr in state.HealingCrystals)
        {
            if (!_crystals.TryGetValue(cr.Id, out var vis)) continue;
            if (!GodotObject.IsInstanceValid(vis.Wrapper)) continue;

            if (!cr.Used)
            {
                Vector3 p = vis.Wrapper.Position;
                p.Y = 0.14f + Mathf.Sin(_time * 2.5f + p.X) * 0.12f;
                vis.Wrapper.Position = p;
                vis.Wrapper.Rotation = new Vector3(0f, _time * 0.7f, 0f);
            }

            if (cr.Used != vis.WasUsed)
            {
                vis.WasUsed = cr.Used;
                if (vis.Light != null && GodotObject.IsInstanceValid(vis.Light))
                {
                    vis.Light.Visible = true;
                    vis.Light.LightEnergy = cr.Used ? 0.28f : 1.8f;
                }
                if (cr.Used)
                {
                    // Preserve a crystalline translucent depleted emerald-quartz appearance instead of flat opaque grey
                    foreach (var m in vis.Meshes)
                    {
                        m.MaterialOverride = new StandardMaterial3D
                        {
                            AlbedoColor = new Color(0.24f, 0.72f, 0.58f, 0.54f),
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                            Roughness = 0.16f,
                            Metallic = 0.18f,
                            EmissionEnabled = true,
                            Emission = Color.FromHtml("#1f8a65"),
                            EmissionEnergyMultiplier = 0.22f,
                        };
                    }
                }
                else
                {
                    GlbHelper.ApplyTintAndEmission(
                        vis.Meshes,
                        Color.FromHtml("#3ef59c"),
                        0.22f,
                        Color.FromHtml("#3ef59c"),
                        1.25f);
                }
            }
        }
    }

    // =========================================================================
    // OVERWORLD CONSTRUCTION
    // =========================================================================

    private void BuildOverworld()
    {
        BuildCoastalOcean();

        // Main island Félingard + 7 archipelago islands with PBR multi-biome splatting
        foreach (string islandId in _db.IslandsFile.AllIslandIds)
            BuildIslandTerrainMesh(islandId);

        // Special Island Landmarks (Desert Oasis, Volcanic Lava Caldera, Tropical Pirate Ship Wreck)
        BuildSpecialIslandLandmarks();

        // Miaou-bourg buildings (real GLB + Quest Board with 5 pinned 3D posters)
        foreach (var b in _db.Overworld.Buildings)
            BuildBuilding(b);

        // 16 Overworld wrought-iron lampposts
        BuildOverworldLampposts();

        // 3 Real 3D NPCs
        foreach (var npc in _db.Overworld.Npcs)
            BuildNpc(npc);

        // Overworld Dungeon Portals (main island + archipelago islands)
        foreach (var portal in _db.Overworld.DungeonPortals)
            BuildOverworldPortal(portal);
        foreach (var isl in _db.IslandsFile.NewIslands.Values)
        {
            if (isl.DungeonPortals == null) continue;
            foreach (var portal in isl.DungeonPortals)
                BuildOverworldPortal(portal);
        }

        // Overworld Chests (main + archipelago)
        foreach (var ch in _db.Overworld.Chests)
            BuildChest(_overworldRoot, ch.Id, (float)ch.X, (float)ch.Z, ch.Tier, ch.LockedUntilBossDefeated != null);
        foreach (var isl in _db.IslandsFile.NewIslands.Values)
        {
            foreach (var ch in isl.Chests)
                BuildChest(_overworldRoot, ch.Id, (float)ch.X, (float)ch.Z, ch.Tier, ch.LockedUntilBossDefeated != null);
        }

        // ALL World Props (real GLBs!)
        foreach (var prop in _db.Overworld.Props)
            BuildProp(_overworldRoot, prop, "felingard");
        foreach (var isl in _db.IslandsFile.NewIslands.Values)
        {
            foreach (var prop in isl.Props)
                BuildProp(_overworldRoot, prop, isl.Id);
        }

        // 360 Instanced Grass Tufts & 72 Drifting Wind Petals
        BuildGrassTufts();
        BuildWindPetals();
    }

    private void BuildCoastalOcean()
    {
        const int segs = 112;
        const float halfSpan = 198f;
        float step = (halfSpan * 2f) / segs;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var verts = new Vector3[(segs + 1) * (segs + 1)];
        var cols = new Color[(segs + 1) * (segs + 1)];

        for (int iz = 0; iz <= segs; iz++)
        {
            float z = -halfSpan + iz * step;
            for (int ix = 0; ix <= segs; ix++)
            {
                float x = -halfSpan + ix * step;
                var sample = _shoreline.SampleShorelineField(x, z);
                // sample.SignedDistance > 0 in open water, <= 0 on land
                float waterDist = (float)sample.SignedDistance;

                float shallow = Mathf.Clamp(1.0f - (waterDist / 16.0f), 0f, 1f);
                float shore = waterDist < 4.5f
                    ? Mathf.Clamp(1.0f - Mathf.Max(0f, waterDist) / 4.5f, 0f, 1f)
                    : 0f;
                float calm = Mathf.Clamp(waterDist / 12.0f, 0.15f, 1.0f);

                int idx = iz * (segs + 1) + ix;
                verts[idx] = new Vector3(x, (float)ShorelineNavigation.WaterLevelY, z);
                cols[idx] = new Color(shallow, shore, calm, 1f);
            }
        }

        for (int iz = 0; iz < segs; iz++)
        {
            for (int ix = 0; ix < segs; ix++)
            {
                int i00 = iz * (segs + 1) + ix;
                int i10 = i00 + 1;
                int i01 = i00 + (segs + 1);
                int i11 = i01 + 1;

                st.SetNormal(Vector3.Up);
                st.SetColor(cols[i00]); st.AddVertex(verts[i00]);
                st.SetColor(cols[i10]); st.AddVertex(verts[i10]);
                st.SetColor(cols[i11]); st.AddVertex(verts[i11]);

                st.SetNormal(Vector3.Up);
                st.SetColor(cols[i00]); st.AddVertex(verts[i00]);
                st.SetColor(cols[i11]); st.AddVertex(verts[i11]);
                st.SetColor(cols[i01]); st.AddVertex(verts[i01]);
            }
        }

        var oceanMesh = st.Commit();
        var oceanShader = GlbHelper.LoadShader("res://shaders/ocean_water.gdshader");
        Material mat;
        if (oceanShader != null)
        {
            _oceanMat = new ShaderMaterial { Shader = oceanShader, RenderPriority = 2 };
            mat = _oceanMat;
        }
        else
        {
            mat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.08f, 0.48f, 0.66f, 0.72f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                Roughness = 0.14f,
            };
        }

        var mi = new MeshInstance3D
        {
            Name = "CrystallineOcean",
            Mesh = oceanMesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _overworldRoot.AddChild(mi);

        // Sculpted sandy seabed visible right through the crystalline transparent ocean!
        BuildSandySeabed();
    }

    private void BuildSandySeabed()
    {
        const int segs = 72;
        const float halfSpan = 198f;
        float step = (halfSpan * 2f) / segs;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var verts = new Vector3[(segs + 1) * (segs + 1)];
        var cols = new Color[(segs + 1) * (segs + 1)];

        for (int iz = 0; iz <= segs; iz++)
        {
            float z = -halfSpan + iz * step;
            for (int ix = 0; ix <= segs; ix++)
            {
                float x = -halfSpan + ix * step;
                float waterDist = Mathf.Max(0f, (float)_shoreline.SampleShorelineField(x, z).SignedDistance);
                float depth = Mathf.Clamp(0.55f + waterDist * 0.20f, 0.55f, 4.8f);
                float ripple = Mathf.Sin(x * 0.22f) * Mathf.Cos(z * 0.19f) * 0.16f;
                int idx = iz * (segs + 1) + ix;
                verts[idx] = new Vector3(x, (float)ShorelineNavigation.WaterLevelY - depth + ripple, z);

                float shallowT = Mathf.Clamp(1f - waterDist / 20f, 0f, 1f);
                cols[idx] = Color.FromHtml("#0d364a").Lerp(Color.FromHtml("#dfc993"), shallowT);
            }
        }

        for (int iz = 0; iz < segs; iz++)
        {
            for (int ix = 0; ix < segs; ix++)
            {
                int i00 = iz * (segs + 1) + ix;
                int i10 = i00 + 1;
                int i01 = i00 + (segs + 1);
                int i11 = i01 + 1;

                st.SetNormal(Vector3.Up);
                st.SetColor(cols[i00]); st.AddVertex(verts[i00]);
                st.SetColor(cols[i10]); st.AddVertex(verts[i10]);
                st.SetColor(cols[i11]); st.AddVertex(verts[i11]);

                st.SetNormal(Vector3.Up);
                st.SetColor(cols[i00]); st.AddVertex(verts[i00]);
                st.SetColor(cols[i11]); st.AddVertex(verts[i11]);
                st.SetColor(cols[i01]); st.AddVertex(verts[i01]);
            }
        }

        st.GenerateNormals();
        var sandAlbedo = LoadRealisticOrFallbackTex("sand", "albedo", "res://assets/textures/path_albedo.png");
        var sandNormal = LoadRealisticOrFallbackTex("sand", "normal", "res://assets/textures/path_normal.png");
        var seabedMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoTexture = sandAlbedo,
            NormalEnabled = sandNormal != null,
            NormalTexture = sandNormal,
            NormalScale = 0.7f,
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(0.14f, 0.14f, 0.14f),
            Roughness = 0.88f,
        };
        _overworldRoot.AddChild(new MeshInstance3D
        {
            Name = "SandySeabed",
            Mesh = st.Commit(),
            MaterialOverride = seabedMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    private static Texture2D? LoadRealisticOrFallbackTex(string webSlot, string mapType, string fallbackPath)
    {
        string webPath = $"res://assets/realistic_web/pbr/{webSlot}_{mapType}.jpg";
        var tex = GlbHelper.LoadTexture(webPath);
        if (tex != null) return tex;
        return GlbHelper.LoadTexture(fallbackPath);
    }

    private void BuildIslandTerrainMesh(string islandId)
    {
        var profile = _shoreline.GetProfile(islandId);
        float cx = (float)profile.CenterX;
        float cz = (float)profile.CenterZ;
        float maxR = (float)profile.BaseRadius + 9.5f;

        int radialSegs = islandId == "felingard" ? 76 : 44;
        int ringSegs = islandId == "felingard" ? 24 : 16;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var gridVerts = new Vector3[(ringSegs + 1) * (radialSegs + 1)];
        var gridCols = new Color[(ringSegs + 1) * (radialSegs + 1)];

        for (int r = 0; r <= ringSegs; r++)
        {
            float frac = (float)r / ringSegs;
            for (int a = 0; a <= radialSegs; a++)
            {
                float angle = ((float)a / radialSegs) * Mathf.Tau;
                double coastR = _shoreline.GetIslandCoastRadius(islandId, angle);
                float dist = frac * ((float)coastR + 7.5f);
                float wx = cx + Mathf.Cos(angle) * dist;
                float wz = cz + Mathf.Sin(angle) * dist;
                float wy = (float)_shoreline.GetIslandTerrainHeight(islandId, wx, wz);

                int idx = r * (radialSegs + 1) + a;
                gridVerts[idx] = new Vector3(wx, wy, wz);
                gridCols[idx] = ComputeBiomeWeights(islandId, wx, wz, cx, cz);
            }
        }

        for (int r = 0; r < ringSegs; r++)
        {
            for (int a = 0; a < radialSegs; a++)
            {
                int i00 = r * (radialSegs + 1) + a;
                int i10 = i00 + 1;
                int i01 = i00 + (radialSegs + 1);
                int i11 = i01 + 1;

                st.SetColor(gridCols[i00]); st.AddVertex(gridVerts[i00]);
                st.SetColor(gridCols[i01]); st.AddVertex(gridVerts[i01]);
                st.SetColor(gridCols[i11]); st.AddVertex(gridVerts[i11]);

                st.SetColor(gridCols[i00]); st.AddVertex(gridVerts[i00]);
                st.SetColor(gridCols[i11]); st.AddVertex(gridVerts[i11]);
                st.SetColor(gridCols[i10]); st.AddVertex(gridVerts[i10]);
            }
        }

        st.GenerateNormals();
        var mesh = st.Commit();

        var shader = GlbHelper.LoadShader("res://shaders/terrain_blended.gdshader");
        Material mat;
        if (shader != null)
        {
            var sm = new ShaderMaterial { Shader = shader };
            static void SetTexParam(ShaderMaterial mat, string param, Texture2D? tex)
            {
                if (tex != null) mat.SetShaderParameter(param, tex);
            }
            SetTexParam(sm, "tex_grass_albedo", LoadRealisticOrFallbackTex("grass", "albedo", "res://assets/textures/grass_albedo.png"));
            SetTexParam(sm, "tex_grass_normal", LoadRealisticOrFallbackTex("grass", "normal", "res://assets/textures/grass_normal.png"));
            SetTexParam(sm, "tex_forest_albedo", LoadRealisticOrFallbackTex("forest", "albedo", "res://assets/textures/forest_albedo.png"));
            SetTexParam(sm, "tex_forest_normal", LoadRealisticOrFallbackTex("forest", "normal", "res://assets/textures/forest_normal.png"));
            SetTexParam(sm, "tex_snow_albedo", LoadRealisticOrFallbackTex("snow", "albedo", "res://assets/textures/snow_albedo.png"));
            SetTexParam(sm, "tex_snow_normal", LoadRealisticOrFallbackTex("snow", "normal", "res://assets/textures/snow_normal.png"));
            SetTexParam(sm, "tex_path_albedo", LoadRealisticOrFallbackTex("path", "albedo", "res://assets/textures/path_albedo.png"));
            SetTexParam(sm, "tex_path_normal", LoadRealisticOrFallbackTex("path", "normal", "res://assets/textures/path_normal.png"));

            var (tintCol, tintStr) = IslandTints.TryGetValue(islandId, out var t) ? t : (Colors.White, 0f);
            sm.SetShaderParameter("island_tint", tintCol);
            sm.SetShaderParameter("tint_strength", tintStr);
            sm.SetShaderParameter("tile_size", islandId == "felingard" ? 7.2f : 6.4f);
            sm.SetShaderParameter("u_wetness", 0.0f);
            _terrainMaterials.Add(sm);
            mat = sm;
        }
        else
        {
            mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.88f };
        }

        var mi = new MeshInstance3D
        {
            Name = $"Terrain_{islandId}",
            Mesh = mesh,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _overworldRoot.AddChild(mi);
    }

    private Color ComputeBiomeWeights(string islandId, float wx, float wz, float cx, float cz)
    {
        if (islandId == "felingard")
        {
            float wGrass = 0.85f;
            float wForest = 0f;
            float wSnow = 0f;
            float wPath = 0f;

            // North Snow Peaks (z < -18)
            if (wz < -14f)
                wSnow = Mathf.Clamp((-14f - wz) / 14f, 0f, 1f);

            // West Mystic Forest (x < -10)
            if (wx < -8f && wz > -24f)
                wForest = Mathf.Clamp((-8f - wx) / 14f, 0f, 1f);

            // Miaou-bourg Village Plaza & Dirt Roads
            float distVillage = Mathf.Sqrt(wx * wx + (wz - 22f) * (wz - 22f));
            if (distVillage < 11.5f)
                wPath = Mathf.Max(wPath, Mathf.Clamp(1.0f - (distVillage - 5.5f) / 6.0f, 0f, 0.92f));

            float roadDist = MinDistanceToRoads(wx, wz);
            if (roadDist < 2.8f)
                wPath = Mathf.Max(wPath, Mathf.Clamp(1.0f - (roadDist - 1.15f) / 1.65f, 0f, 0.95f));

            wGrass = Mathf.Max(0.05f, 1.0f - Mathf.Max(wSnow, Mathf.Max(wForest, wPath)));
            float sum = wGrass + wForest + wSnow + wPath;
            return new Color(wGrass / sum, wForest / sum, wSnow / sum, wPath / sum);
        }

        // Archipelago island biome blend weights
        return islandId switch
        {
            "mountain" => new Color(0.10f, 0.12f, 0.78f, 0.0f),
            "mystic" => new Color(0.15f, 0.80f, 0.0f, 0.05f),
            "desert" => new Color(0.05f, 0.0f, 0.0f, 0.95f),
            "tropical" => new Color(0.55f, 0.15f, 0.0f, 0.30f),
            "volcanic" => new Color(0.05f, 0.25f, 0.0f, 0.70f),
            "wild" => new Color(0.45f, 0.50f, 0.0f, 0.05f),
            _ => new Color(0.68f, 0.22f, 0.0f, 0.10f),
        };
    }

    private float MinDistanceToRoads(float x, float z)
    {
        float best = 999f;
        foreach (var road in _db.OverworldFile.Roads)
        {
            for (int i = 0; i < road.Count - 1; i++)
            {
                float ax = (float)road[i].X;
                float az = (float)road[i].Z;
                float bx = (float)road[i + 1].X;
                float bz = (float)road[i + 1].Z;
                float dx = bx - ax;
                float dz = bz - az;
                float lenSq = dx * dx + dz * dz;
                float t = lenSq > 0.0001f ? Mathf.Clamp(((x - ax) * dx + (z - az) * dz) / lenSq, 0f, 1f) : 0f;
                float px = ax + dx * t;
                float pz = az + dz * t;
                float d = Mathf.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
                if (d < best) best = d;
            }
        }
        return best;
    }

    private void BuildSpecialIslandLandmarks()
    {
        // Desert Oasis turquoise pool
        if (_db.IslandsFile.NewIslands.TryGetValue("desert", out var desert))
        {
            float ox = (float)desert.CenterX + 4f;
            float oz = (float)desert.CenterZ + 2f;
            float oy = (float)_shoreline.GetIslandTerrainHeight("desert", ox, oz) + 0.06f;
            var pool = new MeshInstance3D
            {
                Name = "DesertOasis",
                Mesh = new CylinderMesh { TopRadius = 7.2f, BottomRadius = 7.4f, Height = 0.08f, RadialSegments = 28 },
                Position = new Vector3(ox, oy, oz),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Color.FromHtml("#22d3ee"),
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#0e7490"),
                    EmissionEnergyMultiplier = 0.45f,
                    Roughness = 0.15f,
                },
            };
            _overworldRoot.AddChild(pool);
        }

        // Volcanic Lava Caldera + glowing light
        if (_db.IslandsFile.NewIslands.TryGetValue("volcanic", out var volc))
        {
            float vx = (float)volc.CenterX;
            float vz = (float)volc.CenterZ - 4f;
            float vy = (float)_shoreline.GetIslandTerrainHeight("volcanic", vx, vz) + 0.08f;
            var lava = new MeshInstance3D
            {
                Name = "VolcanicCaldera",
                Mesh = new CylinderMesh { TopRadius = 8.5f, BottomRadius = 8.8f, Height = 0.12f, RadialSegments = 28 },
                Position = new Vector3(vx, vy, vz),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Color.FromHtml("#ff5a1f"),
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#ff4500"),
                    EmissionEnergyMultiplier = 2.1f,
                    Roughness = 0.35f,
                },
            };
            _overworldRoot.AddChild(lava);

            var lavaLight = new OmniLight3D
            {
                Position = new Vector3(vx, vy + 3.2f, vz),
                LightColor = Color.FromHtml("#ff6b2b"),
                LightEnergy = 2.8f,
                OmniRange = 22f,
            };
            _overworldRoot.AddChild(lavaLight);
        }

        // Wrecked Pirate Ship on Tropical Island
        if (_db.IslandsFile.NewIslands.TryGetValue("tropical", out var trop))
        {
            float px = (float)trop.CenterX + 16f;
            float pz = (float)trop.CenterZ + 12f;
            float py = (float)_shoreline.GetIslandTerrainHeight("tropical", px, pz) - 0.15f;
            var wreck = GlbHelper.InstantiateNormalized("res://assets/models/ships/pirate_ship.glb", 5.4f, yawOffsetDeg: -38f);
            if (wreck != null)
            {
                wreck.Wrapper.Position = new Vector3(px, py, pz);
                wreck.Wrapper.RotationDegrees = new Vector3(9f, -38f, -14f);
                _overworldRoot.AddChild(wreck.Wrapper);
            }
        }
    }

    private void BuildBuilding(BuildingDef b)
    {
        float y = GetOverworldGroundY((float)b.X, (float)b.Z);
        if (b.Kind == "quest_board")
        {
            BuildQuestBoard((float)b.X, y, (float)b.Z);
            return;
        }

        string path = b.Kind switch
        {
            "inn" => "res://assets/models/buildings/inn.glb",
            "forge" => "res://assets/models/buildings/forge.glb",
            _ => (b.Id.GetHashCode() & 1) == 0
                ? "res://assets/models/buildings/house_1.glb"
                : "res://assets/models/buildings/house_2.glb",
        };
        float height = b.Kind switch
        {
            "inn" => 6.2f,
            "forge" => 5.2f,
            _ => 4.8f,
        };
        float yawDeg = b.Kind switch
        {
            "inn" => Mathf.RadToDeg(0.18f),
            "forge" => Mathf.RadToDeg(-0.32f),
            _ => b.X < 0 ? Mathf.RadToDeg(0.35f) : Mathf.RadToDeg(-0.35f),
        };

        var glb = GlbHelper.InstantiateNormalized(path, height, yawOffsetDeg: yawDeg);
        if (glb != null)
        {
            glb.Wrapper.Name = $"Building_{b.Id}";
            glb.Wrapper.Position = new Vector3((float)b.X, y, (float)b.Z);
            if (b.Kind == "inn")
            {
                var warm = new OmniLight3D
                {
                    Position = new Vector3(0f, 2.2f, 2.5f),
                    LightColor = Color.FromHtml("#ffc66e"),
                    LightEnergy = 1.4f,
                    OmniRange = 9.5f,
                };
                glb.Wrapper.AddChild(warm);

                var innkeeper = GlbHelper.InstantiateNormalized("res://assets/models/characters/npc_innkeeper.glb", 2.25f, hardenVisibility: true);
                if (innkeeper != null)
                {
                    float ikX = (float)b.X - 2.35f;
                    float ikZ = (float)b.Z + 3.15f;
                    innkeeper.Wrapper.Position = new Vector3(ikX, GetOverworldGroundY(ikX, ikZ), ikZ);
                    if (innkeeper.AnimPlayer != null)
                    {
                        GlbHelper.PlayBestAnimation(innkeeper.AnimPlayer, "idle");
                        innkeeper.AnimPlayer.SpeedScale = 0.90f;
                    }
                    _overworldRoot.AddChild(innkeeper.Wrapper);
                    _npcVisuals.Add((innkeeper.Wrapper, "innkeeper", innkeeper.Wrapper.Position));
                }
            }
            else if (b.Kind == "forge")
            {
                var forgeGlow = new OmniLight3D
                {
                    Position = new Vector3(0f, 1.8f, 2.3f),
                    LightColor = Color.FromHtml("#ff7020"),
                    LightEnergy = 2.0f,
                    OmniRange = 10.5f,
                };
                glb.Wrapper.AddChild(forgeGlow);

                var blacksmith = GlbHelper.InstantiateNormalized("res://assets/models/characters/npc_forge.glb", 2.35f, hardenVisibility: true);
                if (blacksmith != null)
                {
                    float bsX = (float)b.X + 2.35f;
                    float bsZ = (float)b.Z + 3.05f;
                    blacksmith.Wrapper.Position = new Vector3(bsX, GetOverworldGroundY(bsX, bsZ), bsZ);
                    if (blacksmith.AnimPlayer != null)
                    {
                        GlbHelper.PlayBestAnimation(blacksmith.AnimPlayer, "idle");
                        blacksmith.AnimPlayer.SpeedScale = 0.95f;
                    }
                    _overworldRoot.AddChild(blacksmith.Wrapper);
                    _npcVisuals.Add((blacksmith.Wrapper, "forgeron_griffe", blacksmith.Wrapper.Position));
                }
            }
            _overworldRoot.AddChild(glb.Wrapper);
        }
    }

    private void BuildQuestBoard(float x, float y, float z)
    {
        var root = new Node3D { Name = "QuestBoard", Position = new Vector3(x, y, z) };

        var roofMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#6e3d24"), Roughness = 0.86f };
        var darkWood = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#472b18"), Roughness = 0.88f };
        var frameWood = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#5d3920"), Roughness = 0.84f };
        var corkMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#9e7246"), Roughness = 0.94f };
        var stoneMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#6b7078"), Roughness = 0.92f };
        var ironMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#2b2f38"), Roughness = 0.45f, Metallic = 0.78f };

        // Left & right carved posts with stone footings and diagonal braces
        for (int s = -1; s <= 1; s += 2)
        {
            root.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.36f, 0.24f, 0.36f) },
                Position = new Vector3(s * 1.28f, 0.12f, 0f),
                MaterialOverride = stoneMat,
            });
            root.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.22f, 2.75f, 0.22f) },
                Position = new Vector3(s * 1.28f, 1.48f, 0f),
                MaterialOverride = darkWood,
            });
            root.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.56f, 0.14f) },
                Position = new Vector3(s * 1.06f, 0.82f, 0f),
                RotationDegrees = new Vector3(0f, 0f, s * 36f),
                MaterialOverride = darkWood,
            });
        }

        // Recessed cork/plank backing board
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(2.34f, 1.42f, 0.12f) },
            Position = new Vector3(0f, 1.82f, 0f),
            MaterialOverride = corkMat,
        });

        // Molded wooden frame around the board (top, bottom, left, right rails)
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(2.58f, 0.14f, 0.19f) },
            Position = new Vector3(0f, 2.55f, 0f),
            MaterialOverride = frameWood,
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(2.58f, 0.14f, 0.19f) },
            Position = new Vector3(0f, 1.08f, 0f),
            MaterialOverride = frameWood,
        });
        for (int s = -1; s <= 1; s += 2)
        {
            root.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.12f, 1.56f, 0.19f) },
                Position = new Vector3(s * 1.18f, 1.82f, 0f),
                MaterialOverride = frameWood,
            });
        }

        // Double-pitched shingled roof + ridge cap beam
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(3.04f, 0.12f, 0.72f) },
            Position = new Vector3(0f, 2.86f, 0.28f),
            RotationDegrees = new Vector3(24f, 0f, 0f),
            MaterialOverride = roofMat,
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(3.04f, 0.12f, 0.72f) },
            Position = new Vector3(0f, 2.86f, -0.28f),
            RotationDegrees = new Vector3(-24f, 0f, 0f),
            MaterialOverride = roofMat,
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(3.12f, 0.14f, 0.16f) },
            Position = new Vector3(0f, 3.04f, 0f),
            MaterialOverride = darkWood,
        });

        // Hanging warm village lantern on right eave
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.24f, 0.05f) },
            Position = new Vector3(1.38f, 2.66f, 0.34f),
            MaterialOverride = ironMat,
        });
        var lanternBulb = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.18f, 0.24f, 0.18f) },
            Position = new Vector3(1.38f, 2.44f, 0.34f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#ffdf8c"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#ffaa38"),
                EmissionEnergyMultiplier = 1.9f,
                Roughness = 0.25f,
            },
        };
        root.AddChild(lanternBulb);

        // 5 flat, crisp parchment quest notices pinned with red wax seals & ink lines (no giant 3D books!)
        var inkMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#3b281c"), Roughness = 0.95f };
        var headerCrimsonMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#9b2c2c"), Roughness = 0.85f };
        var sealRedMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#c53030"), Roughness = 0.45f };
        var sealGoldMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#e2ad32"), Roughness = 0.35f, Metallic = 0.4f };

        (float px, float py, float rz, float w, float h, string paperHex, bool featured)[] notices =
        {
            (-0.76f, 2.08f,  5.5f, 0.44f, 0.54f, "#f4e5c3", false),
            (-0.04f, 2.04f, -2.5f, 0.52f, 0.62f, "#fbf1d6", true),
            ( 0.72f, 2.06f,  6.5f, 0.42f, 0.52f, "#eedcb4", false),
            (-0.46f, 1.46f, -5.0f, 0.46f, 0.48f, "#f2e2bc", false),
            ( 0.44f, 1.44f,  4.0f, 0.46f, 0.48f, "#f7e9c8", false),
        };

        foreach (var (px, py, rz, w, h, paperHex, featured) in notices)
        {
            var noteRoot = new Node3D
            {
                Position = new Vector3(px, py, 0.072f),
                RotationDegrees = new Vector3(0f, 0f, rz),
            };
            var paperMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml(paperHex),
                Roughness = 0.92f,
            };

            // Thin flat parchment sheet
            noteRoot.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(w, h, 0.014f) },
                MaterialOverride = paperMat,
            });

            // Header bar (crimson on featured bounty notice, ink on regular notices)
            noteRoot.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(w * 0.72f, 0.045f, 0.006f) },
                Position = new Vector3(0f, h * 0.28f, 0.009f),
                MaterialOverride = featured ? headerCrimsonMat : inkMat,
            });

            // 3 neat ink text lines
            for (int line = 0; line < 3; line++)
            {
                float lineW = w * (line == 2 ? 0.52f : 0.74f);
                float lineY = h * (0.10f - line * 0.14f);
                noteRoot.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(lineW, 0.022f, 0.005f) },
                    Position = new Vector3(-(w * 0.74f - lineW) * 0.5f, lineY, 0.009f),
                    MaterialOverride = inkMat,
                });
            }

            // Red wax seal / brass tack pinning top center (and bottom-right wax seal on featured bounty)
            noteRoot.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.032f },
                Position = new Vector3(0f, h * 0.42f, 0.014f),
                Scale = new Vector3(1f, 1f, 0.45f),
                MaterialOverride = featured ? sealGoldMat : sealRedMat,
            });
            if (featured)
            {
                noteRoot.AddChild(new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 0.042f },
                    Position = new Vector3(w * 0.24f, -h * 0.30f, 0.012f),
                    Scale = new Vector3(1f, 1f, 0.35f),
                    MaterialOverride = sealRedMat,
                });
            }

            root.AddChild(noteRoot);
        }

        // Floating golden '!' Quest Beacon
        var beacon = new Node3D { Position = new Vector3(0f, 3.75f, 0f) };
        var goldMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#ffe066"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#f5b027"),
            EmissionEnergyMultiplier = 1.6f,
            Roughness = 0.25f,
            Metallic = 0.5f,
        };
        beacon.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.24f, 0.72f, 0.24f) },
            Position = new Vector3(0f, 0.36f, 0f),
            MaterialOverride = goldMat,
        });
        beacon.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.16f },
            Position = new Vector3(0f, -0.18f, 0f),
            MaterialOverride = goldMat,
        });
        root.AddChild(beacon);
        _bobbingBeacons.Add((beacon, 3.75f, 0.2f));

        _overworldRoot.AddChild(root);
    }

    private void BuildOverworldLampposts()
    {
        var stoneMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#6b7280"), Roughness = 0.92f };
        var ironMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#262b33"), Roughness = 0.45f, Metallic = 0.75f };

        int idx = 0;
        foreach (var (lx, lz) in OverworldLampCoords)
        {
            float ly = GetOverworldGroundY(lx, lz);
            var root = new Node3D { Name = $"Lamppost_{idx++}", Position = new Vector3(lx, ly, lz) };

            root.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.24f, BottomRadius = 0.32f, Height = 0.42f, RadialSegments = 8 },
                Position = new Vector3(0f, 0.21f, 0f),
                MaterialOverride = stoneMat,
            });
            root.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.09f, Height = 2.95f, RadialSegments = 8 },
                Position = new Vector3(0f, 1.85f, 0f),
                MaterialOverride = ironMat,
            });
            root.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.62f, 0.07f, 0.07f) },
                Position = new Vector3(0.28f, 3.22f, 0f),
                MaterialOverride = ironMat,
            });

            var bulbMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#ffe49e"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#ffbe55"),
                EmissionEnergyMultiplier = 1.2f,
                Roughness = 0.2f,
            };
            var bulb = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.16f, RadialSegments = 10, Rings = 6 },
                Position = new Vector3(0.55f, 3.04f, 0f),
                MaterialOverride = bulbMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(bulb);

            var light = new OmniLight3D
            {
                Position = new Vector3(0.55f, 2.95f, 0f),
                LightColor = Color.FromHtml("#ffbe55"),
                LightEnergy = 0f,
                OmniRange = 11.5f,
                Visible = false,
            };
            root.AddChild(light);
            _overworldLamps.Add((light, bulb, 2.1f));

            _overworldRoot.AddChild(root);
        }
    }

    private void BuildNpc(NpcDef npc)
    {
        float y = GetOverworldGroundY((float)npc.X, (float)npc.Z);
        string path = npc.Id switch
        {
            "mayor_moustache" => "res://assets/models/characters/npc_mayor.glb",
            "forgeron_griffe" => "res://assets/models/characters/npc_forge.glb",
            "innkeeper" => "res://assets/models/characters/npc_innkeeper.glb",
            _ => "res://assets/models/characters/npc_mayor.glb",
        };
        float targetH = npc.Id == "mayor_moustache" ? 2.55f : 2.35f;

        var root = new Node3D { Name = $"Npc_{npc.Id}", Position = new Vector3((float)npc.X, y, (float)npc.Z) };
        var glb = GlbHelper.InstantiateNormalized(path, targetH, hardenVisibility: true);
        if (glb != null)
        {
            root.AddChild(glb.Wrapper);
            if (glb.AnimPlayer != null)
            {
                GlbHelper.PlayBestAnimation(glb.AnimPlayer, "idle");
                glb.AnimPlayer.SpeedScale = 0.92f;
            }
        }

        var nameTag = new Label3D
        {
            Text = npc.Name,
            Position = new Vector3(0f, targetH + 0.55f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 30,
            OutlineSize = 10,
            Modulate = Color.FromHtml("#fff3cf"),
            OutlineModulate = Color.FromHtml("#2b1e16"),
            PixelSize = 0.0085f,
            NoDepthTest = true,
        };
        root.AddChild(nameTag);

        _overworldRoot.AddChild(root);
        _npcVisuals.Add((root, npc.Id, root.Position));
    }

    private void BuildOverworldPortal(DungeonPortalDef portal)
    {
        float y = GetOverworldGroundY((float)portal.X, (float)portal.Z);
        bool isDragon = portal.TargetZoneId == "dragon_lair";
        float height = isDragon ? 6.2f : 5.4f;

        string theme = "ghost_cave";
        if (_db.DungeonsFile.Dungeons.TryGetValue(portal.TargetZoneId, out var d))
            theme = d.Theme;
        var visTheme = DungeonVisualThemes.TryGetValue(theme, out var vt) ? vt : DungeonVisualThemes["ghost_cave"];

        var root = new Node3D { Name = $"Portal_{portal.Id}", Position = new Vector3((float)portal.X, y, (float)portal.Z) };

        var arch = GlbHelper.InstantiateNormalized("res://assets/models/external/dungeon_portal_new.glb", height);
        if (arch != null)
            root.AddChild(arch.Wrapper);

        // Swirling runic seal inside portal arch
        var sealShader = GlbHelper.LoadShader("res://shaders/portal_seal.gdshader");
        if (sealShader != null)
        {
            var sm = new ShaderMaterial { Shader = sealShader };
            sm.SetShaderParameter("u_color_a", Color.FromHtml(visTheme.PortalA));
            sm.SetShaderParameter("u_color_b", Color.FromHtml(visTheme.PortalB));
            sm.SetShaderParameter("u_sealed", portal.RequiresRunicKey ? 0.8f : 0.0f);
            _portalMaterials.Add(sm);

            var quad = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(height * 0.48f, height * 0.62f) },
                Position = new Vector3(0f, height * 0.42f, 0.08f),
                MaterialOverride = sm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(quad);
        }

        // Portal light
        root.AddChild(new OmniLight3D
        {
            Position = new Vector3(0f, 2.2f, 0.8f),
            LightColor = Color.FromHtml(visTheme.PortalA),
            LightEnergy = 1.9f,
            OmniRange = 9.5f,
        });

        // Sealed cyan barrier ring
        if (portal.RequiresRunicKey)
        {
            var ring = new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 2.0f, OuterRadius = 2.25f, Rings = 28, RingSegments = 10 },
                Position = new Vector3(0f, 0.14f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Color.FromHtml("#38bdf8"),
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#38bdf8"),
                    EmissionEnergyMultiplier = 2.2f,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                },
            };
            root.AddChild(ring);
            _portalBarriers.Add((ring, true));
        }

        // Floating Level Badge
        string lvStr = portal.RecommendedLevel.HasValue ? $" • Niv. {portal.RecommendedLevel.Value}" : "";
        string sealStr = portal.RequiresRunicKey ? " [Clé Runique]" : "";
        root.AddChild(new Label3D
        {
            Text = $"{portal.ShortLabel}{lvStr}{sealStr}",
            Position = new Vector3(0f, height + 0.65f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 32,
            OutlineSize = 11,
            Modulate = Color.FromHtml("#ffe89c"),
            OutlineModulate = Color.FromHtml("#1e120a"),
            PixelSize = 0.009f,
            NoDepthTest = true,
        });

        _overworldRoot.AddChild(root);
    }

    private void BuildProp(Node3D parent, WorldPropDef prop, string islandId)
    {
        float wx = (float)prop.X;
        float wz = (float)prop.Z;
        float wy = (float)_shoreline.GetIslandTerrainHeight(islandId, wx, wz);
        float s = Mathf.Max(0.35f, (float)prop.Scale);
        uint hash = (uint)(prop.Id.GetHashCode() ^ (int)(wx * 13) ^ (int)(wz * 29));
        float randYaw = (hash % 360) * 1.0f;

        if (prop.Kind is "signpost" or "fence")
        {
            BuildProceduralWoodProp(parent, prop.Kind, wx, wy, wz, s, randYaw);
            return;
        }

        (string path, float baseH, bool castShadow) = prop.Kind switch
        {
            "oak_tree" => ((hash & 1) == 0 ? "res://assets/models/nature/oak_tree.glb" : "res://assets/models/nature/oak_tree_2.glb", 4.8f, true),
            "twisted_tree" => ("res://assets/models/nature/twisted_tree.glb", 5.0f, true),
            "snow_pine" => ("res://assets/models/nature/snow_pine.glb", 5.2f, true),
            "palm_tree" => ("res://assets/models/nature/palm_tree.glb", 5.5f, true),
            "swamp_willow" => ("res://assets/models/nature/swamp_willow.glb", 5.3f, true),
            "cactus" => ("res://assets/models/nature/cactus.glb", 2.6f, true),
            "rock" => ((hash & 1) == 0 ? "res://assets/models/nature/rock.glb" : "res://assets/models/nature/rock_moss.glb", 2.0f, true),
            "snow_rock" => ("res://assets/models/nature/snow_rock.glb", 2.2f, true),
            "bush" => ("res://assets/models/nature/bush.glb", 1.45f, true),
            "barrel" => ("res://assets/models/nature/barrel.glb", 1.35f, true),
            "flower_patch" => ($"res://assets/models/nature/flower_{(hash % 6) + 1}.glb", 0.85f, false),
            "mushroom" => ($"res://assets/models/nature/mushroom_{(hash % 5) + 1}.glb", 1.35f, false),
            "house_cat" => ("res://assets/models/buildings/house_2.glb", 4.8f, true),
            "well" => ("res://assets/models/buildings/well.glb", 2.9f, true),
            "market_stand" => ("res://assets/models/buildings/market_stand.glb", 3.1f, true),
            "mill" => ("res://assets/models/buildings/mill.glb", 6.8f, true),
            "bell_tower" => ("res://assets/models/buildings/bell_tower.glb", 7.6f, true),
            "gazebo" => ("res://assets/models/buildings/gazebo.glb", 4.5f, true),
            "tower" => ("res://assets/models/buildings/tower.glb", 8.6f, true),
            "bridge" => ("res://assets/models/buildings/bridge.glb", 1.2f, true),
            "bonfire" => ("res://assets/models/nature/bonfire.glb", 1.5f, true),
            _ => ("res://assets/models/nature/rock.glb", 1.8f, true),
        };

        var glb = GlbHelper.InstantiateNormalized(path, baseH * s, yawOffsetDeg: randYaw, castShadow: castShadow);
        if (glb == null) return;

        glb.Wrapper.Position = new Vector3(wx, wy, wz);
        parent.AddChild(glb.Wrapper);

        // Animated glowing flame & warm OmniLight on bonfires
        if (prop.Kind == "bonfire")
        {
            var flame = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.32f, Height = 0.82f, RadialSegments = 8 },
                Position = new Vector3(0f, 0.58f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Color.FromHtml("#ff9b26"),
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#ff6b1a"),
                    EmissionEnergyMultiplier = 2.6f,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            glb.Wrapper.AddChild(flame);

            var light = new OmniLight3D
            {
                Position = new Vector3(0f, 1.35f, 0f),
                LightColor = Color.FromHtml("#ff8c33"),
                LightEnergy = 2.4f,
                OmniRange = 11.5f,
            };
            glb.Wrapper.AddChild(light);
            _animatedFlames.Add((flame, light, wx + wz, 2.4f));
        }
    }

    private static void BuildProceduralWoodProp(Node3D parent, string kind, float x, float y, float z, float s, float yawDeg)
    {
        var root = new Node3D { Position = new Vector3(x, y, z), RotationDegrees = new Vector3(0f, yawDeg, 0f) };
        var wood = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#7a5031"), Roughness = 0.88f };

        if (kind == "signpost")
        {
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.16f, 1.65f, 0.16f) * s }, Position = new Vector3(0f, 0.82f * s, 0f), MaterialOverride = wood });
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.1f, 0.36f, 0.1f) * s }, Position = new Vector3(0.18f * s, 1.32f * s, 0.08f * s), MaterialOverride = wood });
        }
        else // fence
        {
            for (int i = -1; i <= 1; i++)
                root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.95f, 0.14f) * s }, Position = new Vector3(i * 0.9f * s, 0.47f * s, 0f), MaterialOverride = wood });
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(2.1f, 0.12f, 0.08f) * s }, Position = new Vector3(0f, 0.68f * s, 0f), MaterialOverride = wood });
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(2.1f, 0.12f, 0.08f) * s }, Position = new Vector3(0f, 0.34f * s, 0f), MaterialOverride = wood });
        }
        parent.AddChild(root);
    }

    private void BuildGrassTufts()
    {
        // 360 instanced upright grass tufts distributed across Félingard meadows with wind sway & hero parting shader
        var rng = new RandomNumberGenerator { Seed = 202604 };
        const int perVariant = 60;
        var windShader = GlbHelper.LoadShader("res://shaders/vegetation_wind.gdshader");

        for (int v = 1; v <= 6; v++)
        {
            var (mesh, scale, offset) = GlbHelper.ExtractFirstMeshNormalized($"res://assets/models/nature/grass_{v}.glb", 0.62f);
            if (mesh == null) continue;

            ShaderMaterial? grassMat = null;
            if (windShader != null)
            {
                grassMat = new ShaderMaterial { Shader = windShader };
                Color baseTint = new(0.28f + (v % 3) * 0.03f, 0.64f + (v % 2) * 0.04f, 0.27f, 1.0f);
                if (mesh.GetSurfaceCount() > 0 && mesh.SurfaceGetMaterial(0) is BaseMaterial3D origMat)
                {
                    if (origMat.AlbedoTexture != null)
                    {
                        grassMat.SetShaderParameter("u_albedo_tex", origMat.AlbedoTexture);
                        grassMat.SetShaderParameter("u_has_tex", true);
                        baseTint = origMat.AlbedoColor;
                    }
                    else
                    {
                        baseTint = origMat.AlbedoColor;
                    }
                }
                grassMat.SetShaderParameter("u_albedo", baseTint);
                _grassMaterials.Add(grassMat);
            }

            var mm = new MultiMesh
            {
                Mesh = mesh,
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                InstanceCount = perVariant,
            };

            int placed = 0;
            int tries = 0;
            while (placed < perVariant && tries < 600)
            {
                tries++;
                float x = rng.RandfRange(-44f, 44f);
                float z = rng.RandfRange(-44f, 44f);
                if (z < -16f) continue; // skip snow peak
                if (!_shoreline.IsInsideIsland("felingard", x, z, 3.6)) continue;
                if (MinDistanceToRoads(x, z) < 2.6f) continue;
                if (x * x + (z - 22f) * (z - 22f) < 100f) continue; // keep village plaza tidy

                float y = (float)_shoreline.GetIslandTerrainHeight("felingard", x, z);
                float s = scale * rng.RandfRange(0.78f, 1.35f);
                Basis b = Basis.FromEuler(new Vector3(0f, rng.RandfRange(0f, Mathf.Tau), 0f)).Scaled(Vector3.One * s);
                mm.SetInstanceTransform(placed, new Transform3D(b, new Vector3(x, y, z) + offset * (s / scale)));
                placed++;
            }
            mm.VisibleInstanceCount = placed;

            _overworldRoot.AddChild(new MultiMeshInstance3D
            {
                Name = $"GrassTufts_{v}",
                Multimesh = mm,
                MaterialOverride = grassMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            });
        }
    }

    private void BuildWindPetals()
    {
        var quad = new QuadMesh { Size = new Vector2(0.16f, 0.11f) };
        quad.Material = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#ffe8b6"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#ffd580"),
            EmissionEnergyMultiplier = 0.35f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Roughness = 0.6f,
        };

        _petalsMm = new MultiMesh
        {
            Mesh = quad,
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            InstanceCount = PetalCount,
        };

        var rng = new RandomNumberGenerator { Seed = 8842 };
        for (int i = 0; i < PetalCount; i++)
        {
            _petalPos[i] = new Vector3(rng.RandfRange(-44f, 44f), rng.RandfRange(0.8f, 3.6f), rng.RandfRange(-44f, 44f));
            _petalPhase[i] = rng.RandfRange(0f, Mathf.Tau);
        }

        _petalsMesh = new MultiMeshInstance3D
        {
            Name = "WindPetals",
            Multimesh = _petalsMm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _overworldRoot.AddChild(_petalsMesh);
    }

    // =========================================================================
    // DUNGEON CONSTRUCTION (100% REAL TEXTURES + GLB ARCHITECTURE + THRONE)
    // =========================================================================

    private void RebuildDungeon(string dungeonId)
    {
        foreach (Node child in _dungeonRoot.GetChildren())
            child.QueueFree();

        // Remove stale dungeon chests/crystals (keep overworld chests)
        foreach (var key in _chests.Keys.ToList())
        {
            if (!_db.Overworld.Chests.Any(c => c.Id == key) && !_db.IslandsFile.NewIslands.Values.Any(i => i.Chests.Any(c => c.Id == key)))
                _chests.Remove(key);
        }
        _crystals.Clear();

        if (!_db.DungeonsFile.Dungeons.TryGetValue(dungeonId, out var d)) return;

        var visTheme = DungeonVisualThemes.TryGetValue(d.Theme, out var vt) ? vt : DungeonVisualThemes["ghost_cave"];

        // Realistic PBR stone floor & wall materials (Poly Haven CC0 with local fallback)
        var floorMat = new StandardMaterial3D
        {
            AlbedoTexture = LoadRealisticOrFallbackTex("dungeon_floor", "albedo", $"res://assets/textures/{visTheme.FloorTex}_albedo.png"),
            NormalEnabled = true,
            NormalTexture = LoadRealisticOrFallbackTex("dungeon_floor", "normal", $"res://assets/textures/{visTheme.FloorTex}_normal.png"),
            NormalScale = 1.15f,
            RoughnessTexture = LoadRealisticOrFallbackTex("dungeon_floor", "roughness", $"res://assets/textures/{visTheme.FloorTex}_roughness.png"),
            AlbedoColor = Color.FromHtml(d.FloorColor).Lerp(Colors.White, 0.58f),
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(0.22f, 0.22f, 0.22f),
            Roughness = 0.80f,
        };

        var wallMat = new StandardMaterial3D
        {
            AlbedoTexture = LoadRealisticOrFallbackTex("dungeon_wall", "albedo", $"res://assets/textures/{visTheme.FloorTex}_albedo.png"),
            NormalEnabled = true,
            NormalTexture = LoadRealisticOrFallbackTex("dungeon_wall", "normal", $"res://assets/textures/{visTheme.FloorTex}_normal.png"),
            NormalScale = 1.25f,
            RoughnessTexture = LoadRealisticOrFallbackTex("dungeon_wall", "roughness", $"res://assets/textures/{visTheme.FloorTex}_roughness.png"),
            AlbedoColor = Color.FromHtml(d.WallColor).Lerp(Colors.White, 0.40f),
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(0.26f, 0.26f, 0.26f),
            Roughness = 0.86f,
        };

        // Floors per room
        float maxRoomZ = float.MinValue;
        foreach (var room in d.Rooms)
        {
            float w = (float)(room.MaxX - room.MinX);
            float h = (float)(room.MaxZ - room.MinZ);
            float cx = (float)(room.MinX + room.MaxX) * 0.5f;
            float cz = (float)(room.MinZ + room.MaxZ) * 0.5f;
            if ((float)room.MaxZ > maxRoomZ) maxRoomZ = (float)room.MaxZ;

            _dungeonRoot.AddChild(new MeshInstance3D
            {
                Name = $"Floor_{room.Id}",
                Mesh = new BoxMesh { Size = new Vector3(w, 0.4f, h) },
                Position = new Vector3(cx, -0.2f, cz),
                MaterialOverride = floorMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

        // Walls (cutaway south outer wall to 1.25m for crisp diorama camera visibility!)
        foreach (var w in d.Walls)
        {
            float sx = Mathf.Max(0.4f, (float)(w.MaxX - w.MinX));
            float sz = Mathf.Max(0.4f, (float)(w.MaxZ - w.MinZ));
            float cx = (float)(w.MinX + w.MaxX) * 0.5f;
            float cz = (float)(w.MinZ + w.MaxZ) * 0.5f;
            bool isSouthCutaway = cz > maxRoomZ - 1.5f && sx > sz * 1.4f;
            float wh = isSouthCutaway ? 1.25f : (float)(w.Height ?? 3.1);

            _dungeonRoot.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(sx, wh, sz) },
                Position = new Vector3(cx, wh * 0.5f, cz),
                MaterialOverride = wallMat,
            });
        }

        // Pillars (dungeon/pillar.glb + glowing theme torus collar)
        var collarMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml(visTheme.PortalA),
            EmissionEnabled = true,
            Emission = Color.FromHtml(visTheme.PortalA),
            EmissionEnergyMultiplier = 1.4f,
        };
        foreach (var p in d.Pillars)
        {
            var pillar = GlbHelper.InstantiateNormalized("res://assets/models/dungeon/pillar.glb", 4.1f);
            if (pillar != null)
            {
                pillar.Wrapper.Position = new Vector3((float)p.X, 0f, (float)p.Z);
                pillar.Wrapper.AddChild(new MeshInstance3D
                {
                    Mesh = new TorusMesh { InnerRadius = 0.58f, OuterRadius = 0.72f, Rings = 16, RingSegments = 8 },
                    Position = new Vector3(0f, 2.85f, 0f),
                    MaterialOverride = collarMat,
                });
                _dungeonRoot.AddChild(pillar.Wrapper);
            }
        }

        // Torches (dungeon/torch.glb + animated flame + pooled OmniLights)
        var torchColor = Color.FromHtml(visTheme.TorchHex);
        int torchIdx = 0;
        foreach (var t in d.Torches)
        {
            var torch = GlbHelper.InstantiateNormalized("res://assets/models/dungeon/torch.glb", 1.95f);
            var holder = torch?.Wrapper ?? new Node3D();
            holder.Position = new Vector3((float)t.X, 0f, (float)t.Z);

            var flame = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.16f, Height = 0.42f, RadialSegments = 8 },
                Position = new Vector3(0f, 2.04f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = torchColor,
                    EmissionEnabled = true,
                    Emission = torchColor,
                    EmissionEnergyMultiplier = 2.8f,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            holder.AddChild(flame);

            OmniLight3D? light = null;
            if (torchIdx % 2 == 0) // keep GL Compatibility OmniLight count lean & rock-solid
            {
                light = new OmniLight3D
                {
                    Position = new Vector3(0f, 2.3f, 0f),
                    LightColor = torchColor,
                    LightEnergy = 2.2f,
                    OmniRange = 12.0f,
                };
                holder.AddChild(light);
            }
            _animatedFlames.Add((flame, light, torchIdx * 1.3f, 2.2f));
            _dungeonRoot.AddChild(holder);
            torchIdx++;
        }

        // Exit Portal Arch
        var exitRoot = new Node3D { Name = "DungeonExit", Position = new Vector3((float)d.ExitPortal.X, 0f, (float)d.ExitPortal.Z) };
        var exitArch = GlbHelper.InstantiateNormalized("res://assets/models/dungeon/arch.glb", 3.9f);
        if (exitArch != null)
            exitRoot.AddChild(exitArch.Wrapper);

        var exitShader = GlbHelper.LoadShader("res://shaders/portal_seal.gdshader");
        if (exitShader != null)
        {
            var sm = new ShaderMaterial { Shader = exitShader };
            sm.SetShaderParameter("u_color_a", Color.FromHtml(visTheme.PortalA));
            sm.SetShaderParameter("u_color_b", Color.FromHtml(visTheme.PortalB));
            _portalMaterials.Add(sm);
            exitRoot.AddChild(new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(2.1f, 2.65f) },
                Position = new Vector3(0f, 1.65f, 0f),
                MaterialOverride = sm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        exitRoot.AddChild(new Label3D
        {
            Text = "Sortie vers Félingard",
            Position = new Vector3(0f, 4.3f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 28,
            OutlineSize = 9,
            Modulate = Color.FromHtml("#b6f4ff"),
            OutlineModulate = Color.FromHtml("#0f172a"),
            PixelSize = 0.0085f,
            NoDepthTest = true,
        });
        _dungeonRoot.AddChild(exitRoot);

        // Chests
        foreach (var ch in d.Chests)
            BuildChest(_dungeonRoot, ch.Id, (float)ch.X, (float)ch.Z, ch.Tier, ch.LockedUntilBossDefeated != null);

        // Healing Crystals
        foreach (var cr in d.HealingCrystals)
            BuildCrystal(_dungeonRoot, cr);

        // Ghost Cave Special Gothic Throne Room + 8 Cheese Offerings + 6 Glowing Cave Mushrooms!
        if (dungeonId == "ghost_cave")
            BuildGhostCaveThroneRoom();
    }

    private void BuildGhostCaveThroneRoom()
    {
        var throne = GlbHelper.InstantiateNormalized("res://assets/models/props/throne_chair.glb", 4.1f);
        if (throne != null)
        {
            throne.Wrapper.Position = new Vector3(0f, 0f, -20.6f);
            _dungeonRoot.AddChild(throne.Wrapper);
        }

        // Purple runic halo under throne
        _dungeonRoot.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 2.6f, OuterRadius = 2.95f, Rings = 32, RingSegments = 10 },
            Position = new Vector3(0f, 0.08f, -20.6f),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#a855f7"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#9333ea"),
                EmissionEnergyMultiplier = 2.1f,
            },
        });

        // 8 Cheese offerings around Rat King's throne
        for (int i = 0; i < 8; i++)
        {
            float ang = (i / 8f) * Mathf.Tau + 0.35f;
            float r = 2.9f + (i % 2) * 0.85f;
            string model = $"res://assets/models/props/cheese_{(i % 3) + 1}.glb";
            var cheese = GlbHelper.InstantiateNormalized(model, 0.62f, yawOffsetDeg: i * 47f);
            if (cheese != null)
            {
                cheese.Wrapper.Position = new Vector3(Mathf.Cos(ang) * r, 0f, -20.6f + Mathf.Sin(ang) * r);
                _dungeonRoot.AddChild(cheese.Wrapper);
            }
        }

        // 6 Glowing cave mushrooms
        (float mx, float mz)[] mushCoords = { (-6.2f, -18.5f), (6.4f, -19.2f), (-5.5f, -13.0f), (5.8f, -12.4f), (-4.2f, -22.5f), (4.6f, -22.0f) };
        for (int i = 0; i < mushCoords.Length; i++)
        {
            var m = GlbHelper.InstantiateNormalized($"res://assets/models/nature/mushroom_{(i % 5) + 1}.glb", 1.15f, yawOffsetDeg: i * 62f);
            if (m != null)
            {
                m.Wrapper.Position = new Vector3(mushCoords[i].mx, 0f, mushCoords[i].mz);
                GlbHelper.ApplyTintAndEmission(m.Meshes, Color.FromHtml("#c084fc"), 0.25f, Color.FromHtml("#a855f7"), 0.9f);
                _dungeonRoot.AddChild(m.Wrapper);
            }
        }
    }

    private void BuildChest(Node3D parent, string id, float x, float z, string tier, bool initiallyLocked)
    {
        float y = parent == _overworldRoot ? GetOverworldGroundY(x, z) : 0f;
        float h = tier switch { "gold" => 1.48f, "iron" => 1.36f, _ => 1.24f };
        string closedPath = tier == "gold"
            ? "res://assets/models/dungeon/chest_new_gold.glb"
            : "res://assets/models/external/chest_sketchfab.glb";

        var container = new Node3D { Name = $"Chest_{id}", Position = new Vector3(x, y, z) };

        var closedGlb = GlbHelper.InstantiateNormalized(closedPath, h, maxHorizontalSpan: h * 1.55f, hardenVisibility: true);
        Node3D closedNode = closedGlb?.Wrapper ?? new Node3D();
        container.AddChild(closedNode);

        var openGlb = GlbHelper.InstantiateNormalized("res://assets/models/dungeon/chest_open.glb", h * 0.96f, maxHorizontalSpan: h * 1.55f, hardenVisibility: true);
        Node3D openNode = openGlb?.Wrapper ?? new Node3D();
        openNode.Visible = false;
        container.AddChild(openNode);

        // Hidden golden light shaft that bursts upward when the chest opens
        var shaftMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.88f, 0.42f, 0.0f),
            EmissionEnabled = true,
            Emission = tier == "gold" ? Color.FromHtml("#ffe066") : Color.FromHtml("#ffb84d"),
            EmissionEnergyMultiplier = 2.4f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };
        var lightShaft = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.72f, BottomRadius = 0.28f, Height = 3.2f, RadialSegments = 16 },
            Position = new Vector3(0f, 1.7f, 0f),
            MaterialOverride = shaftMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        container.AddChild(lightShaft);

        MeshInstance3D? lockRing = null;
        if (initiallyLocked)
        {
            lockRing = new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 1.05f, OuterRadius = 1.2f, Rings = 20, RingSegments = 8 },
                Position = new Vector3(0f, 0.12f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = Color.FromHtml("#f43f5e"),
                    EmissionEnabled = true,
                    Emission = Color.FromHtml("#e11d48"),
                    EmissionEnergyMultiplier = 1.8f,
                },
            };
            container.AddChild(lockRing);
        }

        float baseGlow = tier == "gold" ? 1.55f : 0.95f;
        var glow = new OmniLight3D
        {
            Position = new Vector3(0f, 1.35f, 0f),
            LightColor = tier == "gold" ? Color.FromHtml("#ffd54f") : Color.FromHtml("#ffbe76"),
            LightEnergy = baseGlow,
            OmniRange = 5.5f,
        };
        container.AddChild(glow);

        parent.AddChild(container);
        _chests[id] = new ChestVisual
        {
            Container = container,
            ClosedNode = closedNode,
            OpenNode = openNode,
            LockRing = lockRing,
            GlowLight = glow,
            LightShaft = lightShaft,
            LightShaftMat = shaftMat,
            BaseY = y,
            BaseGlowEnergy = baseGlow,
            Phase = (x * 0.37f + z * 0.53f),
        };
    }

    private void BuildCrystal(Node3D parent, HealingCrystalDef cr)
    {
        var glb = GlbHelper.InstantiateNormalized("res://assets/models/external/crystal_new.glb", 2.1f);
        if (glb == null) return;

        glb.Wrapper.Name = $"Crystal_{cr.Id}";
        glb.Wrapper.Position = new Vector3((float)cr.X, 0.14f, (float)cr.Z);
        GlbHelper.ApplyTintAndEmission(glb.Meshes, Color.FromHtml("#3ef59c"), 0.22f, Color.FromHtml("#3ef59c"), 1.25f);

        var light = new OmniLight3D
        {
            Position = new Vector3(0f, 1.3f, 0f),
            LightColor = Color.FromHtml("#3ef59c"),
            LightEnergy = 1.8f,
            OmniRange = 7.5f,
        };
        glb.Wrapper.AddChild(light);
        parent.AddChild(glb.Wrapper);

        _crystals[cr.Id] = new CrystalVisual
        {
            Wrapper = glb.Wrapper,
            Meshes = glb.Meshes,
            Light = light,
        };
    }

    private float GetOverworldGroundY(float x, float z)
    {
        var sample = _shoreline.SampleShorelineField(x, z);
        if (!string.IsNullOrEmpty(sample.NearestIslandId))
            return Mathf.Max(0f, (float)_shoreline.GetIslandTerrainHeight(sample.NearestIslandId, x, z));
        return 0f;
    }
}
