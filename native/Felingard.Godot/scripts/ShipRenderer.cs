using Felingard.Core.Models;
using Felingard.Core.Physics;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Renders the enlarged Grand Realistic Galleon (~9.4m) with:
/// - Poly Haven CC0 wooden sailing ship (galleon_pinnace.gltf) or upgraded multi-mast galleon fallback
/// - 4 real-time Verlet physical cloth simulations:
///   1) Grand-Voile (Mainsail 15x15 = 225 particles, 1204 constraints)
///   2) Hunier (Topsail 13x11 = 143 particles, 742 constraints)
///   3) Misaine (Foresail 13x13 = 169 particles, 888 constraints)
///   4) Pavillon (Pennant 12x5 = 60 particles, 273 constraints)
/// - 3D sculpted curling Kelvin bow-wave crests + persistent curved V-shaped foam wake trail + heavy crashing bow spray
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

    // 3D sculpted curling Kelvin bow-wave crests flanking port & starboard bow
    private Node3D _bowWaveRoot = null!;
    private MeshInstance3D _portBowWaveCrest = null!;
    private MeshInstance3D _stbdBowWaveCrest = null!;
    private StandardMaterial3D _bowWaveMat = null!;

    // Persistent world-space curved foam wake ribbons (left & right stern trails)
    private const int WakeRibbonCount = 34;
    private readonly WakeDrop[] _wakeDrops = new WakeDrop[WakeRibbonCount];
    private int _wakeCursor;
    private float _wakeSpawnAccum;

    private struct WakeDrop
    {
        public MeshInstance3D Mesh;
        public StandardMaterial3D Mat;
        public float Age;
        public float MaxAge;
        public float BaseScale;
    }

    // Crashing bow spray droplets
    private MultiMeshInstance3D _sprayMesh = null!;
    private MultiMesh _sprayMm = null!;
    private const int SprayCount = 36;
    private readonly float[] _sprayPhases = new float[SprayCount];

    private MeshInstance3D _disembarkRing = null!;
    private float _time;
    private double _lastShipSpeed;

    public void Initialize()
    {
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
            yOffset: -0.30f,
            castShadow: true,
            hardenVisibility: true);

        bool usingWebShip = webShip != null;
        if (webShip != null)
        {
            // Hide frozen static sails from the GLTF so our 4 real-time Verlet physical cloth sails take over cleanly!
            foreach (var mi in webShip.Meshes)
            {
                if (mi.Name.ToString().Contains("sail", StringComparison.OrdinalIgnoreCase))
                    mi.Visible = false;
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
        BuildPersistentFoamWake();
        BuildBowSpray();

        // Glowing disembark target ring on nearby sandy beach
        _disembarkRing = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 1.05f, OuterRadius = 1.28f, Rings = 24, RingSegments = 8 },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#4ade80"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#22c55e"),
                EmissionEnergyMultiplier = 2.1f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_disembarkRing);
    }

    private void BuildGalleonSuperstructureAndVerletSails(bool usingWebShip)
    {
        var darkOakMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#4a2f1d"),
            Roughness = 0.78f,
        };
        var brassMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#c79b42"),
            Metallic = 0.72f,
            Roughness = 0.34f,
        };
        var canvasMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#f5ecd8"),
            Roughness = 0.84f,
            Metallic = 0.02f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RimEnabled = true,
            Rim = 0.26f,
            RimTint = 0.30f,
        };
        var pennantMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#c82828"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#991b1b"),
            EmissionEnergyMultiplier = 0.24f,
            Roughness = 0.68f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RimEnabled = true,
            Rim = 0.32f,
        };

        // Raised quarterdeck helm wheel right in front of the cat captain (aft Z = +0.52)
        _helmWheel = new Node3D { Position = new Vector3(0f, 1.85f, 0.52f) };
        _helmWheel.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.30f, OuterRadius = 0.37f, Rings = 14, RingSegments = 6 },
            RotationDegrees = new Vector3(90f, 0f, 0f),
            MaterialOverride = darkOakMat,
        });
        for (int sp = 0; sp < 4; sp++)
        {
            _helmWheel.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 0.92f, RadialSegments = 6 },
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
                        Mesh = new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.15f, Height = 0.78f, RadialSegments = 8 },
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
            Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.09f, Height = 4.6f, RadialSegments = 8 },
            RotationDegrees = new Vector3(0f, 0f, 90f),
            MaterialOverride = darkOakMat,
        });
        _mainSailCloth = new ClothMeshNode3D { Name = "VerletMainsail" };
        var mainSolver = ClothVerletCore.CreateMainsailPreset();
        // Vertical mast cylinder collider behind the sail (Z = +0.26) so backing wind never pushes cloth through the mast
        mainSolver.AddOrUpdateVerticalCylinderCollider(0, centerX: 0f, centerZ: 0.26f, radius: 0.26f);
        _mainSailCloth.InitializeWithSolver(mainSolver, canvasMat);
        _mainYardPivot.AddChild(_mainSailCloth);
        _hullPivot.AddChild(_mainYardPivot);

        // 2. HUNIER (Topsail: 13x11 = 143 particles, 742 constraints, width 3.1m, height 1.75m)
        _topYardPivot = new Node3D { Position = new Vector3(0f, usingWebShip ? 6.25f : 5.75f, -0.45f) };
        _topYardPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.055f, BottomRadius = 0.07f, Height = 3.45f, RadialSegments = 8 },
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
            Mesh = new CylinderMesh { TopRadius = 0.055f, BottomRadius = 0.07f, Height = 3.2f, RadialSegments = 8 },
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
            AlbedoColor = new Color(0.88f, 0.97f, 1.0f, 0.78f),
            EmissionEnabled = true,
            Emission = new Color(0.72f, 0.94f, 1.0f),
            EmissionEnergyMultiplier = 0.35f,
            Roughness = 0.18f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };

        var curlingWaveMesh = BuildCurlingBowWaveMesh();
        _portBowWaveCrest = new MeshInstance3D
        {
            Mesh = curlingWaveMesh,
            Position = new Vector3(-0.95f, 0.08f, -3.45f),
            RotationDegrees = new Vector3(0f, -24f, 0f),
            MaterialOverride = _bowWaveMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _stbdBowWaveCrest = new MeshInstance3D
        {
            Mesh = curlingWaveMesh,
            Position = new Vector3(0.95f, 0.08f, -3.45f),
            RotationDegrees = new Vector3(0f, 24f, 0f),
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
        const int segsZ = 10;
        const int segsU = 6;
        Vector3[,] pts = new Vector3[segsZ + 1, segsU + 1];

        for (int iz = 0; iz <= segsZ; iz++)
        {
            float tz = iz / (float)segsZ; // 0 = bow tip, 1 = midship trail
            float z = tz * 4.4f;
            float archHeight = Mathf.Sin(Mathf.Pow(tz, 0.65f) * Mathf.Pi) * 0.62f;
            float spreadX = -tz * 1.45f;
            for (int iu = 0; iu <= segsU; iu++)
            {
                float tu = iu / (float)segsU; // 0 = water surface base, 1 = curling lip crest
                float curlX = spreadX - Mathf.Pow(tu, 1.4f) * (0.45f + tz * 0.55f);
                float curlY = Mathf.Sin(tu * Mathf.Pi * 0.78f) * archHeight - (1f - tu) * 0.08f;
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
        var ironMat = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#26221e"), Metallic = 0.7f, Roughness = 0.45f };
        var glassMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#ffdfa0"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#ffae34"),
            EmissionEnergyMultiplier = 2.6f,
        };

        _hullPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.05f, Height = 1.45f, RadialSegments = 6 },
            Position = new Vector3(0f, 2.45f, 3.45f),
            RotationDegrees = new Vector3(-20f, 0f, 0f),
            MaterialOverride = ironMat,
        });

        _lanternPivot = new Node3D { Position = new Vector3(0f, 3.05f, 3.72f) };
        _lanternPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.02f, Height = 0.48f, RadialSegments = 5 },
            Position = new Vector3(0f, -0.24f, 0f),
            MaterialOverride = ironMat,
        });
        _lanternPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.16f, BottomRadius = 0.12f, Height = 0.34f, RadialSegments = 6 },
            Position = new Vector3(0f, -0.58f, 0f),
            MaterialOverride = glassMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        _lanternPivot.AddChild(new OmniLight3D
        {
            Position = new Vector3(0f, -0.58f, 0f),
            LightColor = Color.FromHtml("#ffcf75"),
            LightEnergy = 1.85f,
            OmniRange = 13.0f,
            ShadowEnabled = true,
        });
        _hullPivot.AddChild(_lanternPivot);
    }

    private void BuildPersistentFoamWake()
    {
        // 3D volumetric flattened foam ellipsoids instead of flat 2D quads
        var wakeRibbonMesh = new CylinderMesh { TopRadius = 0.72f, BottomRadius = 0.92f, Height = 0.11f, RadialSegments = 12 };
        for (int i = 0; i < WakeRibbonCount; i++)
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.94f, 0.99f, 1.0f, 0f),
                EmissionEnabled = true,
                Emission = new Color(0.82f, 0.96f, 1.0f),
                EmissionEnergyMultiplier = 0.22f,
                Roughness = 0.35f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };
            var mi = new MeshInstance3D
            {
                Mesh = wakeRibbonMesh,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false,
            };
            AddChild(mi);
            _wakeDrops[i] = new WakeDrop { Mesh = mi, Mat = mat, Age = 99f, MaxAge = 1.85f, BaseScale = 1f };
        }
    }

    private void BuildBowSpray()
    {
        var dropMesh = new SphereMesh { Radius = 0.16f, RadialSegments = 6, Rings = 4 };
        dropMesh.Material = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.95f, 0.99f, 1.0f, 0.82f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        _sprayMm = new MultiMesh { Mesh = dropMesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = SprayCount };
        _sprayMesh = new MultiMeshInstance3D { Multimesh = _sprayMm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        _shipRoot.AddChild(_sprayMesh);
        for (int i = 0; i < SprayCount; i++)
            _sprayPhases[i] = i / (float)SprayCount;
    }

    public void Sync(GameState state, WeatherController weather, float dt)
    {
        bool visible = state.ZoneId == "overworld";
        Visible = visible;
        if (!visible) return;

        _time += dt;
        var s = state.Ship;

        float waveBoost = Mathf.Clamp(weather.WaveAmplitude, 0.7f, 1.8f);
        float bob = (float)s.BobY * waveBoost;
        _shipRoot.Position = new Vector3((float)s.X, (float)ShorelineNavigation.WaterLevelY + bob, (float)s.Z);
        _shipRoot.Rotation = new Vector3(0f, (float)s.Angle, 0f);
        _hullPivot.Rotation = new Vector3((float)s.Pitch * waveBoost, 0f, (float)s.Roll * waveBoost);

        // Turn wooden helm wheel with rudder!
        _helmWheel.Rotation = new Vector3(0f, 0f, -(float)s.Rudder * 2.2f);

        // Orient yardarms smoothly toward the trade wind
        float yardYaw = (float)s.SailYardAngle;
        _mainYardPivot.Rotation = new Vector3(0f, yardYaw, 0f);
        _topYardPivot.Rotation = new Vector3(0f, yardYaw * 0.96f, 0f);
        _foreYardPivot.Rotation = new Vector3(0f, yardYaw * 0.92f, 0f);

        // Orient masthead pennant pivot into the relative wind
        float relWindYaw = (float)(System.Math.Atan2(System.Math.Cos(s.WindAngle), System.Math.Sin(s.WindAngle)) - s.Angle);
        _pennantPivot.Rotation = new Vector3(0f, relWindYaw - Mathf.Pi * 0.5f, 0f);

        // Step the 4 physical Verlet cloth simulations (Mainsail, Topsail, Foresail, Pennant)
        if (dt > 0.0001f)
        {
            float billow = Mathf.Clamp((float)s.SailBillow, 0.22f, 1.18f);
            float windMetersPerSec = (3.8f + (float)s.WindStrength * 6.5f + weather.WindIntensity * 4.2f) * (0.65f + billow * 0.75f);
            float forwardPushZ = -windMetersPerSec; // -Z in yardarm local space pushes the belly toward the bow!
            float crossWindX = Mathf.Sin(relWindYaw - yardYaw) * windMetersPerSec * 0.38f;
            float liftY = 0.65f + billow * 0.95f;

            float shipAccel = (float)((s.Speed - _lastShipSpeed) / System.Math.Max(0.004, dt));
            _lastShipSpeed = s.Speed;

            var sailWind = new System.Numerics.Vector3(crossWindX, liftY, forwardPushZ);
            var sailInertial = new System.Numerics.Vector3(
                Mathf.Clamp(-(float)s.Roll * 4.5f, -5.0f, 5.0f),
                Mathf.Clamp(-(float)s.Pitch * 3.5f, -4.0f, 4.0f),
                Mathf.Clamp(shipAccel * 0.32f, -6.0f, 6.0f));
            float sailTurb = 1.45f + (float)s.WindStrength * 1.65f + weather.WindIntensity * 1.4f;

            _mainSailCloth.Solver.SetExternalForces(sailWind, sailInertial, sailTurb);
            _mainSailCloth.StepAndUpload(dt);

            _topSailCloth.Solver.SetExternalForces(sailWind * 1.12f, sailInertial, sailTurb * 1.15f);
            _topSailCloth.StepAndUpload(dt);

            _foreSailCloth.Solver.SetExternalForces(sailWind * 1.05f, sailInertial, sailTurb * 1.08f);
            _foreSailCloth.StepAndUpload(dt);

            // Pennant streams along +X in its local wind-aligned pivot space
            var pennantWind = new System.Numerics.Vector3(windMetersPerSec * 1.45f + (float)s.Speed * 0.55f, 0.45f, 0f);
            _pennantCloth.Solver.SetExternalForces(pennantWind, sailInertial * 0.5f, sailTurb * 1.8f);
            _pennantCloth.StepAndUpload(dt);
        }

        // Swinging pendular stern lantern reacting to sea roll & pitch
        _lanternPivot.Rotation = new Vector3((float)s.LanternSwingZ, 0f, (float)s.LanternSwingX);

        // Update 3D sculpted curling Kelvin bow-wave crests
        float wake = Mathf.Clamp((float)s.WakeIntensity, 0f, 1f);
        _bowWaveRoot.Visible = wake > 0.08f;
        if (_bowWaveRoot.Visible)
        {
            float bowScale = 0.55f + wake * 0.85f;
            float surge = Mathf.Sin(_time * 9.5f) * 0.06f * wake;
            _portBowWaveCrest.Scale = new Vector3(bowScale, bowScale + surge, bowScale);
            _stbdBowWaveCrest.Scale = new Vector3(-bowScale, bowScale - surge, bowScale);
            _bowWaveMat.AlbedoColor = new Color(0.90f, 0.98f, 1.0f, Mathf.Clamp(wake * 0.86f, 0.15f, 0.88f));
        }

        // Spawn persistent 3D volumetric V-wake foam cushions in world space as the galleon moves
        if (wake > 0.10f)
        {
            _wakeSpawnAccum += dt * (4.5f + wake * 8.5f);
            while (_wakeSpawnAccum >= 1f)
            {
                _wakeSpawnAccum -= 1f;
                SpawnWakePair(s, wake);
            }
        }

        // Update existing world-space wake foam cushions riding the 6-wave Gerstner surface
        for (int i = 0; i < WakeRibbonCount; i++)
        {
            ref var w = ref _wakeDrops[i];
            if (w.Age >= w.MaxAge) continue;
            w.Age += dt;
            if (w.Age >= w.MaxAge)
            {
                w.Mesh.Visible = false;
                continue;
            }
            float u = w.Age / w.MaxAge;
            float scXZ = w.BaseScale * (0.65f + u * 2.35f);
            float scY = w.BaseScale * (1.15f - u * 0.65f);
            var pos = w.Mesh.Position;
            double waveH = ShipPhysics.SampleOceanWave(pos.X, pos.Z, state.ElapsedTime, weather.WaveAmplitude).Height;
            w.Mesh.Position = new Vector3(pos.X, (float)(ShorelineNavigation.WaterLevelY + waveH + 0.04), pos.Z);
            w.Mesh.Scale = new Vector3(scXZ, scY, scXZ);
            w.Mat.AlbedoColor = new Color(0.93f, 0.98f, 1.0f, (1f - u) * (1f - u) * 0.64f);
        }

        // Heavy crashing bow spray droplets slicing through ocean waves
        _sprayMesh.Visible = wake > 0.16f;
        if (_sprayMesh.Visible)
        {
            for (int i = 0; i < SprayCount; i++)
            {
                float t = (_time * (1.75f + wake * 0.85f) + _sprayPhases[i]) % 1.0f;
                float side = (i & 1) == 0 ? 1f : -1f;
                float x = side * (0.85f + t * 2.55f);
                float y = Mathf.Sin(t * Mathf.Pi) * (0.85f + wake * 0.85f);
                float z = -3.85f + t * 3.8f;
                float sc = (1f - t) * (0.65f + wake * 0.75f);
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

    private void SpawnWakePair(ShipState s, float wake)
    {
        for (int side = -1; side <= 1; side += 2)
        {
            ref var drop = ref _wakeDrops[_wakeCursor];
            _wakeCursor = (_wakeCursor + 1) % WakeRibbonCount;
            var worldPt = ShipPhysics.ShipLocalToWorld(s.X, s.Z, s.Angle, side * 1.65, 3.65);
            drop.Mesh.Position = new Vector3((float)worldPt.X, (float)ShorelineNavigation.WaterLevelY + 0.05f, (float)worldPt.Z);
            drop.Mesh.RotationDegrees = new Vector3(0f, (float)GD.RandRange(0.0, 360.0), 0f);
            drop.Mesh.Visible = true;
            drop.Age = 0f;
            drop.MaxAge = 1.65f + wake * 0.90f;
            drop.BaseScale = 0.78f + wake * 0.72f;
            drop.Mat.AlbedoColor = new Color(0.94f, 0.99f, 1.0f, 0.62f * wake);
        }
    }
}
