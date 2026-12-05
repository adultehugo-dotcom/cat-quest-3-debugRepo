using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Live custom-drawn 176x148 Cat Quest minimap using Godot Control._Draw():
/// renders shaped islands (or dungeon rooms), Miaou-bourg plaza, portals, unopened chests,
/// ship icon, enemies/bosses, pulsing quest star/edge arrow, and oriented player chevron.
/// </summary>
public partial class MinimapControl : Control
{
    private GameEngine _engine = null!;
    private float _pulseTime;

    private static readonly Dictionary<string, Color> IslandFillColors = new()
    {
        ["felingard"] = Color.FromHtml("#6db55c"),
        ["tropical"] = Color.FromHtml("#d2be73"),
        ["mountain"] = Color.FromHtml("#c5dce8"),
        ["mystic"] = Color.FromHtml("#6e8c73"),
        ["wild"] = Color.FromHtml("#5d9952"),
        ["archipelago"] = Color.FromHtml("#7eb86d"),
        ["desert"] = Color.FromHtml("#e6bf67"),
        ["volcanic"] = Color.FromHtml("#593f44"),
    };

    public void Initialize(GameEngine engine)
    {
        _engine = engine;
        CustomMinimumSize = new Vector2(176f, 148f);
        ClipContents = true;
    }

    public void Tick(float dt)
    {
        _pulseTime += dt;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_engine == null) return;
        var s = _engine.State;
        Vector2 sz = Size;
        Vector2 center = sz * 0.5f;

        bool isOverworld = s.ZoneId == "overworld";
        Color bgCol = isOverworld ? Color.FromHtml("#1a5b82") : Color.FromHtml("#1a1526");
        DrawRect(new Rect2(Vector2.Zero, sz), bgCol, true);

        float focusX = s.Ship.IsSailing ? (float)s.Ship.X : (float)s.Player.X;
        float focusZ = s.Ship.IsSailing ? (float)s.Ship.Z : (float)s.Player.Z;
        float scale = isOverworld ? (s.Ship.IsSailing ? 1.15f : 1.75f) : 2.9f;

        Vector2 WorldToMini(double wx, double wz) =>
            new(center.X + ((float)wx - focusX) * scale, center.Y + ((float)wz - focusZ) * scale);

        if (isOverworld)
        {
            // Subtle ocean grid lines
            Color gridCol = new(1f, 1f, 1f, 0.06f);
            for (int g = -160; g <= 160; g += 40)
            {
                Vector2 p1 = WorldToMini(g, -180);
                Vector2 p2 = WorldToMini(g, 180);
                DrawLine(p1, p2, gridCol, 1f);
                Vector2 h1 = WorldToMini(-180, g);
                Vector2 h2 = WorldToMini(180, g);
                DrawLine(h1, h2, gridCol, 1f);
            }

            // Draw shaped coastline polygons for all 8 islands
            foreach (string iid in _engine.Db.IslandsFile.AllIslandIds)
            {
                var prof = _engine.Shoreline.GetProfile(iid);
                const int segs = 28;
                var pts = new Vector2[segs];
                var outline = new Vector2[segs + 1];
                for (int i = 0; i < segs; i++)
                {
                    double ang = (i / (double)segs) * System.Math.PI * 2.0;
                    double r = _engine.Shoreline.GetIslandCoastRadius(iid, ang);
                    pts[i] = WorldToMini(prof.CenterX + System.Math.Cos(ang) * r, prof.CenterZ + System.Math.Sin(ang) * r);
                    outline[i] = pts[i];
                }
                outline[segs] = pts[0];
                Color fill = IslandFillColors.TryGetValue(iid, out var c) ? c : Color.FromHtml("#6db55c");
                DrawColoredPolygon(pts, fill);
                DrawPolyline(outline, Color.FromHtml("#f3dfb4"), 1.6f, true);
            }

            // Miaou-bourg warm village plaza dot
            DrawCircle(WorldToMini(0, 22), 5.5f, Color.FromHtml("#e7c78f"));

            // Dungeon portals (purple / fiery orange)
            foreach (var p in _engine.Db.Overworld.DungeonPortals)
                DrawCircle(WorldToMini(p.X, p.Z), 3.8f, p.TargetZoneId == "dragon_lair" ? Color.FromHtml("#ff6224") : Color.FromHtml("#a855f7"));
            foreach (var isl in _engine.Db.IslandsFile.NewIslands.Values)
            {
                if (isl.DungeonPortals == null) continue;
                foreach (var p in isl.DungeonPortals)
                    DrawCircle(WorldToMini(p.X, p.Z), 3.8f, Color.FromHtml("#38bdf8"));
            }

            // Parked/sailing ship marker
            Vector2 shipPt = WorldToMini(s.Ship.X, s.Ship.Z);
            DrawCircle(shipPt, 4.0f, Color.FromHtml("#f5e8cc"));
            DrawCircle(shipPt, 2.3f, Color.FromHtml("#875534"));
        }
        else if (_engine.Db.DungeonsFile.Dungeons.TryGetValue(s.ZoneId, out var d))
        {
            foreach (var room in d.Rooms)
            {
                Vector2 tl = WorldToMini(room.MinX, room.MinZ);
                Vector2 br = WorldToMini(room.MaxX, room.MaxZ);
                DrawRect(new Rect2(tl, br - tl), Color.FromHtml("#4b4063"), true);
                DrawRect(new Rect2(tl, br - tl), Color.FromHtml("#8f7bb8"), false, 1.5f);
            }
            DrawCircle(WorldToMini(d.ExitPortal.X, d.ExitPortal.Z), 4.5f, Color.FromHtml("#38bdf8"));
        }

        // Unopened chests (gold dots)
        foreach (var ch in s.Chests)
        {
            if (ch.Opened) continue;
            DrawCircle(WorldToMini(ch.X, ch.Z), 2.8f, Color.FromHtml("#ffd700"));
        }

        // Living enemies & bosses
        foreach (var e in s.Enemies)
        {
            if (e.State == "dead") continue;
            DrawCircle(WorldToMini(e.X, e.Z), e.IsBoss ? 4.6f : 2.3f, e.IsBoss ? Color.FromHtml("#ff3b30") : Color.FromHtml("#f87171"));
        }

        // Quest Objective Star (or clamped edge indicator!)
        if (s.QuestMarker != null && s.QuestMarker.ZoneId == s.ZoneId)
        {
            Vector2 qPt = WorldToMini(s.QuestMarker.X, s.QuestMarker.Z);
            float pulse = 4.2f + Mathf.Sin(_pulseTime * 5.2f) * 1.4f;
            bool clamped = qPt.X < 9f || qPt.X > sz.X - 9f || qPt.Y < 9f || qPt.Y > sz.Y - 9f;
            Vector2 drawPt = new(Mathf.Clamp(qPt.X, 10f, sz.X - 10f), Mathf.Clamp(qPt.Y, 10f, sz.Y - 10f));
            DrawCircle(drawPt, clamped ? 5.2f : pulse, Color.FromHtml("#ffe066"));
            DrawCircle(drawPt, 2.2f, Color.FromHtml("#7c2d12"));
        }

        // Player arrow centered
        float pYaw = s.Ship.IsSailing ? -(float)s.Ship.Angle : (float)s.Player.AimAngle;
        Vector2 dir = new(Mathf.Cos(pYaw), Mathf.Sin(pYaw));
        Vector2 perp = new(-dir.Y, dir.X);
        var tri = new Vector2[]
        {
            center + dir * 7.2f,
            center - dir * 4.5f + perp * 4.5f,
            center - dir * 4.5f - perp * 4.5f,
        };
        var triOutline = new Vector2[] { tri[0], tri[1], tri[2], tri[0] };
        DrawColoredPolygon(tri, Color.FromHtml("#ffffff"));
        DrawPolyline(triOutline, Color.FromHtml("#2b1e16"), 1.4f, true);
    }
}
