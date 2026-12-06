using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Full-screen illustrated parchment-and-sea-chart Archipelago World Map ('Carte de l'Archipel de Félingard'):
/// multi-layer ocean depth bands, subtle wave chevrons, nautical rhumb lines & dashed sea routes,
/// all 8 shaped biome islands with reefs, turquoise shallows, sandy beaches, road network, landmarks,
/// pill-backed island titles, dungeon portals with lock/level tags, chests, oriented boat & hero arrows,
/// pulsing quest beacon, 8-point compass rose, and bottom legend.
/// </summary>
public partial class WorldMapControl : Control
{
    private GameEngine _engine = null!;
    private float _time;

    private static readonly Dictionary<string, (Color Fill, Color Edge, Color Beach, string Name, float LabelDy)> IslandStyles = new()
    {
        ["felingard"]   = (Color.FromHtml("#68ad53"), Color.FromHtml("#3c6e32"), Color.FromHtml("#e7cfa0"), "Félingard", -26f),
        ["tropical"]    = (Color.FromHtml("#7bbd62"), Color.FromHtml("#4b803c"), Color.FromHtml("#f4dfa6"), "Île Tropicale", -16f),
        ["mountain"]    = (Color.FromHtml("#b7d2e2"), Color.FromHtml("#688da3"), Color.FromHtml("#e6f2fa"), "Pic Givré", -16f),
        ["mystic"]      = (Color.FromHtml("#5c7d66"), Color.FromHtml("#324d3b"), Color.FromHtml("#9eb5a1"), "Marais Mystique", -16f),
        ["wild"]        = (Color.FromHtml("#4f8d49"), Color.FromHtml("#2e5c2b"), Color.FromHtml("#c4d197"), "Terres Sauvages", -16f),
        ["archipelago"] = (Color.FromHtml("#73b363"), Color.FromHtml("#447a39"), Color.FromHtml("#ebdda8"), "Archipel Émeraude", -16f),
        ["desert"]      = (Color.FromHtml("#dfb35a"), Color.FromHtml("#9e742b"), Color.FromHtml("#f7df9d"), "Dunes du Sphinx", -16f),
        ["volcanic"]    = (Color.FromHtml("#5a3b40"), Color.FromHtml("#c2522d"), Color.FromHtml("#804b44"), "Caldeira du Dragon", -18f),
    };

    public void Initialize(GameEngine engine)
    {
        _engine = engine;
        CustomMinimumSize = new Vector2(860f, 540f);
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
        Vector2 center = new(sz.X * 0.5f, sz.Y * 0.485f);
        Font font = GetThemeDefaultFont();

        // 1. Multi-layer nautical ocean backdrop (deep outer sea -> sunlit turquoise inner archipelago)
        DrawRect(new Rect2(Vector2.Zero, sz), Color.FromHtml("#0f3c5c"), true);
        DrawCircle(center, Mathf.Max(sz.X, sz.Y) * 0.54f, new Color(0.10f, 0.36f, 0.53f, 0.72f));
        DrawCircle(center, Mathf.Min(sz.X, sz.Y) * 0.46f, new Color(0.13f, 0.46f, 0.62f, 0.45f));

        // 2. Nautical latitude/longitude graticule & subtle wave chevrons
        Color chartLine = new(0.96f, 0.90f, 0.72f, 0.11f);
        for (int i = 1; i < 10; i++)
        {
            float x = sz.X * i / 10f;
            DrawLine(new Vector2(x, 10f), new Vector2(x, sz.Y - 34f), chartLine, 1f);
        }
        for (int j = 1; j < 7; j++)
        {
            float y = (sz.Y - 28f) * j / 7f;
            DrawLine(new Vector2(10f, y), new Vector2(sz.X - 10f, y), chartLine, 1f);
        }

        Color waveCol = new(0.75f, 0.93f, 1.0f, 0.10f);
        for (int wy = 36; wy < (int)sz.Y - 46; wy += 44)
        {
            int offset = ((wy / 44) % 2) * 38;
            for (int wx = 34 + offset; wx < (int)sz.X - 34; wx += 76)
            {
                var wv = new Vector2[]
                {
                    new(wx - 10f, wy + 2f),
                    new(wx - 5f,  wy - 2f),
                    new(wx,       wy + 2f),
                    new(wx + 5f,  wy - 2f),
                    new(wx + 10f, wy + 2f),
                };
                DrawPolyline(wv, waveCol, 1.3f, true);
            }
        }

        // Map world [-162..162] X [-142..142] onto canvas with room for bottom legend
        float mapScale = Mathf.Min((sz.X - 64f) / 316f, (sz.Y - 84f) / 276f);
        Vector2 WorldToMap(double wx, double wz) =>
            new(center.X + (float)wx * mapScale, center.Y + (float)wz * mapScale);

        // 3. Dashed sea-voyage routes radiating from Félingard to the 7 outer islands
        Vector2 felCenter = WorldToMap(0, 0);
        Color routeCol = new(0.96f, 0.89f, 0.68f, 0.24f);
        foreach (string iid in _engine.Db.IslandsFile.NewIslandIds)
        {
            var prof = _engine.Shoreline.GetProfile(iid);
            Vector2 target = WorldToMap(prof.CenterX, prof.CenterZ);
            DrawDashedRoute(felCenter, target, routeCol, 7f, 6f, 1.5f);
        }

        // 4. All 8 shaped islands: deep reef -> turquoise shallows -> golden sand beach -> biome interior -> landmarks
        foreach (string iid in _engine.Db.IslandsFile.AllIslandIds)
        {
            var prof = _engine.Shoreline.GetProfile(iid);
            const int segs = 48;
            var outerReef = new Vector2[segs];
            var shallows = new Vector2[segs];
            var beach = new Vector2[segs];
            var land = new Vector2[segs];
            var coastLine = new Vector2[segs + 1];

            for (int i = 0; i < segs; i++)
            {
                double ang = (i / (double)segs) * System.Math.PI * 2.0;
                double r = _engine.Shoreline.GetIslandCoastRadius(iid, ang);
                double ca = System.Math.Cos(ang);
                double sa = System.Math.Sin(ang);
                outerReef[i] = WorldToMap(prof.CenterX + ca * (r + 7.2), prof.CenterZ + sa * (r + 7.2));
                shallows[i]  = WorldToMap(prof.CenterX + ca * (r + 3.6), prof.CenterZ + sa * (r + 3.6));
                beach[i]     = WorldToMap(prof.CenterX + ca * (r + 0.5), prof.CenterZ + sa * (r + 0.5));
                land[i]      = WorldToMap(prof.CenterX + ca * System.Math.Max(2.0, r - 2.4), prof.CenterZ + sa * System.Math.Max(2.0, r - 2.4));
                coastLine[i] = beach[i];
            }
            coastLine[segs] = beach[0];

            var (islandFill, _, islandBeach, _, _) = IslandStyles.TryGetValue(iid, out var info)
                ? info
                : (Color.FromHtml("#68ad53"), Color.FromHtml("#3c6e32"), Color.FromHtml("#e7cfa0"), prof.Name, -16f);

            DrawColoredPolygon(outerReef, new Color(0.14f, 0.62f, 0.72f, 0.24f));
            DrawColoredPolygon(shallows, new Color(0.22f, 0.80f, 0.78f, 0.42f));
            DrawColoredPolygon(beach, islandBeach);
            DrawColoredPolygon(land, islandFill);
            DrawPolyline(coastLine, new Color(0.20f, 0.14f, 0.08f, 0.65f), 2.0f, true);

            // Stylized biome landmark features on each island
            Vector2 ic = WorldToMap(prof.CenterX, prof.CenterZ);
            float radPx = (float)prof.BaseRadius * mapScale;

            if (iid == "felingard")
            {
                // Snowy Northern Highlands cap
                Vector2 snowPt = WorldToMap(0, -34);
                DrawCircle(snowPt, radPx * 0.30f, new Color(0.86f, 0.93f, 0.98f, 0.72f));
                DrawPeakChevron(snowPt + new Vector2(-10f, 3f), 8f, Color.FromHtml("#e8f4fc"), Color.FromHtml("#6b8ba4"));
                DrawPeakChevron(snowPt + new Vector2(8f, -2f), 10f, Color.FromHtml("#f4faff"), Color.FromHtml("#6b8ba4"));

                // Actual overworld roads from overworld.json!
                foreach (var road in _engine.Db.OverworldFile.Roads)
                {
                    if (road.Count < 2) continue;
                    var rPts = new Vector2[road.Count];
                    for (int k = 0; k < road.Count; k++)
                        rPts[k] = WorldToMap(road[k].X, road[k].Z);
                    DrawPolyline(rPts, new Color(0.32f, 0.22f, 0.12f, 0.55f), 5.2f, true);
                    DrawPolyline(rPts, Color.FromHtml("#dfc088"), 3.0f, true);
                }
            }
            else if (iid == "mountain")
            {
                DrawPeakChevron(ic + new Vector2(-7f, 2f), 9f, Color.FromHtml("#f5fbff"), Color.FromHtml("#5d7f99"));
                DrawPeakChevron(ic + new Vector2(6f, -3f), 11f, Color.FromHtml("#ffffff"), Color.FromHtml("#5d7f99"));
            }
            else if (iid == "volcanic")
            {
                DrawCircle(ic, radPx * 0.42f, Color.FromHtml("#3d2226"));
                DrawCircle(ic, radPx * 0.24f, Color.FromHtml("#ff6b2b"));
                DrawCircle(ic, radPx * 0.11f, Color.FromHtml("#ffd166"));
            }
            else if (iid == "desert")
            {
                DrawPeakChevron(ic + new Vector2(2f, 3f), 10f, Color.FromHtml("#f4d06f"), Color.FromHtml("#8f6420"));
                DrawCircle(ic + new Vector2(-radPx * 0.30f, radPx * 0.15f), 4.2f, Color.FromHtml("#22c3c3"));
            }
            else if (iid == "tropical")
            {
                DrawCircle(ic + new Vector2(radPx * 0.15f, radPx * 0.10f), radPx * 0.24f, Color.FromHtml("#2cd4c4"));
            }
            else if (iid == "mystic")
            {
                DrawCircle(ic + new Vector2(-5f, 3f), 5f, new Color(0.60f, 0.42f, 0.85f, 0.55f));
                DrawCircle(ic + new Vector2(7f, -2f), 4f, new Color(0.55f, 0.85f, 0.72f, 0.50f));
            }
        }

        // 5. Miaou-bourg Village Crest
        Vector2 mb = WorldToMap(0, 22);
        DrawCircle(mb, 8.5f, Color.FromHtml("#382314"));
        DrawCircle(mb, 6.5f, Color.FromHtml("#f2be42"));
        DrawCircle(mb, 3.4f, Color.FromHtml("#fff3c4"));
        DrawLabelPill(font, mb + new Vector2(0f, 18f), "Miaou-bourg", 11, Color.FromHtml("#ffe58a"), new Color(0.18f, 0.12f, 0.07f, 0.84f));

        // 6. Island Name Banners (drawn above terrain & roads for crisp legibility)
        foreach (string iid in _engine.Db.IslandsFile.AllIslandIds)
        {
            var prof = _engine.Shoreline.GetProfile(iid);
            var (_, _, _, islandName, labelDy) = IslandStyles.TryGetValue(iid, out var info)
                ? info
                : (Color.FromHtml("#68ad53"), Color.FromHtml("#3c6e32"), Color.FromHtml("#e7cfa0"), prof.Name, -16f);
            Vector2 labelCenter = WorldToMap(prof.CenterX, prof.CenterZ) + new Vector2(0f, labelDy);
            DrawLabelPill(font, labelCenter, islandName, 12, Color.FromHtml("#fdf6e4"), new Color(0.14f, 0.10f, 0.07f, 0.78f));
        }

        // 7. Dungeon Portals (overworld + outer islands)
        void DrawPortalPin(double x, double z, string label, int? recLv, bool isDragon, bool locked)
        {
            Vector2 pt = WorldToMap(x, z);
            Color col = isDragon ? Color.FromHtml("#ff6224") : Color.FromHtml("#c084fc");
            DrawCircle(pt, 7.2f, Color.FromHtml("#1f1510"));
            DrawCircle(pt, 5.2f, locked ? Color.FromHtml("#888894") : col);
            DrawCircle(pt, 2.2f, Colors.White);

            string tag = recLv.HasValue ? $"{label} (N.{recLv.Value})" : label;
            if (locked) tag += " [Clé]";
            DrawLabelPill(font, pt + new Vector2(0f, 15f), tag, 10,
                locked ? Color.FromHtml("#cbd5e1") : Color.FromHtml("#fde68a"),
                new Color(0.12f, 0.09f, 0.14f, 0.82f));
        }

        foreach (var p in _engine.Db.Overworld.DungeonPortals)
            DrawPortalPin(p.X, p.Z, p.ShortLabel, p.RecommendedLevel, p.TargetZoneId == "dragon_lair", p.RequiresRunicKey && !s.Player.HasRunicKey);
        foreach (var isl in _engine.Db.IslandsFile.NewIslands.Values)
        {
            if (isl.DungeonPortals == null) continue;
            foreach (var p in isl.DungeonPortals)
                DrawPortalPin(p.X, p.Z, p.ShortLabel, p.RecommendedLevel, false, p.RequiresRunicKey && !s.Player.HasRunicKey);
        }

        // 8. Unopened Chests (overworld + outer islands) as crisp golden diamonds
        void DrawChestDiamond(double cx, double cz)
        {
            Vector2 cp = WorldToMap(cx, cz);
            var dia = new Vector2[]
            {
                cp + new Vector2(0f, -4.4f),
                cp + new Vector2(3.8f, 0f),
                cp + new Vector2(0f, 4.4f),
                cp + new Vector2(-3.8f, 0f),
            };
            DrawColoredPolygon(dia, Color.FromHtml("#ffd54f"));
            DrawPolyline(new[] { dia[0], dia[1], dia[2], dia[3], dia[0] }, Color.FromHtml("#4a2d0b"), 1.2f, true);
        }

        foreach (var ch in _engine.Db.Overworld.Chests)
            if (!s.OpenedChestIds.Contains(ch.Id)) DrawChestDiamond(ch.X, ch.Z);
        foreach (var isl in _engine.Db.IslandsFile.NewIslands.Values)
            foreach (var ch in isl.Chests)
                if (!s.OpenedChestIds.Contains(ch.Id)) DrawChestDiamond(ch.X, ch.Z);

        // 9. Ship Marker (oriented hull + bright cream sail using exact ShipPhysics forward)
        Vector2 sp = WorldToMap(s.Ship.X, s.Ship.Z);
        Vector2 shipFwd = new(-Mathf.Sin((float)s.Ship.Angle), -Mathf.Cos((float)s.Ship.Angle));
        Vector2 shipSide = new(-shipFwd.Y, shipFwd.X);
        var hull = new Vector2[]
        {
            sp + shipFwd * 9.5f,
            sp + shipSide * 5.2f - shipFwd * 2.0f,
            sp + shipSide * 3.8f - shipFwd * 7.5f,
            sp - shipSide * 3.8f - shipFwd * 7.5f,
            sp - shipSide * 5.2f - shipFwd * 2.0f,
        };
        DrawColoredPolygon(hull, Color.FromHtml("#8c5530"));
        DrawPolyline(new[] { hull[0], hull[1], hull[2], hull[3], hull[4], hull[0] }, Color.FromHtml("#26150a"), 1.6f, true);
        DrawCircle(sp + shipFwd * 1.2f, 3.2f, Color.FromHtml("#fff6de"));

        // 10. Pulsing Quest Marker + Objective Label
        if (s.QuestMarker != null && s.QuestMarker.ZoneId == "overworld")
        {
            Vector2 qp = WorldToMap(s.QuestMarker.X, s.QuestMarker.Z);
            float r1 = 9f + Mathf.Sin(_time * 4.8f) * 3.5f;
            float r2 = 15f + Mathf.Cos(_time * 4.8f) * 3.0f;
            DrawArc(qp, r2, 0f, Mathf.Tau, 28, new Color(1f, 0.88f, 0.35f, 0.45f), 2.0f);
            DrawArc(qp, r1, 0f, Mathf.Tau, 28, Color.FromHtml("#ffe066"), 2.6f);
            DrawCircle(qp, 4.6f, Color.FromHtml("#f59e0b"));
            DrawCircle(qp, 2.0f, Colors.White);
            if (!string.IsNullOrEmpty(s.QuestMarker.Label))
                DrawLabelPill(font, qp + new Vector2(0f, -18f), s.QuestMarker.Label, 11, Color.FromHtml("#fff5b8"), new Color(0.32f, 0.16f, 0.04f, 0.88f));
        }

        // 11. Oriented Player Marker
        Vector2 pp = s.ZoneId == "overworld"
            ? WorldToMap(s.Ship.IsSailing ? s.Ship.X : s.Player.X, s.Ship.IsSailing ? s.Ship.Z : s.Player.Z)
            : WorldToMap(0, 22);
        Vector2 pDir = s.Ship.IsSailing
            ? shipFwd
            : new Vector2(Mathf.Cos((float)s.Player.AimAngle), Mathf.Sin((float)s.Player.AimAngle));
        Vector2 pPerp = new(-pDir.Y, pDir.X);
        var pTri = new Vector2[]
        {
            pp + pDir * 10.5f,
            pp - pDir * 6.5f + pPerp * 6.5f,
            pp - pDir * 3.2f,
            pp - pDir * 6.5f - pPerp * 6.5f,
        };
        DrawCircle(pp, 11f, new Color(0.28f, 0.90f, 0.50f, 0.25f));
        DrawColoredPolygon(pTri, Color.FromHtml("#4ade80"));
        DrawPolyline(new[] { pTri[0], pTri[1], pTri[2], pTri[3], pTri[0] }, Color.FromHtml("#14331f"), 1.8f, true);

        // 12. Ornate 8-point Nautical Compass Rose (bottom-left above legend)
        DrawCompassRose(font, new Vector2(54f, sz.Y - 76f), 28f);

        // 13. Clean Bottom Legend Bar
        float legH = 30f;
        DrawRect(new Rect2(0f, sz.Y - legH, sz.X, legH), new Color(0.11f, 0.08f, 0.06f, 0.86f), true);
        DrawLine(new Vector2(0f, sz.Y - legH), new Vector2(sz.X, sz.Y - legH), Color.FromHtml("#b89356"), 1.5f);

        float lx = 24f;
        float ly = sz.Y - legH * 0.5f;
        lx = DrawLegendItem(font, lx, ly, Color.FromHtml("#4ade80"), "Héros");
        lx = DrawLegendItem(font, lx, ly, Color.FromHtml("#d9b382"), "Navire");
        lx = DrawLegendItem(font, lx, ly, Color.FromHtml("#c084fc"), "Donjon");
        lx = DrawLegendItem(font, lx, ly, Color.FromHtml("#ff6224"), "Antre du Dragon");
        lx = DrawLegendItem(font, lx, ly, Color.FromHtml("#ffd54f"), "Coffre");
        DrawLegendItem(font, lx, ly, Color.FromHtml("#f59e0b"), "Objectif de quête");

        // 14. Double Cartographic Gold Border Frame
        DrawRect(new Rect2(Vector2.One * 2f, sz - Vector2.One * 4f), Color.FromHtml("#caa871"), false, 3f);
        DrawRect(new Rect2(Vector2.One * 7f, sz - Vector2.One * 14f), new Color(0.82f, 0.68f, 0.44f, 0.42f), false, 1f);
    }

    private void DrawDashedRoute(Vector2 a, Vector2 b, Color col, float dash, float gap, float width)
    {
        Vector2 delta = b - a;
        float len = delta.Length();
        if (len < 1f) return;
        Vector2 dir = delta / len;
        float d = 16f;
        while (d < len - 14f)
        {
            float end = Mathf.Min(d + dash, len - 14f);
            DrawLine(a + dir * d, a + dir * end, col, width);
            d += dash + gap;
        }
    }

    private void DrawPeakChevron(Vector2 basePos, float size, Color fill, Color outline)
    {
        var tri = new Vector2[]
        {
            basePos + new Vector2(0f, -size),
            basePos + new Vector2(size * 0.85f, size * 0.45f),
            basePos + new Vector2(-size * 0.85f, size * 0.45f),
        };
        DrawColoredPolygon(tri, fill);
        DrawPolyline(new[] { tri[0], tri[1], tri[2], tri[0] }, outline, 1.3f, true);
    }

    private void DrawLabelPill(Font font, Vector2 center, string text, int fontSize, Color textCol, Color bgCol)
    {
        Vector2 ts = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize);
        float padX = 7f;
        float padY = 3f;
        var rect = new Rect2(center.X - ts.X * 0.5f - padX, center.Y - ts.Y * 0.5f - padY, ts.X + padX * 2f, ts.Y + padY * 2f);
        DrawRect(rect, bgCol, true);
        DrawRect(rect, new Color(0.85f, 0.72f, 0.44f, 0.42f), false, 1f);
        DrawString(font, new Vector2(center.X - ts.X * 0.5f, center.Y + ts.Y * 0.34f), text, HorizontalAlignment.Left, -1, fontSize, textCol);
    }

    private void DrawCompassRose(Font font, Vector2 c, float r)
    {
        DrawCircle(c, r + 4f, new Color(0.11f, 0.08f, 0.06f, 0.78f));
        DrawArc(c, r + 4f, 0f, Mathf.Tau, 32, Color.FromHtml("#d4af63"), 2.0f);
        DrawArc(c, r - 3f, 0f, Mathf.Tau, 24, new Color(0.85f, 0.72f, 0.44f, 0.40f), 1.0f);

        // Diagonal minor needles
        for (int i = 0; i < 4; i++)
        {
            float a = (i * 0.5f + 0.25f) * Mathf.Pi;
            Vector2 tip = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (r * 0.68f);
            Vector2 side = new Vector2(-Mathf.Sin(a), Mathf.Cos(a)) * 3.2f;
            DrawColoredPolygon(new[] { tip, c + side, c - side }, Color.FromHtml("#9e8352"));
        }

        // Cardinal major needles (North accented gold-crimson)
        Vector2[] cardinals = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };
        for (int i = 0; i < 4; i++)
        {
            Vector2 d = cardinals[i];
            Vector2 p = new(-d.Y, d.X);
            Vector2 tip = c + d * (r * 0.96f);
            DrawColoredPolygon(new[] { tip, c + p * 4.5f, c }, i == 0 ? Color.FromHtml("#f5b027") : Color.FromHtml("#f3dfb4"));
            DrawColoredPolygon(new[] { tip, c - p * 4.5f, c }, i == 0 ? Color.FromHtml("#b91c1c") : Color.FromHtml("#8a6d3b"));
        }
        DrawCircle(c, 3.2f, Color.FromHtml("#ffe58a"));

        DrawString(font, c + new Vector2(-4.5f, -r - 7f), "N", HorizontalAlignment.Left, -1, 12, Color.FromHtml("#ffe58a"));
        DrawString(font, c + new Vector2(-4f, r + 16f), "S", HorizontalAlignment.Left, -1, 10, Color.FromHtml("#cbb68c"));
        DrawString(font, c + new Vector2(r + 8f, 4f), "E", HorizontalAlignment.Left, -1, 10, Color.FromHtml("#cbb68c"));
        DrawString(font, c + new Vector2(-r - 17f, 4f), "O", HorizontalAlignment.Left, -1, 10, Color.FromHtml("#cbb68c"));
    }

    private float DrawLegendItem(Font font, float x, float cy, Color col, string label)
    {
        DrawCircle(new Vector2(x + 5f, cy), 4.5f, col);
        DrawArc(new Vector2(x + 5f, cy), 4.5f, 0f, Mathf.Tau, 12, Color.FromHtml("#1a120b"), 1.0f);
        DrawString(font, new Vector2(x + 14f, cy + 4f), label, HorizontalAlignment.Left, -1, 11, Color.FromHtml("#f4e8cd"));
        Vector2 ts = font.GetStringSize(label, HorizontalAlignment.Left, -1, 11);
        return x + 28f + ts.X;
    }
}
