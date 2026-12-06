using Felingard.Core.Simulation;
using Godot;

namespace Felingard.Godot;

/// <summary>
/// Nautical brass wind compass HUD drawn live while sailing the Grand Galleon:
/// displays world trade wind vector, galleon heading, wind-catch arc, speed in knots,
/// and live sail allure status ("Plein Vent !", "Vent de Travers", "Près serré").
/// </summary>
public partial class MaritimeCompassControl : Control
{
    private GameEngine _engine = null!;

    public void Initialize(GameEngine engine)
    {
        _engine = engine;
        CustomMinimumSize = new Vector2(116f, 116f);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void Tick() => QueueRedraw();

    public override void _Draw()
    {
        if (_engine == null) return;
        var s = _engine.State.Ship;
        Vector2 c = Size * 0.5f;
        float r = Mathf.Min(c.X, c.Y) - 6f;

        // Aged nautical brass ring & dark sea dial
        DrawCircle(c, r + 3f, Color.FromHtml("#c79b42"));
        DrawCircle(c, r, Color.FromHtml("#0d2233"));
        DrawArc(c, r - 4f, 0f, Mathf.Tau, 32, new Color(0.85f, 0.72f, 0.42f, 0.35f), 1.2f);

        // Cardinal tick marks
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.Pi * 0.25f;
            Vector2 dir = new(Mathf.Sin(a), -Mathf.Cos(a));
            float inner = (i % 2 == 0) ? r - 10f : r - 6f;
            DrawLine(c + dir * inner, c + dir * (r - 2f), Color.FromHtml("#d9b970"), (i % 2 == 0) ? 2.0f : 1.1f);
        }

        // Trade wind arrow (bright cyan-white streaming across the dial)
        Vector2 windDir = new((float)System.Math.Cos(s.WindAngle), (float)System.Math.Sin(s.WindAngle));
        Vector2 windPerp = new(-windDir.Y, windDir.X);
        Vector2 wTail = c - windDir * (r * 0.68f);
        Vector2 wTip = c + windDir * (r * 0.76f);
        DrawLine(wTail, wTip, Color.FromHtml("#38bdf8"), 2.8f, true);
        var wHead = new Vector2[]
        {
            wTip + windDir * 4f,
            wTip - windDir * 8f + windPerp * 6f,
            wTip - windDir * 8f - windPerp * 6f,
        };
        DrawColoredPolygon(wHead, Color.FromHtml("#7dd3fc"));

        // Galleon prow heading silhouette in the center
        Vector2 shipFwd = new(-(float)System.Math.Sin(s.Angle), -(float)System.Math.Cos(s.Angle));
        Vector2 shipSide = new(-shipFwd.Y, shipFwd.X);
        Color prowCol = s.SailEfficiency >= 1.12
            ? Color.FromHtml("#4ade80")
            : (s.SailEfficiency >= 0.82 ? Color.FromHtml("#fde047") : Color.FromHtml("#fb923c"));

        var prow = new Vector2[]
        {
            c + shipFwd * 17f,
            c + shipSide * 7.5f - shipFwd * 2f,
            c + shipSide * 5.2f - shipFwd * 13f,
            c - shipSide * 5.2f - shipFwd * 13f,
            c - shipSide * 7.5f - shipFwd * 2f,
        };
        DrawColoredPolygon(prow, prowCol);
        DrawPolyline(new[] { prow[0], prow[1], prow[2], prow[3], prow[4], prow[0] }, Color.FromHtml("#141a1e"), 1.5f, true);
    }
}
