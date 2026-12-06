using Felingard.Core.Models;
using Felingard.Core.Physics;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Renders the Grand Realistic Galleon (~9.4m) with:
/// - Poly Haven CC0 wooden sailing ship (galleon_pinnace.gltf) or upgraded multi-mast galleon fallback
/// - Anisotropic weathered wood shader (ship_wood.gdshader) & woven translucent sail canvas shader (sail_fabric.gdshader)
/// - 4 real-time Verlet physical cloth simulations:
///   1) Grand-Voile (Mainsail 15x15 = 225 particles, 1204 constraints)
///   2) Hunier (Topsail 13x11 = 143 particles, 742 constraints)
///   3) Misaine (Foresail 13x13 = 169 particles, 888 constraints)
///   4) Pavillon (Pennant 12x5 = 60 particles, 273 constraints)
/// - Trajectory-driven persistent world-space hydrodynamic wake buffer (24 nodes) fed directly into ocean_water.gdshader
///   (zero artificial painted cylinders or ribbons!)
/// - Fine physically lit bow sea-spray mist droplets triggered by wave-crest impacts
/// - Swinging pendular stern lantern + raised quarterdeck helm wheel
/// </summary>
public partial class ShipRenderer : Node3D
{
    private Node3D _shipRoot = null!;
    private Node3D _hullPivot = null!;
    private Node3D _mainYardPivot = null!;
    private Node3D _topYardPivot = null!;
    private Node3D _foreYardPivot = null!;
    private Node3D _pennantPivot = null!;

    private ClothMeshNode3D _mainSailCloth = null!;
    private ClothMeshNode3D _topSailCloth = null!;
    private ClothMeshNode3D _foreSailCloth = null!;
    private ClothMeshNode3D _pennantCloth = null!;

    private Node3D _lanternPivot = null!;
    private Node3D _helmWheel = null!;

    private ShaderMaterial? _darkOakShaderMat;
    private ShaderMaterial? _sailCanvasShaderMat;
    private ShaderMaterial? _pennantShaderMat;

    // 3D sculpted translucent Kelvin bow-wave water lip flanking port & starboard bow
    private Node3D _bowWaveRoot = null!;
    private MeshInstance3D _portBowWaveCrest = null!;
    private MeshInstance3D _stbdBowWaveCrest = null!;
    private StandardMaterial3D _bowWaveMat = null!;

    // Trajectory-driven persistent wake ring buffer (fed directly to ocean_water.gdshader)
    public const int MaxWakeTrailNodes = 24;
    private readonly WakeTrailNode[] _wakeTrail = new WakeTrailNode[MaxWakeTrailNodes];
    private readonly global::Godot.Collections.Array<Vector4> _shaderWakeArray = new();
    private Vector2 _lastRecordedWakePos;
    private bool _hasRecordedWakePos;

    private struct WakeTrailNode
    {
        public Vector2 WorldPosXZ;
        public float HeadingRad;
        public float InitialStrength;
        public float Age;
        public float MaxAge;
        public bool Active;
    }

    public int ActiveWakeNodeCount { get; private set; }
    public global::Godot.Collections.Array<Vector4> ShaderWakeArray => _shaderWakeArray;

    // Fine physically lit bow spray mist droplets
    private MultiMeshInstance3D _sprayMesh = null!;
    private MultiMesh _sprayMm = null!;
    private StandardMaterial3D _sprayMat = null!;
    private const int SprayCount = 64;
    private readonly float[] _sprayPhases = new float[SprayCount];
    private readonly Vector3[] _sprayRandoms = new Vector3[SprayCount];

    private MeshInstance3D _disembarkRing = null!;
    private float _time;
    private double _lastShipSpeed;
    private float _smoothedPitch;
    private float _smoothedRoll;
    private float _smoothedHeave;
    private float _smoothedTurnBank;

    public void Initialize()
    {
        for (int i = 0; i < MaxWakeTrailNodes; i++)
            _shaderWakeArray.Add(Vector4.Zero);

        _shipRoot = new Node3D { Name = "GrandGalleonRoot" };
        AddChild(_shipRoot);

        _hullPivot = new Node3D { Name = "GalleonHullPivot" };
        _shipRoot.AddChild(_hullPivot);

        // 1) Prefer downloaded CC0 Poly Haven realistic 3D wooden sailing ship (ship_pinnace)
        var webShip = GlbHelper.InstantiateNormalized(
            "res://assets/realistic_web/ship/galleon_pinnace.gltf",
            targetSize: 9.4f,
            fitByMaxHorizontalSpan: true,
            yawOffsetDeg: 180f,
            yOffset: -0.32f,
            castShadow: true,
            hardenVisibility: true);

        bool usingWebShip = webShip != null;
        if (webShip != null)
        {
            // Hide static GLTF sails so our 4 real-time Verlet physical cloth sails take over cleanly,
            // and refine hull material roughness so wood responds naturally to sunlight
            foreach (var mi in webShip.Meshes)
            {
                if (mi.Name.ToString().Contains("sail", StringComparison.OrdinalIgnoreCase))
                {
                    mi.Visible = false;
                }
                else if (mi.Mesh != null)
                {
                    for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
                    {
                        if (mi.Mesh.SurfaceGetMaterial(s) is StandardMaterial3D sm)
                        {
                            sm.Roughness = Mathf.Clamp(sm.Roughness, 0.46f, 0.78f);
                            sm.Metallic = Mathf.Min(sm.Metallic, 0.15f);
                        }
                    }
                }
            }
            _hullPivot.AddChild(webShip.Wrapper);
        }
        else
        {
            var baseShip = GlbHelper.InstantiateNormalized(
                "res://assets/models/ships/sail_ship.glb",
                targetSize: 8.9f,
                fitByMaxHorizontalSpan: true,
                yawOffsetDeg: 180f,
                yOffset: -0.45f,
                castShadow: true,
                hardenVisibility: true);
            if (baseShip != null)
                _hullPivot.AddChild(baseShip.Wrapper);
        }

        BuildGalleonSuperstructureAndVerletSails(usingWebShip);
        BuildSwingingSternLantern();
        BuildSculpted3DBowWaves();
        BuildBowSpray();

        // Subtle natural disembark target ring on nearby sandy beach
        _disembarkRing = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 1.05f, OuterRadius = 1.24f, Rings = 28, RingSegments = 8 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.32f, 0.85f, 0.62f, 0.72f),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#10b981"),
                EmissionEnergyMultiplier = 1.15f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_disembarkRing);
    }

    private void BuildGalleonSuperstructureAndVerletSails(bool usingWebShip)
    {
        var woodShader = GlbHelper.LoadShader("res://shaders/ship_wood.gdshader");
        Material darkOakMat;
        if (woodShader != null)
        {
            _darkOakShaderMat = new ShaderMaterial { Shader = woodShader };
            _darkOakShaderMat.SetShaderParameter("u_base_wood_color", Color.FromHtml("#4e311d"));
            _darkOakShaderMat.SetShaderParameter("u_grain_dark_color", Color.FromHtml("#2b190d"));
            _darkOakShaderMat.SetShaderParameter("u_weather_tint", Color.FromHtml("#5c5349"));
            _darkOakShaderMat.SetShaderParameter("u_base_roughness", 0.62f);
            _darkOakShaderMat.SetShaderParameter("u_weathering", 0.36f);
            darkOakMat = _darkOakShaderMat;
        }
        else
        {
            darkOakMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#4a2f1d"),
                Roughness = 0.68f,
            };
        }

        // Weathered naval bronze/brass with realistic metallic sheen and subtle patina roughness
        var brassMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#b88e3e"),
            Metallic = 0.82f,
            Roughness = 0.32f,
        };

        var sailShader = GlbHelper.LoadShader("res://shaders/sail_fabric.gdshader");
        Material canvasMat;
        Material pennantMat;
        if (sailShader != null)
        {
            _sailCanvasShaderMat = new ShaderMaterial { Shader = sailShader };
            _sailCanvasShaderMat.SetShaderParameter("u_albedo_color", Color.FromHtml("#f3ead8"));
            _sailCanvasShaderMat.SetShaderParameter("u_seam_color", Color.FromHtml("#cbbda2"));
            _sailCanvasShaderMat.SetShaderParameter("u_backlight_tint", Color.FromHtml("#6e5e44"));
            _sailCanvasShaderMat.SetShaderParameter("u_weave_scale", 52.0f);
            _sailCanvasShaderMat.SetShaderParameter("u_panel_count", 7.0f);
            _sailCanvasShaderMat.SetShaderParameter("u_roughness", 0.82f);
            _sailCanvasShaderMat.SetShaderParameter("u_weathering", 0.28f);
            canvasMat = _sailCanvasShaderMat;

            _pennantShaderMat = new ShaderMaterial { Shader = sailShader };
            _pennantShaderMat.SetShaderParameter("u_albedo_color", Color.FromHtml("#b52424"));
            _pennantShaderMat.SetShaderParameter("u_seam_color", Color.FromHtml("#7d1616"));
            _pennantShaderMat.SetShaderParameter("u_backlight_tint", Color.FromHtml("#661414"));
            _pennantShaderMat.SetShaderParameter("u_weave_scale", 38.0f);
            _pennantShaderMat.SetShaderParameter("u_panel_count", 2.0f);
            _pennantShaderMat.SetShaderParameter("u_roughness", 0.74f);
            _pennantShaderMat.SetShaderParameter("u_weathering", 0.22f);
            pennantMat = _pennantShaderMat;
        }
        else
        {
            canvasMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#f3ead8"),
                Roughness = 0.82f,
                Metallic = 0.0f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                RimEnabled = true,
                Rim = 0.22f,
                RimTint = 0.25f,
            };
            pennantMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#b52424"),
                Roughness = 0.74f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                RimEnabled = true,
                Rim = 0.26f,
            };
        }

        // Raised quarterdeck helm wheel right in front of the cat captain (aft Z = +0.52)
        _helmWheel = new Node3D { Position = new Vector3(0f, 1.85f, 0.52f) };
        _helmWheel.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.30f, OuterRadius = 0.37f, Rings = 16, RingSegments = 8 },
            RotationDegrees = new Vector3(90f, 0f, 0f),
            MaterialOverride = darkOakMat,
        });
        for (int sp = 0; sp < 4; sp++)
        {
            _helmWheel.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.024f, BottomRadius = 0.024f, Height = 0.92f, RadialSegments = 8 },
                RotationDegrees = new Vector3(0f, 0f, sp * 45f),
                MaterialOverride = brassMat,
            });
        }
        _hullPivot.AddChild(_helmWheel);

        if (!usingWebShip)
        {
            float[] cannonZ = { -1.35f, -0.15f, 1.05f };
            foreach (float cz in cannonZ)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    _hullPivot.AddChild(new MeshInstance3D
                    {
                        Mesh = new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.15f, Height = 0.78f, RadialSegments = 10 },
                        Position = new Vector3(side * 1.72f, 1.15f, cz),
                        RotationDegrees = new Vector3(0f, 0f, side * 90f),
                        MaterialOverride = brassMat,
                    });
                }
            }
        }

        // 1. GRAND-VOILE (Mainsail: 15x15 = 225 particles, 1204 constraints, width 4.1m, height 2.65m)
        _mainYardPivot = new Node3D { Position = new Vector3(0f, usingWebShip ? 4.45f : 4.15f, -0.45f) };
        _mainYardPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.09f, Height = 4.6f, RadialSegments = 10 },
            RotationDegrees = new Vector3(0f, 0f, 90f),
            MaterialOverride = darkOakMat,
        });
        _mainSailCloth = new ClothMeshNode3D { Name = "VerletMainsail" };
        var mainSolver = ClothVerletCore.CreateMainsailPreset();
        mainSolver.AddOrUpdateVerticalCylinderCollider(0, centerX: 0f, centerZ: 0.26f, radius: 0.26f);
        _mainSailCloth.InitializeWithSolver(mainSolver, canvasMat);
        _mainYardPivot.AddChild(_mainSailCloth);
        _hullPivot.AddChild(_mainYardPivot);

        // 2. HUNIER (Topsail: 13x11 = 143 particles, 742 constraints, width 3.1m, height 1.75m)
        _topYardPivot = new Node3D { Position = new Vector3(0f, usingWebShip ? 6.25f : 5.75f, -0.45f) };
        _topYardPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.055f, BottomRadius = 0.07f, Height = 3.45f, RadialSegments = 10 },
            RotationDegrees = new Vector3(0f, 0f, 90f),
            MaterialOverride = darkOakMat,
        });
        _topSailCloth = new ClothMeshNode3D { Name = "VerletTopsail" };
        var topSolver = ClothVerletCore.CreateTopsailPreset();
        topSolver.AddOrUpdateVerticalCylinderCollider(0, centerX: 0f, centerZ: 0.22f, radius: 0.22f);
        _topSailCloth.InitializeWithSolver(topSolver, canvasMat);
        _topYardPivot.AddChild(_topSailCloth);
        _hullPivot.AddChild(_topYardPivot);

        // 3. MISAINE (Foresail: 13x13 = 169 particles, 888 constraints, width 2.85m, height 1.95m)
        _foreYardPivot = new Node3D { Position = new Vector3(0f, usingWebShip ? 3.65f : 3.35f, -2.55f) };
        _foreYardPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.055f, BottomRadius = 0.07f, Height = 3.2f, RadialSegments = 10 },
            RotationDegrees = new Vector3(0f, 0f, 90f),
            MaterialOverride = darkOakMat,
        });
        _foreSailCloth = new ClothMeshNode3D { Name = "VerletForesail" };
        var foreSolver = ClothVerletCore.CreateForesailPreset();
        foreSolver.AddOrUpdateVerticalCylinderCollider(0, centerX: 0f, centerZ: 0.22f, radius: 0.22f);
        _foreSailCloth.InitializeWithSolver(foreSolver, canvasMat);
        _foreYardPivot.AddChild(_foreSailCloth);
        _hullPivot.AddChild(_foreYardPivot);

        // 4. PAVILLON (Pennant: 12x5 = 60 particles, 273 constraints, length 1.65m, height 0.45m)
        _pennantPivot = new Node3D { Position = new Vector3(0f, usingWebShip ? 6.95f : 6.25f, -0.45f) };
        _pennantCloth = new ClothMeshNode3D { Name = "VerletPennant" };
        var pennantSolver = ClothVerletCore.CreatePennantPreset();
        _pennantCloth.InitializeWithSolver(pennantSolver, pennantMat);
        _pennantPivot.AddChild(_pennantCloth);
        _hullPivot.AddChild(_pennantPivot);
    }

    private void BuildSculpted3DBowWaves()
    {
        _bowWaveRoot = new Node3D { Name = "Sculpted3DBowWaves", Visible = false };
        _bowWaveMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.84f, 0.96f, 0.99f, 0.52f),
            Roughness = 0.12f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };

        var curlingWaveMesh = BuildCurlingBowWaveMesh();
        _portBowWaveCrest = new MeshInstance3D
        {
            Mesh = curlingWaveMesh,
            Position = new Vector3(-0.92f, 0.04f, -3.45f),
            RotationDegrees = new Vector3(0f, -21f, 0f),
            MaterialOverride = _bowWaveMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _stbdBowWaveCrest = new MeshInstance3D
        {
            Mesh = curlingWaveMesh,
            Position = new Vector3(0.92f, 0.04f, -3.45f),
            RotationDegrees = new Vector3(0f, 21f, 0f),
            Scale = new Vector3(-1f, 1f, 1f),
            MaterialOverride = _bowWaveMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _bowWaveRoot.AddChild(_portBowWaveCrest);
        _bowWaveRoot.AddChild(_stbdBowWaveCrest);
        _shipRoot.AddChild(_bowWaveRoot);
    }

    private static ArrayMesh BuildCurlingBowWaveMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int segsZ = 12;
        const int segsU = 7;
        Vector3[,] pts = new Vector3[segsZ + 1, segsU + 1];

        for (int iz = 0; iz <= segsZ; iz++)
        {
            float tz = iz / (float)segsZ;
            float z = tz * 3.8f;
            float archHeight = Mathf.Sin(Mathf.Pow(tz, 0.68f) * Mathf.Pi) * 0.44f;
            float spreadX = -tz * 1.28f;
            for (int iu = 0; iu <= segsU; iu++)
            {
                float tu = iu / (float)segsU;
                float curlX = spreadX - Mathf.Pow(tu, 1.35f) * (0.36f + tz * 0.42f);
                float curlY = Mathf.Sin(tu * Mathf.Pi * 0.80f) * archHeight - (1f - tu) * 0.06f;
                pts[iz, iu] = new Vector3(curlX, curlY, z);
            }
        }

        for (int iz = 0; iz < segsZ; iz++)
        {
            for (int iu = 0; iu < segsU; iu++)
            {
                st.AddVertex(pts[iz, iu]);
                st.AddVertex(pts[iz, iu + 1]);
                st.AddVertex(pts[iz + 1, iu + 1]);

                st.AddVertex(pts[iz, iu]);
                st.AddVertex(pts[iz + 1, iu + 1]);
                st.AddVertex(pts[iz + 1, iu]);
            }
        }
        st.GenerateNormals();
        return st.Commit();
    }

    private void BuildSwingingSternLantern()
    {
        var ironMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#24201c"),
            Metallic = 0.78f,
            Roughness = 0.42f,
        };
        var glassMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#ffe4ad"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#f59e0b"),
            EmissionEnergyMultiplier = 1.85f,
            Roughness = 0.18f,
        };

        _hullPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.05f, Height = 1.45f, RadialSegments = 8 },
            Position = new Vector3(0f, 2.45f, 3.45f),
            RotationDegrees = new Vector3(-20f, 0f, 0f),
            MaterialOverride = ironMat,
        });

        _lanternPivot = new Node3D { Position = new Vector3(0f, 3.05f, 3.72f) };
        _lanternPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.02f, Height = 0.48f, RadialSegments = 6 },
            Position = new Vector3(0f, -0.24f, 0f),
            MaterialOverride = ironMat,
        });
        _lanternPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.16f, BottomRadius = 0.12f, Height = 0.34f, RadialSegments = 8 },
            Position = new Vector3(0f, -0.58f, 0f),
            MaterialOverride = glassMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        _lanternPivot.AddChild(new OmniLight3D
        {
            Position = new Vector3(0f, -0.58f, 0f),
            LightColor = Color.FromHtml("#ffcf75"),
            LightEnergy = 1.45f,
            OmniRange = 12.5f,
            ShadowEnabled = true,
        });
        _hullPivot.AddChild(_lanternPivot);
    }

    private void BuildBowSpray()
    {
        // Fine physically shaded sea-spray mist droplets (never giant opaque unshaded spheres)
        var dropMesh = new SphereMesh { Radius = 0.068f, RadialSegments = 6, Rings = 4 };
        _sprayMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.92f, 0.98f, 1.0f, 0.56f),
            Roughness = 0.14f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        dropMesh.Material = _sprayMat;
        _sprayMm = new MultiMesh
        {
            Mesh = dropMesh,
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            InstanceCount = SprayCount,
        };
        _sprayMesh = new MultiMeshInstance3D
        {
            Multimesh = _sprayMm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _shipRoot.AddChild(_sprayMesh);

        var rng = new RandomNumberGenerator { Seed = 9182 };
        for (int i = 0; i < SprayCount; i++)
        {
            _sprayPhases[i] = i / (float)SprayCount;
            _sprayRandoms[i] = new Vector3(
                rng.RandfRange(0.75f, 1.35f),
                rng.RandfRange(0.70f, 1.40f),
                rng.RandfRange(-0.45f, 0.45f));
        }
    }

    public void Sync(GameState state, WeatherController weather, float dt)
    {
        bool visible = state.ZoneId == "overworld";
        Visible = visible;
        if (!visible) return;

        _time += dt;
        var s = state.Ship;

        float waveBoost = Mathf.Clamp(weather.WaveAmplitude, 0.75f, 1.75f);
        float speedRatio = Mathf.Clamp((float)System.Math.Abs(s.Speed) / 15.6f, 0f, 1f);

        // Hydrodynamic hull response: 4-point Gerstner buoyancy + dynamic speed bow-rise (planing trim) + turn banking
        float targetHeave = (float)s.BobY * waveBoost + speedRatio * 0.045f;
        float dynamicBowRise = speedRatio * speedRatio * 0.048f; // Bow lifts slightly as hull planes over water
        float targetPitch = (float)s.Pitch * waveBoost + dynamicBowRise;
        float targetTurnBank = -(float)s.Rudder * speedRatio * 0.085f;
        float targetRoll = (float)s.Roll * waveBoost + targetTurnBank;

        float hullBlend = 1f - Mathf.Exp(-11.5f * Mathf.Max(0.001f, dt));
        _smoothedHeave = Mathf.Lerp(_smoothedHeave, targetHeave, hullBlend);
        _smoothedPitch = Mathf.Lerp(_smoothedPitch, targetPitch, hullBlend);
        _smoothedRoll = Mathf.Lerp(_smoothedRoll, targetRoll, hullBlend);
        _smoothedTurnBank = Mathf.Lerp(_smoothedTurnBank, targetTurnBank, hullBlend);

        _shipRoot.Position = new Vector3((float)s.X, (float)ShorelineNavigation.WaterLevelY + _smoothedHeave, (float)s.Z);
        _shipRoot.Rotation = new Vector3(0f, (float)s.Angle, 0f);
        _hullPivot.Rotation = new Vector3(_smoothedPitch, 0f, _smoothedRoll);

        // Update wood & sail wetness from weather + sea spray
        float wake = Mathf.Clamp((float)s.WakeIntensity, 0f, 1f);
        float effectiveWetness = Mathf.Clamp(weather.Wetness + wake * 0.25f, 0f, 1f);
        _darkOakShaderMat?.SetShaderParameter("u_wetness", effectiveWetness);
        _sailCanvasShaderMat?.SetShaderParameter("u_wetness", weather.Wetness * 0.85f);
        _pennantShaderMat?.SetShaderParameter("u_wetness", weather.Wetness * 0.85f);

        // Turn wooden helm wheel smoothly with rudder
        _helmWheel.Rotation = new Vector3(0f, 0f, -(float)s.Rudder * 2.2f);

        // Orient yardarms smoothly toward the trade wind with subtle aerodynamic oscillation
        float yardGust = Mathf.Sin(_time * 1.35f) * 0.025f * (0.4f + weather.WindIntensity);
        float yardYaw = (float)s.SailYardAngle + yardGust;
        _mainYardPivot.Rotation = new Vector3(0f, yardYaw, 0f);
        _topYardPivot.Rotation = new Vector3(0f, yardYaw * 0.96f, 0f);
        _foreYardPivot.Rotation = new Vector3(0f, yardYaw * 0.92f, 0f);

        // Orient masthead pennant pivot into the relative wind
        float relWindYaw = (float)(System.Math.Atan2(System.Math.Cos(s.WindAngle), System.Math.Sin(s.WindAngle)) - s.Angle);
        _pennantPivot.Rotation = new Vector3(0f, relWindYaw - Mathf.Pi * 0.5f, 0f);

        // Step the 4 physical Verlet cloth simulations (Mainsail, Topsail, Foresail, Pennant)
        if (dt > 0.0001f)
        {
            // Natural wind gust breathing so sails tension and relax organically
            float gustWave = 1.0f + 0.14f * Mathf.Sin(_time * 1.85f) + 0.08f * Mathf.Cos(_time * 3.10f);
            float billow = Mathf.Clamp((float)s.SailBillow * gustWave, 0.20f, 1.18f);
            float windMetersPerSec = (3.6f + (float)s.WindStrength * 6.4f + weather.WindIntensity * 4.2f) * (0.62f + billow * 0.74f);
            float forwardPushZ = -windMetersPerSec;
            float crossWindX = Mathf.Sin(relWindYaw - yardYaw) * windMetersPerSec * 0.42f;
            float liftY = 0.62f + billow * 0.92f;

            float shipAccel = (float)((s.Speed - _lastShipSpeed) / System.Math.Max(0.004, dt));
            _lastShipSpeed = s.Speed;

            var sailWind = new System.Numerics.Vector3(crossWindX, liftY, forwardPushZ);
            var sailInertial = new System.Numerics.Vector3(
                Mathf.Clamp(-_smoothedRoll * 4.2f, -4.8f, 4.8f),
                Mathf.Clamp(-_smoothedPitch * 3.4f, -3.8f, 3.8f),
                Mathf.Clamp(shipAccel * 0.30f, -5.5f, 5.5f));
            float sailTurb = (1.25f + (float)s.WindStrength * 1.45f + weather.WindIntensity * 1.35f) * gustWave;

            // Update sail furling/deployment open ratio smoothly
            float openRatio = s.IsSailing ? Mathf.Clamp(0.45f + billow * 0.55f, 0.35f, 1.0f) : 0.28f;
            _mainSailCloth.Solver.UpdateSailOpenRatio(openRatio);
            _topSailCloth.Solver.UpdateSailOpenRatio(openRatio);
            _foreSailCloth.Solver.UpdateSailOpenRatio(openRatio);

            _mainSailCloth.Solver.SetExternalForces(sailWind, sailInertial, sailTurb);
            _mainSailCloth.StepAndUpload(dt);

            _topSailCloth.Solver.SetExternalForces(sailWind * 1.10f, sailInertial, sailTurb * 1.12f);
            _topSailCloth.StepAndUpload(dt);

            _foreSailCloth.Solver.SetExternalForces(sailWind * 1.04f, sailInertial, sailTurb * 1.06f);
            _foreSailCloth.StepAndUpload(dt);

            var pennantWind = new System.Numerics.Vector3(windMetersPerSec * 1.40f + (float)s.Speed * 0.52f, 0.42f, Mathf.Sin(_time * 4.2f) * 0.65f);
            _pennantCloth.Solver.SetExternalForces(pennantWind, sailInertial * 0.45f, sailTurb * 1.65f);
            _pennantCloth.StepAndUpload(dt);
        }

        // Swinging pendular stern lantern reacting to sea roll & pitch
        _lanternPivot.Rotation = new Vector3((float)s.LanternSwingZ, 0f, (float)s.LanternSwingX);

        // Update 3D sculpted translucent Kelvin bow-wave water crests
        _bowWaveRoot.Visible = wake > 0.08f;
        if (_bowWaveRoot.Visible)
        {
            float bowScale = 0.50f + wake * 0.80f;
            float surge = Mathf.Sin(_time * 8.2f) * 0.05f * wake;
            _portBowWaveCrest.Scale = new Vector3(bowScale, bowScale + surge, bowScale);
            _stbdBowWaveCrest.Scale = new Vector3(-bowScale, bowScale - surge, bowScale);
            _bowWaveMat.AlbedoColor = new Color(0.84f, 0.96f, 0.99f, Mathf.Clamp(wake * 0.58f, 0.08f, 0.62f));
        }

        // Update trajectory-driven persistent world-space wake buffer (fed to ocean_water.gdshader)
        UpdateTrajectoryWakeBuffer(s, wake, dt);

        // Update fine physically shaded bow spray mist droplets
        _sprayMesh.Visible = wake > 0.14f;
        if (_sprayMesh.Visible)
        {
            _sprayMat.AlbedoColor = new Color(0.92f, 0.98f, 1.0f, Mathf.Clamp(wake * 0.62f, 0.12f, 0.62f));
            for (int i = 0; i < SprayCount; i++)
            {
                Vector3 rnd = _sprayRandoms[i];
                float t = (_time * (1.55f + wake * 0.95f) * rnd.X + _sprayPhases[i]) % 1.0f;
                float side = (i & 1) == 0 ? 1f : -1f;
                // Parabolic trajectory bursting outward from the Kelvin bow wave and drifting aft
                float x = side * (0.78f + t * 2.15f * rnd.Y);
                float y = (4.0f * t * (1.0f - t)) * (0.65f + wake * 0.75f * rnd.Y) - t * 0.18f;
                float z = -3.75f + t * 3.4f + rnd.Z * 0.4f;
                float sc = Mathf.Sin(t * Mathf.Pi) * (0.55f + wake * 0.65f);
                _sprayMm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * sc), new Vector3(x, y, z)));
            }
        }

        // Highlight safe disembark spot on nearby beach when sailing
        bool showLanding = s.IsSailing && s.DisembarkStatus.CanDisembark && s.DisembarkStatus.LandingPos.HasValue;
        _disembarkRing.Visible = showLanding;
        if (showLanding)
        {
            var lp = s.DisembarkStatus.LandingPos!.Value;
            _disembarkRing.Position = new Vector3((float)lp.X, 0.16f, (float)lp.Z);
            float pulse = 1.0f + Mathf.Sin(_time * 4.2f) * 0.08f;
            _disembarkRing.Scale = new Vector3(pulse, 1f, pulse);
        }
    }

    private void UpdateTrajectoryWakeBuffer(ShipState s, float wake, float dt)
    {
        // 1. Age and naturally dissipate all active trajectory nodes
        for (int i = 0; i < MaxWakeTrailNodes; i++)
        {
            if (!_wakeTrail[i].Active) continue;
            _wakeTrail[i].Age += dt;
            if (_wakeTrail[i].Age >= _wakeTrail[i].MaxAge)
            {
                _wakeTrail[i].Active = false;
            }
        }

        // 2. Record new trajectory nodes ONLY when the boat actually moves through water
        Vector2 sternWorld = new(
            (float)(s.X + System.Math.Sin(s.Angle) * 1.85),
            (float)(s.Z + System.Math.Cos(s.Angle) * 1.85));

        if (wake > 0.04f && System.Math.Abs(s.Speed) > 0.35)
        {
            if (!_hasRecordedWakePos)
            {
                _lastRecordedWakePos = sternWorld;
                _hasRecordedWakePos = true;
                PushWakeTrailNode(sternWorld, (float)s.Angle, wake);
            }
            else
            {
                float distMoved = sternWorld.DistanceTo(_lastRecordedWakePos);
                if (distMoved >= 1.35f)
                {
                    _lastRecordedWakePos = sternWorld;
                    PushWakeTrailNode(sternWorld, (float)s.Angle, wake);
                }
            }
        }
        else if (System.Math.Abs(s.Speed) < 0.15)
        {
            _hasRecordedWakePos = false;
        }

        // 3. Pack active nodes ordered from newest (0) to oldest into _shaderWakeArray
        int count = 0;
        for (int i = 0; i < MaxWakeTrailNodes; i++)
        {
            ref var n = ref _wakeTrail[i];
            if (!n.Active) continue;
            float lifeRatio = Mathf.Clamp(1.0f - (n.Age / n.MaxAge), 0f, 1f);
            // Smooth quadratic dissipation curve so old wake disturbances fade naturally into the sea
            float remStrength = n.InitialStrength * lifeRatio * lifeRatio;
            if (remStrength <= 0.01f) continue;

            _shaderWakeArray[count] = new Vector4(n.WorldPosXZ.X, n.WorldPosXZ.Y, n.HeadingRad, remStrength);
            count++;
        }
        ActiveWakeNodeCount = count;
        for (int i = count; i < MaxWakeTrailNodes; i++)
        {
            _shaderWakeArray[i] = Vector4.Zero;
        }
    }

    private void PushWakeTrailNode(Vector2 worldPosXZ, float headingRad, float wakeIntensity)
    {
        // Shift existing nodes down by 1 so index 0 is always the freshest disturbance behind the stern
        for (int i = MaxWakeTrailNodes - 1; i > 0; i--)
        {
            _wakeTrail[i] = _wakeTrail[i - 1];
        }
        _wakeTrail[0] = new WakeTrailNode
        {
            WorldPosXZ = worldPosXZ,
            HeadingRad = headingRad,
            InitialStrength = Mathf.Clamp(wakeIntensity, 0.05f, 1.0f),
            Age = 0f,
            MaxAge = 3.2f + wakeIntensity * 2.6f,
            Active = true,
        };
    }
}
