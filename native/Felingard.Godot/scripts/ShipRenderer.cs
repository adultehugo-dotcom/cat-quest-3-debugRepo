using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Renders the player's Cat Quest sailing vessel (sail_ship.glb) with wave-synchronized bobbing/rolling/pitching,
/// animated trailing foam wake ribbon, bow spray droplets, and glowing disembark readiness ring.
/// </summary>
public partial class ShipRenderer : Node3D
{
    private Node3D _shipRoot = null!;
    private Node3D _hullPivot = null!;
    private MeshInstance3D _wakeLeft = null!;
    private MeshInstance3D _wakeRight = null!;
    private StandardMaterial3D _wakeMat = null!;
    private MultiMeshInstance3D _sprayMesh = null!;
    private MultiMesh _sprayMm = null!;
    private MeshInstance3D _disembarkRing = null!;
    private const int SprayCount = 18;
    private readonly float[] _sprayPhases = new float[SprayCount];
    private float _time;

    public void Initialize()
    {
        _shipRoot = new Node3D { Name = "ShipRoot" };
        AddChild(_shipRoot);

        _hullPivot = new Node3D { Name = "HullPivot" };
        _shipRoot.AddChild(_hullPivot);

        var glb = GlbHelper.InstantiateNormalized(
            "res://assets/models/ships/sail_ship.glb",
            targetSize: 5.5f,
            fitByMaxHorizontalSpan: true,
            yawOffsetDeg: 180f,
            yOffset: -0.32f);
        if (glb != null)
            _hullPivot.AddChild(glb.Wrapper);

        // Warm stern ship lantern
        _hullPivot.AddChild(new OmniLight3D
        {
            Position = new Vector3(0f, 1.85f, 1.75f),
            LightColor = Color.FromHtml("#ffcf70"),
            LightEnergy = 1.45f,
            OmniRange = 9.0f,
        });

        // Trailing V-shaped foam wake ribbons
        _wakeMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.92f, 0.98f, 1.0f, 0.65f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var wakeQuad = new QuadMesh { Size = new Vector2(0.85f, 5.2f) };
        _wakeLeft = new MeshInstance3D
        {
            Mesh = wakeQuad,
            Position = new Vector3(-1.15f, 0.04f, 4.1f),
            RotationDegrees = new Vector3(-90f, -15f, 0f),
            MaterialOverride = _wakeMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _wakeRight = new MeshInstance3D
        {
            Mesh = wakeQuad,
            Position = new Vector3(1.15f, 0.04f, 4.1f),
            RotationDegrees = new Vector3(-90f, 15f, 0f),
            MaterialOverride = _wakeMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _shipRoot.AddChild(_wakeLeft);
        _shipRoot.AddChild(_wakeRight);

        // Bow spray droplets
        var dropMesh = new SphereMesh { Radius = 0.13f, RadialSegments = 6, Rings = 4 };
        dropMesh.Material = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.94f, 0.99f, 1.0f, 0.78f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        _sprayMm = new MultiMesh { Mesh = dropMesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = SprayCount };
        _sprayMesh = new MultiMeshInstance3D { Multimesh = _sprayMm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        _shipRoot.AddChild(_sprayMesh);
        for (int i = 0; i < SprayCount; i++)
            _sprayPhases[i] = i / (float)SprayCount;

        // Disembark landing target ring
        _disembarkRing = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.85f, OuterRadius = 1.05f, Rings = 22, RingSegments = 8 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#4ade80"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#22c55e"),
                EmissionEnergyMultiplier = 2.0f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_disembarkRing);
    }

    public void Sync(GameState state, WeatherController weather, float dt)
    {
        bool visible = state.ZoneId == "overworld";
        Visible = visible;
        if (!visible) return;

        _time += dt;
        var s = state.Ship;

        float waveBoost = weather.WaveAmplitude;
        float bob = (float)s.BobY * waveBoost + Mathf.Sin(_time * 2.1f) * 0.04f * waveBoost;
        _shipRoot.Position = new Vector3((float)s.X, (float)ShorelineNavigation.WaterLevelY + bob, (float)s.Z);
        _shipRoot.Rotation = new Vector3(0f, (float)s.Angle, 0f);
        _hullPivot.Rotation = new Vector3((float)s.Pitch * waveBoost, 0f, (float)s.Roll * waveBoost);

        float wake = Mathf.Clamp((float)s.WakeIntensity, 0f, 1f);
        bool showWake = wake > 0.08f;
        _wakeLeft.Visible = showWake;
        _wakeRight.Visible = showWake;
        if (showWake)
        {
            _wakeMat.AlbedoColor = new Color(0.92f, 0.98f, 1.0f, wake * 0.58f);
            float scaleLen = 0.6f + wake * 0.95f + Mathf.Sin(_time * 8f) * 0.06f;
            _wakeLeft.Scale = new Vector3(0.8f + wake * 0.4f, scaleLen, 1f);
            _wakeRight.Scale = new Vector3(0.8f + wake * 0.4f, scaleLen, 1f);
        }

        _sprayMesh.Visible = wake > 0.22f;
        if (_sprayMesh.Visible)
        {
            for (int i = 0; i < SprayCount; i++)
            {
                float t = (_time * 1.85f + _sprayPhases[i]) % 1.0f;
                float side = (i & 1) == 0 ? 1f : -1f;
                float x = side * (0.55f + t * 1.45f);
                float y = Mathf.Sin(t * Mathf.Pi) * (0.55f + wake * 0.45f);
                float z = -2.1f + t * 2.6f;
                float sc = (1f - t) * (0.6f + wake * 0.6f);
                _sprayMm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * sc), new Vector3(x, y, z)));
            }
        }

        // Highlight safe disembark spot on nearby beach when sailing!
        bool showLanding = s.IsSailing && s.DisembarkStatus.CanDisembark && s.DisembarkStatus.LandingPos.HasValue;
        _disembarkRing.Visible = showLanding;
        if (showLanding)
        {
            var lp = s.DisembarkStatus.LandingPos!.Value;
            _disembarkRing.Position = new Vector3((float)lp.X, 0.16f, (float)lp.Z);
            float pulse = 1.0f + Mathf.Sin(_time * 5.2f) * 0.12f;
            _disembarkRing.Scale = new Vector3(pulse, 1f, pulse);
        }
    }
}
