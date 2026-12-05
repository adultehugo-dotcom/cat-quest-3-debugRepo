using Felingard.Core.Models;

namespace Felingard.Core.Math;

public static class Math2D
{
    public const double TwoPi = System.Math.PI * 2.0;

    public static double LengthSq(double x, double z) => x * x + z * z;
    public static double Length(double x, double z) => System.Math.Sqrt(x * x + z * z);

    public static double DistSq(double x1, double z1, double x2, double z2)
    {
        double dx = x2 - x1;
        double dz = z2 - z1;
        return dx * dx + dz * dz;
    }

    public static double Dist(double x1, double z1, double x2, double z2) =>
        System.Math.Sqrt(DistSq(x1, z1, x2, z2));

    public static double Dot(double ax, double az, double bx, double bz) => ax * bx + az * bz;

    public static Vec2 Normalize(double x, double z)
    {
        double len = Length(x, z);
        return len < 1e-8 ? Vec2.Zero : new Vec2(x / len, z / len);
    }

    public static double Clamp(double value, double min, double max) =>
        value < min ? min : (value > max ? max : value);

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    public static double Smoothstep01(double t)
    {
        double u = Clamp(t, 0.0, 1.0);
        return u * u * (3.0 - 2.0 * u);
    }

    public static double AngleBetween(double x1, double z1, double x2, double z2) =>
        System.Math.Atan2(z2 - z1, x2 - x1);

    public static double NormalizeAngle(double angle)
    {
        double a = angle % TwoPi;
        if (a > System.Math.PI) a -= TwoPi;
        if (a < -System.Math.PI) a += TwoPi;
        return a;
    }

    public static double AngleDiff(double a, double b) => NormalizeAngle(b - a);

    public static bool CirclesOverlap(double x1, double z1, double r1, double x2, double z2, double r2)
    {
        double sum = r1 + r2;
        return DistSq(x1, z1, x2, z2) < sum * sum;
    }

    public static Vec2 ResolveCircleCircle(double x1, double z1, double r1, double x2, double z2, double r2)
    {
        double dx = x1 - x2;
        double dz = z1 - z2;
        double minDist = r1 + r2;
        double dSq = dx * dx + dz * dz;
        if (dSq >= minDist * minDist) return Vec2.Zero;
        double d = System.Math.Sqrt(dSq);
        if (d < 1e-6) return new Vec2(minDist, 0);
        double overlap = minDist - d;
        return new Vec2((dx / d) * overlap, (dz / d) * overlap);
    }

    public static bool CircleIntersectsAABB(double cx, double cz, double r, WallRect rect)
    {
        double closestX = Clamp(cx, rect.MinX, rect.MaxX);
        double closestZ = Clamp(cz, rect.MinZ, rect.MaxZ);
        return DistSq(cx, cz, closestX, closestZ) < r * r;
    }

    public static Vec2 ResolveCircleAABB(double cx, double cz, double r, double minX, double maxX, double minZ, double maxZ)
    {
        double closestX = Clamp(cx, minX, maxX);
        double closestZ = Clamp(cz, minZ, maxZ);
        double dx = cx - closestX;
        double dz = cz - closestZ;
        double dSq = dx * dx + dz * dz;

        if (dSq >= r * r) return new Vec2(cx, cz);

        if (dSq < 1e-10)
        {
            double penLeft = cx - minX;
            double penRight = maxX - cx;
            double penTop = cz - minZ;
            double penBottom = maxZ - cz;
            double minPen = System.Math.Min(System.Math.Min(penLeft, penRight), System.Math.Min(penTop, penBottom));

            if (minPen == penLeft) return new Vec2(minX - r, cz);
            if (minPen == penRight) return new Vec2(maxX + r, cz);
            if (minPen == penTop) return new Vec2(cx, minZ - r);
            return new Vec2(cx, maxZ + r);
        }

        double d = System.Math.Sqrt(dSq);
        double overlap = r - d;
        return new Vec2(cx + (dx / d) * overlap, cz + (dz / d) * overlap);
    }

    public static double DistPointToSegmentSq(double px, double pz, double ax, double az, double bx, double bz)
    {
        double abx = bx - ax;
        double abz = bz - az;
        double abLenSq = abx * abx + abz * abz;
        if (abLenSq < 1e-10) return DistSq(px, pz, ax, az);
        double t = Clamp(((px - ax) * abx + (pz - az) * abz) / abLenSq, 0.0, 1.0);
        return DistSq(px, pz, ax + abx * t, az + abz * t);
    }

    public static bool IsPointInCircle(double px, double pz, double cx, double cz, double radius, double targetRadius = 0)
    {
        double maxR = radius + System.Math.Max(0, targetRadius);
        return DistSq(px, pz, cx, cz) <= maxR * maxR;
    }

    public static bool IsPointInCone(double px, double pz, double ox, double oz, double angle, double radius, double arcAngle, double targetRadius = 0)
    {
        double tr = System.Math.Max(0, targetRadius);
        double dx = px - ox;
        double dz = pz - oz;
        double dSq = dx * dx + dz * dz;
        double maxR = radius + tr;
        if (dSq > maxR * maxR) return false;
        if (dSq <= tr * tr + 1e-8) return true;

        double halfArc = arcAngle * 0.5;
        double targetAngle = System.Math.Atan2(dz, dx);
        if (System.Math.Abs(AngleDiff(angle, targetAngle)) <= halfArc + 1e-6) return true;
        if (tr <= 0) return false;

        double trSq = tr * tr;
        double leftA = angle - halfArc;
        double rightA = angle + halfArc;
        if (DistPointToSegmentSq(px, pz, ox, oz, ox + System.Math.Cos(leftA) * radius, oz + System.Math.Sin(leftA) * radius) <= trSq)
            return true;
        return DistPointToSegmentSq(px, pz, ox, oz, ox + System.Math.Cos(rightA) * radius, oz + System.Math.Sin(rightA) * radius) <= trSq;
    }

    public static bool IsPointInLine(double px, double pz, double ox, double oz, double angle, double lineLength, double width, double targetRadius = 0)
    {
        double tr = System.Math.Max(0, targetRadius);
        double cos = System.Math.Cos(angle);
        double sin = System.Math.Sin(angle);
        double relX = px - ox;
        double relZ = pz - oz;
        double along = relX * cos + relZ * sin;
        double across = -relX * sin + relZ * cos;
        double halfW = width * 0.5;

        if (tr <= 0)
            return along >= -1e-6 && along <= lineLength + 1e-6 && System.Math.Abs(across) <= halfW + 1e-6;

        double clampedAlong = Clamp(along, 0, lineLength);
        double clampedAcross = Clamp(across, -halfW, halfW);
        double da = along - clampedAlong;
        double dc = across - clampedAcross;
        return da * da + dc * dc <= tr * tr;
    }

    public static bool IsPointInRing(double px, double pz, double cx, double cz, double innerRadius, double outerRadius, double targetRadius = 0)
    {
        double tr = System.Math.Max(0, targetRadius);
        double d = Dist(px, pz, cx, cz);
        double minR = System.Math.Max(0, innerRadius - tr);
        double maxR = outerRadius + tr;
        return d >= minR - 1e-6 && d <= maxR + 1e-6;
    }

    public static bool IsTargetInTelegraph(TelegraphZone t, double px, double pz, double targetRadius = 0) =>
        t.Shape switch
        {
            "circle" => IsPointInCircle(px, pz, t.X, t.Z, t.Radius, targetRadius),
            "cone" => IsPointInCone(px, pz, t.X, t.Z, t.Angle, t.Radius, t.ArcAngle, targetRadius),
            "line" => IsPointInLine(px, pz, t.X, t.Z, t.Angle, t.Radius, t.Width, targetRadius),
            "ring" => IsPointInRing(px, pz, t.X, t.Z, t.InnerRadius, t.Radius, targetRadius),
            _ => IsPointInCircle(px, pz, t.X, t.Z, t.Radius, targetRadius),
        };
}

/// <summary>Deterministic PRNG matching mulberry32 in src/game/math.ts.</summary>
public sealed class Mulberry32
{
    private uint _state;
    public Mulberry32(uint seed) => _state = seed;

    public double NextDouble()
    {
        _state += 0x6D2B79F5u;
        uint t = _state;
        t = (t ^ (t >> 15)) * (t | 1u);
        t ^= t + (t ^ (t >> 7)) * (t | 61u);
        return ((t ^ (t >> 14)) >> 0) / 4294967296.0;
    }
}
