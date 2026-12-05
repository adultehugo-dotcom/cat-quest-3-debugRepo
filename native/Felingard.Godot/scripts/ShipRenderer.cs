using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

public partial class ShipRenderer : Node3D
{
    private Node3D _hullPivot = null!;

    public void Initialize()
    {
        _hullPivot = new Node3D { Name = "ShipHullPivot" };
        AddChild(_hullPivot);

        // Normalize sail_ship.glb to a full 5.4m hull length floating cleanly on the waterline
        var norm = GlbHelper.InstantiateNormalized(
            "res://assets/models/ships/sail_ship.glb",
            targetSize: 5.4f,
            fitByMaxHorizontalSpan: true,
            yawOffsetDeg: 180f,
            yOffset: -0.25f);

        if (norm != null)
        {
            _hullPivot.AddChild(norm.Wrapper);
            return;
        }

        var hull = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(2.3f, 0.85f, 4.8f) },
            Position = new Vector3(0, 0.35f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#7a4626"), Roughness = 0.78f },
        };
        var mast = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.12f, Height = 4.2f },
            Position = new Vector3(0, 2.35f, -0.2f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#5a321a") },
        };
        var sail = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(2.4f, 2.5f, 0.12f) },
            Position = new Vector3(0, 2.65f, -0.35f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHtml("#f8f1df"), Roughness = 0.9f },
        };
        _hullPivot.AddChild(hull);
        _hullPivot.AddChild(mast);
        _hullPivot.AddChild(sail);
    }

    public void Sync(GameState state)
    {
        Visible = state.ZoneId == "overworld";
        if (!Visible) return;

        var ship = state.Ship;
        Position = new Vector3(
            (float)ship.X,
            (float)(ShorelineNavigation.WaterLevelY + ship.BobY),
            (float)ship.Z);

        Rotation = new Vector3((float)ship.Pitch, (float)ship.Angle, (float)ship.Roll);
    }
}
