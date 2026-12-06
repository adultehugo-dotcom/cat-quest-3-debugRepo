using System.Diagnostics;
using Felingard.Core.Physics;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Godot 4.4 MeshInstance3D wrapper around ClothVerletCore.
/// Pre-allocates vertex, normal, UV, and index buffers and instruments real CPU solver time,
/// vertex upload time, and per-frame GC allocations.
/// </summary>
public partial class ClothMeshNode3D : MeshInstance3D
{
    public static readonly List<ClothMeshNode3D> ActiveInstances = new();

    public ClothVerletCore Solver { get; private set; } = null!;

    private ArrayMesh _mesh = null!;
    private Vector3[] _godotVertices = Array.Empty<Vector3>();
    private Vector3[] _godotNormals = Array.Empty<Vector3>();
    private Vector2[] _godotUvs = Array.Empty<Vector2>();
    private int[] _godotIndices = Array.Empty<int>();
    private global::Godot.Collections.Array _surfaceArrays = null!;
    private Material? _clothMaterial;

    // Real-time measured performance telemetry (never estimated)
    public double LastSolverCpuMs { get; private set; }
    public double LastUploadCpuMs { get; private set; }
    public long LastGcAllocatedBytes { get; private set; }

    public void InitializeWithSolver(ClothVerletCore solver, Material? material = null)
    {
        Solver = solver;
        int n = solver.ParticleCount;

        _godotVertices = new Vector3[n];
        _godotNormals = new Vector3[n];
        _godotUvs = new Vector2[n];
        _godotIndices = new int[solver.TriangleIndices.Length];

        for (int i = 0; i < n; i++)
        {
            var uv = solver.Uvs[i];
            _godotUvs[i] = new Vector2(uv.X, uv.Y);
        }
        Array.Copy(solver.TriangleIndices, _godotIndices, _godotIndices.Length);

        _surfaceArrays = new global::Godot.Collections.Array();
        _surfaceArrays.Resize((int)Mesh.ArrayType.Max);
        _surfaceArrays[(int)Mesh.ArrayType.TexUV] = _godotUvs;
        _surfaceArrays[(int)Mesh.ArrayType.Index] = _godotIndices;

        _mesh = new ArrayMesh();
        Mesh = _mesh;

        if (material != null)
        {
            _clothMaterial = material;
        }
        else
        {
            _clothMaterial = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.78f, 0.18f, 0.22f, 1.0f),
                Roughness = 0.82f,
                Metallic = 0.04f,
                SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                RimEnabled = true,
                Rim = 0.24f,
                RimTint = 0.35f,
            };
        }

        CastShadow = ShadowCastingSetting.DoubleSided;
        UploadMeshFromSolver();

        if (!ActiveInstances.Contains(this))
            ActiveInstances.Add(this);
    }

    public override void _ExitTree()
    {
        ActiveInstances.Remove(this);
        base._ExitTree();
    }

    public void SetClothMaterial(Material material)
    {
        _clothMaterial = material;
        if (_mesh != null && _mesh.GetSurfaceCount() > 0)
            _mesh.SurfaceSetMaterial(0, _clothMaterial);
    }

    public void StepAndUpload(float dt)
    {
        if (Solver == null || !IsVisibleInTree())
        {
            LastSolverCpuMs = 0.0;
            LastUploadCpuMs = 0.0;
            LastGcAllocatedBytes = 0;
            return;
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();

        Solver.Step(dt);
        LastSolverCpuMs = Solver.LastSolverCpuMs;

        long uploadStartTicks = Stopwatch.GetTimestamp();
        UploadMeshFromSolver();
        long uploadEndTicks = Stopwatch.GetTimestamp();

        long gcAfter = GC.GetAllocatedBytesForCurrentThread();

        LastUploadCpuMs = (uploadEndTicks - uploadStartTicks) * 1000.0 / Stopwatch.Frequency;
        LastGcAllocatedBytes = System.Math.Max(0L, gcAfter - gcBefore);
    }

    private void UploadMeshFromSolver()
    {
        int n = Solver.ParticleCount;
        var srcPos = Solver.Positions;
        var srcNorm = Solver.Normals;

        for (int i = 0; i < n; i++)
        {
            var p = srcPos[i];
            var nm = srcNorm[i];
            _godotVertices[i] = new Vector3(p.X, p.Y, p.Z);
            _godotNormals[i] = new Vector3(nm.X, nm.Y, nm.Z);
        }

        _surfaceArrays[(int)Mesh.ArrayType.Vertex] = _godotVertices;
        _surfaceArrays[(int)Mesh.ArrayType.Normal] = _godotNormals;

        _mesh.ClearSurfaces();
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, _surfaceArrays);
        if (_clothMaterial != null && _mesh.GetSurfaceCount() > 0)
        {
            _mesh.SurfaceSetMaterial(0, _clothMaterial);
        }
    }
}
