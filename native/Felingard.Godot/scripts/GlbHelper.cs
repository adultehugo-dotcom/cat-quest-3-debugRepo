using Godot;

namespace Felingard.Godot;

/// <summary>
/// Normalizes any imported .glb PackedScene to an exact target height or length,
/// centers XZ, grounds Min.Y to Y = 0, and exposes AnimationPlayer helpers.
/// Fixes microscopic/giant/underground Blender/Quaternius GLB exports automatically.
/// </summary>
public static class GlbHelper
{
    public sealed class NormalizedGlb
    {
        public required Node3D Wrapper { get; init; }
        public AnimationPlayer? AnimPlayer { get; init; }
        public List<MeshInstance3D> Meshes { get; init; } = new();
    }

    public static NormalizedGlb? InstantiateNormalized(
        string resPath,
        float targetSize,
        bool fitByMaxHorizontalSpan = false,
        float yawOffsetDeg = 0f,
        float yOffset = 0f)
    {
        if (!ResourceLoader.Exists(resPath)) return null;
        var packed = ResourceLoader.Load<PackedScene>(resPath);
        if (packed == null) return null;

        var raw = packed.Instantiate<Node3D>();
        if (raw == null) return null;

        var meshes = new List<MeshInstance3D>();
        bool hasBounds = false;
        Aabb combined = new Aabb();
        CollectBoundsRecursive(raw, Transform3D.Identity, meshes, ref hasBounds, ref combined);

        var wrapper = new Node3D { Name = raw.Name };
        var pivot = new Node3D { Name = "NormalizedPivot" };
        var normNode = new Node3D { Name = "NormalizedTransform" };
        wrapper.AddChild(pivot);
        pivot.AddChild(normNode);
        normNode.AddChild(raw);

        if (hasBounds)
        {
            Vector3 size = combined.Size;
            float referenceDim = fitByMaxHorizontalSpan
                ? Mathf.Max(size.X, size.Z)
                : size.Y;

            if (referenceDim < 0.0001f)
                referenceDim = Mathf.Max(size.X, Mathf.Max(size.Y, size.Z));

            float scale = referenceDim > 0.0001f ? (targetSize / referenceDim) : 1.0f;
            scale = Mathf.Clamp(scale, 0.01f, 500f);

            Vector3 center = combined.Position + size * 0.5f;
            normNode.Scale = Vector3.One * scale;
            normNode.Position = new Vector3(
                -center.X * scale,
                -combined.Position.Y * scale + yOffset,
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
            AnimPlayer = animPlayer,
            Meshes = meshes,
        };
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
                if (nl.Contains("run") || nl.Contains("gallop") || nl.Contains("jump") || nl.Contains("swim"))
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
