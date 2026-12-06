using System.Diagnostics;
using System.Text;
using Felingard.Core.Physics;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Isolated comparative test harness for Phase 1B (Forward+ vs GL Compatibility renderer validation)
/// and Phase 1C (Isolated 5-cloth Verlet physics solver benchmark & visual inspection rig).
/// Toggled at runtime via F10 (Renderer Benchmark) and F11 (Isolated Cloth Physics Rig),
/// or via CLI flags --benchmark-renderer and --test-cloth-rig.
/// </summary>
public partial class RendererBenchmarkHarness : Node3D
{
    public bool RendererTestActive { get; private set; }
    public bool ClothRigActive { get; private set; }

    private Rid _viewportRid;
    private CanvasLayer _hudLayer = null!;
    private PanelContainer _hudPanel = null!;
    private Label _hudLabel = null!;

    // Phase 1B: Isolated 3D material/shadow/transparency/water test pedestals
    private Node3D _rendererPedestalRoot = null!;

    // Phase 1C: Isolated 5-cloth physics test rig (does not touch hero or ship)
    private Node3D _clothRigRoot = null!;
    private ClothMeshNode3D _testCape = null!;
    private ClothMeshNode3D _testMainsail = null!;
    private ClothMeshNode3D _testTopsail = null!;
    private ClothMeshNode3D _testForesail = null!;
    private ClothMeshNode3D _testPennant = null!;
    private float _clothTestTime;
    private float _hudRefreshAccum;

    // Smoothed real-time measurements
    private double _smoothedMainCpuMs = 1.0;
    private double _smoothedRenderCpuMs = 1.0;
    private double _smoothedGpuMs;
    private double _smoothedClothSolverMs;
    private double _smoothedClothUploadMs;
    private long _lastClothGcBytes;

    public void Initialize(Viewport rootViewport)
    {
        _viewportRid = rootViewport.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(_viewportRid, true);

        BuildTelemetryHud();
        BuildRendererComparisonPedestals();
        BuildIsolatedClothTestRig();

        string[] cmdArgs = OS.GetCmdlineArgs();
        foreach (string arg in cmdArgs)
        {
            if (arg == "--benchmark-renderer")
                SetRendererTestActive(true);
            else if (arg == "--test-cloth-rig")
                SetClothRigActive(true);
        }
    }

    public void SetRendererTestActive(bool active)
    {
        RendererTestActive = active;
        _rendererPedestalRoot.Visible = active;
        UpdateHudVisibility();
    }

    public void SetClothRigActive(bool active)
    {
        ClothRigActive = active;
        _clothRigRoot.Visible = active;
        if (active)
        {
            _testCape.Solver.ResetToRestPose();
            _testMainsail.Solver.ResetToRestPose();
            _testTopsail.Solver.ResetToRestPose();
            _testForesail.Solver.ResetToRestPose();
            _testPennant.Solver.ResetToRestPose();
        }
        UpdateHudVisibility();
    }

    private void UpdateHudVisibility()
    {
        _hudPanel.Visible = RendererTestActive || ClothRigActive;
    }

    public void UpdateHarness(float dt, Vector3 cameraFocusPos, double mainThreadProcessMs)
    {
        if (!RendererTestActive && !ClothRigActive) return;

        // Position isolated rigs cleanly relative to current camera focus so they are always visible
        if (RendererTestActive)
        {
            _rendererPedestalRoot.GlobalPosition = cameraFocusPos + new Vector3(-3.8f, 0.05f, 2.2f);
        }

        if (ClothRigActive)
        {
            _clothRigRoot.GlobalPosition = cameraFocusPos + new Vector3(0f, 0.2f, 1.5f);
            StepIsolatedClothTestRig(dt);
        }

        // Sample real hardware timings from RenderingServer (never conflating CPU TimeProcess with GPU time)
        double renderCpuMs = RenderingServer.ViewportGetMeasuredRenderTimeCpu(_viewportRid)
                           + RenderingServer.ViewportGetMeasuredRenderTimeSetupCpu(_viewportRid);
        double gpuMs = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewportRid);

        double totalClothSolverMs = 0.0;
        double totalClothUploadMs = 0.0;
        long totalClothGcBytes = 0;
        int activeClothCount = 0;
        int totalParticles = 0;
        int totalConstraints = 0;
        int totalTriangles = 0;
        float maxStrain = 1.0f;

        foreach (var cloth in ClothMeshNode3D.ActiveInstances)
        {
            if (!cloth.IsVisibleInTree() || cloth.Solver == null) continue;
            activeClothCount++;
            totalParticles += cloth.Solver.ParticleCount;
            totalConstraints += cloth.Solver.TotalConstraintCount;
            totalTriangles += cloth.Solver.TriangleCount;
            totalClothSolverMs += cloth.LastSolverCpuMs;
            totalClothUploadMs += cloth.LastUploadCpuMs;
            totalClothGcBytes += cloth.LastGcAllocatedBytes;
            if (cloth.Solver.MaxObservedStrainRatio > maxStrain)
                maxStrain = cloth.Solver.MaxObservedStrainRatio;
        }

        float blend = 1f - Mathf.Exp(-8.0f * dt);
        _smoothedMainCpuMs = Mathf.Lerp((float)_smoothedMainCpuMs, (float)mainThreadProcessMs, blend);
        _smoothedRenderCpuMs = Mathf.Lerp((float)_smoothedRenderCpuMs, (float)renderCpuMs, blend);
        _smoothedGpuMs = Mathf.Lerp((float)_smoothedGpuMs, (float)gpuMs, blend);
        _smoothedClothSolverMs = Mathf.Lerp((float)_smoothedClothSolverMs, (float)totalClothSolverMs, blend);
        _smoothedClothUploadMs = Mathf.Lerp((float)_smoothedClothUploadMs, (float)totalClothUploadMs, blend);
        _lastClothGcBytes = totalClothGcBytes;

        _hudRefreshAccum += dt;
        if (_hudRefreshAccum >= 0.12f)
        {
            _hudRefreshAccum = 0f;
            RefreshHudText(activeClothCount, totalParticles, totalConstraints, totalTriangles, maxStrain);
        }
    }

    private void StepIsolatedClothTestRig(float dt)
    {
        _clothTestTime += dt;

        // Cycle wind regimes every 4 seconds:
        // [0..4s]: Tailwind billowing (+Z)
        // [4..8s]: Headwind mast collision (-Z)
        // [8..12s]: Crosswind + rapid dash / tacking inertia impulses
        float phase = _clothTestTime % 12.0f;
        System.Numerics.Vector3 wind;
        float sailOpen = 1.0f;
        float dashOffsetX = 0f;
        float yawOsc = 0f;

        if (phase < 4.0f)
        {
            wind = new System.Numerics.Vector3(0.8f, 0f, 7.5f);
            sailOpen = 1.0f;
        }
        else if (phase < 8.0f)
        {
            // Headwind pushes sail backward against the vertical mast cylinder collider (Z = -0.28m)
            wind = new System.Numerics.Vector3(0.4f, 0f, -6.8f);
            sailOpen = 0.85f;
        }
        else
        {
            // Rapid lateral dash & yaw tacking + partial furling
            wind = new System.Numerics.Vector3(5.2f * MathF.Sin(_clothTestTime * 3.2f), 0.3f, 6.2f);
            dashOffsetX = MathF.Sin(_clothTestTime * 7.5f) * 0.85f;
            yawOsc = MathF.Sin(_clothTestTime * 4.5f) * 0.65f;
            sailOpen = 0.55f + 0.45f * MathF.Sin(_clothTestTime * 2.5f);
        }

        var anchorSimPos = new System.Numerics.Vector3(dashOffsetX, 0f, 0f);

        // 1. Cape (10x14) with torso capsule collider
        _testCape.Solver.LocalWindVelocity = wind;
        _testCape.Solver.NotifyAnchorTransform(anchorSimPos, yawOsc, 0f, 0f, dt);
        _testCape.StepAndUpload(dt);

        // 2. Mainsail (15x15) with mast cylinder collider
        _testMainsail.Solver.LocalWindVelocity = wind;
        _testMainsail.Solver.UpdateSailOpenRatio(sailOpen);
        _testMainsail.Solver.NotifyAnchorTransform(anchorSimPos, yawOsc * 0.5f, 0f, 0f, dt);
        _testMainsail.StepAndUpload(dt);

        // 3. Topsail (13x11)
        _testTopsail.Solver.LocalWindVelocity = wind * 1.12f;
        _testTopsail.Solver.UpdateSailOpenRatio(sailOpen);
        _testTopsail.Solver.NotifyAnchorTransform(anchorSimPos, yawOsc * 0.5f, 0f, 0f, dt);
        _testTopsail.StepAndUpload(dt);

        // 4. Foresail (13x13)
        _testForesail.Solver.LocalWindVelocity = wind;
        _testForesail.Solver.UpdateSailOpenRatio(sailOpen);
        _testForesail.Solver.NotifyAnchorTransform(anchorSimPos, yawOsc * 0.5f, 0f, 0f, dt);
        _testForesail.StepAndUpload(dt);

        // 5. Pennant (12x5)
        _testPennant.Solver.LocalWindVelocity = wind * 1.35f;
        _testPennant.Solver.NotifyAnchorTransform(anchorSimPos, yawOsc, 0f, 0f, dt);
        _testPennant.StepAndUpload(dt);
    }

    private void RefreshHudText(
        int activeCloths,
        int totalParticles,
        int totalConstraints,
        int totalTriangles,
        float maxStrain)
    {
        string method = RenderingServer.GetCurrentRenderingMethod();
        string adapter = RenderingServer.GetVideoAdapterName();
        double fps = Engine.GetFramesPerSecond();
        double drawCalls = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        double primitives = Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        double objects = Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);

        string gpuText = _smoothedGpuMs > 0.001
            ? $"{_smoothedGpuMs:F2} ms (horodatage GPU matériel)"
            : "N/A sur ce pilote OpenGL (actif en Vulkan/Forward+)";

        var sb = new StringBuilder(512);
        sb.AppendLine("=== DIAGNOSTIC TEMPS RÉEL — PHASES 1B & 1C [F10: Renderer | F11: Tissus] ===");
        sb.AppendLine($"Renderer actif      : {method.ToUpperInvariant()}  |  GPU : {adapter}");
        sb.AppendLine($"Framerate           : {fps:F1} FPS");
        sb.AppendLine($"Temps CPU _Process  : {_smoothedMainCpuMs:F2} ms (Thread principal)");
        sb.AppendLine($"Temps CPU Rendu     : {_smoothedRenderCpuMs:F2} ms (RenderingServer)");
        sb.AppendLine($"Temps GPU Matériel  : {gpuText}");
        sb.AppendLine($"Géométrie Frame     : {drawCalls:F0} Draw Calls | {primitives:F0} Primitives | {objects:F0} Objets");
        if (method == "forward_plus")
            sb.AppendLine("Fonctions Forward+  : SSAO=ON | SSIL=ON | SSR=ON | VolumetricFog=ON | Shadows=4096 4-Splits");
        else
            sb.AppendLine("Fonctions Compat.   : Mode GL Compatibility (Fallback de référence sans SSAO/SSR/VolFog)");

        sb.AppendLine("----------------------------------------------------------------------------");
        sb.AppendLine($"Tissus Verlet Actifs: {activeCloths} instances | {totalParticles} particules | {totalConstraints} contraintes | {totalTriangles} triangles");
        sb.AppendLine($"Coût CPU Solveur    : {_smoothedClothSolverMs:F3} ms / frame (mesure Stopwatch réelle)");
        sb.AppendLine($"Coût CPU Envoi Mesh : {_smoothedClothUploadMs:F3} ms / frame (mesure Stopwatch réelle)");
        sb.AppendLine($"Allocations GC Tissu: {_lastClothGcBytes} octets / frame  |  Élongation max (Provot) : {maxStrain * 100f:F1}%");

        _hudLabel.Text = sb.ToString();
    }

    private void BuildTelemetryHud()
    {
        _hudLayer = new CanvasLayer { Name = "BenchmarkTelemetryLayer", Layer = 25 };
        AddChild(_hudLayer);

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.07f, 0.12f, 0.88f),
            BorderColor = new Color(0.35f, 0.72f, 0.95f, 0.85f),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = 14,
            ContentMarginRight = 14,
            ContentMarginTop = 10,
            ContentMarginBottom = 10,
        };

        _hudPanel = new PanelContainer
        {
            Name = "TelemetryPanel",
            Position = new Vector2(16f, 84f),
            Visible = false,
        };
        _hudPanel.AddThemeStyleboxOverride("panel", style);
        _hudLayer.AddChild(_hudPanel);

        _hudLabel = new Label
        {
            Name = "TelemetryLabel",
            Modulate = new Color(0.92f, 0.96f, 1.0f, 1.0f),
        };
        _hudLabel.AddThemeFontSizeOverride("font_size", 13);
        _hudPanel.AddChild(_hudLabel);
    }

    private void BuildRendererComparisonPedestals()
    {
        _rendererPedestalRoot = new Node3D
        {
            Name = "RendererComparisonPedestals",
            Visible = false,
        };
        AddChild(_rendererPedestalRoot);

        // White shadow-receiving base slab
        var slab = new MeshInstance3D
        {
            Name = "ShadowReceiverSlab",
            Mesh = new BoxMesh { Size = new Vector3(7.5f, 0.14f, 3.2f) },
            Position = new Vector3(3.0f, 0.07f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        slab.MaterialOverride = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.84f, 0.82f, 0.78f),
            Roughness = 0.75f,
        };
        _rendererPedestalRoot.AddChild(slab);

        // 1. PBR Metallic/Roughness test spheres (Polished Gold, Brushed Steel, Matte Stone, Wet Stone)
        (Color col, float metal, float rough)[] pbrSamples =
        {
            (new Color(0.95f, 0.78f, 0.32f), 0.92f, 0.14f),
            (new Color(0.76f, 0.80f, 0.86f), 0.88f, 0.28f),
            (new Color(0.48f, 0.46f, 0.44f), 0.02f, 0.86f),
            (new Color(0.32f, 0.31f, 0.30f), 0.05f, 0.16f),
        };

        for (int i = 0; i < pbrSamples.Length; i++)
        {
            var sample = pbrSamples[i];
            var sphere = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.38f, Height = 0.76f },
                Position = new Vector3(0.4f + i * 0.95f, 0.55f, -0.55f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            sphere.MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = sample.col,
                Metallic = sample.metal,
                Roughness = sample.rough,
            };
            _rendererPedestalRoot.AddChild(sphere);
        }

        // 2. Active Emissive Crystal vs Used Disabled Grey Crystal (5.12 preview)
        var activeCrystal = new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(0.55f, 1.25f, 0.55f) },
            Position = new Vector3(4.5f, 0.78f, -0.45f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        activeCrystal.MaterialOverride = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#38bdf8"),
            Roughness = 0.16f,
            Metallic = 0.15f,
            EmissionEnabled = true,
            Emission = Color.FromHtml("#22d3ee"),
            EmissionEnergyMultiplier = 1.85f,
        };
        _rendererPedestalRoot.AddChild(activeCrystal);

        var activeLight = new OmniLight3D
        {
            LightColor = Color.FromHtml("#38bdf8"),
            LightEnergy = 1.4f,
            OmniRange = 3.5f,
            Position = new Vector3(4.5f, 1.1f, -0.45f),
        };
        _rendererPedestalRoot.AddChild(activeLight);

        var usedCrystal = new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(0.55f, 1.25f, 0.55f) },
            Position = new Vector3(5.55f, 0.78f, -0.45f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        usedCrystal.MaterialOverride = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#4b525c"),
            Roughness = 0.92f,
            Metallic = 0.05f,
            EmissionEnabled = false,
        };
        _rendererPedestalRoot.AddChild(usedCrystal);
    }

    private void BuildIsolatedClothTestRig()
    {
        _clothRigRoot = new Node3D
        {
            Name = "IsolatedClothTestRig",
            Visible = false,
        };
        AddChild(_clothRigRoot);

        // 1. Hero Cape (10x14) with Torso Capsule Collider
        var capePivot = new Node3D { Name = "TestCapePivot", Position = new Vector3(-4.2f, 2.2f, 0f) };
        _clothRigRoot.AddChild(capePivot);

        var torsoVisual = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.32f, Height = 0.95f },
            Position = new Vector3(0f, -0.42f, -0.28f),
        };
        torsoVisual.MaterialOverride = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.35f, 0.42f, 0.52f, 0.65f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 0.6f,
        };
        capePivot.AddChild(torsoVisual);

        var capeSolver = ClothVerletCore.CreateHeroCapePreset();
        capeSolver.SetCapsuleCollider(
            0,
            new System.Numerics.Vector3(0f, -0.15f, -0.28f),
            new System.Numerics.Vector3(0f, -0.70f, -0.28f),
            0.34f);
        capeSolver.GroundPlaneEnabled = true;
        capeSolver.GroundPlaneY = -1.8f;

        _testCape = new ClothMeshNode3D { Name = "IsolatedHeroCape_10x14" };
        _testCape.InitializeWithSolver(capeSolver, new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#b91c1c"),
            Roughness = 0.80f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RimEnabled = true,
            Rim = 0.25f,
        });
        capePivot.AddChild(_testCape);

        // 2. Mainsail (15x15) with Vertical Mast Cylinder Collider
        var mainSailPivot = new Node3D { Name = "TestMainsailPivot", Position = new Vector3(-1.2f, 3.8f, 0f) };
        _clothRigRoot.AddChild(mainSailPivot);
        AddVisualMastAndYard(mainSailPivot, 3.80f, 3.6f, -0.28f);

        var mainSolver = ClothVerletCore.CreateMainsailPreset();
        mainSolver.SetVerticalCylinderCollider(0, 0f, -0.28f, -3.5f, 0.3f, 0.28f);
        _testMainsail = new ClothMeshNode3D { Name = "IsolatedMainsail_15x15" };
        _testMainsail.InitializeWithSolver(mainSolver, CreateSailCanvasMaterial(Color.FromHtml("#f5ebd6")));
        mainSailPivot.AddChild(_testMainsail);

        // 3. Topsail (13x11)
        var topSailPivot = new Node3D { Name = "TestTopsailPivot", Position = new Vector3(2.8f, 3.8f, 0f) };
        _clothRigRoot.AddChild(topSailPivot);
        AddVisualMastAndYard(topSailPivot, 3.10f, 2.5f, -0.26f);

        var topSolver = ClothVerletCore.CreateTopsailPreset();
        topSolver.SetVerticalCylinderCollider(0, 0f, -0.26f, -2.5f, 0.3f, 0.26f);
        _testTopsail = new ClothMeshNode3D { Name = "IsolatedTopsail_13x11" };
        _testTopsail.InitializeWithSolver(topSolver, CreateSailCanvasMaterial(Color.FromHtml("#efe2c6")));
        topSailPivot.AddChild(_testTopsail);

        // 4. Foresail (13x13)
        var foreSailPivot = new Node3D { Name = "TestForesailPivot", Position = new Vector3(6.2f, 3.8f, 0f) };
        _clothRigRoot.AddChild(foreSailPivot);
        AddVisualMastAndYard(foreSailPivot, 2.90f, 2.8f, -0.26f);

        var foreSolver = ClothVerletCore.CreateForesailPreset();
        foreSolver.SetVerticalCylinderCollider(0, 0f, -0.26f, -2.8f, 0.3f, 0.26f);
        _testForesail = new ClothMeshNode3D { Name = "IsolatedForesail_13x13" };
        _testForesail.InitializeWithSolver(foreSolver, CreateSailCanvasMaterial(Color.FromHtml("#eadbc0")));
        foreSailPivot.AddChild(_testForesail);

        // 5. Mast Pennant (12x5)
        var pennantPivot = new Node3D { Name = "TestPennantPivot", Position = new Vector3(-4.2f, 3.4f, 0f) };
        _clothRigRoot.AddChild(pennantPivot);

        var pennantSolver = ClothVerletCore.CreatePennantPreset();
        _testPennant = new ClothMeshNode3D { Name = "IsolatedPennant_12x5" };
        _testPennant.InitializeWithSolver(pennantSolver, new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#f59e0b"),
            Roughness = 0.72f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RimEnabled = true,
            Rim = 0.28f,
        });
        pennantPivot.AddChild(_testPennant);
    }

    private static StandardMaterial3D CreateSailCanvasMaterial(Color albedo)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = albedo,
            Roughness = 0.84f,
            Metallic = 0.02f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RimEnabled = true,
            Rim = 0.22f,
            RimTint = 0.30f,
        };
    }

    private static void AddVisualMastAndYard(Node3D parent, float yardWidth, float mastHeight, float mastZ)
    {
        var woodMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#5c3a21"),
            Roughness = 0.78f,
        };

        var yard = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = yardWidth + 0.3f },
            RotationDegrees = new Vector3(0f, 0f, 90f),
            MaterialOverride = woodMat,
        };
        parent.AddChild(yard);

        var mast = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.16f, BottomRadius = 0.20f, Height = mastHeight },
            Position = new Vector3(0f, -mastHeight * 0.45f, mastZ),
            MaterialOverride = woodMat,
        };
        parent.AddChild(mast);
    }
}
