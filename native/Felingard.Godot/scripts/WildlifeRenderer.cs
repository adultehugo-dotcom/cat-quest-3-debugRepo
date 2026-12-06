using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Ambient living wildlife matching src/render/wildlifeSystem.ts:
/// - Soaring birds & seagulls circling above islands
/// - Colorful daytime meadow butterflies
/// - Glowing dusk/night fireflies
/// - Playful leaping dolphins alongside the ship at sea!
/// </summary>
public partial class WildlifeRenderer : Node3D
{
    private const int MaxBirds = 24;
    private const int MaxButterflies = 32;
    private const int MaxFireflies = 48;
    private const int MaxDolphins = 10;

    private ShorelineNavigation _shoreline = null!;

    private MultiMeshInstance3D _birdsMesh = null!;
    private MultiMesh _birdsMm = null!;
    private readonly Vector3[] _birdCenters = new Vector3[MaxBirds];
    private readonly float[] _birdRadii = new float[MaxBirds];
    private readonly float[] _birdSpeeds = new float[MaxBirds];
    private readonly float[] _birdPhases = new float[MaxBirds];

    private MultiMeshInstance3D _butterfliesMesh = null!;
    private MultiMesh _butterfliesMm = null!;
    private readonly Vector3[] _bfHomes = new Vector3[MaxButterflies];
    private readonly float[] _bfPhases = new float[MaxButterflies];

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

    private float _time;

    public void Initialize(GameDatabase db, ShorelineNavigation shoreline)
    {
        _shoreline = shoreline;
        var rng = new RandomNumberGenerator { Seed = 42429 };

        // 1. Soaring Birds (stylized V-wing silhouettes)
        var birdMesh = new BoxMesh { Size = new Vector3(0.75f, 0.08f, 0.24f) };
        birdMesh.Material = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#f8fafc"), Roughness = 0.7f };
        _birdsMm = new MultiMesh { Mesh = birdMesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = MaxBirds };
        _birdsMesh = new MultiMeshInstance3D { Name = "Birds", Multimesh = _birdsMm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_birdsMesh);

        var islandIds = db.IslandsFile.AllIslandIds;
        for (int i = 0; i < MaxBirds; i++)
        {
            string iid = islandIds[i % islandIds.Count];
            var p = shoreline.GetProfile(iid);
            _birdCenters[i] = new Vector3((float)p.CenterX, rng.RandfRange(10.5f, 17.5f), (float)p.CenterZ);
            _birdRadii[i] = rng.RandfRange(14f, (float)p.BaseRadius * 0.9f);
            _birdSpeeds[i] = rng.RandfRange(0.22f, 0.44f) * ((i & 1) == 0 ? 1f : -1f);
            _birdPhases[i] = rng.RandfRange(0f, Mathf.Tau);
        }

        // 2. Meadow Butterflies (colorful fluttering sprites)
        var bfMesh = new QuadMesh { Size = new Vector2(0.28f, 0.22f) };
        bfMesh.Material = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#ffd166"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#ffae33"),
            EmissionEnergyMultiplier = 0.45f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _butterfliesMm = new MultiMesh { Mesh = bfMesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = MaxButterflies };
        _butterfliesMesh = new MultiMeshInstance3D { Name = "Butterflies", Multimesh = _butterfliesMm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_butterfliesMesh);

        for (int i = 0; i < MaxButterflies; i++)
        {
            float bx = rng.RandfRange(-36f, 36f);
            float bz = rng.RandfRange(-10f, 38f);
            _bfHomes[i] = new Vector3(bx, rng.RandfRange(0.8f, 2.2f), bz);
            _bfPhases[i] = rng.RandfRange(0f, Mathf.Tau);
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

        // 4. Autonomous Open-Sea Dolphin Pods (never parented or locked to the ship!)
        var dolphinMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#5a8fb8"), Roughness = 0.24f, Metallic = 0.14f };
        var bellyMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#cbd5e1"), Roughness = 0.32f };
        for (int i = 0; i < MaxDolphins; i++)
        {
            var dRoot = new Node3D { Name = $"Dolphin_{i}", Visible = true };
            // Sleek sculpted dolphin fuselage, rostrum snout, dorsal fin, and tail flukes
            dRoot.AddChild(new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = 0.23f, Height = 1.42f },
                RotationDegrees = new Vector3(90f, 0f, 0f),
                MaterialOverride = dolphinMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            });
            dRoot.AddChild(new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = 0.17f, Height = 1.15f },
                Position = new Vector3(0f, -0.07f, 0.02f),
                RotationDegrees = new Vector3(90f, 0f, 0f),
                MaterialOverride = bellyMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            dRoot.AddChild(new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.09f, 0.36f, 0.38f) },
                Position = new Vector3(0f, 0.25f, -0.04f),
                MaterialOverride = dolphinMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            });
            dRoot.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.54f, 0.05f, 0.22f) },
                Position = new Vector3(0f, 0.0f, -0.72f),
                MaterialOverride = dolphinMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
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
    }

    public void Sync(GameState state, WeatherController weather, float densityMult, float dt)
    {
        bool isOverworld = state.ZoneId == "overworld";
        Visible = isOverworld;
        if (!isOverworld) return;

        _time += dt;

        // Birds
        int activeBirds = Mathf.Clamp((int)(MaxBirds * densityMult * (1f - weather.StormIntensity * 0.7f)), 0, MaxBirds);
        _birdsMm.VisibleInstanceCount = activeBirds;
        for (int i = 0; i < activeBirds; i++)
        {
            float ang = _time * _birdSpeeds[i] + _birdPhases[i];
            float r = _birdRadii[i];
            Vector3 c = _birdCenters[i];
            Vector3 pos = new(c.X + Mathf.Cos(ang) * r, c.Y + Mathf.Sin(_time * 1.3f + _birdPhases[i]) * 0.9f, c.Z + Mathf.Sin(ang) * r);
            float yaw = -ang + (_birdSpeeds[i] > 0 ? 0f : Mathf.Pi);
            float flap = Mathf.Sin(_time * 7.5f + _birdPhases[i]) * 0.24f;
            Basis b = Basis.FromEuler(new Vector3(0f, yaw, flap));
            _birdsMm.SetInstanceTransform(i, new Transform3D(b, pos));
        }

        // Daytime Butterflies
        bool dayActive = weather.NightFactor < 0.45f && weather.StormIntensity < 0.35f;
        int activeBf = dayActive ? Mathf.Clamp((int)(MaxButterflies * densityMult), 0, MaxButterflies) : 0;
        _butterfliesMm.VisibleInstanceCount = activeBf;
        for (int i = 0; i < activeBf; i++)
        {
            float ph = _bfPhases[i];
            Vector3 h = _bfHomes[i];
            Vector3 pos = h + new Vector3(
                Mathf.Sin(_time * 1.15f + ph) * 2.4f,
                Mathf.Sin(_time * 3.8f + ph * 2f) * 0.42f,
                Mathf.Cos(_time * 0.95f + ph * 1.3f) * 2.4f);
            Basis b = Basis.FromEuler(new Vector3(Mathf.Sin(_time * 14f + ph) * 0.6f, _time * 1.2f + ph, 0f));
            _butterfliesMm.SetInstanceTransform(i, new Transform3D(b, pos));
        }

        // Night Fireflies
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

        // Autonomous open-sea dolphin pods (completely independent of ship parenting)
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

            // Position & tangent velocity along autonomous open-sea migratory ellipse
            float wx = c.X + Mathf.Cos(ang) * rx;
            float wz = c.Z + Mathf.Sin(ang) * rz;
            float tx = -Mathf.Sin(ang) * rx * Mathf.Sign(_dolphinSpeeds[i]);
            float tz = Mathf.Cos(ang) * rz * Mathf.Sign(_dolphinSpeeds[i]);
            Vector2 tangent = new Vector2(tx, tz).Normalized();
            Vector2 normal = new(-tangent.Y, tangent.X);

            wx += normal.X * _dolphinPodOffsets[i];
            wz += normal.Y * _dolphinPodOffsets[i];

            // Gentle autonomous hull avoidance if the galleon passes close to the pod
            Vector2 deltaShip = new Vector2(wx, wz) - shipXZ;
            float distShip = deltaShip.Length();
            if (distShip < 6.5f && distShip > 0.05f)
            {
                Vector2 push = (deltaShip / distShip) * (6.5f - distShip) * 0.85f;
                wx += push.X;
                wz += push.Y;
            }

            // Ensure pod stays in deep enough water
            var shoreSample = _shoreline.SampleShorelineField(wx, wz);
            if (shoreSample.SignedDistance < 7.5)
            {
                _dolphins[i].Visible = false;
                continue;
            }

            // Graceful periodic porpoising leap out of the Gerstner ocean waves
            float waveY = (float)ShipPhysics.SampleOceanWave(wx, wz, _time, weather.WaveAmplitude).Height;
            float cycle = (_time * 1.15f + _dolphinPhases[i]) % 3.8f;
            float arcY;
            float pitch;
            if (cycle < 1.45f)
            {
                float t = cycle / 1.45f; // 0..1 parabolic breach above the wave crest
                arcY = Mathf.Sin(t * Mathf.Pi) * 1.65f - 0.18f;
                pitch = -Mathf.Cos(t * Mathf.Pi) * 0.72f;
            }
            else
            {
                // Cruising just below the translucent surface between breaches
                float subT = (cycle - 1.45f) / 2.35f;
                arcY = -0.38f - Mathf.Sin(subT * Mathf.Pi) * 0.35f;
                pitch = Mathf.Cos(subT * Mathf.Pi) * 0.14f;
            }

            float yaw = Mathf.Atan2(tangent.X, tangent.Y);
            _dolphins[i].Visible = true;
            _dolphins[i].Position = new Vector3(wx, (float)ShorelineNavigation.WaterLevelY + waveY + arcY, wz);
            _dolphins[i].Rotation = new Vector3(pitch, yaw, Mathf.Sin(_time * 2.4f + _dolphinPhases[i]) * 0.10f);
        }
    }
}
