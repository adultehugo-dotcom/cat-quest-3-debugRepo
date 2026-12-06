using Felingard.Core.Data;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Brings the crystalline ocean depths to life beneath the transparent water surface:
/// - Shimmering schools of tropical & silver reef fish circling island shallows
/// - Gliding manta rays (with flapping wings) and sea turtles over sandy seabeds
/// - Colorful coral reef clusters, swaying underwater kelp fronds, and sunken ruins
/// - Rare majestic sightings of the Loch Ness Monster (Nessie) out at sea: loads the CC0
///   realistic web GLB if downloaded, or a rich multi-segment articulated PBR plesiosaur
///   that surfaces in swirling foam rings, cruises with undulating neck/humps, and dives!
/// </summary>
public partial class UnderwaterLifeRenderer : Node3D
{
    private ShorelineNavigation _shoreline = null!;
    private float _time;

    // 1) Shimmering fish schools (MultiMesh for zero-overhead 60+ FPS)
    private const int FishCount = 128;
    private MultiMesh _fishMm = null!;
    private readonly FishAgent[] _fish = new FishAgent[FishCount];

    private struct FishAgent
    {
        public Vector3 Center;
        public float OrbitRadius;
        public float OrbitAngle;
        public float Speed;
        public float DepthY;
        public float Phase;
        public float Scale;
    }

    // 2) Gliding manta rays & sea turtles
    private readonly List<MarineSwimmer> _swimmers = new();

    private sealed class MarineSwimmer
    {
        public required Node3D Root { get; init; }
        public Node3D? LeftWing { get; init; }
        public Node3D? RightWing { get; init; }
        public Vector3 Center { get; init; }
        public float OrbitRx { get; init; }
        public float OrbitRz { get; init; }
        public float Angle { get; set; }
        public float Speed { get; init; }
        public float DepthY { get; init; }
        public float Phase { get; init; }
        public bool IsManta { get; init; }
    }

    // 3) Swaying underwater kelp fronds
    private readonly List<(Node3D Node, float Phase, float BaseYaw)> _kelpNodes = new();

    // 4) Loch Ness Monster (Nessie) oceanic sighting event!
    private Node3D _nessieRoot = null!;
    private Node3D? _nessieGlbHolder;
    private readonly List<Node3D> _nessieNeckSegments = new();
    private readonly List<Node3D> _nessieFlippers = new();
    private Node3D? _nessieTail;
    private MeshInstance3D _nessieFoamRingA = null!;
    private MeshInstance3D _nessieFoamRingB = null!;
    private StandardMaterial3D _nessieFoamMatA = null!;
    private StandardMaterial3D _nessieFoamMatB = null!;

    private enum NessieState { Waiting, Surfacing, Cruising, Diving }
    private NessieState _nessieState = NessieState.Waiting;
    private float _nessieTimer = 8.0f; // First sighting arrives fairly soon once player explores the sea!
    private float _nessieStateDuration = 12.0f;
    private Vector3 _nessiePos = new(56f, -6.5f, 32f);
    private Vector3 _nessieHeading = new(0.8f, 0f, -0.6f);
    private float _nessieTurnRate = 0.08f;

    public void Initialize(GameDatabase db, ShorelineNavigation shoreline)
    {
        _shoreline = shoreline;
        var rng = new Random(7741);

        BuildCoralReefsAndKelp(db, rng);
        BuildFishSchools(db, rng);
        BuildMantasAndTurtles(db, rng);
        BuildLochNessMonster();
    }

    private void BuildCoralReefsAndKelp(GameDatabase db, Random rng)
    {
        var coralColors = new[]
        {
            Color.FromHtml("#e85d75"),
            Color.FromHtml("#f4a261"),
            Color.FromHtml("#9b5de5"),
            Color.FromHtml("#2ec4b6"),
            Color.FromHtml("#e9c46a"),
        };

        var coralMats = new StandardMaterial3D[coralColors.Length];
        for (int i = 0; i < coralColors.Length; i++)
        {
            coralMats[i] = new StandardMaterial3D
            {
                AlbedoColor = coralColors[i],
                Roughness = 0.72f,
                EmissionEnabled = true,
                Emission = coralColors[i],
                EmissionEnergyMultiplier = 0.16f,
            };
        }

        var kelpMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#1f7a5a"),
            Roughness = 0.65f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var ruinStoneMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#4b6369"),
            Roughness = 0.88f,
        };

        var coralSphere = new SphereMesh { Radius = 0.42f, RadialSegments = 8, Rings = 5 };
        var coralBranch = new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.22f, Height = 0.95f, RadialSegments = 7 };
        var kelpBlade = new BoxMesh { Size = new Vector3(0.24f, 1.85f, 0.06f) };

        foreach (string iid in db.IslandsFile.AllIslandIds)
        {
            var prof = _shoreline.GetProfile(iid);
            int reefClusters = iid == "felingard" ? 18 : 9;

            for (int i = 0; i < reefClusters; i++)
            {
                double ang = (i / (double)reefClusters) * System.Math.PI * 2.0 + (rng.NextDouble() - 0.5) * 0.28;
                double coastR = _shoreline.GetIslandCoastRadius(iid, ang);
                double dist = coastR + 2.8 + rng.NextDouble() * 8.5;
                float wx = (float)(prof.CenterX + System.Math.Cos(ang) * dist);
                float wz = (float)(prof.CenterZ + System.Math.Sin(ang) * dist);

                var sample = _shoreline.SampleShorelineField(wx, wz);
                if (sample.SignedDistance < 2.2) continue;

                float depthY = -Mathf.Clamp((float)sample.SignedDistance * 0.24f + 0.65f, 0.95f, 3.6f);
                var cluster = new Node3D { Position = new Vector3(wx, depthY, wz) };
                AddChild(cluster);

                // Coral heads + branching staghorn coral
                int pieces = 2 + rng.Next(3);
                for (int c = 0; c < pieces; c++)
                {
                    var mat = coralMats[rng.Next(coralMats.Length)];
                    bool isBranch = rng.NextDouble() > 0.45;
                    cluster.AddChild(new MeshInstance3D
                    {
                        Mesh = isBranch ? coralBranch : coralSphere,
                        Position = new Vector3((float)(rng.NextDouble() - 0.5) * 1.4f, isBranch ? 0.35f : 0.12f, (float)(rng.NextDouble() - 0.5) * 1.4f),
                        RotationDegrees = new Vector3((float)(rng.NextDouble() - 0.5) * 26f, (float)(rng.NextDouble() * 360.0), (float)(rng.NextDouble() - 0.5) * 26f),
                        Scale = Vector3.One * (0.75f + (float)rng.NextDouble() * 0.85f),
                        MaterialOverride = mat,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                }

                // Swaying underwater kelp fronds
                int fronds = 1 + rng.Next(3);
                for (int k = 0; k < fronds; k++)
                {
                    float byaw = (float)(rng.NextDouble() * Mathf.Tau);
                    var kPivot = new Node3D
                    {
                        Position = new Vector3((float)(rng.NextDouble() - 0.5) * 1.8f, 0.0f, (float)(rng.NextDouble() - 0.5) * 1.8f),
                        Rotation = new Vector3(0f, byaw, 0f),
                    };
                    kPivot.AddChild(new MeshInstance3D
                    {
                        Mesh = kelpBlade,
                        Position = new Vector3(0f, 0.85f, 0f),
                        MaterialOverride = kelpMat,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                    cluster.AddChild(kPivot);
                    _kelpNodes.Add((kPivot, (float)(rng.NextDouble() * Mathf.Tau), byaw));
                }

                // Occasional sunken stone ruin pillars visible through the clear turquoise water!
                if (i % 5 == 0)
                {
                    cluster.AddChild(new MeshInstance3D
                    {
                        Mesh = new CylinderMesh { TopRadius = 0.48f, BottomRadius = 0.55f, Height = 2.6f, RadialSegments = 8 },
                        Position = new Vector3(0.7f, 0.25f, -0.5f),
                        RotationDegrees = new Vector3(68f, (float)(rng.NextDouble() * 360.0), 18f),
                        MaterialOverride = ruinStoneMat,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    });
                }
            }
        }
    }

    private void BuildFishSchools(GameDatabase db, Random rng)
    {
        // Sleek elongated fish body mesh with golden-cyan shimmer
        var fishMesh = new SphereMesh { Radius = 0.16f, Height = 0.52f, RadialSegments = 6, Rings = 4 };
        fishMesh.Material = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#ffe08a"),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#5eead4"),
            EmissionEnergyMultiplier = 0.28f,
            Roughness = 0.25f,
            Metallic = 0.35f,
        };

        _fishMm = new MultiMesh
        {
            Mesh = fishMesh,
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            InstanceCount = FishCount,
        };
        AddChild(new MultiMeshInstance3D
        {
            Name = "FishSchools",
            Multimesh = _fishMm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        var islands = db.IslandsFile.AllIslandIds;
        int schoolCount = 16;
        var schoolCenters = new Vector3[schoolCount];
        for (int s = 0; s < schoolCount; s++)
        {
            string iid = islands[s % islands.Count];
            var prof = _shoreline.GetProfile(iid);
            double ang = (s * 1.93 + rng.NextDouble() * 0.5) % (System.Math.PI * 2.0);
            double coastR = _shoreline.GetIslandCoastRadius(iid, ang);
            double dist = coastR + 4.5 + rng.NextDouble() * 7.5;
            schoolCenters[s] = new Vector3(
                (float)(prof.CenterX + System.Math.Cos(ang) * dist),
                0f,
                (float)(prof.CenterZ + System.Math.Sin(ang) * dist));
        }

        for (int i = 0; i < FishCount; i++)
        {
            int sc = i % schoolCount;
            _fish[i] = new FishAgent
            {
                Center = schoolCenters[sc],
                OrbitRadius = 2.2f + (float)rng.NextDouble() * 3.8f,
                OrbitAngle = (float)(rng.NextDouble() * Mathf.Tau),
                Speed = (0.48f + (float)rng.NextDouble() * 0.42f) * ((sc & 1) == 0 ? 1f : -1f),
                DepthY = -0.62f - (float)rng.NextDouble() * 0.95f,
                Phase = (float)(rng.NextDouble() * Mathf.Tau),
                Scale = 0.65f + (float)rng.NextDouble() * 0.65f,
            };
        }
    }

    private void BuildMantasAndTurtles(GameDatabase db, Random rng)
    {
        var mantaMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#1f3b54"),
            Roughness = 0.35f,
            Metallic = 0.12f,
        };
        var turtleShellMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#2e664b"),
            Roughness = 0.55f,
        };
        var turtleSkinMat = new StandardMaterial3D
        {
            AlbedoColor = Color.FromHtml("#5d8c65"),
            Roughness = 0.62f,
        };

        var islands = db.IslandsFile.AllIslandIds;
        for (int i = 0; i < 18; i++)
        {
            bool isManta = i < 10;
            string iid = islands[i % islands.Count];
            var prof = _shoreline.GetProfile(iid);
            double ang = (i * 1.37) % (System.Math.PI * 2.0);
            double coastR = _shoreline.GetIslandCoastRadius(iid, ang);
            double dist = coastR + (isManta ? 9.5 + rng.NextDouble() * 14.0 : 4.0 + rng.NextDouble() * 7.0);
            Vector3 center = new(
                (float)(prof.CenterX + System.Math.Cos(ang) * dist),
                0f,
                (float)(prof.CenterZ + System.Math.Sin(ang) * dist));

            var root = new Node3D { Name = isManta ? $"Manta_{i}" : $"Turtle_{i}" };
            AddChild(root);

            Node3D? leftWing = null;
            Node3D? rightWing = null;

            if (isManta)
            {
                // Sleek gliding manta ray with articulated flapping pectoral wings + whip tail
                root.AddChild(new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 0.55f, Height = 0.35f, RadialSegments = 8, Rings = 5 },
                    Scale = new Vector3(1.1f, 0.32f, 1.85f),
                    MaterialOverride = mantaMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                leftWing = new Node3D { Position = new Vector3(-0.35f, 0f, 0.05f) };
                leftWing.AddChild(new MeshInstance3D
                {
                    Mesh = new PrismMesh { Size = new Vector3(1.65f, 0.09f, 1.35f) },
                    Position = new Vector3(-0.68f, 0f, 0f),
                    RotationDegrees = new Vector3(0f, 90f, 0f),
                    MaterialOverride = mantaMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                rightWing = new Node3D { Position = new Vector3(0.35f, 0f, 0.05f) };
                rightWing.AddChild(new MeshInstance3D
                {
                    Mesh = new PrismMesh { Size = new Vector3(1.65f, 0.09f, 1.35f) },
                    Position = new Vector3(0.68f, 0f, 0f),
                    RotationDegrees = new Vector3(0f, -90f, 0f),
                    MaterialOverride = mantaMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                root.AddChild(leftWing);
                root.AddChild(rightWing);
                root.AddChild(new MeshInstance3D
                {
                    Mesh = new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.07f, Height = 1.9f, RadialSegments = 6 },
                    Position = new Vector3(0f, 0f, -1.55f),
                    RotationDegrees = new Vector3(90f, 0f, 0f),
                    MaterialOverride = mantaMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
            }
            else
            {
                // Graceful sea turtle with domed carapace, head & paddling flippers
                root.AddChild(new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 0.58f, Height = 0.55f, RadialSegments = 10, Rings = 6 },
                    Scale = new Vector3(1.0f, 0.55f, 1.25f),
                    MaterialOverride = turtleShellMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                root.AddChild(new MeshInstance3D
                {
                    Mesh = new SphereMesh { Radius = 0.20f, RadialSegments = 7, Rings = 5 },
                    Position = new Vector3(0f, -0.02f, 0.78f),
                    Scale = new Vector3(0.85f, 0.75f, 1.25f),
                    MaterialOverride = turtleSkinMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                leftWing = new Node3D { Position = new Vector3(-0.46f, -0.04f, 0.30f) };
                leftWing.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(0.65f, 0.07f, 0.26f) },
                    Position = new Vector3(-0.28f, 0f, 0f),
                    MaterialOverride = turtleSkinMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                rightWing = new Node3D { Position = new Vector3(0.46f, -0.04f, 0.30f) };
                rightWing.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(0.65f, 0.07f, 0.26f) },
                    Position = new Vector3(0.28f, 0f, 0f),
                    MaterialOverride = turtleSkinMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
                root.AddChild(leftWing);
                root.AddChild(rightWing);
            }

            _swimmers.Add(new MarineSwimmer
            {
                Root = root,
                LeftWing = leftWing,
                RightWing = rightWing,
                Center = center,
                OrbitRx = isManta ? 6.5f + (float)rng.NextDouble() * 6.5f : 3.2f + (float)rng.NextDouble() * 3.8f,
                OrbitRz = isManta ? 5.5f + (float)rng.NextDouble() * 5.5f : 2.8f + (float)rng.NextDouble() * 3.5f,
                Angle = (float)(rng.NextDouble() * Mathf.Tau),
                Speed = isManta ? 0.22f + (float)rng.NextDouble() * 0.14f : 0.18f + (float)rng.NextDouble() * 0.10f,
                DepthY = isManta ? -1.15f - (float)rng.NextDouble() * 0.75f : -0.78f - (float)rng.NextDouble() * 0.45f,
                Phase = (float)(rng.NextDouble() * Mathf.Tau),
                IsManta = isManta,
            });
        }
    }

    private void BuildLochNessMonster()
    {
        _nessieRoot = new Node3D { Name = "LochNessMonster", Visible = false };
        AddChild(_nessieRoot);

        // 1) Prefer downloaded CC0 realistic Plesiosaur / Loch Ness web GLB if present!
        const string webNessiePath = "res://assets/realistic_web/creatures/loch_ness.glb";
        var webGlb = GlbHelper.InstantiateNormalized(
            webNessiePath,
            targetSize: 13.5f,
            fitByMaxHorizontalSpan: true,
            yawOffsetDeg: 0f,
            yOffset: -1.8f,
            castShadow: true,
            hardenVisibility: true);

        if (webGlb != null)
        {
            _nessieGlbHolder = webGlb.Wrapper;
            _nessieRoot.AddChild(webGlb.Wrapper);
            if (webGlb.AnimPlayer != null)
                GlbHelper.PlayBestAnimation(webGlb.AnimPlayer, "walk");
        }
        else
        {
            // 2) High-detail sculpted articulated PBR Loch Ness Plesiosaur fallback (always looks awesome!)
            var skinMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#1c3d3c"),
                Roughness = 0.26f,
                Metallic = 0.12f,
            };
            var bellyMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#3c665f"),
                Roughness = 0.34f,
            };
            var finMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#152e2e"),
                Roughness = 0.30f,
            };
            var eyeMat = new StandardMaterial3D
            {
                AlbedoColor = Color.FromHtml("#facc15"),
                EmissionEnabled = true,
                Emission = Color.FromHtml("#fbbf24"),
                EmissionEnergyMultiplier = 2.4f,
            };

            // Powerful submerged plesiosaur torso + two iconic arched Loch Ness dorsal humps!
            _nessieRoot.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 1.55f, Height = 3.2f, RadialSegments = 14, Rings = 8 },
                Position = new Vector3(0f, 0.25f, 0f),
                Scale = new Vector3(1.15f, 0.85f, 2.35f),
                MaterialOverride = skinMat,
            });
            _nessieRoot.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 1.15f, Height = 2.2f, RadialSegments = 12, Rings = 8 },
                Position = new Vector3(0f, 0.55f, -3.55f),
                Scale = new Vector3(0.88f, 0.92f, 1.55f),
                MaterialOverride = skinMat,
            });
            // Dorsal ridge spines along humps
            for (int r = 0; r < 6; r++)
            {
                float rz = 1.6f - r * 1.15f;
                float ry = r < 3 ? 1.50f : 1.38f;
                _nessieRoot.AddChild(new MeshInstance3D
                {
                    Mesh = new PrismMesh { Size = new Vector3(0.22f, 0.55f, 0.52f) },
                    Position = new Vector3(0f, ry, rz),
                    MaterialOverride = finMat,
                });
            }

            // Articulated 5-segment serpentine neck rising gracefully out of the sea + sculpted head
            Node3D parentSeg = _nessieRoot;
            Vector3 firstOffset = new(0f, 0.85f, 2.85f);
            float[] segRadii = { 0.72f, 0.58f, 0.48f, 0.40f, 0.34f };
            for (int s = 0; s < segRadii.Length; s++)
            {
                var seg = new Node3D
                {
                    Position = s == 0 ? firstOffset : new Vector3(0f, 0.92f, 0.34f),
                };
                seg.AddChild(new MeshInstance3D
                {
                    Mesh = new CylinderMesh
                    {
                        TopRadius = segRadii[Mathf.Min(s + 1, segRadii.Length - 1)],
                        BottomRadius = segRadii[s],
                        Height = 1.18f,
                        RadialSegments = 10,
                    },
                    Position = new Vector3(0f, 0.48f, 0.14f),
                    RotationDegrees = new Vector3(18f, 0f, 0f),
                    MaterialOverride = s % 2 == 0 ? skinMat : bellyMat,
                });
                parentSeg.AddChild(seg);
                _nessieNeckSegments.Add(seg);
                parentSeg = seg;
            }

            // Sculpted plesiosaur head with snout & glowing golden eyes
            var head = new Node3D { Position = new Vector3(0f, 0.98f, 0.45f) };
            head.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.44f, RadialSegments = 10, Rings = 6 },
                Scale = new Vector3(0.88f, 0.72f, 1.75f),
                Position = new Vector3(0f, 0f, 0.38f),
                MaterialOverride = skinMat,
            });
            head.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.085f, RadialSegments = 6, Rings = 4 },
                Position = new Vector3(-0.27f, 0.12f, 0.48f),
                MaterialOverride = eyeMat,
            });
            head.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.085f, RadialSegments = 6, Rings = 4 },
                Position = new Vector3(0.27f, 0.12f, 0.48f),
                MaterialOverride = eyeMat,
            });
            parentSeg.AddChild(head);
            _nessieNeckSegments.Add(head);

            // 4 wide marine flippers
            float[] fz = { 1.25f, -2.05f };
            for (int row = 0; row < 2; row++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    var fl = new Node3D { Position = new Vector3(side * 1.25f, -0.35f, fz[row]) };
                    fl.AddChild(new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = new Vector3(2.35f, 0.16f, 0.85f) },
                        Position = new Vector3(side * 1.05f, 0f, -0.15f),
                        RotationDegrees = new Vector3(0f, -side * 22f, 0f),
                        MaterialOverride = finMat,
                    });
                    _nessieRoot.AddChild(fl);
                    _nessieFlippers.Add(fl);
                }
            }

            // Long sweeping aquatic tail
            _nessieTail = new Node3D { Position = new Vector3(0f, 0.15f, -5.2f) };
            _nessieTail.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.62f, Height = 4.2f, RadialSegments = 8 },
                Position = new Vector3(0f, -0.1f, -2.0f),
                RotationDegrees = new Vector3(90f, 0f, 0f),
                MaterialOverride = skinMat,
            });
            _nessieRoot.AddChild(_nessieTail);
        }

        // Expanding concentric surface foam wake rings around Nessie whenever surfacing/cruising/diving
        _nessieFoamMatA = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.92f, 0.98f, 1.0f, 0.72f),
            EmissionEnabled = true,
            Emission = Color.FromHtml("#bae6fd"),
            EmissionEnergyMultiplier = 0.35f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        _nessieFoamMatB = (StandardMaterial3D)_nessieFoamMatA.Duplicate();

        _nessieFoamRingA = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 2.6f, OuterRadius = 3.15f, Rings = 28, RingSegments = 8 },
            MaterialOverride = _nessieFoamMatA,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _nessieFoamRingB = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 3.8f, OuterRadius = 4.35f, Rings = 28, RingSegments = 8 },
            MaterialOverride = _nessieFoamMatB,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_nessieFoamRingA);
        AddChild(_nessieFoamRingB);
    }

    public void Sync(GameState state, WeatherController weather, float dt)
    {
        bool active = state.ZoneId == "overworld";
        Visible = active;
        if (!active) return;

        _time += dt;

        Vector2 shipXZ = new((float)state.Ship.X, (float)state.Ship.Z);

        // 1) Animate shimmering fish schools with autonomous school drift & hull-avoidance scattering
        for (int i = 0; i < FishCount; i++)
        {
            ref var f = ref _fish[i];
            f.OrbitAngle += f.Speed * dt;
            float r = f.OrbitRadius + Mathf.Sin(_time * 1.8f + f.Phase) * 0.45f;
            // Autonomous figure-8 school drift across reefs and channels
            float driftX = Mathf.Sin(_time * 0.24f + (i % 16) * 0.7f) * 2.6f;
            float driftZ = Mathf.Cos(_time * 0.19f + (i % 16) * 0.7f) * 2.6f;
            float fx = f.Center.X + driftX + Mathf.Cos(f.OrbitAngle) * r;
            float fz = f.Center.Z + driftZ + Mathf.Sin(f.OrbitAngle) * r;

            // Scatter away from the ship's hull if it passes over the school
            Vector2 deltaShip = new Vector2(fx, fz) - shipXZ;
            float distShip = deltaShip.Length();
            float evadeYaw = 0f;
            if (distShip < 5.8f && distShip > 0.05f)
            {
                Vector2 push = (deltaShip / distShip) * (5.8f - distShip) * 0.92f;
                fx += push.X;
                fz += push.Y;
                evadeYaw = Mathf.Atan2(push.X, push.Y) * 0.35f;
            }

            float waveOffset = (float)ShipPhysics.SampleOceanWave(fx, fz, _time, weather.WaveAmplitude).Height * 0.35f;
            float fy = (float)ShorelineNavigation.WaterLevelY + f.DepthY + waveOffset + Mathf.Sin(_time * 2.6f + f.Phase) * 0.16f;

            float dirSign = f.Speed >= 0f ? 1f : -1f;
            float yaw = Mathf.Atan2(-Mathf.Sin(f.OrbitAngle) * dirSign, Mathf.Cos(f.OrbitAngle) * dirSign) + evadeYaw;
            float wag = Mathf.Sin(_time * 11.5f + f.Phase) * 0.18f;
            Basis b = Basis.FromEuler(new Vector3(Mathf.Pi * 0.5f, yaw + wag, 0f)).Scaled(new Vector3(f.Scale * 0.65f, f.Scale * 1.15f, f.Scale * 0.65f));
            _fishMm.SetInstanceTransform(i, new Transform3D(b, new Vector3(fx, fy, fz)));
        }

        // 2) Animate gliding manta rays & sea turtles with hull avoidance
        foreach (var sw in _swimmers)
        {
            sw.Angle += sw.Speed * dt;
            float x = sw.Center.X + Mathf.Cos(sw.Angle) * sw.OrbitRx;
            float z = sw.Center.Z + Mathf.Sin(sw.Angle) * sw.OrbitRz;
            float vx = -Mathf.Sin(sw.Angle) * sw.OrbitRx;
            float vz = Mathf.Cos(sw.Angle) * sw.OrbitRz;

            Vector2 deltaShip = new Vector2(x, z) - shipXZ;
            float distShip = deltaShip.Length();
            if (distShip < 6.4f && distShip > 0.05f)
            {
                Vector2 push = (deltaShip / distShip) * (6.4f - distShip) * 0.75f;
                x += push.X;
                z += push.Y;
            }

            float y = (float)ShorelineNavigation.WaterLevelY + sw.DepthY + Mathf.Sin(_time * 1.4f + sw.Phase) * 0.14f;

            sw.Root.Position = new Vector3(x, y, z);
            sw.Root.Rotation = new Vector3(0f, Mathf.Atan2(vx, vz), Mathf.Sin(_time * 1.2f + sw.Phase) * 0.12f);

            float flapFreq = sw.IsManta ? 2.4f : 3.2f;
            float flapAmp = sw.IsManta ? 0.32f : 0.24f;
            float flap = Mathf.Sin(_time * flapFreq + sw.Phase) * flapAmp;
            if (sw.LeftWing != null)
                sw.LeftWing.Rotation = sw.IsManta ? new Vector3(0f, 0f, flap) : new Vector3(0f, flap * 0.7f, flap * 0.5f);
            if (sw.RightWing != null)
                sw.RightWing.Rotation = sw.IsManta ? new Vector3(0f, 0f, -flap) : new Vector3(0f, -flap * 0.7f, -flap * 0.5f);
        }

        // 3) Gently sway underwater kelp fronds in the ocean current
        for (int i = 0; i < _kelpNodes.Count; i++)
        {
            var (node, ph, byaw) = _kelpNodes[i];
            float swayX = Mathf.Sin(_time * 1.55f + ph) * 0.24f;
            float swayZ = Mathf.Cos(_time * 1.25f + ph * 1.3f) * 0.20f;
            node.Rotation = new Vector3(swayX, byaw, swayZ);
        }

        // 4) Loch Ness Monster (Nessie) rare open-sea sighting state machine!
        UpdateLochNessMonster(state, weather, dt);
    }

    private void UpdateLochNessMonster(GameState state, WeatherController weather, float dt)
    {
        Vector3 focus = state.Ship.IsSailing
            ? new Vector3((float)state.Ship.X, 0f, (float)state.Ship.Z)
            : new Vector3((float)state.Player.X, 0f, (float)state.Player.Z);

        _nessieTimer -= dt * (state.Ship.IsSailing ? 1.35f : 0.75f);

        switch (_nessieState)
        {
            case NessieState.Waiting:
                _nessieRoot.Visible = false;
                _nessieFoamRingA.Visible = false;
                _nessieFoamRingB.Visible = false;
                if (_nessieTimer <= 0f)
                {
                    if (TryPickOpenSeaSpot(focus, out Vector3 spawnPos, out Vector3 heading))
                    {
                        _nessiePos = new Vector3(spawnPos.X, -5.8f, spawnPos.Z);
                        _nessieHeading = heading;
                        _nessieTurnRate = (float)GD.RandRange(-0.12, 0.12);
                        _nessieState = NessieState.Surfacing;
                        _nessieStateDuration = 3.2f;
                        _nessieTimer = _nessieStateDuration;
                    }
                    else
                    {
                        _nessieTimer = 4.0f;
                    }
                }
                break;

            case NessieState.Surfacing:
            {
                float u = 1f - Mathf.Clamp(_nessieTimer / _nessieStateDuration, 0f, 1f);
                float ease = 1f - Mathf.Pow(1f - u, 2.6f);
                AdvanceNessieCourse(dt, 2.2f);
                float waveY = (float)ShipPhysics.SampleOceanWave(_nessiePos.X, _nessiePos.Z, _time, weather.WaveAmplitude).Height;
                _nessiePos.Y = Mathf.Lerp(-5.6f, (float)ShorelineNavigation.WaterLevelY - 0.55f + waveY, ease);
                ApplyNessiePose(dt, focus, u);
                UpdateNessieFoam(0.85f * u);
                if (_nessieTimer <= 0f)
                {
                    _nessieState = NessieState.Cruising;
                    _nessieStateDuration = 14.0f;
                    _nessieTimer = _nessieStateDuration;
                }
                break;
            }

            case NessieState.Cruising:
            {
                AdvanceNessieCourse(dt, 3.3f);
                float waveY = (float)ShipPhysics.SampleOceanWave(_nessiePos.X, _nessiePos.Z, _time, weather.WaveAmplitude).Height;
                _nessiePos.Y = (float)ShorelineNavigation.WaterLevelY - 0.55f + waveY + Mathf.Sin(_time * 1.45f) * 0.24f;
                ApplyNessiePose(dt, focus, 1f);
                UpdateNessieFoam(0.75f);

                // Dive gracefully if getting close to any island coastline or timer completes
                var coast = _shoreline.SampleShorelineField(_nessiePos.X, _nessiePos.Z);
                if (_nessieTimer <= 0f || coast.SignedDistance < 12.0)
                {
                    _nessieState = NessieState.Diving;
                    _nessieStateDuration = 3.6f;
                    _nessieTimer = _nessieStateDuration;
                }
                break;
            }

            case NessieState.Diving:
            {
                float u = 1f - Mathf.Clamp(_nessieTimer / _nessieStateDuration, 0f, 1f);
                AdvanceNessieCourse(dt, 2.4f);
                _nessiePos.Y = Mathf.Lerp((float)ShorelineNavigation.WaterLevelY - 0.55f, -6.5f, u * u);
                ApplyNessiePose(dt, focus, 1f - u);
                UpdateNessieFoam((1f - u) * 0.9f);
                if (_nessieTimer <= 0f)
                {
                    _nessieState = NessieState.Waiting;
                    _nessieTimer = (float)GD.RandRange(18.0, 32.0);
                    _nessieRoot.Visible = false;
                    _nessieFoamRingA.Visible = false;
                    _nessieFoamRingB.Visible = false;
                }
                break;
            }
        }
    }

    private bool TryPickOpenSeaSpot(Vector3 focus, out Vector3 pos, out Vector3 heading)
    {
        for (int attempt = 0; attempt < 24; attempt++)
        {
            float ang = (float)GD.RandRange(0.0, Mathf.Tau);
            float dist = (float)GD.RandRange(22.0, 38.0);
            float x = Mathf.Clamp(focus.X + Mathf.Cos(ang) * dist, -138f, 138f);
            float z = Mathf.Clamp(focus.Z + Mathf.Sin(ang) * dist, -138f, 138f);
            var s = _shoreline.SampleShorelineField(x, z);
            if (s.SignedDistance >= 14.5)
            {
                pos = new Vector3(x, -5.5f, z);
                // Swim roughly perpendicular to the viewer so the dramatic serpentine profile is unmistakable!
                Vector3 toFocus = (focus - pos).Normalized();
                heading = new Vector3(-toFocus.Z, 0f, toFocus.X).Normalized();
                return true;
            }
        }
        pos = Vector3.Zero;
        heading = Vector3.Forward;
        return false;
    }

    private void AdvanceNessieCourse(float dt, float speed)
    {
        float cos = Mathf.Cos(_nessieTurnRate * dt);
        float sin = Mathf.Sin(_nessieTurnRate * dt);
        _nessieHeading = new Vector3(
            _nessieHeading.X * cos - _nessieHeading.Z * sin,
            0f,
            _nessieHeading.X * sin + _nessieHeading.Z * cos).Normalized();
        _nessiePos.X += _nessieHeading.X * speed * dt;
        _nessiePos.Z += _nessieHeading.Z * speed * dt;
    }

    private void ApplyNessiePose(float dt, Vector3 focus, float surfacePresence)
    {
        _nessieRoot.Visible = true;
        _nessieRoot.Position = _nessiePos;
        float yaw = Mathf.Atan2(_nessieHeading.X, _nessieHeading.Z);
        float pitch = _nessieState == NessieState.Diving ? 0.34f : (_nessieState == NessieState.Surfacing ? -0.22f : Mathf.Sin(_time * 1.45f) * 0.08f);
        _nessieRoot.Rotation = new Vector3(pitch, yaw, Mathf.Sin(_time * 1.2f) * 0.07f);

        // Undulate sculpted neck segments & peer curiously toward the player's galleon
        for (int i = 0; i < _nessieNeckSegments.Count; i++)
        {
            float swayY = Mathf.Sin(_time * 1.85f - i * 0.45f) * 0.14f;
            float nodX = Mathf.Cos(_time * 1.45f - i * 0.38f) * 0.10f;
            _nessieNeckSegments[i].Rotation = new Vector3(nodX, swayY, 0f);
        }
        for (int i = 0; i < _nessieFlippers.Count; i++)
        {
            float side = (i & 1) == 0 ? -1f : 1f;
            float stroke = Mathf.Sin(_time * 2.4f + (i / 2) * 1.4f) * 0.32f;
            _nessieFlippers[i].Rotation = new Vector3(stroke * 0.5f, 0f, side * stroke);
        }
        if (_nessieTail != null)
            _nessieTail.Rotation = new Vector3(0f, Mathf.Sin(_time * 2.6f) * 0.32f, 0f);

        if (_nessieGlbHolder != null)
            _nessieGlbHolder.Scale = Vector3.One * (0.94f + surfacePresence * 0.06f);
    }

    private void UpdateNessieFoam(float alpha)
    {
        bool show = alpha > 0.05f;
        _nessieFoamRingA.Visible = show;
        _nessieFoamRingB.Visible = show;
        if (!show) return;

        float pA = (_time * 0.55f) % 1.0f;
        float pB = (_time * 0.55f + 0.5f) % 1.0f;
        float wy = (float)ShorelineNavigation.WaterLevelY + 0.06f;

        _nessieFoamRingA.Position = new Vector3(_nessiePos.X, wy, _nessiePos.Z);
        _nessieFoamRingA.Scale = new Vector3(0.7f + pA * 1.45f, 0.35f, 1.05f + pA * 1.65f);
        _nessieFoamMatA.AlbedoColor = new Color(0.92f, 0.98f, 1.0f, (1f - pA) * alpha * 0.72f);

        _nessieFoamRingB.Position = new Vector3(_nessiePos.X, wy, _nessiePos.Z);
        _nessieFoamRingB.Scale = new Vector3(0.7f + pB * 1.45f, 0.35f, 1.05f + pB * 1.65f);
        _nessieFoamMatB.AlbedoColor = new Color(0.92f, 0.98f, 1.0f, (1f - pB) * alpha * 0.72f);
    }
}
