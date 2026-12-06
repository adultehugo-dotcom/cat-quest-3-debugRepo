using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Live custom-drawn Cat Quest minimap using Godot Control._Draw():
/// renders turquoise shallows, sandy coasts, shaped biome islands, Félingard roads & Miaou-bourg plaza
/// (or dungeon rooms + glowing boss arena), portals, diamond chests, oriented boat hull,
/// enemies/bosses, directional golden quest beacon / edge pointer, and accurately oriented player/ship chevron.
/// </summary>
public partial class MinimapControl : Control
{
    private GameEngine _engine = null!;
    private float _pulseTime;

    private static readonly Dictionary<string, (Color Fill, Color Beach)> IslandPalette = new()
    {
        ["felingard"]   = (Color.FromHtml("#68ad53"), Color.FromHtml("#e7cfa0")),
        ["tropical"]    = (Color.FromHtml("#7bbd62"), Color.FromHtml("#f4dfa6")),
        ["mountain"]    = (Color.FromHtml("#b7d2e2"), Color.FromHtml("#e6f2fa")),
        ["mystic"]      = (Color.FromHtml("#5c7d66"), Color.FromHtml("#9eb5a1")),
        ["wild"]        = (Color.FromHtml("#4f8d49"), Color.FromHtml("#c4d197")),
        ["archipelago"] = (Color.FromHtml("#73b363"), Color.FromHtml("#ebdda8")),
        ["desert"]      = (Color.FromHtml("#dfb35a"), Color.FromHtml("#f7df9d")),
        ["volcanic"]    = (Color.FromHtml("#5a3b40"), Color.FromHtml("#a8523b")),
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
        Color bgCol = isOverworld ? Color.FromHtml("#134a6e") : Color.FromHtml("#181324");
        DrawRect(new Rect2(Vector2.Zero, sz), bgCol, true);

        float focusX = s.Ship.IsSailing ? (float)s.Ship.X : (float)s.Player.X;
        float focusZ = s.Ship.IsSailing ? (float)s.Ship.Z : (float)s.Player.Z;
        float scale = isOverworld ? (s.Ship.IsSailing ? 1.18f : 1.95f) : 2.95f;

        Vector2 WorldToMini(double wx, double wz) =>
            new(center.X + ((float)wx - focusX) * scale, center.Y + ((float)wz - focusZ) * scale);

        if (isOverworld)
        {
            // Subtle nautical grid lines
            Color gridCol = new(0.95f, 0.90f, 0.72f, 0.08f);
            for (int g = -160; g <= 160; g += 40)
            {
                DrawLine(WorldToMini(g, -180), WorldToMini(g, 180), gridCol, 1f);
                DrawLine(WorldToMini(-180, g), WorldToMini(180, g), gridCol, 1f);
            }

            // Draw shaped islands with turquoise coastal shallows + sandy beach + biome fill
            foreach (string iid in _engine.Db.IslandsFile.AllIslandIds)
            {
                var prof = _engine.Shoreline.GetProfile(iid);
                const int segs = 32;
                var shallows = new Vector2[segs];
                var beach = new Vector2[segs];
                var land = new Vector2[segs];
                var outline = new Vector2[segs + 1];

                for (int i = 0; i < segs; i++)
                {
                    double ang = (i / (double)segs) * System.Math.PI * 2.0;
                    double r = _engine.Shoreline.GetIslandCoastRadius(iid, ang);
                    double ca = System.Math.Cos(ang);
                    double sa = System.Math.Sin(ang);
                    shallows[i] = WorldToMini(prof.CenterX + ca * (r + 3.4), prof.CenterZ + sa * (r + 3.4));
                    beach[i]    = WorldToMini(prof.CenterX + ca * r, prof.CenterZ + sa * r);
                    land[i]     = WorldToMini(prof.CenterX + ca * System.Math.Max(1.5, r - 2.0), prof.CenterZ + sa * System.Math.Max(1.5, r - 2.0));
                    outline[i]  = beach[i];
                }
                outline[segs] = beach[0];

                var (fill, beachCol) = IslandPalette.TryGetValue(iid, out var pal)
                    ? pal
                    : (Color.FromHtml("#68ad53"), Color.FromHtml("#e7cfa0"));

                DrawColoredPolygon(shallows, new Color(0.22f, 0.80f, 0.78f, 0.36f));
                DrawColoredPolygon(beach, beachCol);
                DrawColoredPolygon(land, fill);
                DrawPolyline(outline, new Color(0.18f, 0.12f, 0.08f, 0.55f), 1.4f, true);
            }

            // Actual Félingard roads
            foreach (var road in _engine.Db.OverworldFile.Roads)
            {
                if (road.Count < 2) continue;
                var rPts = new Vector2[road.Count];
                for (int k = 0; k < road.Count; k++)
                    rPts[k] = WorldToMini(road[k].X, road[k].Z);
                DrawPolyline(rPts, new Color(0.32f, 0.22f, 0.12f, 0.50f), 4.0f, true);
                DrawPolyline(rPts, Color.FromHtml("#dfc088"), 2.2f, true);
            }

            // Miaou-bourg warm village plaza + tiny house markers
            Vector2 mb = WorldToMini(0, 22);
            DrawCircle(mb, 6.2f * (scale / 1.95f), Color.FromHtml("#e7c78f"));
            foreach (var b in _engine.Db.Overworld.Buildings)
            {
                Vector2 bp = WorldToMini(b.X, b.Z);
                Color bCol = b.Kind switch
                {
                    "forge" => Color.FromHtml("#f97316"),
                    "inn" => Color.FromHtml("#eab308"),
                    "quest_board" => Color.FromHtml("#ffe066"),
                    _ => Color.FromHtml("#8c5230"),
                };
                DrawRect(new Rect2(bp - new Vector2(2.2f, 2.2f), new Vector2(4.4f, 4.4f)), bCol, true);
            }

            // Dungeon portals (purple / fiery orange / cyan)
            foreach (var p in _engine.Db.Overworld.DungeonPortals)
            {
                Vector2 pp = WorldToMini(p.X, p.Z);
                DrawCircle(pp, 4.6f, Color.FromHtml("#1c120d"));
                DrawCircle(pp, 3.3f, p.TargetZoneId == "dragon_lair" ? Color.FromHtml("#ff6224") : Color.FromHtml("#c084fc"));
            }
            foreach (var isl in _engine.Db.IslandsFile.NewIslands.Values)
            {
                if (isl.DungeonPortals == null) continue;
                foreach (var p in isl.DungeonPortals)
                {
                    Vector2 pp = WorldToMini(p.X, p.Z);
                    DrawCircle(pp, 4.6f, Color.FromHtml("#1c120d"));
                    DrawCircle(pp, 3.3f, Color.FromHtml("#38bdf8"));
                }
            }

            // Parked/sailing ship hull silhouette
            Vector2 shipPt = WorldToMini(s.Ship.X, s.Ship.Z);
            Vector2 sf = new(-Mathf.Sin((float)s.Ship.Angle), -Mathf.Cos((float)s.Ship.Angle));
            Vector2 ss = new(-sf.Y, sf.X);
            var hull = new Vector2[]
            {
                shipPt + sf * 5.8f,
                shipPt + ss * 3.2f - sf * 1.4f,
                shipPt + ss * 2.2f - sf * 4.6f,
                shipPt - ss * 2.2f - sf * 4.6f,
                shipPt - ss * 3.2f - sf * 1.4f,
            };
            DrawColoredPolygon(hull, Color.FromHtml("#8c5530"));
            DrawPolyline(new[] { hull[0], hull[1], hull[2], hull[3], hull[4], hull[0] }, Color.FromHtml("#24140a"), 1.2f, true);
            DrawCircle(shipPt + sf * 0.8f, 2.0f, Color.FromHtml("#fff5dc"));
        }
        else if (_engine.Db.DungeonsFile.Dungeons.TryGetValue(s.ZoneId, out var d))
        {
            foreach (var room in d.Rooms)
            {
                Vector2 tl = WorldToMini(room.MinX, room.MinZ);
                Vector2 br = WorldToMini(room.MaxX, room.MaxZ);
                Color roomFill = room.IsBossArena ? Color.FromHtml("#5a2f46") : Color.FromHtml("#443a5e");
                Color roomEdge = room.IsBossArena ? Color.FromHtml("#f43f5e") : Color.FromHtml("#8f7bb8");
                DrawRect(new Rect2(tl, br - tl), roomFill, true);
                DrawRect(new Rect2(tl, br - tl), roomEdge, false, 1.5f);
            }
            Vector2 ex = WorldToMini(d.ExitPortal.X, d.ExitPortal.Z);
            DrawCircle(ex, 5.4f, Color.FromHtml("#181324"));
            DrawCircle(ex, 4.0f, Color.FromHtml("#38bdf8"));
        }

        // Unopened chests (gold diamonds)
        foreach (var ch in s.Chests)
        {
            if (ch.Opened) continue;
            Vector2 cp = WorldToMini(ch.X, ch.Z);
            var dia = new Vector2[]
            {
                cp + new Vector2(0f, -3.5f),
                cp + new Vector2(3.0f, 0f),
                cp + new Vector2(0f, 3.5f),
                cp + new Vector2(-3.0f, 0f),
            };
            DrawColoredPolygon(dia, Color.FromHtml("#ffd54f"));
            DrawPolyline(new[] { dia[0], dia[1], dia[2], dia[3], dia[0] }, Color.FromHtml("#4a2d0b"), 1.0f, true);
        }

        // Living enemies & bosses
        foreach (var e in s.Enemies)
        {
            if (e.State == "dead") continue;
            Vector2 ep = WorldToMini(e.X, e.Z);
            if (e.IsBoss)
            {
                float bp = 5.0f + Mathf.Sin(_pulseTime * 5.0f) * 1.1f;
                DrawCircle(ep, bp + 1.4f, Color.FromHtml("#260808"));
                DrawCircle(ep, bp, Color.FromHtml("#ff3b30"));
            }
            else
            {
                DrawCircle(ep, 2.5f, Color.FromHtml("#f87171"));
            }
        }

        // Quest Objective Beacon (star if visible, directional golden edge pointer if off-screen)
        if (s.QuestMarker != null && s.QuestMarker.ZoneId == s.ZoneId)
        {
            Vector2 qPt = WorldToMini(s.QuestMarker.X, s.QuestMarker.Z);
            bool clamped = qPt.X < 10f || qPt.X > sz.X - 10f || qPt.Y < 10f || qPt.Y > sz.Y - 10f;
            if (!clamped)
            {
                float pulse = 5.0f + Mathf.Sin(_pulseTime * 5.2f) * 1.6f;
                DrawArc(qPt, pulse + 2.2f, 0f, Mathf.Tau, 18, new Color(1f, 0.88f, 0.35f, 0.55f), 1.6f);
                DrawCircle(qPt, 4.0f, Color.FromHtml("#ffe066"));
                DrawCircle(qPt, 1.8f, Color.FromHtml("#7c2d12"));
            }
            else
            {
                Vector2 rel = qPt - center;
                Vector2 dir = rel.Normalized();
                float halfW = Mathf.Max(10f, center.X - 13f);
                float halfH = Mathf.Max(10f, center.Y - 13f);
                float tx = Mathf.Abs(dir.X) > 0.0001f ? halfW / Mathf.Abs(dir.X) : 1e6f;
                float ty = Mathf.Abs(dir.Y) > 0.0001f ? halfH / Mathf.Abs(dir.Y) : 1e6f;
                Vector2 edge = center + dir * Mathf.Min(tx, ty);
                Vector2 perp = new(-dir.Y, dir.X);
                var arrow = new Vector2[]
                {
                    edge + dir * 6.8f,
                    edge - dir * 4.2f + perp * 4.8f,
                    edge - dir * 4.2f - perp * 4.8f,
                };
                DrawColoredPolygon(arrow, Color.FromHtml("#ffe066"));
                DrawPolyline(new[] { arrow[0], arrow[1], arrow[2], arrow[0] }, Color.FromHtml("#5c2d06"), 1.3f, true);
            }
        }

        // Centered Player/Ship directional chevron (ShipPhysics.GetShipForward = (-sin(a), -cos(a))!)
        Vector2 pDir = s.Ship.IsSailing
            ? new Vector2(-Mathf.Sin((float)s.Ship.Angle), -Mathf.Cos((float)s.Ship.Angle))
            : new Vector2(Mathf.Cos((float)s.Player.AimAngle), Mathf.Sin((float)s.Player.AimAngle));
        Vector2 pPerp = new(-pDir.Y, pDir.X);
        var tri = new Vector2[]
        {
            center + pDir * 8.0f,
            center - pDir * 5.0f + pPerp * 5.0f,
            center - pDir * 2.2f,
            center - pDir * 5.0f - pPerp * 5.0f,
        };
        DrawColoredPolygon(tri, Color.FromHtml("#4ade80"));
        DrawPolyline(new[] { tri[0], tri[1], tri[2], tri[3], tri[0] }, Color.FromHtml("#142b1c"), 1.5f, true);

        // Subtle golden inner frame (North badge is overlaid cleanly by UiController)
        DrawRect(new Rect2(Vector2.One, sz - Vector2.One * 2f), new Color(0.80f, 0.66f, 0.42f, 0.72f), false, 1.8f);
    }
}
