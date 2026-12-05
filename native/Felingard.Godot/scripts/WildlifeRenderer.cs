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
    private const int MaxDolphins = 6;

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
    private readonly float[] _dolphinPhases = new float[MaxDolphins];
    private readonly float[] _dolphinSides = new float[MaxDolphins];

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

        // 4. Playful Leaping Dolphins alongside the ship
        var dolphinMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#6495b8"), Roughness = 0.3f, Metallic = 0.1f };
        for (int i = 0; i < MaxDolphins; i++)
        {
            var dRoot = new Node3D { Name = $"Dolphin_{i}", Visible = false };
            dRoot.AddChild(new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = 0.22f, Height = 1.25f },
                RotationDegrees = new Vector3(90f, 0f, 0f),
                MaterialOverride = dolphinMat,
            });
            dRoot.AddChild(new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.1f, 0.34f, 0.36f) },
                Position = new Vector3(0f, 0.22f, 0.05f),
                MaterialOverride = dolphinMat,
            });
            AddChild(dRoot);
            _dolphins.Add(dRoot);
            _dolphinPhases[i] = i * 1.45f;
            _dolphinSides[i] = (i % 2 == 0 ? 1f : -1f) * rng.RandfRange(4.8f, 8.8f);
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

        // Leaping Dolphins when sailing fast in open water!
        bool showDolphins = state.Ship.IsSailing && Mathf.Abs((float)state.Ship.Speed) > 3.2f;
        int activeDolphins = showDolphins ? Mathf.Clamp((int)(MaxDolphins * densityMult), 0, MaxDolphins) : 0;
        float shipYaw = (float)state.Ship.Angle;
        Vector3 shipPos = new((float)state.Ship.X, (float)ShorelineNavigation.WaterLevelY, (float)state.Ship.Z);
        Vector3 fwd = new(-Mathf.Sin(shipYaw), 0f, -Mathf.Cos(shipYaw));
        Vector3 right = new(Mathf.Cos(shipYaw), 0f, -Mathf.Sin(shipYaw));

        for (int i = 0; i < MaxDolphins; i++)
        {
            bool vis = i < activeDolphins;
            _dolphins[i].Visible = vis;
            if (!vis) continue;

            float cycle = (_time * 1.45f + _dolphinPhases[i]) % 3.2f;
            if (cycle > 1.35f)
            {
                _dolphins[i].Visible = false;
                continue;
            }
            float t = cycle / 1.35f; // 0..1 parabolic leap out of water
            float arcY = Mathf.Sin(t * Mathf.Pi) * 1.45f - 0.35f;
            float fwdOffset = (t - 0.35f) * 6.5f;
            Vector3 pos = shipPos + right * _dolphinSides[i] + fwd * fwdOffset + new Vector3(0f, arcY, 0f);
            float pitch = Mathf.Cos(t * Mathf.Pi) * 0.75f;
            _dolphins[i].Position = pos;
            _dolphins[i].Rotation = new Vector3(pitch, shipYaw, 0f);
        }
    }
}
