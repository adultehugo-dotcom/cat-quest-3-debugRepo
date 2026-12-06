using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Renders the enlarged Grand Realistic Galleon (~9.2m) with:
/// - Poly Haven CC0 wooden sailing ship (galleon_pinnace.gltf) or upgraded multi-mast galleon fallback
/// - Wind-reactive articulated sails that orient toward the trade wind & billow dynamically
/// - Swinging pendular stern lantern + warm deck illumination
/// - Raised quarterdeck where the cat captain stands clearly visible
/// - Persistent curved V-shaped foam wake trail + heavy crashing bow spray + disembark beacon
/// </summary>
public partial class ShipRenderer : Node3D
{
    private Node3D _shipRoot = null!;
    private Node3D _hullPivot = null!;
    private Node3D _mainYardPivot = null!;
    private Node3D _foreYardPivot = null!;
    private MeshInstance3D _mainSailMesh = null!;
    private MeshInstance3D _foreSailMesh = null!;
    private MeshInstance3D _pennantMesh = null!;
    private Node3D _lanternPivot = null!;
    private Node3D _helmWheel = null!;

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
            // Hide frozen static sails from the GLTF so our dynamic wind-orienting, billowing sails take over cleanly!
            foreach (var mi in webShip.Meshes)
            {
                if (mi.Name.ToString().Contains("sail", StringComparison.OrdinalIgnoreCase))
                    mi.Visible = false;
            }
            _hullPivot.AddChild(webShip.Wrapper);
        }
        else
        {
            // Fallback: enlarged realistic galleon hull based on sail_ship.glb (~9.0m) + rich wooden detailing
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

        BuildGalleonSuperstructureAndSails(usingWebShip);
        BuildSwingingSternLantern();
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

    private void BuildGalleonSuperstructureAndSails(bool usingWebShip)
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
            AlbedoColor = Color.FromHtml("#f3ead8"),
            Roughness = 0.88f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var pennantMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#c82828"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#991b1b"),
            EmissionEnergyMultiplier = 0.25f,
            Roughness = 0.72f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };

        // Raised quarterdeck helm wheel right in front of the cat captain (aft Z = +0.55)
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

        // Side brass cannon barrels on fallback hull (ship_pinnace already has authentic realistic hull details)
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

        // Dynamic Wind-Reactive Main Sail Yardarm (rotates into the wind & billows!)
        _mainYardPivot = new Node3D { Position = new Vector3(0f, usingWebShip ? 4.45f : 4.15f, -0.45f) };
        _mainYardPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.09f, Height = 4.6f, RadialSegments = 8 },
            RotationDegrees = new Vector3(0f, 0f, 90f),
            MaterialOverride = darkOakMat,
        });
        _mainSailMesh = new MeshInstance3D
        {
            Mesh = BuildBillowingSailMesh(4.1f, 2.65f, 0.58f),
            Position = new Vector3(0f, -1.35f, 0f),
            MaterialOverride = canvasMat,
        };
        _mainYardPivot.AddChild(_mainSailMesh);
        _hullPivot.AddChild(_mainYardPivot);

        // Dynamic Fore Sail Yardarm
        _foreYardPivot = new Node3D { Position = new Vector3(0f, usingWebShip ? 3.65f : 3.35f, -2.55f) };
        _foreYardPivot.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.055f, BottomRadius = 0.07f, Height = 3.2f, RadialSegments = 8 },
            RotationDegrees = new Vector3(0f, 0f, 90f),
            MaterialOverride = darkOakMat,
        });
        _foreSailMesh = new MeshInstance3D
        {
            Mesh = BuildBillowingSailMesh(2.85f, 1.95f, 0.44f),
            Position = new Vector3(0f, -1.0f, 0f),
            MaterialOverride = canvasMat,
        };
        _foreYardPivot.AddChild(_foreSailMesh);
        _hullPivot.AddChild(_foreYardPivot);

        // Main mast fluttering crimson pennant showing real-time wind direction
        _pennantMesh = new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(0.06f, 0.55f, 1.65f) },
            Position = new Vector3(0f, usingWebShip ? 6.85f : 5.45f, -0.45f),
            RotationDegrees = new Vector3(90f, 0f, 0f),
            MaterialOverride = pennantMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _hullPivot.AddChild(_pennantMesh);
    }

    private static ArrayMesh BuildBillowingSailMesh(float width, float height, float bellyDepth)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int cols = 8;
        const int rows = 6;

        Vector3[,] pts = new Vector3[rows + 1, cols + 1];
        for (int r = 0; r <= rows; r++)
        {
            float v = r / (float)rows; // 0 = top spar, 1 = bottom edge
            float y = (0.5f - v) * height;
            float vBelly = Mathf.Sin(v * Mathf.Pi);
            for (int c = 0; c <= cols; c++)
            {
                float u = c / (float)cols;
                float x = (u - 0.5f) * width;
                float uBelly = Mathf.Sin(u * Mathf.Pi);
                // Curve forward (-Z is ship bow!) when catching wind!
                float z = -vBelly * (0.45f + 0.55f * uBelly) * bellyDepth;
                pts[r, c] = new Vector3(x, y, z);
            }
        }

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                st.AddVertex(pts[r, c]);
                st.AddVertex(pts[r, c + 1]);
                st.AddVertex(pts[r + 1, c + 1]);

                st.AddVertex(pts[r, c]);
                st.AddVertex(pts[r + 1, c + 1]);
                st.AddVertex(pts[r + 1, c]);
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

        // Hanging brass bracket on the stern taffrail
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
        });
        _hullPivot.AddChild(_lanternPivot);
    }

    private void BuildPersistentFoamWake()
    {
        var wakeQuad = new QuadMesh { Size = new Vector2(1.55f, 1.55f) };
        for (int i = 0; i < WakeRibbonCount; i++)
        {
            var mat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.94f, 0.99f, 1.0f, 0f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };
            var mi = new MeshInstance3D
            {
                Mesh = wakeQuad,
                RotationDegrees = new Vector3(-90f, 0f, 0f),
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

        // Orient yardarms smoothly toward the trade wind & inflate sails dynamically!
        float yardYaw = (float)s.SailYardAngle;
        float billow = Mathf.Clamp((float)s.SailBillow, 0.2f, 1.15f);
        float flutter = Mathf.Sin(_time * (5.5f + (float)s.WindStrength * 4.0f)) * (0.04f + (1f - billow) * 0.08f);
        _mainYardPivot.Rotation = new Vector3(0f, yardYaw, 0f);
        _foreYardPivot.Rotation = new Vector3(0f, yardYaw * 0.92f, 0f);
        _mainSailMesh.Scale = new Vector3(1f, 1f, 0.55f + billow * 0.95f + flutter);
        _foreSailMesh.Scale = new Vector3(1f, 1f, 0.55f + billow * 0.92f - flutter);

        // Masthead crimson pennant points cleanly downwind!
        float relWindYaw = (float)(System.Math.Atan2(System.Math.Cos(s.WindAngle), System.Math.Sin(s.WindAngle)) - s.Angle);
        _pennantMesh.Rotation = new Vector3(Mathf.Pi * 0.5f, relWindYaw + Mathf.Sin(_time * 8.5f) * 0.14f, 0f);

        // Swinging pendular stern lantern reacting to sea roll & pitch
        _lanternPivot.Rotation = new Vector3((float)s.LanternSwingZ, 0f, (float)s.LanternSwingX);

        // Spawn persistent curved V-wake foam puffs in world space as the galleon moves
        float wake = Mathf.Clamp((float)s.WakeIntensity, 0f, 1f);
        if (wake > 0.10f)
        {
            _wakeSpawnAccum += dt * (4.5f + wake * 8.5f);
            while (_wakeSpawnAccum >= 1f)
            {
                _wakeSpawnAccum -= 1f;
                SpawnWakePair(s, wake);
            }
        }

        // Update existing world-space wake foam puffs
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
            float sc = w.BaseScale * (0.65f + u * 2.45f);
            w.Mesh.Scale = new Vector3(sc, sc, 1f);
            w.Mat.AlbedoColor = new Color(0.93f, 0.98f, 1.0f, (1f - u) * (1f - u) * 0.58f);
        }

        // Heavy crashing bow spray droplets slicing through ocean waves
        _sprayMesh.Visible = wake > 0.18f;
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
            drop.Mesh.RotationDegrees = new Vector3(-90f, (float)GD.RandRange(0.0, 360.0), 0f);
            drop.Mesh.Visible = true;
            drop.Age = 0f;
            drop.MaxAge = 1.55f + wake * 0.85f;
            drop.BaseScale = 0.75f + wake * 0.70f;
            drop.Mat.AlbedoColor = new Color(0.94f, 0.99f, 1.0f, 0.56f * wake);
        }
    }
}
