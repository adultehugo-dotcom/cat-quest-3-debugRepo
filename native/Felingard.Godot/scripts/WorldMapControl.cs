using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Full-screen illustrated Archipelago World Map ('Carte de l'Archipel de Félingard') rendered via Control._Draw():
/// parchment-style sea chart, compass rose, all 8 shaped biome-colored islands with labels,
/// 6 dungeon portals with level badges, ship marker, chests, player marker, and pulsing quest objective!
/// </summary>
public partial class WorldMapControl : Control
{
    private GameEngine _engine = null!;
    private float _time;

    private static readonly Dictionary<string, (Color Fill, Color Edge, string Name)> IslandStyles = new()
    {
        ["felingard"] = (Color.FromHtml("#6eb55c"), Color.FromHtml("#f3dfb4"), "Félingard"),
        ["tropical"] = (Color.FromHtml("#d6c072"), Color.FromHtml("#f7e7b2"), "Île Tropicale"),
        ["mountain"] = (Color.FromHtml("#c2d9e6"), Color.FromHtml("#edf6fc"), "Pic Givré"),
        ["mystic"] = (Color.FromHtml("#6b8c72"), Color.FromHtml("#b7cfbc"), "Marais Mystique"),
        ["wild"] = (Color.FromHtml("#5b9651"), Color.FromHtml("#b8d9a3"), "Terres Sauvages"),
        ["archipelago"] = (Color.FromHtml("#7db86b"), Color.FromHtml("#e2d9a8"), "Archipel Émeraude"),
        ["desert"] = (Color.FromHtml("#e6be65"), Color.FromHtml("#fae4a7"), "Dunes du Sphinx"),
        ["volcanic"] = (Color.FromHtml("#614348"), Color.FromHtml("#e87b4a"), "Caldeira du Dragon"),
    };

    public void Initialize(GameEngine engine)
    {
        _engine = engine;
        CustomMinimumSize = new Vector2(820f, 520f);
        ClipContents = true;
    }

    public void Tick(float dt)
    {
        if (!Visible) return;
        _time += dt;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_engine == null) return;
        var s = _engine.State;
        Vector2 sz = Size;
        Vector2 center = sz * 0.5f;
        Font font = GetThemeDefaultFont();

        // Illustrated deep-sea chart background
        DrawRect(new Rect2(Vector2.Zero, sz), Color.FromHtml("#1a587e"), true);

        // Decorative sea latitude/longitude chart lines
        Color chartLine = new(0.95f, 0.90f, 0.72f, 0.14f);
        for (int i = 1; i < 8; i++)
        {
            float x = sz.X * i / 8f;
            DrawLine(new Vector2(x, 0), new Vector2(x, sz.Y), chartLine, 1f);
        }
        for (int j = 1; j < 6; j++)
        {
            float y = sz.Y * j / 6f;
            DrawLine(new Vector2(0, y), new Vector2(sz.X, y), chartLine, 1f);
        }

        // Map world [-165..165] onto canvas
        float mapScale = Mathf.Min((sz.X - 48f) / 310f, (sz.Y - 48f) / 280f);
        Vector2 WorldToMap(double wx, double wz) =>
            new(center.X + (float)wx * mapScale, center.Y + (float)wz * mapScale);

        // Draw all 8 islands with shaped coastlines + shallow turquoise halo
        foreach (string iid in _engine.Db.IslandsFile.AllIslandIds)
        {
            var prof = _engine.Shoreline.GetProfile(iid);
            const int segs = 36;
            var halo = new Vector2[segs];
            var land = new Vector2[segs];
            var outline = new Vector2[segs + 1];
            for (int i = 0; i < segs; i++)
            {
                double ang = (i / (double)segs) * System.Math.PI * 2.0;
                double r = _engine.Shoreline.GetIslandCoastRadius(iid, ang);
                halo[i] = WorldToMap(prof.CenterX + System.Math.Cos(ang) * (r + 5.2), prof.CenterZ + System.Math.Sin(ang) * (r + 5.2));
                land[i] = WorldToMap(prof.CenterX + System.Math.Cos(ang) * r, prof.CenterZ + System.Math.Sin(ang) * r);
                outline[i] = land[i];
            }
            outline[segs] = land[0];
            DrawColoredPolygon(halo, new Color(0.18f, 0.76f, 0.75f, 0.34f));

            var (islandFill, islandEdge, islandName) = IslandStyles.TryGetValue(iid, out var info)
                ? info
                : (Color.FromHtml("#6eb55c"), Color.FromHtml("#f3dfb4"), prof.Name);
            DrawColoredPolygon(land, islandFill);
            DrawPolyline(outline, islandEdge, 2.2f, true);

            // Island Name Label
            Vector2 labelPt = WorldToMap(prof.CenterX, prof.CenterZ - prof.BaseRadius * 0.15);
            DrawString(font, labelPt + new Vector2(-38f, 5f), islandName, HorizontalAlignment.Center, 120f, 13, Color.FromHtml("#2b1e16"));
            DrawString(font, labelPt + new Vector2(-39f, 4f), islandName, HorizontalAlignment.Center, 120f, 13, Color.FromHtml("#fdf6e4"));
        }

        // Miaou-bourg Village Star
        Vector2 mb = WorldToMap(0, 22);
        DrawCircle(mb, 7.5f, Color.FromHtml("#f2be42"));
        DrawCircle(mb, 4.5f, Color.FromHtml("#5e3922"));
        DrawString(font, mb + new Vector2(-36f, 20f), "Miaou-bourg", HorizontalAlignment.Center, 90f, 12, Color.FromHtml("#ffe58a"));

        // Dungeon Portals (overworld + islands)
        void DrawPortalPin(double x, double z, string label, int? recLv, bool isDragon)
        {
            Vector2 pt = WorldToMap(x, z);
            Color col = isDragon ? Color.FromHtml("#ff6224") : Color.FromHtml("#c084fc");
            DrawCircle(pt, 6.2f, Color.FromHtml("#2b1e16"));
            DrawCircle(pt, 4.5f, col);
            string tag = recLv.HasValue ? $"{label} (N.{recLv.Value})" : label;
            DrawString(font, pt + new Vector2(8f, 4f), tag, HorizontalAlignment.Left, -1, 11, Color.FromHtml("#fdf6e4"));
        }

        foreach (var p in _engine.Db.Overworld.DungeonPortals)
            DrawPortalPin(p.X, p.Z, p.ShortLabel, p.RecommendedLevel, p.TargetZoneId == "dragon_lair");
        foreach (var isl in _engine.Db.IslandsFile.NewIslands.Values)
        {
            if (isl.DungeonPortals == null) continue;
            foreach (var p in isl.DungeonPortals)
                DrawPortalPin(p.X, p.Z, p.ShortLabel, p.RecommendedLevel, false);
        }

        // Unopened Overworld Chests
        foreach (var ch in _engine.Db.Overworld.Chests)
        {
            if (s.OpenedChestIds.Contains(ch.Id)) continue;
            DrawCircle(WorldToMap(ch.X, ch.Z), 3.2f, Color.FromHtml("#ffd700"));
        }

        // Ship Marker
        Vector2 sp = WorldToMap(s.Ship.X, s.Ship.Z);
        DrawCircle(sp, 6.5f, Color.FromHtml("#f5e8cc"));
        DrawCircle(sp, 4.0f, Color.FromHtml("#875534"));

        // Pulsing Quest Marker
        if (s.QuestMarker != null && s.QuestMarker.ZoneId == "overworld")
        {
            Vector2 qp = WorldToMap(s.QuestMarker.X, s.QuestMarker.Z);
            float ring = 8f + Mathf.Sin(_time * 5f) * 3f;
            DrawArc(qp, ring, 0f, Mathf.Tau, 24, Color.FromHtml("#ffe066"), 2.5f);
            DrawCircle(qp, 4.2f, Color.FromHtml("#f5b027"));
        }

        // Player Marker
        Vector2 pp = s.ZoneId == "overworld"
            ? WorldToMap(s.Ship.IsSailing ? s.Ship.X : s.Player.X, s.Ship.IsSailing ? s.Ship.Z : s.Player.Z)
            : WorldToMap(0, 22);
        DrawCircle(pp, 7.0f, Color.FromHtml("#2b1e16"));
        DrawCircle(pp, 5.2f, Color.FromHtml("#4ade80"));

        // Compass Rose (Bottom-Left)
        Vector2 rose = new(44f, sz.Y - 44f);
        DrawCircle(rose, 24f, new Color(0.17f, 0.12f, 0.08f, 0.65f));
        DrawArc(rose, 24f, 0f, Mathf.Tau, 28, Color.FromHtml("#f2be42"), 2f);
        DrawLine(rose + new Vector2(0, -18), rose + new Vector2(0, 18), Color.FromHtml("#ffe58a"), 2f);
        DrawLine(rose + new Vector2(-18, 0), rose + new Vector2(18, 0), Color.FromHtml("#ffe58a"), 2f);
        DrawString(font, rose + new Vector2(-5f, -26f), "N", HorizontalAlignment.Left, -1, 13, Color.FromHtml("#ffe58a"));

        // Gold inner border frame
        DrawRect(new Rect2(Vector2.One * 2f, sz - Vector2.One * 4f), Color.FromHtml("#caa871"), false, 3f);
    }
}
