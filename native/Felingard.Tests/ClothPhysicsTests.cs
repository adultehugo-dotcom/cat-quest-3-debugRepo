using System.Diagnostics;
using System.Numerics;
using Felingard.Core.Physics;
using Xunit;

namespace Felingard.Tests;

public sealed class ClothPhysicsTests
{
    [Fact]
    public void GridTopology_MatchesExactFormulasForAllFiveCloths()
    {
        var cape = ClothVerletCore.CreateHeroCapePreset();
        var mainsail = ClothVerletCore.CreateMainsailPreset();
        var topsail = ClothVerletCore.CreateTopsailPreset();
        var foresail = ClothVerletCore.CreateForesailPreset();
        var pennant = ClothVerletCore.CreatePennantPreset();

        // 1. Cape (10 x 14)
        Assert.Equal(10, cape.GridWidth);
        Assert.Equal(14, cape.GridHeight);
        Assert.Equal(140, cape.ParticleCount);
        Assert.Equal(256, cape.StructuralConstraintCount);
        Assert.Equal(234, cape.ShearConstraintCount);
        Assert.Equal(232, cape.BendingConstraintCount);
        Assert.Equal(722, cape.TotalConstraintCount);
        Assert.Equal(234, cape.TriangleCount);

        // 2. Mainsail (15 x 15)
        Assert.Equal(15, mainsail.GridWidth);
        Assert.Equal(15, mainsail.GridHeight);
        Assert.Equal(225, mainsail.ParticleCount);
        Assert.Equal(420, mainsail.StructuralConstraintCount);
        Assert.Equal(392, mainsail.ShearConstraintCount);
        Assert.Equal(390, mainsail.BendingConstraintCount);
        Assert.Equal(1202, mainsail.TotalConstraintCount);
        Assert.Equal(392, mainsail.TriangleCount);

        // 3. Topsail (13 x 11)
        Assert.Equal(13, topsail.GridWidth);
        Assert.Equal(11, topsail.GridHeight);
        Assert.Equal(143, topsail.ParticleCount);
        Assert.Equal(262, topsail.StructuralConstraintCount);
        Assert.Equal(240, topsail.ShearConstraintCount);
        Assert.Equal(238, topsail.BendingConstraintCount);
        Assert.Equal(740, topsail.TotalConstraintCount);
        Assert.Equal(240, topsail.TriangleCount);

        // 4. Foresail (13 x 13)
        Assert.Equal(13, foresail.GridWidth);
        Assert.Equal(13, foresail.GridHeight);
        Assert.Equal(169, foresail.ParticleCount);
        Assert.Equal(312, foresail.StructuralConstraintCount);
        Assert.Equal(288, foresail.ShearConstraintCount);
        Assert.Equal(286, foresail.BendingConstraintCount);
        Assert.Equal(886, foresail.TotalConstraintCount);
        Assert.Equal(288, foresail.TriangleCount);

        // 5. Pennant (12 x 5)
        Assert.Equal(12, pennant.GridWidth);
        Assert.Equal(5, pennant.GridHeight);
        Assert.Equal(60, pennant.ParticleCount);
        Assert.Equal(103, pennant.StructuralConstraintCount);
        Assert.Equal(88, pennant.ShearConstraintCount);
        Assert.Equal(86, pennant.BendingConstraintCount);
        Assert.Equal(277, pennant.TotalConstraintCount);
        Assert.Equal(88, pennant.TriangleCount);

        // Aggregate totals across all 5 cloths
        int totalParticles = cape.ParticleCount + mainsail.ParticleCount + topsail.ParticleCount + foresail.ParticleCount + pennant.ParticleCount;
        int totalStruct = cape.StructuralConstraintCount + mainsail.StructuralConstraintCount + topsail.StructuralConstraintCount + foresail.StructuralConstraintCount + pennant.StructuralConstraintCount;
        int totalShear = cape.ShearConstraintCount + mainsail.ShearConstraintCount + topsail.ShearConstraintCount + foresail.ShearConstraintCount + pennant.ShearConstraintCount;
        int totalBend = cape.BendingConstraintCount + mainsail.BendingConstraintCount + topsail.BendingConstraintCount + foresail.BendingConstraintCount + pennant.BendingConstraintCount;
        int totalConstraints = cape.TotalConstraintCount + mainsail.TotalConstraintCount + topsail.TotalConstraintCount + foresail.TotalConstraintCount + pennant.TotalConstraintCount;
        int totalTriangles = cape.TriangleCount + mainsail.TriangleCount + topsail.TriangleCount + foresail.TriangleCount + pennant.TriangleCount;

        Assert.Equal(737, totalParticles);
        Assert.Equal(1353, totalStruct);
        Assert.Equal(1242, totalShear);
        Assert.Equal(1232, totalBend);
        Assert.Equal(3827, totalConstraints);
        Assert.Equal(1242, totalTriangles);
    }

    [Fact]
    public void GravityEquilibrium_RespectsProvotStrainLimit()
    {
        var cape = ClothVerletCore.CreateHeroCapePreset();
        cape.LocalWindVelocity = Vector3.Zero;
        cape.WindTurbulenceAmplitude = 0f;

        for (int frame = 0; frame < 300; frame++)
        {
            cape.Step(1f / 60f);
        }

        for (int i = 0; i < cape.ParticleCount; i++)
        {
            Vector3 p = cape.Positions[i];
            Assert.False(float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsNaN(p.Z));
            Assert.False(float.IsInfinity(p.X) || float.IsInfinity(p.Y) || float.IsInfinity(p.Z));
        }

        // Top row (v = 0) must remain pinned at Y = 0
        for (int u = 0; u < cape.GridWidth; u++)
        {
            Assert.Equal(0f, cape.Positions[cape.IndexOf(u, 0)].Y, precision: 5);
        }

        // Provot strain limiter guarantees structural edges never exceed 108% (+ tiny floating point epsilon)
        Assert.True(cape.MaxObservedStrainRatio <= 1.082f,
            $"Expected MaxObservedStrainRatio <= 1.082, got {cape.MaxObservedStrainRatio}");
    }

    [Fact]
    public void WindAerodynamics_BillowsForwardAndCollidesWithMastOnHeadwind()
    {
        var mainsail = ClothVerletCore.CreateMainsailPreset();
        const float mastZ = -0.28f;
        const float mastRadius = 0.28f;
        mainsail.SetVerticalCylinderCollider(0, 0f, mastZ, -4.0f, 0.5f, mastRadius);

        // 1. Tailwind (+Z = +9.5 m/s) -> center of sail must billow forward (+Z > +0.22m under 12% Provot strain limit)
        mainsail.LocalWindVelocity = new Vector3(0f, 0f, 9.5f);
        for (int f = 0; f < 120; f++)
            mainsail.Step(1f / 60f);

        int centerIdx = mainsail.IndexOf(7, 7);
        Assert.True(mainsail.Positions[centerIdx].Z > 0.22f,
            $"Expected center of sail to billow forward > 0.22m under tailwind, got Z={mainsail.Positions[centerIdx].Z}");

        // 2. Headwind (-Z = -9.5 m/s) -> sail blows back against mast cylinder, must not penetrate mast radius
        mainsail.LocalWindVelocity = new Vector3(0f, 0f, -9.5f);
        for (int f = 0; f < 120; f++)
            mainsail.Step(1f / 60f);

        for (int i = 0; i < mainsail.ParticleCount; i++)
        {
            Vector3 p = mainsail.Positions[i];
            if (p.Y >= -4.0f && p.Y <= 0.5f)
            {
                float dx = p.X;
                float dz = p.Z - mastZ;
                float distToMastAxis = MathF.Sqrt(dx * dx + dz * dz);
                Assert.True(distToMastAxis >= mastRadius - 0.002f,
                    $"Particle {i} penetrated mast cylinder: dist={distToMastAxis} < radius={mastRadius}");
            }
        }
    }

    [Fact]
    public void HeroCape_NeverPenetratesTorsoCapsuleAndSurvivesRapidDashAndTeleport()
    {
        var cape = ClothVerletCore.CreateHeroCapePreset();
        var capA = new Vector3(0f, -0.15f, -0.28f);
        var capB = new Vector3(0f, -0.70f, -0.28f);
        const float capRadius = 0.34f;
        cape.SetCapsuleCollider(0, capA, capB, capRadius);

        Vector3 worldPos = Vector3.Zero;
        float yaw = 0f;
        const float dt = 1f / 60f;

        // 1. Rapid dash at 14.5 m/s for 20 frames, then sudden 180-degree reversal
        for (int f = 0; f < 40; f++)
        {
            if (f < 20)
                worldPos += new Vector3(14.5f * dt, 0f, 0f);
            else
            {
                yaw = MathF.PI;
                worldPos -= new Vector3(14.5f * dt, 0f, 0f);
            }
            cape.NotifyAnchorTransform(worldPos, yaw, 0f, 0f, dt);
            cape.Step(dt);
        }

        // 2. Sudden 50-meter teleportation in 1 frame (island/dungeon transition)
        worldPos += new Vector3(50.0f, 0f, -50.0f);
        cape.NotifyAnchorTransform(worldPos, yaw, 0f, 0f, dt);
        cape.Step(dt);

        // Verify all particles are finite and none penetrate the torso capsule
        Vector3 ab = capB - capA;
        float abLenSq = ab.LengthSquared();

        for (int i = 0; i < cape.ParticleCount; i++)
        {
            Vector3 p = cape.Positions[i];
            Assert.False(float.IsNaN(p.X) || float.IsNaN(p.Y) || float.IsNaN(p.Z));
            if (cape.InvMasses[i] <= 0f) continue;

            float t = System.Math.Clamp(Vector3.Dot(p - capA, ab) / abLenSq, 0f, 1f);
            Vector3 closest = capA + ab * t;
            float dist = Vector3.Distance(p, closest);
            Assert.True(dist >= capRadius - 0.002f,
                $"Cape particle {i} penetrated torso capsule: dist={dist} < radius={capRadius}");
        }
    }

    [Fact]
    public void ZeroGcAllocation_And_RealCpuSolverBenchmarkAcrossAllFiveCloths()
    {
        var cloths = new[]
        {
            ClothVerletCore.CreateHeroCapePreset(),
            ClothVerletCore.CreateMainsailPreset(),
            ClothVerletCore.CreateTopsailPreset(),
            ClothVerletCore.CreateForesailPreset(),
            ClothVerletCore.CreatePennantPreset(),
        };

        // Warm-up 10 frames so JIT compilation finishes before allocation & timing measurement
        for (int w = 0; w < 10; w++)
        {
            for (int c = 0; c < cloths.Length; c++)
                cloths[c].Step(1f / 60f);
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        long startTicks = Stopwatch.GetTimestamp();

        const int benchmarkFrames = 200;
        for (int frame = 0; frame < benchmarkFrames; frame++)
        {
            for (int c = 0; c < cloths.Length; c++)
            {
                cloths[c].Step(1f / 60f);
            }
        }

        long endTicks = Stopwatch.GetTimestamp();
        long gcAfter = GC.GetAllocatedBytesForCurrentThread();

        long allocatedBytes = gcAfter - gcBefore;
        double totalMs = (endTicks - startTicks) * 1000.0 / Stopwatch.Frequency;
        double avgFrameMs = totalMs / benchmarkFrames;

        Assert.Equal(0L, allocatedBytes);
        Assert.True(avgFrameMs >= 0.0 && avgFrameMs < 15.0,
            $"Solver average CPU time per frame across all 5 cloths was {avgFrameMs:F3} ms");
    }
}
