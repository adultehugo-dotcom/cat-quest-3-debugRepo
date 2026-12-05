using Godot;

namespace Felingard.Godot;

/// <summary>
/// High-performance GLB loader & normalizer with PackedScene caching, height/span normalization,
/// ground-alignment (Min.Y = 0), material tint/emissive helpers, and AnimationPlayer control.
/// </summary>
public static class GlbHelper
{
    public sealed class NormalizedGlb
    {
        public required Node3D Wrapper { get; init; }
        public required Node3D Pivot { get; init; }
        public AnimationPlayer? AnimPlayer { get; init; }
        public List<MeshInstance3D> Meshes { get; init; } = new();
    }

    private sealed class CachedGlbBounds
    {
        public required PackedScene Scene { get; init; }
        public bool HasBounds { get; init; }
        public Aabb Bounds { get; init; }
    }

    private static readonly Dictionary<string, CachedGlbBounds?> Cache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Texture2D?> TexCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Shader?> ShaderCache = new(StringComparer.Ordinal);

    public static Texture2D? LoadTexture(string resPath)
    {
        if (TexCache.TryGetValue(resPath, out var cached)) return cached;
        Texture2D? tex = ResourceLoader.Exists(resPath) ? ResourceLoader.Load<Texture2D>(resPath) : null;
        TexCache[resPath] = tex;
        return tex;
    }

    public static Shader? LoadShader(string resPath)
    {
        if (ShaderCache.TryGetValue(resPath, out var cached)) return cached;
        Shader? sh = ResourceLoader.Exists(resPath) ? ResourceLoader.Load<Shader>(resPath) : null;
        ShaderCache[resPath] = sh;
        return sh;
    }

    private static CachedGlbBounds? GetOrLoad(string resPath)
    {
        if (Cache.TryGetValue(resPath, out var existing)) return existing;
        if (!ResourceLoader.Exists(resPath))
        {
            Cache[resPath] = null;
            return null;
        }
        var packed = ResourceLoader.Load<PackedScene>(resPath);
        if (packed == null)
        {
            Cache[resPath] = null;
            return null;
        }

        // Compute bounds once on a probe instance so repeated instantiations are ultra-fast
        var probe = packed.Instantiate<Node3D>();
        var meshes = new List<MeshInstance3D>();
        bool hasBounds = false;
        Aabb combined = new();
        if (probe != null)
        {
            CollectBoundsRecursive(probe, Transform3D.Identity, meshes, ref hasBounds, ref combined);
            probe.Free();
        }

        var entry = new CachedGlbBounds
        {
            Scene = packed,
            HasBounds = hasBounds,
            Bounds = combined,
        };
        Cache[resPath] = entry;
        return entry;
    }

    public static NormalizedGlb? InstantiateNormalized(
        string resPath,
        float targetSize,
        bool fitByMaxHorizontalSpan = false,
        float yawOffsetDeg = 0f,
        float yOffset = 0f,
        bool castShadow = true)
    {
        var entry = GetOrLoad(resPath);
        if (entry == null) return null;

        var raw = entry.Scene.Instantiate<Node3D>();
        if (raw == null) return null;

        var meshes = new List<MeshInstance3D>();
        CollectMeshesRecursive(raw, meshes);

        var shadowMode = castShadow
            ? GeometryInstance3D.ShadowCastingSetting.On
            : GeometryInstance3D.ShadowCastingSetting.Off;
        foreach (var mi in meshes)
            mi.CastShadow = shadowMode;

        var wrapper = new Node3D { Name = raw.Name };
        var pivot = new Node3D { Name = "NormalizedPivot" };
        var normNode = new Node3D { Name = "NormalizedTransform" };
        wrapper.AddChild(pivot);
        pivot.AddChild(normNode);
        normNode.AddChild(raw);

        if (entry.HasBounds)
        {
            Vector3 size = entry.Bounds.Size;
            float referenceDim = fitByMaxHorizontalSpan
                ? Mathf.Max(size.X, size.Z)
                : size.Y;

            if (referenceDim < 0.0001f)
                referenceDim = Mathf.Max(size.X, Mathf.Max(size.Y, size.Z));

            float scale = referenceDim > 0.0001f ? (targetSize / referenceDim) : 1.0f;
            scale = Mathf.Clamp(scale, 0.005f, 500f);

            Vector3 center = entry.Bounds.Position + size * 0.5f;
            normNode.Scale = Vector3.One * scale;
            normNode.Position = new Vector3(
                -center.X * scale,
                -entry.Bounds.Position.Y * scale + yOffset,
                -center.Z * scale);
        }

        if (Mathf.Abs(yawOffsetDeg) > 0.01f)
            pivot.RotationDegrees = new Vector3(0f, yawOffsetDeg, 0f);

        var animPlayer = FindAnimationPlayer(raw);
        if (animPlayer != null)
            PlayBestAnimation(animPlayer, "idle");

        return new NormalizedGlb
        {
            Wrapper = wrapper,
            Pivot = pivot,
            AnimPlayer = animPlayer,
            Meshes = meshes,
        };
    }

    public static void ApplyTintAndEmission(
        List<MeshInstance3D> meshes,
        Color? tintColor = null,
        float tintStrength = 0f,
        Color? emissionColor = null,
        float emissionEnergy = 0f)
    {
        if (tintColor == null && emissionColor == null) return;

        foreach (var mi in meshes)
        {
            if (mi.Mesh == null) continue;
            int surfCount = mi.Mesh.GetSurfaceCount();
            for (int s = 0; s < surfCount; s++)
            {
                var orig = mi.GetActiveMaterial(s);
                StandardMaterial3D mat;
                if (orig is StandardMaterial3D std)
                {
                    mat = (StandardMaterial3D)std.Duplicate();
                }
                else
                {
                    mat = new StandardMaterial3D { Roughness = 0.72f };
                }

                if (tintColor.HasValue && tintStrength > 0.001f)
                    mat.AlbedoColor = mat.AlbedoColor.Lerp(tintColor.Value, Mathf.Clamp(tintStrength, 0f, 1f));

                if (emissionColor.HasValue && emissionEnergy > 0.001f)
                {
                    mat.EmissionEnabled = true;
                    mat.Emission = emissionColor.Value;
                    mat.EmissionEnergyMultiplier = emissionEnergy;
                }

                mi.SetSurfaceOverrideMaterial(s, mat);
            }
        }
    }

    public static void SetHitFlash(List<MeshInstance3D> meshes, float flashAmount)
    {
        bool flashing = flashAmount > 0.01f;
        foreach (var mi in meshes)
        {
            if (mi.Mesh == null) continue;
            int surfCount = mi.Mesh.GetSurfaceCount();
            for (int s = 0; s < surfCount; s++)
            {
                var mat = mi.GetSurfaceOverrideMaterial(s) as StandardMaterial3D;
                if (mat == null)
                {
                    if (!flashing) continue;
                    var orig = mi.GetActiveMaterial(s);
                    mat = orig is StandardMaterial3D std
                        ? (StandardMaterial3D)std.Duplicate()
                        : new StandardMaterial3D { Roughness = 0.72f };
                    mi.SetSurfaceOverrideMaterial(s, mat);
                }

                if (flashing)
                {
                    mat.EmissionEnabled = true;
                    mat.Emission = new Color(1.0f, 0.92f, 0.85f);
                    mat.EmissionEnergyMultiplier = 1.8f * flashAmount;
                }
                else if (mat.Emission == new Color(1.0f, 0.92f, 0.85f))
                {
                    mat.EmissionEnabled = false;
                    mat.EmissionEnergyMultiplier = 0f;
                }
            }
        }
    }

    public static (Mesh? mesh, float scale, Vector3 offset) ExtractFirstMeshNormalized(string resPath, float targetHeight)
    {
        var entry = GetOrLoad(resPath);
        if (entry == null) return (null, 1f, Vector3.Zero);

        var raw = entry.Scene.Instantiate<Node3D>();
        if (raw == null) return (null, 1f, Vector3.Zero);

        var meshes = new List<MeshInstance3D>();
        CollectMeshesRecursive(raw, meshes);
        Mesh? found = meshes.Count > 0 ? meshes[0].Mesh : null;
        float scale = 1f;
        Vector3 offset = Vector3.Zero;
        if (found != null)
        {
            Aabb aabb = found.GetAabb();
            float h = Mathf.Max(0.001f, aabb.Size.Y);
            scale = Mathf.Clamp(targetHeight / h, 0.01f, 200f);
            Vector3 c = aabb.Position + aabb.Size * 0.5f;
            offset = new Vector3(-c.X * scale, -aabb.Position.Y * scale, -c.Z * scale);
        }
        raw.Free();
        return (found, scale, offset);
    }

    private static void CollectMeshesRecursive(Node node, List<MeshInstance3D> meshes)
    {
        if (node is MeshInstance3D mi && mi.Mesh != null)
            meshes.Add(mi);
        foreach (Node child in node.GetChildren())
            CollectMeshesRecursive(child, meshes);
    }

    private static void CollectBoundsRecursive(
        Node node,
        Transform3D parentTransform,
        List<MeshInstance3D> meshes,
        ref bool hasBounds,
        ref Aabb combined)
    {
        Transform3D current = parentTransform;
        if (node is Node3D n3d)
            current = parentTransform * n3d.Transform;

        if (node is MeshInstance3D mi && mi.Mesh != null)
        {
            meshes.Add(mi);
            Aabb localAabb = mi.Mesh.GetAabb();
            Aabb worldAabb = TransformAabb(localAabb, current);
            if (!hasBounds)
            {
                combined = worldAabb;
                hasBounds = true;
            }
            else
            {
                combined = combined.Merge(worldAabb);
            }
        }

        foreach (Node child in node.GetChildren())
            CollectBoundsRecursive(child, current, meshes, ref hasBounds, ref combined);
    }

    private static Aabb TransformAabb(Aabb aabb, Transform3D xform)
    {
        Vector3 min = aabb.Position;
        Vector3 max = aabb.Position + aabb.Size;
        Vector3 first = xform * new Vector3(min.X, min.Y, min.Z);
        Vector3 outMin = first;
        Vector3 outMax = first;

        for (int ix = 0; ix < 2; ix++)
        {
            for (int iy = 0; iy < 2; iy++)
            {
                for (int iz = 0; iz < 2; iz++)
                {
                    Vector3 corner = xform * new Vector3(
                        ix == 0 ? min.X : max.X,
                        iy == 0 ? min.Y : max.Y,
                        iz == 0 ? min.Z : max.Z);
                    outMin = new Vector3(
                        Mathf.Min(outMin.X, corner.X),
                        Mathf.Min(outMin.Y, corner.Y),
                        Mathf.Min(outMin.Z, corner.Z));
                    outMax = new Vector3(
                        Mathf.Max(outMax.X, corner.X),
                        Mathf.Max(outMax.Y, corner.Y),
                        Mathf.Max(outMax.Z, corner.Z));
                }
            }
        }

        return new Aabb(outMin, outMax - outMin);
    }

    private static AnimationPlayer? FindAnimationPlayer(Node root)
    {
        if (root is AnimationPlayer ap) return ap;
        foreach (Node child in root.GetChildren())
        {
            var found = FindAnimationPlayer(child);
            if (found != null) return found;
        }
        return null;
    }

    public static void PlayBestAnimation(AnimationPlayer? ap, string desiredKeyword)
    {
        if (ap == null) return;
        string[] list = ap.GetAnimationList();
        if (list.Length == 0) return;

        string? match = null;
        string lower = desiredKeyword.ToLowerInvariant();
        foreach (string name in list)
        {
            if (name.ToLowerInvariant().Contains(lower))
            {
                match = name;
                break;
            }
        }

        if (match == null && lower == "walk")
        {
            foreach (string name in list)
            {
                string nl = name.ToLowerInvariant();
                if (nl.Contains("run") || nl.Contains("gallop") || nl.Contains("jump") || nl.Contains("swim") || nl.Contains("move"))
                {
                    match = name;
                    break;
                }
            }
        }
        else if (match == null && lower == "attack")
        {
            foreach (string name in list)
            {
                string nl = name.ToLowerInvariant();
                if (nl.Contains("bite") || nl.Contains("slash") || nl.Contains("hit") || nl.Contains("punch") || nl.Contains("claw") || nl.Contains("roar"))
                {
                    match = name;
                    break;
                }
            }
        }

        match ??= list[0];
        if (ap.CurrentAnimation != match || !ap.IsPlaying())
        {
            var anim = ap.GetAnimation(match);
            if (anim != null && lower != "death")
                anim.LoopMode = Animation.LoopModeEnum.Linear;
            ap.Play(match);
        }
    }
}
