using System.Diagnostics;
using System.Numerics;

namespace Felingard.Core.Physics;

public enum ClothConstraintKind : byte
{
    Structural = 0,
    Shear = 1,
    Bending = 2,
}

public enum ClothPinMode : byte
{
    TopEdgePinned = 0,       // Hero cape: top row (v = 0) pinned to shoulders
    SailYardAndClews = 1,    // Ship sail: top row (v = 0) pinned to upper yard + bottom corners tethered to lower sheet clews
    LeftEdgePinned = 2,      // Mast pennant flag: left column (u = 0) pinned to flagpole
}

public readonly record struct ClothConstraint(
    int IndexA,
    int IndexB,
    float RestLength,
    float Stiffness,
    ClothConstraintKind Kind);

public readonly record struct ClothSphereCollider(Vector3 Center, float Radius);

public readonly record struct ClothCapsuleCollider(Vector3 PointA, Vector3 PointB, float Radius);

public readonly record struct ClothVerticalCylinderCollider(
    float CenterX,
    float CenterZ,
    float MinY,
    float MaxY,
    float Radius);

/// <summary>
/// Deterministic, zero-allocation Verlet cloth physics solver with Jakobsen Gauss-Seidel
/// constraint relaxation (structural, shear, bending), Provot 108% strain limiting,
/// per-triangle aerodynamic wind pressure, bounded local-space inertia transfer with
/// teleportation protection, and analytical sphere/capsule/cylinder/ground collisions.
/// </summary>
public sealed class ClothVerletCore
{
    public const float DefaultFixedStepDt = 1f / 120f; // 120 Hz internal substep (8.333 ms)
    public const float DefaultMaxFrameDelta = 0.05f;   // 50 ms frame clamp
    public const int DefaultMaxSubSteps = 4;
    public const int DefaultConstraintIterations = 5;

    public string Name { get; }
    public int GridWidth { get; }
    public int GridHeight { get; }
    public float PhysicalWidth { get; }
    public float PhysicalHeight { get; }
    public ClothPinMode PinMode { get; }

    public int ParticleCount { get; }
    public int StructuralConstraintCount { get; }
    public int ShearConstraintCount { get; }
    public int BendingConstraintCount { get; }
    public int TotalConstraintCount { get; }
    public int QuadCount { get; }
    public int TriangleCount { get; }

    // Simulation tuning parameters
    public float FixedStepDt { get; set; } = DefaultFixedStepDt;
    public float MaxFrameDelta { get; set; } = DefaultMaxFrameDelta;
    public int MaxSubSteps { get; set; } = DefaultMaxSubSteps;
    public int ConstraintIterations { get; set; } = DefaultConstraintIterations;
    public float Damping { get; set; } = 0.025f;
    public float MaxSpeedPerSubStep { get; set; } = 0.35f;
    public float MaxStrainRatio { get; set; } = 1.08f;
    public float TeleportThreshold { get; set; } = 3.5f;
    public float InertiaTransferFactor { get; set; } = 0.72f;
    public float MaxInertiaSpeed { get; set; } = 13.5f;
    public Vector3 Gravity { get; set; } = new(0f, -9.81f, 0f);
    public Vector3 LocalWindVelocity { get; set; } = new(0f, 0f, 3.5f);
    public float WindTurbulenceAmplitude { get; set; } = 1.15f;
    public float WindTurbulenceFrequency { get; set; } = 6.2f;
    public float AerodynamicPressureCoeff { get; set; } = 1.65f;
    public float AerodynamicDragCoeff { get; set; } = 0.28f;
    public float StructuralStiffness { get; set; } = 1.00f;
    public float ShearStiffness { get; set; } = 0.85f;
    public float BendingStiffness { get; set; } = 0.45f;
    public float SailOpenRatio { get; set; } = 1.0f;

    // Pre-allocated simulation buffers (zero per-frame GC allocations)
    public readonly Vector3[] Positions;
    public readonly Vector3[] PrevPositions;
    public readonly Vector3[] RestPositions;
    public readonly Vector3[] PinTargets;
    public readonly float[] InvMasses;
    public readonly Vector3[] Normals;
    public readonly Vector2[] Uvs;
    public readonly int[] TriangleIndices;
    public readonly ClothConstraint[] Constraints;

    private readonly Vector3[] _accumForces;
    private readonly int[] _nearestPinIndex;
    private readonly float[] _nearestPinMaxDist;

    // Pre-allocated analytical collider slots (zero GC allocation)
    private const int MaxColliderSlots = 4;
    private readonly ClothSphereCollider[] _spheres = new ClothSphereCollider[MaxColliderSlots];
    private readonly ClothCapsuleCollider[] _capsules = new ClothCapsuleCollider[MaxColliderSlots];
    private readonly ClothVerticalCylinderCollider[] _cylinders = new ClothVerticalCylinderCollider[MaxColliderSlots];
    private int _sphereCount;
    private int _capsuleCount;
    private int _cylinderCount;
    public bool GroundPlaneEnabled { get; set; }
    public float GroundPlaneY { get; set; } = -10.0f;

    // Anchor history for local-space inertia injection & teleportation guard
    private bool _hasAnchorHistory;
    private Vector3 _lastAnchorWorldPos;
    private float _lastAnchorYaw;
    private float _lastAnchorPitch;
    private float _lastAnchorRoll;
    private Vector3 _pendingLinearInertiaAccel;
    private Vector3 _pendingAngularVelocity;

    // Timing & telemetry
    private float _timeAccumulator;
    private float _simTime;
    public int LastSubStepsExecuted { get; private set; }
    public double LastSolverCpuMs { get; private set; }
    public float MaxObservedStrainRatio { get; private set; } = 1.0f;

    public ClothVerletCore(
        string name,
        int gridWidth,
        int gridHeight,
        float physicalWidth,
        float physicalHeight,
        ClothPinMode pinMode,
        float structuralStiffness = 1.00f,
        float shearStiffness = 0.85f,
        float bendingStiffness = 0.45f)
    {
        if (gridWidth < 3) throw new ArgumentOutOfRangeException(nameof(gridWidth), "GridWidth must be >= 3.");
        if (gridHeight < 3) throw new ArgumentOutOfRangeException(nameof(gridHeight), "GridHeight must be >= 3.");

        Name = name;
        GridWidth = gridWidth;
        GridHeight = gridHeight;
        PhysicalWidth = physicalWidth;
        PhysicalHeight = physicalHeight;
        PinMode = pinMode;
        StructuralStiffness = structuralStiffness;
        ShearStiffness = shearStiffness;
        BendingStiffness = bendingStiffness;

        // Exact analytical counts
        ParticleCount = gridWidth * gridHeight;
        QuadCount = (gridWidth - 1) * (gridHeight - 1);
        TriangleCount = 2 * QuadCount;
        StructuralConstraintCount = (gridWidth - 1) * gridHeight + gridWidth * (gridHeight - 1);
        ShearConstraintCount = 2 * (gridWidth - 1) * (gridHeight - 1);
        BendingConstraintCount = (gridWidth - 2) * gridHeight + gridWidth * (gridHeight - 2);
        TotalConstraintCount = StructuralConstraintCount + ShearConstraintCount + BendingConstraintCount;

        Positions = new Vector3[ParticleCount];
        PrevPositions = new Vector3[ParticleCount];
        RestPositions = new Vector3[ParticleCount];
        PinTargets = new Vector3[ParticleCount];
        InvMasses = new float[ParticleCount];
        Normals = new Vector3[ParticleCount];
        Uvs = new Vector2[ParticleCount];
        TriangleIndices = new int[TriangleCount * 3];
        Constraints = new ClothConstraint[TotalConstraintCount];

        _accumForces = new Vector3[ParticleCount];
        _nearestPinIndex = new int[ParticleCount];
        _nearestPinMaxDist = new float[ParticleCount];

        InitializeTopologyAndRestPose();
    }

    public static ClothVerletCore CreateHeroCapePreset()
    {
        var cape = new ClothVerletCore(
            name: "HeroCape",
            gridWidth: 10,
            gridHeight: 14,
            physicalWidth: 0.54f,
            physicalHeight: 0.78f,
            pinMode: ClothPinMode.TopEdgePinned)
        {
            Damping = 0.024f,
            AerodynamicPressureCoeff = 1.55f,
            AerodynamicDragCoeff = 0.30f,
            WindTurbulenceAmplitude = 0.95f,
            InertiaTransferFactor = 0.76f,
        };
        return cape;
    }

    public static ClothVerletCore CreateMainsailPreset()
    {
        var sail = new ClothVerletCore(
            name: "Mainsail",
            gridWidth: 15,
            gridHeight: 15,
            physicalWidth: 3.80f,
            physicalHeight: 3.20f,
            pinMode: ClothPinMode.SailYardAndClews)
        {
            Damping = 0.028f,
            AerodynamicPressureCoeff = 1.85f,
            AerodynamicDragCoeff = 0.32f,
            WindTurbulenceAmplitude = 1.25f,
            InertiaTransferFactor = 0.65f,
        };
        return sail;
    }

    public static ClothVerletCore CreateTopsailPreset()
    {
        var sail = new ClothVerletCore(
            name: "Topsail",
            gridWidth: 13,
            gridHeight: 11,
            physicalWidth: 3.10f,
            physicalHeight: 2.10f,
            pinMode: ClothPinMode.SailYardAndClews)
        {
            Damping = 0.028f,
            AerodynamicPressureCoeff = 1.80f,
            AerodynamicDragCoeff = 0.32f,
            WindTurbulenceAmplitude = 1.30f,
            InertiaTransferFactor = 0.65f,
        };
        return sail;
    }

    public static ClothVerletCore CreateForesailPreset()
    {
        var sail = new ClothVerletCore(
            name: "Foresail",
            gridWidth: 13,
            gridHeight: 13,
            physicalWidth: 2.90f,
            physicalHeight: 2.50f,
            pinMode: ClothPinMode.SailYardAndClews)
        {
            Damping = 0.028f,
            AerodynamicPressureCoeff = 1.80f,
            AerodynamicDragCoeff = 0.32f,
            WindTurbulenceAmplitude = 1.25f,
            InertiaTransferFactor = 0.65f,
        };
        return sail;
    }

    public static ClothVerletCore CreatePennantPreset()
    {
        var pennant = new ClothVerletCore(
            name: "MastPennant",
            gridWidth: 12,
            gridHeight: 5,
            physicalWidth: 1.45f,
            physicalHeight: 0.38f,
            pinMode: ClothPinMode.LeftEdgePinned)
        {
            Damping = 0.020f,
            Gravity = new Vector3(0f, -3.2f, 0f), // Light silk pennant fabric
            AerodynamicPressureCoeff = 2.10f,
            AerodynamicDragCoeff = 0.42f,
            WindTurbulenceAmplitude = 1.85f,
            WindTurbulenceFrequency = 9.5f,
            InertiaTransferFactor = 0.55f,
        };
        return pennant;
    }

    public int IndexOf(int u, int v) => v * GridWidth + u;

    private void InitializeTopologyAndRestPose()
    {
        float dx = PhysicalWidth / (GridWidth - 1);
        float dy = PhysicalHeight / (GridHeight - 1);

        // 1. Initialize particles, UVs, pins, and rest coordinates
        for (int v = 0; v < GridHeight; v++)
        {
            float vNorm = (float)v / (GridHeight - 1);
            for (int u = 0; u < GridWidth; u++)
            {
                float uNorm = (float)u / (GridWidth - 1);
                int idx = IndexOf(u, v);

                Vector3 restPos;
                if (PinMode == ClothPinMode.LeftEdgePinned)
                {
                    // Pennant extends along +Z (or +X) from mast pole at u = 0, tapering slightly at the tip
                    float taper = 1.0f - uNorm * 0.35f;
                    float x = 0f;
                    float y = (0.5f - vNorm) * PhysicalHeight * taper;
                    float z = uNorm * PhysicalWidth;
                    restPos = new Vector3(x, y, z);
                }
                else
                {
                    // Top-pinned cape or sail: centered horizontally on X, hanging down along -Y from Y = 0
                    float x = (uNorm - 0.5f) * PhysicalWidth;
                    float y = -vNorm * PhysicalHeight;
                    float z = 0f;
                    restPos = new Vector3(x, y, z);
                }

                RestPositions[idx] = restPos;
                Positions[idx] = restPos;
                PrevPositions[idx] = restPos;
                PinTargets[idx] = restPos;
                Uvs[idx] = new Vector2(uNorm, vNorm);
                Normals[idx] = new Vector3(0f, 0f, 1f);

                bool isPinned = false;
                if (PinMode == ClothPinMode.TopEdgePinned)
                {
                    isPinned = (v == 0);
                }
                else if (PinMode == ClothPinMode.SailYardAndClews)
                {
                    // Top row is pinned to the wooden yard; bottom corners (clews) are pinned to sheet ropes
                    isPinned = (v == 0) || (v == GridHeight - 1 && (u == 0 || u == GridWidth - 1));
                }
                else if (PinMode == ClothPinMode.LeftEdgePinned)
                {
                    isPinned = (u == 0);
                }

                InvMasses[idx] = isPinned ? 0f : 1f;

                // Determine nearest primary pin for Provot strain limiting
                if (PinMode == ClothPinMode.LeftEdgePinned)
                {
                    int pinIdx = IndexOf(0, v);
                    _nearestPinIndex[idx] = pinIdx;
                    _nearestPinMaxDist[idx] = MathF.Max(0.001f, (u * dx) * MaxStrainRatio);
                }
                else
                {
                    int pinIdx = IndexOf(u, 0);
                    _nearestPinIndex[idx] = pinIdx;
                    _nearestPinMaxDist[idx] = MathF.Max(0.001f, (v * dy) * MaxStrainRatio);
                }
            }
        }

        // 2. Build triangle index buffer (counter-clockwise winding)
        int tCursor = 0;
        for (int v = 0; v < GridHeight - 1; v++)
        {
            for (int u = 0; u < GridWidth - 1; u++)
            {
                int i00 = IndexOf(u, v);
                int i10 = IndexOf(u + 1, v);
                int i01 = IndexOf(u, v + 1);
                int i11 = IndexOf(u + 1, v + 1);

                TriangleIndices[tCursor++] = i00;
                TriangleIndices[tCursor++] = i10;
                TriangleIndices[tCursor++] = i11;

                TriangleIndices[tCursor++] = i00;
                TriangleIndices[tCursor++] = i11;
                TriangleIndices[tCursor++] = i01;
            }
        }

        // 3. Build all constraints in deterministic order: Structural -> Shear -> Bending
        int cCursor = 0;

        void AddConstraint(int a, int b, float stiffness, ClothConstraintKind kind)
        {
            float restLen = Vector3.Distance(RestPositions[a], RestPositions[b]);
            Constraints[cCursor++] = new ClothConstraint(a, b, restLen, stiffness, kind);
        }

        // 3a. Structural constraints: (W - 1) * H horizontal + W * (H - 1) vertical
        for (int v = 0; v < GridHeight; v++)
        {
            for (int u = 0; u < GridWidth - 1; u++)
                AddConstraint(IndexOf(u, v), IndexOf(u + 1, v), StructuralStiffness, ClothConstraintKind.Structural);
        }
        for (int v = 0; v < GridHeight - 1; v++)
        {
            for (int u = 0; u < GridWidth; u++)
                AddConstraint(IndexOf(u, v), IndexOf(u, v + 1), StructuralStiffness, ClothConstraintKind.Structural);
        }

        // 3b. Shear constraints: 2 * (W - 1) * (H - 1) diagonals
        for (int v = 0; v < GridHeight - 1; v++)
        {
            for (int u = 0; u < GridWidth - 1; u++)
            {
                AddConstraint(IndexOf(u, v), IndexOf(u + 1, v + 1), ShearStiffness, ClothConstraintKind.Shear);
                AddConstraint(IndexOf(u + 1, v), IndexOf(u, v + 1), ShearStiffness, ClothConstraintKind.Shear);
            }
        }

        // 3c. Bending constraints: (W - 2) * H horizontal step-2 + W * (H - 2) vertical step-2
        for (int v = 0; v < GridHeight; v++)
        {
            for (int u = 0; u < GridWidth - 2; u++)
                AddConstraint(IndexOf(u, v), IndexOf(u + 2, v), BendingStiffness, ClothConstraintKind.Bending);
        }
        for (int v = 0; v < GridHeight - 2; v++)
        {
            for (int u = 0; u < GridWidth; u++)
                AddConstraint(IndexOf(u, v), IndexOf(u, v + 2), BendingStiffness, ClothConstraintKind.Bending);
        }

        Debug.Assert(cCursor == TotalConstraintCount, "Constraint count mismatch.");
        RecalculateNormals();
    }

    public void ResetToRestPose()
    {
        for (int i = 0; i < ParticleCount; i++)
        {
            Positions[i] = PinTargets[i];
            PrevPositions[i] = PinTargets[i];
            _accumForces[i] = Vector3.Zero;
        }
        _pendingLinearInertiaAccel = Vector3.Zero;
        _pendingAngularVelocity = Vector3.Zero;
        _timeAccumulator = 0f;
        RecalculateNormals();
    }

    public void ClearColliders()
    {
        _sphereCount = 0;
        _capsuleCount = 0;
        _cylinderCount = 0;
    }

    public void SetSphereCollider(int slot, Vector3 center, float radius)
    {
        if ((uint)slot >= MaxColliderSlots) return;
        _spheres[slot] = new ClothSphereCollider(center, radius);
        if (slot + 1 > _sphereCount) _sphereCount = slot + 1;
    }

    public void SetCapsuleCollider(int slot, Vector3 pointA, Vector3 pointB, float radius)
    {
        if ((uint)slot >= MaxColliderSlots) return;
        _capsules[slot] = new ClothCapsuleCollider(pointA, pointB, radius);
        if (slot + 1 > _capsuleCount) _capsuleCount = slot + 1;
    }

    public void SetVerticalCylinderCollider(int slot, float centerX, float centerZ, float minY, float maxY, float radius)
    {
        if ((uint)slot >= MaxColliderSlots) return;
        _cylinders[slot] = new ClothVerticalCylinderCollider(centerX, centerZ, minY, maxY, radius);
        if (slot + 1 > _cylinderCount) _cylinderCount = slot + 1;
    }

    public void AddOrUpdateCollider(int slot, Vector3 pointA, Vector3 pointB, float radius)
    {
        SetCapsuleCollider(slot, pointA, pointB, radius);
    }

    public void AddOrUpdateCollider(int slot, Vector3 center, float radius)
    {
        SetSphereCollider(slot, center, radius);
    }

    public void AddOrUpdateVerticalCylinderCollider(int slot, float centerX, float centerZ, float radius, float minY = -20f, float maxY = 20f)
    {
        SetVerticalCylinderCollider(slot, centerX, centerZ, minY, maxY, radius);
    }

    public void SetExternalForces(Vector3 localWindVelocity, Vector3 linearInertiaAccel, float turbulenceAmplitude = 1.65f)
    {
        LocalWindVelocity = localWindVelocity;
        _pendingLinearInertiaAccel = linearInertiaAccel;
        WindTurbulenceAmplitude = turbulenceAmplitude;
    }

    /// <summary>
    /// Updates sail furling/clew pin targets when SailOpenRatio changes in [0.15, 1.0].
    /// </summary>
    public void UpdateSailOpenRatio(float openRatio)
    {
        SailOpenRatio = System.Math.Clamp(openRatio, 0.15f, 1.0f);
        if (PinMode != ClothPinMode.SailYardAndClews) return;

        int botLeft = IndexOf(0, GridHeight - 1);
        int botRight = IndexOf(GridWidth - 1, GridHeight - 1);

        Vector3 restBL = RestPositions[botLeft];
        Vector3 restBR = RestPositions[botRight];

        // When sail is furled (openRatio -> 0.15), clews are pulled up toward the upper yard;
        // when deployed (openRatio -> 1.0), clews drop to their full sheet position with slight forward slack
        float slackZ = 0.22f * SailOpenRatio;
        PinTargets[botLeft] = new Vector3(restBL.X, restBL.Y * SailOpenRatio, restBL.Z + slackZ);
        PinTargets[botRight] = new Vector3(restBR.X, restBR.Y * SailOpenRatio, restBR.Z + slackZ);
    }

    /// <summary>
    /// Feeds world-space anchor motion into the local-space solver.
    /// Automatically detects teleportation (> TeleportThreshold) and resets cleanly without exploding.
    /// </summary>
    public void NotifyAnchorTransform(
        Vector3 anchorWorldPos,
        float anchorYawRad,
        float anchorPitchRad,
        float anchorRollRad,
        float dt)
    {
        if (!_hasAnchorHistory || dt <= 1e-5f)
        {
            _hasAnchorHistory = true;
            _lastAnchorWorldPos = anchorWorldPos;
            _lastAnchorYaw = anchorYawRad;
            _lastAnchorPitch = anchorPitchRad;
            _lastAnchorRoll = anchorRollRad;
            _pendingLinearInertiaAccel = Vector3.Zero;
            _pendingAngularVelocity = Vector3.Zero;
            return;
        }

        Vector3 worldDelta = anchorWorldPos - _lastAnchorWorldPos;
        float distMoved = worldDelta.Length();

        _lastAnchorWorldPos = anchorWorldPos;

        float dYaw = WrapAngleDelta(anchorYawRad - _lastAnchorYaw);
        float dPitch = WrapAngleDelta(anchorPitchRad - _lastAnchorPitch);
        float dRoll = WrapAngleDelta(anchorRollRad - _lastAnchorRoll);
        _lastAnchorYaw = anchorYawRad;
        _lastAnchorPitch = anchorPitchRad;
        _lastAnchorRoll = anchorRollRad;

        if (distMoved > TeleportThreshold || float.IsNaN(distMoved))
        {
            ResetToRestPose();
            return;
        }

        float safeDt = MathF.Max(dt, 0.004f);
        Vector3 worldVel = worldDelta / safeDt;
        float speed = worldVel.Length();
        if (speed > MaxInertiaSpeed)
        {
            worldVel *= MaxInertiaSpeed / speed;
        }

        // Rotate inverse world velocity into local anchor frame (inverse yaw around Y)
        float cosY = MathF.Cos(-anchorYawRad);
        float sinY = MathF.Sin(-anchorYawRad);
        Vector3 localVel = new(
            worldVel.X * cosY - worldVel.Z * sinY,
            worldVel.Y,
            worldVel.X * sinY + worldVel.Z * cosY);

        // Inertia pulls free cloth particles opposite to anchor movement
        _pendingLinearInertiaAccel = -localVel * (InertiaTransferFactor * 8.5f);
        _pendingAngularVelocity = new Vector3(
            System.Math.Clamp(dPitch / safeDt, -12f, 12f),
            System.Math.Clamp(dYaw / safeDt, -12f, 12f),
            System.Math.Clamp(dRoll / safeDt, -12f, 12f));
    }

    private static float WrapAngleDelta(float delta)
    {
        while (delta > MathF.PI) delta -= 2f * MathF.PI;
        while (delta < -MathF.PI) delta += 2f * MathF.PI;
        return delta;
    }

    /// <summary>
    /// Advances the cloth physics simulation by frameDt seconds using fixed sub-steps.
    /// Zero heap allocations.
    /// </summary>
    public void Step(float frameDt)
    {
        long startTicks = Stopwatch.GetTimestamp();

        float clampedDt = System.Math.Clamp(frameDt, 0f, MaxFrameDelta);
        _timeAccumulator += clampedDt;

        int subSteps = 0;
        while (_timeAccumulator >= FixedStepDt && subSteps < MaxSubSteps)
        {
            StepSubStep(FixedStepDt);
            _timeAccumulator -= FixedStepDt;
            _simTime += FixedStepDt;
            subSteps++;
        }

        // If frameDt was smaller than FixedStepDt on a very high-refresh monitor, still run 1 step if requested
        if (subSteps == 0 && clampedDt > 1e-5f && _timeAccumulator >= FixedStepDt * 0.5f)
        {
            StepSubStep(FixedStepDt);
            _timeAccumulator = 0f;
            _simTime += FixedStepDt;
            subSteps = 1;
        }

        // Prevent accumulator buildup if capped by MaxSubSteps
        if (_timeAccumulator > FixedStepDt)
            _timeAccumulator = 0f;

        // Decay transient inertia impulses smoothly
        _pendingLinearInertiaAccel *= 0.45f;
        _pendingAngularVelocity *= 0.45f;

        LastSubStepsExecuted = subSteps;
        RecalculateNormals();

        long endTicks = Stopwatch.GetTimestamp();
        LastSolverCpuMs = (endTicks - startTicks) * 1000.0 / Stopwatch.Frequency;
    }

    private void StepSubStep(float dt)
    {
        float dtSq = dt * dt;
        float invDt = 1f / dt;

        // 1. Initialize per-particle forces with gravity + anchor linear & centrifugal inertia
        for (int i = 0; i < ParticleCount; i++)
        {
            if (InvMasses[i] <= 0f)
            {
                _accumForces[i] = Vector3.Zero;
                continue;
            }

            Vector3 f = Gravity + _pendingLinearInertiaAccel;
            if (_pendingAngularVelocity.LengthSquared() > 1e-4f)
            {
                // Tangential reaction force from anchor rotation: -omega x r
                Vector3 r = Positions[i];
                Vector3 rotImpulse = -Vector3.Cross(_pendingAngularVelocity, r) * (InertiaTransferFactor * 2.4f);
                f += rotImpulse;
            }
            _accumForces[i] = f;
        }

        // 2. Per-triangle aerodynamic wind pressure & drag
        int triIdxCount = TriangleIndices.Length;
        for (int t = 0; t < triIdxCount; t += 3)
        {
            int i0 = TriangleIndices[t];
            int i1 = TriangleIndices[t + 1];
            int i2 = TriangleIndices[t + 2];

            Vector3 p0 = Positions[i0];
            Vector3 p1 = Positions[i1];
            Vector3 p2 = Positions[i2];

            Vector3 e1 = p1 - p0;
            Vector3 e2 = p2 - p0;
            Vector3 cross = Vector3.Cross(e1, e2);
            float doubleArea = cross.Length();
            if (doubleArea < 1e-6f) continue;

            float area = 0.5f * doubleArea;
            Vector3 normal = cross / doubleArea;

            // Approximate triangle velocity from Verlet positions
            Vector3 v0 = (p0 - PrevPositions[i0]) * invDt;
            Vector3 v1 = (p1 - PrevPositions[i1]) * invDt;
            Vector3 v2 = (p2 - PrevPositions[i2]) * invDt;
            Vector3 triVel = (v0 + v1 + v2) * (1f / 3f);

            // Travelling spatially coherent gust wave across the cloth surface
            Vector3 centroid = (p0 + p1 + p2) * (1f / 3f);
            float wavePhase = _simTime * WindTurbulenceFrequency
                              - centroid.Y * 3.8f
                              + centroid.X * 2.7f
                              + centroid.Z * 3.1f;
            float flutter = MathF.Sin(wavePhase) * WindTurbulenceAmplitude;
            float crossFlutter = MathF.Cos(wavePhase * 0.73f + 1.1f) * (WindTurbulenceAmplitude * 0.45f);

            Vector3 localWind = LocalWindVelocity + new Vector3(crossFlutter, flutter * 0.22f, flutter);
            Vector3 vRel = localWind - triVel;

            float normalSpeed = Vector3.Dot(vRel, normal);
            Vector3 pressureForce = normal * (AerodynamicPressureCoeff * area * normalSpeed * MathF.Abs(normalSpeed + 0.5f));
            Vector3 dragForce = vRel * (AerodynamicDragCoeff * area);

            Vector3 forcePerVertex = (pressureForce + dragForce) * (1f / 3f);
            if (InvMasses[i0] > 0f) _accumForces[i0] += forcePerVertex;
            if (InvMasses[i1] > 0f) _accumForces[i1] += forcePerVertex;
            if (InvMasses[i2] > 0f) _accumForces[i2] += forcePerVertex;
        }

        // 3. Damped Verlet position integration with velocity safety clamp
        float dampFactor = 1.0f - Damping;
        float maxSpeedSq = MaxSpeedPerSubStep * MaxSpeedPerSubStep;

        for (int i = 0; i < ParticleCount; i++)
        {
            if (InvMasses[i] <= 0f)
            {
                Positions[i] = PinTargets[i];
                PrevPositions[i] = PinTargets[i];
                continue;
            }

            Vector3 cur = Positions[i];
            Vector3 disp = (cur - PrevPositions[i]) * dampFactor + _accumForces[i] * (InvMasses[i] * dtSq);

            float dispLenSq = disp.LengthSquared();
            if (dispLenSq > maxSpeedSq)
            {
                disp *= MaxSpeedPerSubStep / MathF.Sqrt(dispLenSq);
            }

            PrevPositions[i] = cur;
            Positions[i] = cur + disp;
        }

        // 4. Gauss-Seidel constraint relaxation (K iterations) + Provot strain limiting + Collisions
        int iterCount = System.Math.Max(1, ConstraintIterations);
        for (int iter = 0; iter < iterCount; iter++)
        {
            for (int c = 0; c < TotalConstraintCount; c++)
            {
                ref readonly ClothConstraint con = ref Constraints[c];
                int a = con.IndexA;
                int b = con.IndexB;
                float wA = InvMasses[a];
                float wB = InvMasses[b];
                float wSum = wA + wB;
                if (wSum <= 0f) continue;

                Vector3 delta = Positions[b] - Positions[a];
                float len = delta.Length();
                if (len < 1e-6f) continue;

                float diff = (len - con.RestLength) / len;
                Vector3 corr = delta * (diff * con.Stiffness / wSum);

                if (wA > 0f) Positions[a] += corr * wA;
                if (wB > 0f) Positions[b] -= corr * wB;
            }

            // Enforce pin targets
            for (int i = 0; i < ParticleCount; i++)
            {
                if (InvMasses[i] <= 0f)
                    Positions[i] = PinTargets[i];
            }

            // Analytical collision resolution inside relaxation loop for solid contact
            ResolveAnalyticalCollisions();
        }

        // 5. Provot strain-limiting pass (prevents super-elastic elongation near pinned edges)
        ApplyProvotStrainLimiting();
        ResolveAnalyticalCollisions();
    }

    private void ApplyProvotStrainLimiting()
    {
        float maxObserved = 1.0f;

        // Clamp radial distance from each free particle's nearest pinned anchor
        for (int i = 0; i < ParticleCount; i++)
        {
            if (InvMasses[i] <= 0f) continue;
            int pinIdx = _nearestPinIndex[i];
            Vector3 anchor = Positions[pinIdx];
            Vector3 toParticle = Positions[i] - anchor;
            float dist = toParticle.Length();
            float maxAllowed = _nearestPinMaxDist[i];
            if (dist > maxAllowed && dist > 1e-6f)
            {
                Positions[i] = anchor + toParticle * (maxAllowed / dist);
            }
        }

        // Clamp individual structural edges to MaxStrainRatio (108% of RestLength)
        for (int pass = 0; pass < 2; pass++)
        {
            for (int c = 0; c < StructuralConstraintCount; c++)
            {
                ref readonly ClothConstraint con = ref Constraints[c];
                int a = con.IndexA;
                int b = con.IndexB;
                float wA = InvMasses[a];
                float wB = InvMasses[b];
                float wSum = wA + wB;
                if (wSum <= 0f) continue;

                Vector3 delta = Positions[b] - Positions[a];
                float len = delta.Length();
                float maxLen = con.RestLength * MaxStrainRatio;
                if (len > maxLen && len > 1e-6f)
                {
                    float excess = (len - maxLen) / len;
                    Vector3 corr = delta * (excess / wSum);
                    if (wA > 0f) Positions[a] += corr * wA;
                    if (wB > 0f) Positions[b] -= corr * wB;
                    len = maxLen;
                }

                float ratio = len / MathF.Max(1e-5f, con.RestLength);
                if (ratio > maxObserved) maxObserved = ratio;
            }
        }

        MaxObservedStrainRatio = maxObserved;
    }

    private void ResolveAnalyticalCollisions()
    {
        for (int i = 0; i < ParticleCount; i++)
        {
            if (InvMasses[i] <= 0f) continue;
            Vector3 p = Positions[i];

            // 1. Ground plane collision
            if (GroundPlaneEnabled && p.Y < GroundPlaneY)
            {
                p.Y = GroundPlaneY;
            }

            // 2. Sphere colliders
            for (int s = 0; s < _sphereCount; s++)
            {
                ref readonly var sph = ref _spheres[s];
                Vector3 diff = p - sph.Center;
                float dSq = diff.LengthSquared();
                float rSq = sph.Radius * sph.Radius;
                if (dSq < rSq)
                {
                    float d = MathF.Sqrt(dSq);
                    Vector3 dir = d > 1e-5f ? (diff / d) : new Vector3(0f, 0f, 1f);
                    p = sph.Center + dir * sph.Radius;
                }
            }

            // 3. Capsule colliders (e.g. Hero torso and legs)
            for (int c = 0; c < _capsuleCount; c++)
            {
                ref readonly var cap = ref _capsules[c];
                Vector3 ab = cap.PointB - cap.PointA;
                float abLenSq = ab.LengthSquared();
                float t = abLenSq > 1e-6f
                    ? System.Math.Clamp(Vector3.Dot(p - cap.PointA, ab) / abLenSq, 0f, 1f)
                    : 0f;
                Vector3 closest = cap.PointA + ab * t;
                Vector3 diff = p - closest;
                float dSq = diff.LengthSquared();
                float rSq = cap.Radius * cap.Radius;
                if (dSq < rSq)
                {
                    float d = MathF.Sqrt(dSq);
                    Vector3 dir = d > 1e-5f ? (diff / d) : new Vector3(0f, 0f, 1f);
                    p = closest + dir * cap.Radius;
                }
            }

            // 4. Vertical cylinder colliders (e.g. Ship masts)
            for (int m = 0; m < _cylinderCount; m++)
            {
                ref readonly var cyl = ref _cylinders[m];
                if (p.Y >= cyl.MinY && p.Y <= cyl.MaxY)
                {
                    float dx = p.X - cyl.CenterX;
                    float dz = p.Z - cyl.CenterZ;
                    float dSq = dx * dx + dz * dz;
                    float rSq = cyl.Radius * cyl.Radius;
                    if (dSq < rSq)
                    {
                        float d = MathF.Sqrt(dSq);
                        if (d > 1e-5f)
                        {
                            float scale = cyl.Radius / d;
                            p.X = cyl.CenterX + dx * scale;
                            p.Z = cyl.CenterZ + dz * scale;
                        }
                        else
                        {
                            p.Z = cyl.CenterZ + cyl.Radius;
                        }
                    }
                }
            }

            Positions[i] = p;
        }
    }

    public void RecalculateNormals()
    {
        Array.Clear(Normals, 0, ParticleCount);

        int triIdxCount = TriangleIndices.Length;
        for (int t = 0; t < triIdxCount; t += 3)
        {
            int i0 = TriangleIndices[t];
            int i1 = TriangleIndices[t + 1];
            int i2 = TriangleIndices[t + 2];

            Vector3 e1 = Positions[i1] - Positions[i0];
            Vector3 e2 = Positions[i2] - Positions[i0];
            Vector3 faceNormal = Vector3.Cross(e1, e2);

            Normals[i0] += faceNormal;
            Normals[i1] += faceNormal;
            Normals[i2] += faceNormal;
        }

        for (int i = 0; i < ParticleCount; i++)
        {
            Vector3 n = Normals[i];
            float lenSq = n.LengthSquared();
            Normals[i] = lenSq > 1e-8f ? (n / MathF.Sqrt(lenSq)) : new Vector3(0f, 0f, 1f);
        }
    }
}
