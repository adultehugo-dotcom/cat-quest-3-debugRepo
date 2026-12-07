using Godot;

namespace Felingard.Godot;

/// <summary>
/// High-performance GLB loader & normalizer with PackedScene caching, skeleton-aware bounds
/// normalization, horizontal span clamping (preventing gigantic Mimic/Golem scale blowups),
/// skinned-mesh frustum-cull immunity (ExtraCullMargin + IgnoreOcclusionCulling),
/// double-sided & opaque material repair (fixing invisible Sketchfab/ice GLBs in GL Compatibility),
/// and AnimationPlayer control.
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

        // Compute bounds once on a probe instance, evaluating frame 0 of its idle animation first
        // so Sketchfab FBX-to-GLB root scale/rotation tracks are baked into the measured AABB!
        var probe = packed.Instantiate<Node3D>();
        var meshes = new List<MeshInstance3D>();
        bool hasBounds = false;
        Aabb combined = new();
        if (probe != null)
        {
            var probeAnim = FindAnimationPlayer(probe);
            if (probeAnim != null)
            {
                string? idleAnim = FindBestAnimationName(probeAnim, "idle");
                if (!string.IsNullOrEmpty(idleAnim))
                {
                    ApplyFrameZeroNodeTracks(probeAnim, idleAnim);
                }
            }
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
        bool castShadow = true,
        float maxHorizontalSpan = 0f,
        bool hardenVisibility = false)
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
        {
            mi.CastShadow = shadowMode;
            mi.Visible = true;
            // Prevent Godot 4 GL Compatibility from frustum-culling skinned meshes whose animated bones
            // move outside their static rest-pose local AABB (major cause of "shadow only / invisible mob" bug!)
            mi.ExtraCullMargin = 16384f;
            mi.IgnoreOcclusionCulling = true;
        }

        if (hardenVisibility)
        {
            foreach (var mi in meshes)
            {
                Node? cur = mi;
                while (cur != null && cur != raw)
                {
                    if (cur is Node3D n3) n3.Visible = true;
                    cur = cur.GetParent();
                }
            }
            raw.Visible = true;
            HardenMeshMaterialsForVisibility(meshes);
        }

        var wrapper = new Node3D { Name = raw.Name };
        var pivot = new Node3D { Name = "NormalizedPivot" };
        var normNode = new Node3D { Name = "NormalizedTransform" };
        wrapper.AddChild(pivot);
        pivot.AddChild(normNode);
        normNode.AddChild(raw);

        if (entry.HasBounds)
        {
            Vector3 size = entry.Bounds.Size;
            float horizSpan = Mathf.Max(size.X, size.Z);
            float referenceDim = fitByMaxHorizontalSpan
                ? horizSpan
                : Mathf.Max(size.Y, horizSpan * 0.42f);

            if (referenceDim < 0.0001f)
                referenceDim = Mathf.Max(size.X, Mathf.Max(size.Y, size.Z));

            float scale = referenceDim > 0.0001f ? (targetSize / referenceDim) : 1.0f;

            // Cap horizontal span so wide/squat models (Mimic, Crab, Spider, Golem) can NEVER become gigantic
            if (maxHorizontalSpan > 0.01f && horizSpan > 0.0001f)
                scale = Mathf.Min(scale, maxHorizontalSpan / horizSpan);

            scale = Mathf.Clamp(scale, 0.002f, 250f);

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
        {
            string? idleAnim = FindBestAnimationName(animPlayer, "idle");
            if (!string.IsNullOrEmpty(idleAnim))
                ApplyFrameZeroNodeTracks(animPlayer, idleAnim);
            PlayBestAnimation(animPlayer, "idle");
        }
        RepairDegenerateNodeScalesRecursive(raw);

        return new NormalizedGlb
        {
            Wrapper = wrapper,
            Pivot = pivot,
            AnimPlayer = animPlayer,
            Meshes = meshes,
        };
    }

    private static void RepairDegenerateNodeScalesRecursive(Node node)
    {
        if (node is Node3D n3)
        {
            Vector3 sc = n3.Scale;
            if (!float.IsFinite(sc.X) || !float.IsFinite(sc.Y) || !float.IsFinite(sc.Z)
                || Mathf.Abs(sc.X) < 0.0005f || Mathf.Abs(sc.Y) < 0.0005f || Mathf.Abs(sc.Z) < 0.0005f)
            {
                n3.Scale = Vector3.One;
            }
        }
        foreach (Node child in node.GetChildren())
            RepairDegenerateNodeScalesRecursive(child);
    }

    /// <summary>
    /// Ensures every mesh surface is visible in Godot 4 Forward+ and GL Compatibility:
    /// - Disables backface culling (fixes Sketchfab/Blender negative-determinant inside-out models)
    /// - Repairs near-invisible translucent/glass PBR materials (e.g. Ice Golem crystal shaders)
    /// - Enables realistic PBR normal/rim response under Forward+
    /// </summary>
    public static void HardenMeshMaterialsForVisibility(List<MeshInstance3D> meshes)
    {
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
                    mat = new StandardMaterial3D
                    {
                        AlbedoColor = new Color(0.76f, 0.80f, 0.86f, 1.0f),
                        Roughness = 0.65f,
                    };
                }

                // Double-sided rendering kills 100% of inverted-winding invisibility
                mat.CullMode = BaseMaterial3D.CullModeEnum.Disabled;

                // Repair nearly-transparent or broken-alpha PBR shaders (e.g. Ice Golem glass/transmission)
                if (mat.AlbedoColor.A < 0.82f)
                {
                    Color c = mat.AlbedoColor;
                    // If albedo is also near-black (transmission-only material), lift to bright icy/stone tone
                    if (c.R < 0.12f && c.G < 0.12f && c.B < 0.12f && mat.AlbedoTexture == null)
                        c = new Color(0.68f, 0.86f, 0.98f, 1.0f);
                    else
                        c.A = 1.0f;
                    mat.AlbedoColor = c;
                }

                if (mat.Transparency is BaseMaterial3D.TransparencyEnum.Alpha
                    or BaseMaterial3D.TransparencyEnum.AlphaHash
                    or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass)
                {
                    mat.Transparency = mat.AlbedoTexture != null
                        ? BaseMaterial3D.TransparencyEnum.AlphaScissor
                        : BaseMaterial3D.TransparencyEnum.Disabled;
                    mat.AlphaScissorThreshold = 0.25f;
                    mat.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly;
                }

                // Clamp ultra-metallic mirror surfaces so they stay bright & readable
                if (mat.Metallic > 0.72f)
                    mat.Metallic = 0.48f;
                if (mat.Roughness < 0.28f)
                    mat.Roughness = 0.36f;

                mi.SetSurfaceOverrideMaterial(s, mat);
            }
        }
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
                var orig = mi.GetSurfaceOverrideMaterial(s) ?? mi.GetActiveMaterial(s);
                StandardMaterial3D mat;
                if (orig is StandardMaterial3D std)
                {
                    mat = mi.GetSurfaceOverrideMaterial(s) == std ? std : (StandardMaterial3D)std.Duplicate();
                }
                else
                {
                    mat = new StandardMaterial3D
                    {
                        Roughness = 0.68f,
                        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    };
                }

                if (tintColor.HasValue && tintStrength > 0.001f)
                {
                    Color blended = mat.AlbedoColor.Lerp(tintColor.Value, Mathf.Clamp(tintStrength, 0f, 1f));
                    blended.A = Mathf.Max(mat.AlbedoColor.A, 0.95f);
                    mat.AlbedoColor = blended;
                }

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
                        : new StandardMaterial3D { Roughness = 0.72f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
                    mi.SetSurfaceOverrideMaterial(s, mat);
                }

                if (flashing)
                {
                    if (!mat.HasMeta("_hitflash_saved"))
                    {
                        mat.SetMeta("_hitflash_saved", true);
                        mat.SetMeta("_hitflash_orig_en", mat.EmissionEnabled);
                        mat.SetMeta("_hitflash_orig_col", mat.Emission);
                        mat.SetMeta("_hitflash_orig_eng", mat.EmissionEnergyMultiplier);
                    }
                    mat.EmissionEnabled = true;
                    mat.Emission = new Color(1.0f, 0.92f, 0.85f);
                    mat.EmissionEnergyMultiplier = 1.6f * flashAmount;
                }
                else if (mat.HasMeta("_hitflash_saved"))
                {
                    mat.EmissionEnabled = mat.GetMeta("_hitflash_orig_en").AsBool();
                    mat.Emission = mat.GetMeta("_hitflash_orig_col").AsColor();
                    mat.EmissionEnergyMultiplier = mat.GetMeta("_hitflash_orig_eng").AsSingle();
                    mat.RemoveMeta("_hitflash_saved");
                }
            }
        }
    }

    /// <summary>
    /// Extracts the first mesh from a GLB with its parent Node3D transform chain baked in,
    /// AND automatically corrects Z-up / flattened FBX-to-GLB grass or foliage meshes so blades
    /// stand upright along +Y with their base grounded at Y = 0.
    /// </summary>
    public static (Mesh? mesh, float scale, Vector3 offset) ExtractFirstMeshNormalized(string resPath, float targetHeight, bool ensureUprightFoliage = true)
    {
        var entry = GetOrLoad(resPath);
        if (entry == null) return (null, 1f, Vector3.Zero);

        var raw = entry.Scene.Instantiate<Node3D>();
        if (raw == null) return (null, 1f, Vector3.Zero);

        var meshes = new List<MeshInstance3D>();
        CollectMeshesRecursive(raw, meshes);
        Mesh? found = null;
        float scale = 1f;
        Vector3 offset = Vector3.Zero;

        if (meshes.Count > 0 && meshes[0].Mesh != null)
        {
            MeshInstance3D mi = meshes[0];
            // Accumulate local Basis from raw root down to the MeshInstance3D
            Basis accBasis = Basis.Identity;
            Node? cur = mi;
            while (cur != null && cur != raw)
            {
                if (cur is Node3D n3)
                    accBasis = n3.Transform.Basis * accBasis;
                cur = cur.GetParent();
            }

            found = BakeUprightMeshIfNeeded(mi.Mesh, accBasis, ensureUprightFoliage);
            Aabb aabb = found.GetAabb();
            float h = Mathf.Max(0.001f, aabb.Size.Y);
            scale = Mathf.Clamp(targetHeight / h, 0.01f, 200f);
            Vector3 c = aabb.Position + aabb.Size * 0.5f;
            offset = new Vector3(-c.X * scale, -aabb.Position.Y * scale, -c.Z * scale);
        }

        raw.Free();
        return (found, scale, offset);
    }

    private static Mesh BakeUprightMeshIfNeeded(Mesh srcMesh, Basis nodeBasis, bool ensureUprightFoliage)
    {
        Aabb rawAabb = srcMesh.GetAabb();
        Aabb transformedAabb = TransformAabb(rawAabb, new Transform3D(nodeBasis, Vector3.Zero));

        Basis fixBasis = nodeBasis;
        // If even after nodeBasis the mesh is flattened (height Y much smaller than Z or X, common in Z-up grass GLBs),
        // rotate -90 deg around X (or Z) so the vertical blade axis aligns with +Y!
        if (ensureUprightFoliage)
        {
            if (transformedAabb.Size.Y < transformedAabb.Size.Z * 0.55f && transformedAabb.Size.Z > transformedAabb.Size.X * 0.65f)
            {
                fixBasis = new Basis(Vector3.Right, Mathf.Pi * 0.5f) * fixBasis;
            }
            else if (transformedAabb.Size.Y < transformedAabb.Size.X * 0.55f && transformedAabb.Size.X > transformedAabb.Size.Z * 0.65f)
            {
                fixBasis = new Basis(Vector3.Back, Mathf.Pi * 0.5f) * fixBasis;
            }
        }

        // If fixBasis is virtually identity, return srcMesh as-is
        if (fixBasis.IsEqualApprox(Basis.Identity))
            return srcMesh;

        var baked = new ArrayMesh();
        int surfCount = srcMesh.GetSurfaceCount();
        for (int s = 0; s < surfCount; s++)
        {
            var arrays = srcMesh.SurfaceGetArrays(s);
            if (arrays == null || arrays.Count <= (int)Mesh.ArrayType.Vertex) continue;

            var vertsVariant = arrays[(int)Mesh.ArrayType.Vertex];
            Vector3[] verts = vertsVariant.AsVector3Array();
            if (verts == null || verts.Length == 0) continue;

            for (int i = 0; i < verts.Length; i++)
                verts[i] = fixBasis * verts[i];
            arrays[(int)Mesh.ArrayType.Vertex] = verts;

            if (arrays.Count > (int)Mesh.ArrayType.Normal && arrays[(int)Mesh.ArrayType.Normal].VariantType != Variant.Type.Nil)
            {
                Vector3[] norms = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                if (norms != null && norms.Length == verts.Length)
                {
                    Basis normalBasis = fixBasis.Inverse().Transposed();
                    for (int i = 0; i < norms.Length; i++)
                        norms[i] = (normalBasis * norms[i]).Normalized();
                    arrays[(int)Mesh.ArrayType.Normal] = norms;
                }
            }

            baked.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            var mat = srcMesh.SurfaceGetMaterial(s);
            if (mat != null)
                baked.SurfaceSetMaterial(baked.GetSurfaceCount() - 1, mat);
        }

        return baked.GetSurfaceCount() > 0 ? baked : srcMesh;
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

            // Skinned GLBs (Mixamo / Sketchfab cm->m rigs like Ice Golem & Mimic) frequently have
            // a Skeleton3D rest-pose scale or orientation that differs dramatically from raw Mesh.GetAabb()!
            // Keep the exact ground-floor Y minimum so skeletons never float above Y=0!
            if (mi.GetParent() is Skeleton3D skel && skel.GetBoneCount() > 1)
            {
                if (TryComputeSkeletonRestAabb(skel, parentTransform, out Aabb boneAabb))
                {
                    float meshMax = Mathf.Max(worldAabb.Size.X, Mathf.Max(worldAabb.Size.Y, worldAabb.Size.Z));
                    float boneMax = Mathf.Max(boneAabb.Size.X, Mathf.Max(boneAabb.Size.Y, boneAabb.Size.Z));
                    if (boneMax > 0.001f && (meshMax > boneMax * 2.4f || meshMax < boneMax * 0.35f || worldAabb.Size.Y < boneAabb.Size.Y * 0.35f))
                    {
                        Vector3 pad = boneAabb.Size * 0.22f;
                        // Anchor bottom Y to the actual lowest foot bone or mesh vertex without artificial downward padding!
                        float floorY = boneAabb.Position.Y;
                        if (Mathf.Abs(worldAabb.Position.Y - boneAabb.Position.Y) < boneAabb.Size.Y * 0.35f)
                            floorY = Mathf.Min(worldAabb.Position.Y, boneAabb.Position.Y);
                        worldAabb = new Aabb(
                            new Vector3(boneAabb.Position.X - pad.X, floorY, boneAabb.Position.Z - pad.Z),
                            new Vector3(boneAabb.Size.X + pad.X * 2f, boneAabb.Size.Y + pad.Y * 0.85f, boneAabb.Size.Z + pad.Z * 2f));
                    }
                }
            }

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

    private static bool TryComputeSkeletonRestAabb(Skeleton3D skel, Transform3D skelWorldTransform, out Aabb result)
    {
        int count = skel.GetBoneCount();
        if (count <= 0)
        {
            result = new Aabb();
            return false;
        }

        bool any = false;
        Vector3 min = Vector3.Zero;
        Vector3 max = Vector3.Zero;
        for (int b = 0; b < count; b++)
        {
            Vector3 p = skelWorldTransform * skel.GetBoneGlobalRest(b).Origin;
            if (!any)
            {
                min = p;
                max = p;
                any = true;
            }
            else
            {
                min = new Vector3(Mathf.Min(min.X, p.X), Mathf.Min(min.Y, p.Y), Mathf.Min(min.Z, p.Z));
                max = new Vector3(Mathf.Max(max.X, p.X), Mathf.Max(max.Y, p.Y), Mathf.Max(max.Z, p.Z));
            }
        }

        result = new Aabb(min, max - min);
        return any && result.Size.LengthSquared() > 0.0001f;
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

    private static void ApplyFrameZeroNodeTracks(AnimationPlayer ap, string animName)
    {
        try
        {
            var anim = ap.GetAnimation(animName);
            if (anim == null) return;
            Node? animRoot = ap.GetNodeOrNull(ap.RootNode) ?? ap.GetParent();
            if (animRoot == null) return;

            int trackCount = anim.GetTrackCount();
            for (int t = 0; t < trackCount; t++)
            {
                if (anim.TrackGetKeyCount(t) <= 0) continue;
                var trackType = anim.TrackGetType(t);
                if (trackType != Animation.TrackType.Position3D
                    && trackType != Animation.TrackType.Rotation3D
                    && trackType != Animation.TrackType.Scale3D)
                    continue;

                NodePath path = anim.TrackGetPath(t);
                string pathStr = path.ToString();
                if (string.IsNullOrEmpty(pathStr) || pathStr.Contains(':')) continue; // Skip bone/property sub-tracks

                if (animRoot.GetNodeOrNull(path) is not Node3D target) continue;

                switch (trackType)
                {
                    case Animation.TrackType.Position3D:
                        target.Position = anim.PositionTrackInterpolate(t, 0.0);
                        break;
                    case Animation.TrackType.Rotation3D:
                        target.Quaternion = anim.RotationTrackInterpolate(t, 0.0);
                        break;
                    case Animation.TrackType.Scale3D:
                        Vector3 s = anim.ScaleTrackInterpolate(t, 0.0);
                        if (s.LengthSquared() > 1e-8f)
                            target.Scale = s;
                        break;
                }
            }
        }
        catch
        {
            // Keep static rest bounds if any track is malformed
        }
    }

    private static string? FindBestAnimationName(AnimationPlayer ap, string desiredKeyword)
    {
        string[] list = ap.GetAnimationList();
        if (list.Length == 0) return null;

        string lower = desiredKeyword.ToLowerInvariant();

        if (lower == "idle")
        {
            foreach (string name in list)
            {
                string nl = name.ToLowerInvariant();
                if (nl.Equals("idle") || nl.EndsWith("|idle") || nl.Contains("idle_neutral") || nl.Contains("idle_sword") || nl.Contains("snake_idle") || nl.Contains("frog_idle") || nl.Contains("rat_idle") || nl.Contains("spider_idle"))
                    return name;
            }
            foreach (string name in list)
            {
                string nl = name.ToLowerInvariant();
                if (nl.Contains("idle") && !nl.Contains("gun"))
                    return name;
            }
        }

        foreach (string name in list)
        {
            if (name.ToLowerInvariant().Contains(lower))
                return name;
        }

        if (lower is "walk" or "swim" or "fly" or "glide")
        {
            foreach (string name in list)
            {
                string nl = name.ToLowerInvariant();
                if (nl.Contains("walk") || nl.Contains("swim") || nl.Contains("fly") || nl.Contains("run") || nl.Contains("gallop") || nl.Contains("jump") || nl.Contains("move"))
                    return name;
            }
        }
        else if (lower == "attack")
        {
            foreach (string name in list)
            {
                string nl = name.ToLowerInvariant();
                if (nl.Contains("sword_slash") || nl.Contains("attack") || nl.Contains("bite") || nl.Contains("slash") || nl.Contains("headbutt") || nl.Contains("punch") || nl.Contains("claw") || nl.Contains("roar"))
                    return name;
            }
        }
        else if (lower == "hit")
        {
            foreach (string name in list)
            {
                string nl = name.ToLowerInvariant();
                if (nl.Contains("hit") || nl.Contains("hurt") || nl.Contains("react") || nl.Contains("damage"))
                    return name;
            }
        }

        return list[0];
    }

    public static void PlayBestAnimation(AnimationPlayer? ap, string desiredKeyword)
    {
        if (ap == null) return;
        string? match = FindBestAnimationName(ap, desiredKeyword);
        if (string.IsNullOrEmpty(match)) return;

        if (ap.CurrentAnimation != match || !ap.IsPlaying())
        {
            var anim = ap.GetAnimation(match);
            if (anim != null && !desiredKeyword.Equals("death", StringComparison.OrdinalIgnoreCase))
                anim.LoopMode = Animation.LoopModeEnum.Linear;
            ap.Play(match);
        }
    }
}
