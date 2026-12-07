using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Ambient living wildlife using real rigged & animated 3D GLB assets:
/// - Soaring 3D seagulls, royal albatrosses & storks circling above islands
/// - Iridescent 3D morpho & swallowtail butterflies fluttering over meadows
/// - Glowing dusk/night fireflies
/// - Autonomous open-sea 3D dolphin pods porpoising through Gerstner waves
/// - Terrestrial 3D woodland stags, deer & foxes grazing and trotting across island meadows
/// </summary>
public partial class WildlifeRenderer : Node3D
{
    private const int MaxBirds = 24;
    private const int MaxButterflies = 32;
    private const int MaxFireflies = 48;
    private const int MaxDolphins = 10;
    private const int MaxLandMammals = 12;

    private ShorelineNavigation _shoreline = null!;

    private readonly List<Node3D> _birdNodes = new();
    private readonly Vector3[] _birdCenters = new Vector3[MaxBirds];
    private readonly float[] _birdRadii = new float[MaxBirds];
    private readonly float[] _birdSpeeds = new float[MaxBirds];
    private readonly float[] _birdPhases = new float[MaxBirds];
    private readonly float[] _birdScales = new float[MaxBirds];

    private readonly List<Node3D> _butterflyNodes = new();
    private readonly Vector3[] _bfHomes = new Vector3[MaxButterflies];
    private readonly float[] _bfPhases = new float[MaxButterflies];
    private readonly float[] _bfScales = new float[MaxButterflies];

    private MultiMeshInstance3D _firefliesMesh = null!;
    private MultiMesh _firefliesMm = null!;
    private readonly Vector3[] _ffHomes = new Vector3[MaxFireflies];
    private readonly float[] _ffPhases = new float[MaxFireflies];

    private readonly List<Node3D> _dolphins = new();
    private readonly Vector3[] _dolphinPodCenters = new Vector3[MaxDolphins];
    private readonly float[] _dolphinOrbitRx = new float[MaxDolphins];
    private readonly float[] _dolphinOrbitRz = new float[MaxDolphins];
    private readonly float[] _dolphinAngles = new float[MaxDolphins];
    private readonly float[] _dolphinSpeeds = new float[MaxDolphins];
    private readonly float[] _dolphinPhases = new float[MaxDolphins];
    private readonly float[] _dolphinPodOffsets = new float[MaxDolphins];

    private sealed class LandMammalVisual
    {
        public Node3D Root = null!;
        public AnimationPlayer? AnimPlayer;
        public string IslandId = "";
        public Vector3 HomeCenter;
        public float RoamRadius;
        public float OrbitSpeed;
        public float Phase;
        public string CurrentAnim = "";
    }

    private readonly List<LandMammalVisual> _landMammals = new();

    private float _time;

    public void Initialize(GameDatabase db, ShorelineNavigation shoreline)
    {
        _shoreline = shoreline;
        var rng = new RandomNumberGenerator { Seed = 42429 };
        var islandIds = db.IslandsFile.AllIslandIds;

        // 1. Soaring 3D Coastal Birds (Seagulls, Royal Albatrosses, Storks)
        string[] birdGlbPaths =
        [
            "res://assets/models/wildlife/seagull.glb",
            "res://assets/models/wildlife/albatross.glb",
            "res://assets/models/wildlife/stork.glb",
        ];

        for (int i = 0; i < MaxBirds; i++)
        {
            string iid = islandIds[i % islandIds.Count];
            var p = shoreline.GetProfile(iid);
            _birdCenters[i] = new Vector3((float)p.CenterX, rng.RandfRange(10.5f, 17.5f), (float)p.CenterZ);
            _birdRadii[i] = rng.RandfRange(14f, (float)p.BaseRadius * 0.9f);
            _birdSpeeds[i] = rng.RandfRange(0.22f, 0.44f) * ((i & 1) == 0 ? 1f : -1f);
            _birdPhases[i] = rng.RandfRange(0f, Mathf.Tau);
            _birdScales[i] = rng.RandfRange(0.88f, 1.16f);

            var bRoot = new Node3D { Name = $"Seabird_{i}" };
            string chosenBirdPath = birdGlbPaths[i % birdGlbPaths.Length];
            var birdGlb = GlbHelper.InstantiateNormalized(
                chosenBirdPath,
                targetSize: 0.46f * _birdScales[i],
                maxHorizontalSpan: 1.32f * _birdScales[i],
                hardenVisibility: true);
            if (birdGlb != null && birdGlb.Meshes.Count > 0)
            {
                bRoot.AddChild(birdGlb.Wrapper);
                if (birdGlb.AnimPlayer != null)
                {
                    GlbHelper.PlayBestAnimation(birdGlb.AnimPlayer, (i % 3 == 1) ? "glide" : "fly");
                    birdGlb.AnimPlayer.SpeedScale = rng.RandfRange(0.85f, 1.25f);
                }
            }
            AddChild(bRoot);
            _birdNodes.Add(bRoot);
        }

        // 2. Meadow 3D Butterflies (Morpho & Swallowtail GLBs with articulated wings)
        string[] bfGlbPaths =
        [
            "res://assets/models/wildlife/butterfly.glb",
            "res://assets/models/wildlife/butterfly_swallowtail.glb",
        ];

        for (int i = 0; i < MaxButterflies; i++)
        {
            float bx = rng.RandfRange(-36f, 36f);
            float bz = rng.RandfRange(-10f, 38f);
            _bfHomes[i] = new Vector3(bx, rng.RandfRange(0.85f, 2.25f), bz);
            _bfPhases[i] = rng.RandfRange(0f, Mathf.Tau);
            _bfScales[i] = rng.RandfRange(0.85f, 1.20f);

            var bfRoot = new Node3D { Name = $"Butterfly_{i}" };
            var bfGlb = GlbHelper.InstantiateNormalized(
                bfGlbPaths[i % bfGlbPaths.Length],
                targetSize: 0.18f * _bfScales[i],
                maxHorizontalSpan: 0.34f * _bfScales[i],
                hardenVisibility: true);
            if (bfGlb != null && bfGlb.Meshes.Count > 0)
            {
                bfRoot.AddChild(bfGlb.Wrapper);
                if (bfGlb.AnimPlayer != null)
                {
                    GlbHelper.PlayBestAnimation(bfGlb.AnimPlayer, "fly");
                    bfGlb.AnimPlayer.SpeedScale = rng.RandfRange(1.15f, 1.65f);
                }
            }
            AddChild(bfRoot);
            _butterflyNodes.Add(bfRoot);
        }

        // 3. Dusk & Night Glowing Fireflies
        var ffMesh = new SphereMesh { Radius = 0.085f, RadialSegments = 6, Rings = 4 };
        ffMesh.Material = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#eaff7b"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#d9ff4d"),
            EmissionEnergyMultiplier = 2.8f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        _firefliesMm = new MultiMesh { Mesh = ffMesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = MaxFireflies };
        _firefliesMesh = new MultiMeshInstance3D { Name = "Fireflies", Multimesh = _firefliesMm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_firefliesMesh);

        for (int i = 0; i < MaxFireflies; i++)
        {
            float fx = rng.RandfRange(-42f, 42f);
            float fz = rng.RandfRange(-36f, 40f);
            _ffHomes[i] = new Vector3(fx, rng.RandfRange(0.7f, 2.8f), fz);
            _ffPhases[i] = rng.RandfRange(0f, Mathf.Tau);
        }

        // 4. Autonomous Open-Sea 3D Dolphin Pods
        string[] dolphinGlbPaths =
        [
            "res://assets/models/wildlife/dolphin.glb",
            "res://assets/models/wildlife/dolphin_boto.glb",
        ];

        for (int i = 0; i < MaxDolphins; i++)
        {
            var dRoot = new Node3D { Name = $"Dolphin_{i}", Visible = true };
            float dScale = rng.RandfRange(0.92f, 1.12f);
            var dGlb = GlbHelper.InstantiateNormalized(
                dolphinGlbPaths[i % dolphinGlbPaths.Length],
                targetSize: 0.78f * dScale,
                maxHorizontalSpan: 2.15f * dScale,
                hardenVisibility: true);
            if (dGlb != null && dGlb.Meshes.Count > 0)
            {
                dRoot.AddChild(dGlb.Wrapper);
                if (dGlb.AnimPlayer != null)
                {
                    GlbHelper.PlayBestAnimation(dGlb.AnimPlayer, "swim");
                    dGlb.AnimPlayer.SpeedScale = rng.RandfRange(0.90f, 1.20f);
                }
            }
            AddChild(dRoot);
            _dolphins.Add(dRoot);

            // Distribute 5 pods of 2 dolphins each across open-sea channels between islands
            int podIdx = i / 2;
            string iid = islandIds[podIdx % islandIds.Count];
            var prof = shoreline.GetProfile(iid);
            double podAngle = (podIdx * 1.2566 + 0.42) % (System.Math.PI * 2.0);
            double coastR = shoreline.GetIslandCoastRadius(iid, podAngle);
            double podDist = coastR + 18.0 + (podIdx % 3) * 8.5;
            _dolphinPodCenters[i] = new Vector3(
                (float)(prof.CenterX + System.Math.Cos(podAngle) * podDist),
                (float)ShorelineNavigation.WaterLevelY,
                (float)(prof.CenterZ + System.Math.Sin(podAngle) * podDist));
            _dolphinOrbitRx[i] = 14.0f + (podIdx % 3) * 4.5f;
            _dolphinOrbitRz[i] = 10.5f + (podIdx % 2) * 5.0f;
            _dolphinAngles[i] = podIdx * 1.15f + (i & 1) * 0.16f;
            _dolphinSpeeds[i] = (0.28f + (podIdx % 3) * 0.05f) * ((podIdx & 1) == 0 ? 1f : -1f);
            _dolphinPhases[i] = i * 0.85f;
            _dolphinPodOffsets[i] = ((i & 1) == 0 ? -1.45f : 1.45f);
        }

        // 5. Terrestrial 3D Island Fauna (Woodland Stags, Deer & Foxes)
        (string Path, float Height, float Span)[] mammalSpecs =
        [
            ("res://assets/models/wildlife/fox.glb", 0.72f, 1.25f),
            ("res://assets/models/wildlife/stag.glb", 1.58f, 1.85f),
            ("res://assets/models/wildlife/deer.glb", 1.36f, 1.65f),
        ];

        for (int i = 0; i < MaxLandMammals; i++)
        {
            string iid = islandIds[i % islandIds.Count];
            var prof = shoreline.GetProfile(iid);
            float ang = (i * 1.618f) * Mathf.Tau;
            float dist = rng.RandfRange(6.5f, Mathf.Max(10f, (float)prof.BaseRadius * 0.46f));
            float hx = (float)prof.CenterX + Mathf.Cos(ang) * dist;
            float hz = (float)prof.CenterZ + Mathf.Sin(ang) * dist;
            float hy = (float)shoreline.GetIslandTerrainHeight(iid, hx, hz);

            var spec = mammalSpecs[i % mammalSpecs.Length];
            float scaleVar = rng.RandfRange(0.90f, 1.12f);
            var mRoot = new Node3D { Name = $"LandMammal_{i}", Position = new Vector3(hx, hy, hz) };
            var mGlb = GlbHelper.InstantiateNormalized(
                spec.Path,
                targetSize: spec.Height * scaleVar,
                maxHorizontalSpan: spec.Span * scaleVar,
                hardenVisibility: true);

            AnimationPlayer? animPlayer = null;
            if (mGlb != null && mGlb.Meshes.Count > 0)
            {
                mRoot.AddChild(mGlb.Wrapper);
                animPlayer = mGlb.AnimPlayer;
                if (animPlayer != null)
                {
                    GlbHelper.PlayBestAnimation(animPlayer, "idle");
                    animPlayer.SpeedScale = rng.RandfRange(0.88f, 1.14f);
                }
            }
            AddChild(mRoot);
            _landMammals.Add(new LandMammalVisual
            {
                Root = mRoot,
                AnimPlayer = animPlayer,
                IslandId = iid,
                HomeCenter = new Vector3(hx, hy, hz),
                RoamRadius = rng.RandfRange(2.4f, 4.8f),
                OrbitSpeed = rng.RandfRange(0.32f, 0.55f) * ((i & 1) == 0 ? 1f : -1f),
                Phase = rng.RandfRange(0f, Mathf.Tau),
                CurrentAnim = "idle",
            });
        }
    }

    public void Sync(GameState state, WeatherController weather, float densityMult, float dt)
    {
        bool isOverworld = state.ZoneId == "overworld";
        Visible = isOverworld;
        if (!isOverworld) return;

        _time += dt;

        // 1. 3D Seabirds (Seagulls, Albatrosses, Storks)
        int activeBirds = Mathf.Clamp((int)(MaxBirds * densityMult * (1f - weather.StormIntensity * 0.7f)), 0, MaxBirds);
        for (int i = 0; i < MaxBirds; i++)
        {
            if (i >= activeBirds)
            {
                _birdNodes[i].Visible = false;
                continue;
            }
            _birdNodes[i].Visible = true;
            float ang = _time * _birdSpeeds[i] + _birdPhases[i];
            float r = _birdRadii[i];
            Vector3 c = _birdCenters[i];
            Vector3 pos = new(c.X + Mathf.Cos(ang) * r, c.Y + Mathf.Sin(_time * 1.3f + _birdPhases[i]) * 0.9f, c.Z + Mathf.Sin(ang) * r);
            float tx = -Mathf.Sin(ang) * Mathf.Sign(_birdSpeeds[i]);
            float tz = Mathf.Cos(ang) * Mathf.Sign(_birdSpeeds[i]);
            float yaw = Mathf.Atan2(tx, tz);
            float bank = -Mathf.Sign(_birdSpeeds[i]) * 0.22f + Mathf.Sin(_time * 2.5f + _birdPhases[i]) * 0.08f;
            float pitch = Mathf.Cos(_time * 1.3f + _birdPhases[i]) * 0.09f;
            _birdNodes[i].Position = pos;
            _birdNodes[i].Rotation = new Vector3(pitch, yaw, bank);
        }

        // 2. Daytime 3D Butterflies
        bool dayActive = weather.NightFactor < 0.45f && weather.StormIntensity < 0.35f;
        int activeBf = dayActive ? Mathf.Clamp((int)(MaxButterflies * densityMult), 0, MaxButterflies) : 0;
        for (int i = 0; i < MaxButterflies; i++)
        {
            if (i >= activeBf)
            {
                _butterflyNodes[i].Visible = false;
                continue;
            }
            _butterflyNodes[i].Visible = true;
            float ph = _bfPhases[i];
            Vector3 h = _bfHomes[i];
            Vector3 pos = h + new Vector3(
                Mathf.Sin(_time * 1.15f + ph) * 2.4f,
                Mathf.Sin(_time * 3.8f + ph * 2f) * 0.42f,
                Mathf.Cos(_time * 0.95f + ph * 1.3f) * 2.4f);
            float vx = Mathf.Cos(_time * 1.15f + ph) * 1.15f;
            float vz = -Mathf.Sin(_time * 0.95f + ph * 1.3f) * 0.95f;
            float yaw = Mathf.Atan2(vx, vz);
            _butterflyNodes[i].Position = pos;
            _butterflyNodes[i].Rotation = new Vector3(Mathf.Sin(_time * 6.5f + ph) * 0.18f, yaw, Mathf.Cos(_time * 5.2f + ph) * 0.16f);
        }

        // 3. Night Fireflies
        bool nightActive = weather.NightFactor > 0.28f || weather.FogIntensity > 0.4f;
        int activeFf = nightActive ? Mathf.Clamp((int)(MaxFireflies * densityMult), 0, MaxFireflies) : 0;
        _firefliesMm.VisibleInstanceCount = activeFf;
        for (int i = 0; i < activeFf; i++)
        {
            float ph = _ffPhases[i];
            Vector3 h = _ffHomes[i];
            Vector3 pos = h + new Vector3(
                Mathf.Sin(_time * 0.7f + ph) * 2.8f,
                Mathf.Sin(_time * 1.4f + ph * 1.7f) * 0.65f,
                Mathf.Cos(_time * 0.65f + ph) * 2.8f);
            float pulse = 0.45f + 0.55f * Mathf.Abs(Mathf.Sin(_time * 2.6f + ph * 3f));
            _firefliesMm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * pulse), pos));
        }

        // 4. Autonomous Open-Sea 3D Dolphin Pods
        int activeDolphins = Mathf.Clamp((int)Mathf.Ceil(MaxDolphins * Mathf.Max(0.4f, densityMult)), 0, MaxDolphins);
        Vector2 shipXZ = new((float)state.Ship.X, (float)state.Ship.Z);

        for (int i = 0; i < MaxDolphins; i++)
        {
            if (i >= activeDolphins)
            {
                _dolphins[i].Visible = false;
                continue;
            }

            _dolphinAngles[i] += _dolphinSpeeds[i] * dt;
            float ang = _dolphinAngles[i];
            Vector3 c = _dolphinPodCenters[i];
            float rx = _dolphinOrbitRx[i];
            float rz = _dolphinOrbitRz[i];

            float wx = c.X + Mathf.Cos(ang) * rx;
            float wz = c.Z + Mathf.Sin(ang) * rz;
            float tx = -Mathf.Sin(ang) * rx * Mathf.Sign(_dolphinSpeeds[i]);
            float tz = Mathf.Cos(ang) * rz * Mathf.Sign(_dolphinSpeeds[i]);
            Vector2 tangent = new Vector2(tx, tz).Normalized();
            Vector2 normal = new(-tangent.Y, tangent.X);

            wx += normal.X * _dolphinPodOffsets[i];
            wz += normal.Y * _dolphinPodOffsets[i];

            Vector2 deltaShip = new Vector2(wx, wz) - shipXZ;
            float distShip = deltaShip.Length();
            if (distShip < 6.5f && distShip > 0.05f)
            {
                Vector2 push = (deltaShip / distShip) * (6.5f - distShip) * 0.85f;
                wx += push.X;
                wz += push.Y;
            }

            var shoreSample = _shoreline.SampleShorelineField(wx, wz);
            if (shoreSample.SignedDistance < 7.5)
            {
                _dolphins[i].Visible = false;
                continue;
            }

            float waveY = (float)ShipPhysics.SampleOceanWave(wx, wz, _time, weather.WaveAmplitude).Height;
            float cycle = (_time * 1.15f + _dolphinPhases[i]) % 3.8f;
            float arcY;
            float pitch;
            if (cycle < 1.45f)
            {
                float t = cycle / 1.45f;
                arcY = Mathf.Sin(t * Mathf.Pi) * 1.65f - 0.18f;
                pitch = -Mathf.Cos(t * Mathf.Pi) * 0.72f;
            }
            else
            {
                float subT = (cycle - 1.45f) / 2.35f;
                arcY = -0.38f - Mathf.Sin(subT * Mathf.Pi) * 0.35f;
                pitch = Mathf.Cos(subT * Mathf.Pi) * 0.14f;
            }

            float yaw = Mathf.Atan2(tangent.X, tangent.Y);
            _dolphins[i].Visible = true;
            _dolphins[i].Position = new Vector3(wx, (float)ShorelineNavigation.WaterLevelY + waveY + arcY, wz);
            _dolphins[i].Rotation = new Vector3(pitch, yaw, Mathf.Sin(_time * 2.4f + _dolphinPhases[i]) * 0.10f);
        }

        // 5. Terrestrial 3D Woodland Fauna (Foxes, Stags, Deer)
        int activeMammals = Mathf.Clamp((int)Mathf.Ceil(MaxLandMammals * Mathf.Max(0.45f, densityMult)), 0, MaxLandMammals);
        for (int i = 0; i < _landMammals.Count; i++)
        {
            var m = _landMammals[i];
            if (i >= activeMammals)
            {
                m.Root.Visible = false;
                continue;
            }
            m.Root.Visible = true;

            // Alternate organically between peaceful grazing (4.5s) and meadow roaming (4.0s)
            float behaviorCycle = (_time + m.Phase * 3.1f) % 8.5f;
            bool isRoaming = behaviorCycle >= 4.5f;
            string targetClip = isRoaming ? "walk" : "idle";
            if (m.AnimPlayer != null && m.CurrentAnim != targetClip)
            {
                m.CurrentAnim = targetClip;
                GlbHelper.PlayBestAnimation(m.AnimPlayer, targetClip);
            }

            if (isRoaming)
            {
                m.Phase += m.OrbitSpeed * dt;
            }
            float ang = m.Phase;
            float wx = m.HomeCenter.X + Mathf.Cos(ang) * m.RoamRadius;
            float wz = m.HomeCenter.Z + Mathf.Sin(ang) * m.RoamRadius;
            var shore = _shoreline.SampleShorelineField(wx, wz);
            if (shore.SignedDistance > -2.2)
            {
                wx = m.HomeCenter.X;
                wz = m.HomeCenter.Z;
            }
            float wy = (float)_shoreline.GetIslandTerrainHeight(m.IslandId, wx, wz);
            float tx = -Mathf.Sin(ang) * Mathf.Sign(m.OrbitSpeed);
            float tz = Mathf.Cos(ang) * Mathf.Sign(m.OrbitSpeed);
            float yaw = Mathf.Atan2(tx, tz);

            m.Root.Position = new Vector3(wx, wy, wz);
            m.Root.Rotation = new Vector3(0f, Mathf.LerpAngle(m.Root.Rotation.Y, yaw, 1f - Mathf.Exp(-6f * dt)), 0f);
        }
    }
}
