using Felingard.Core.Math;

namespace Felingard.Core.Simulation;

public static class HeroDirection
{
    private const double SectorHalfWidth = System.Math.PI / 8.0;
    private const double DefaultHysteresisRad = 10.0 * System.Math.PI / 180.0;

    private static readonly (string Dir, double Angle)[] Centers =
    {
        ("E", 0.0),
        ("SE", System.Math.PI * 0.25),
        ("S", System.Math.PI * 0.5),
        ("SW", System.Math.PI * 0.75),
        ("W", System.Math.PI),
        ("NW", -System.Math.PI * 0.75),
        ("N", -System.Math.PI * 0.5),
        ("NE", -System.Math.PI * 0.25),
    };

    private static double GetCenterAngle(string dir) => dir switch
    {
        "E" => 0.0,
        "SE" => System.Math.PI * 0.25,
        "S" => System.Math.PI * 0.5,
        "SW" => System.Math.PI * 0.75,
        "W" => System.Math.PI,
        "NW" => -System.Math.PI * 0.75,
        "N" => -System.Math.PI * 0.5,
        "NE" => -System.Math.PI * 0.25,
        _ => System.Math.PI * 0.5,
    };

    public static string ResolveFromAngle(double angleRad, string? prevDir = null, double hysteresisRad = DefaultHysteresisRad)
    {
        if (!double.IsFinite(angleRad)) return prevDir ?? "S";
        if (!string.IsNullOrEmpty(prevDir))
        {
            double prevDelta = System.Math.Abs(Math2D.AngleDiff(angleRad, GetCenterAngle(prevDir)));
            if (prevDelta <= SectorHalfWidth + System.Math.Max(0, hysteresisRad))
                return prevDir;
        }
        string best = "S";
        double bestAbs = double.PositiveInfinity;
        foreach (var (dir, angle) in Centers)
        {
            double delta = System.Math.Abs(Math2D.AngleDiff(angleRad, angle));
            if (delta < bestAbs) { bestAbs = delta; best = dir; }
        }
        return best;
    }

    public static string Resolve(double vx, double vz, double aimAngle, bool isAttacking, string? prevDir)
    {
        if (isAttacking && double.IsFinite(aimAngle))
            return ResolveFromAngle(aimAngle, prevDir, DefaultHysteresisRad * 0.5);
        if (vx * vx + vz * vz > 0.04)
            return ResolveFromAngle(System.Math.Atan2(vz, vx), prevDir, DefaultHysteresisRad);
        if (double.IsFinite(aimAngle))
            return ResolveFromAngle(aimAngle, prevDir, DefaultHysteresisRad);
        return prevDir ?? "S";
    }
}
