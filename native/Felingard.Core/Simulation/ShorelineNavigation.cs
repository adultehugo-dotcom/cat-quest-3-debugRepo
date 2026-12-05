using Felingard.Core.Data;
using Felingard.Core.Math;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public readonly record struct ShorelineSample(
    double SignedDistance,
    string NearestIslandId,
    double NormalX,
    double NormalZ,
    double ShoreX,
    double ShoreZ,
    double IslandAngle,
    string CoastKind,
    bool IsAccessibleShore);

public readonly record struct HullControlPoint(string Tag, double X, double Z, double LocalRight, double LocalAft);

public readonly record struct BoatAnchorage(Vec2 Position, double Angle);

public readonly record struct CoastCollisionResult(
    double X,
    double Z,
    double Angle,
    double Speed,
    double AngularVelocity,
    bool Collided,
    double ImpactIntensity,
    string? NearestIslandId,
    double MaxPenetration,
    bool HitOceanBoundary);

public sealed class ShorelineNavigation
{
    public const double WaterLevelY = -0.14;
    public const double WaterlineOffset = 0.6;
    public const double TerrainSlopeWidth = 3.55;
    public const double TerrainSeabedDepth = -1.85;
    public const double IslandWalkableMargin = 1.8;
    public const double MaxWalkableSlope = 0.35;
    public const double MaxDisembarkElevation = 0.2;
    private const double CliffFeatherRad = 0.18;
    private const double MaxIslandHarmonicPad = 6.2;

    private readonly GameDatabase _db;
    private readonly List<string> _islandIds;

    public ShorelineNavigation(GameDatabase db)
    {
        _db = db;
        _islandIds = db.IslandsFile.AllIslandIds.Count > 0
            ? db.IslandsFile.AllIslandIds
            : GameConstants.AllIslandIds.ToList();
    }

    public IslandCoastProfileDef GetProfile(string islandId) =>
        _db.IslandsFile.CoastProfiles.TryGetValue(islandId, out var p)
            ? p
            : _db.IslandsFile.CoastProfiles["felingard"];

    public double GetIslandCoastRadius(string islandId, double angle)
    {
        var profile = GetProfile(islandId);
        if (islandId == "felingard")
        {
            return 52.5
                + 2.2 * System.Math.Cos(angle * 2.0 - 0.5)
                + 1.5 * System.Math.Sin(angle * 3.0 + 0.9)
                + 1.0 * System.Math.Cos(angle * 5.0 - 0.3);
        }
        return profile.BaseRadius
            + 2.0 * System.Math.Cos(angle * 2.0 - 0.3)
            + 1.5 * System.Math.Sin(angle * 3.0 + 0.7)
            + 0.8 * System.Math.Cos(angle * 5.0 - 0.1);
    }

    public double GetIslandCoastRadiusDerivative(string islandId, double angle)
    {
        if (islandId == "felingard")
        {
            return -4.4 * System.Math.Sin(angle * 2.0 - 0.5)
                + 4.5 * System.Math.Cos(angle * 3.0 + 0.9)
                - 5.0 * System.Math.Sin(angle * 5.0 - 0.3);
        }
        return -4.0 * System.Math.Sin(angle * 2.0 - 0.3)
            + 4.5 * System.Math.Cos(angle * 3.0 + 0.7)
            - 4.0 * System.Math.Sin(angle * 5.0 - 0.1);
    }

    private double GetIslandCoastRadiusSecondDerivative(string islandId, double angle)
    {
        if (islandId == "felingard")
        {
            return -8.8 * System.Math.Cos(angle * 2.0 - 0.5)
                - 13.5 * System.Math.Sin(angle * 3.0 + 0.9)
                - 25.0 * System.Math.Cos(angle * 5.0 - 0.3);
        }
        return -8.0 * System.Math.Cos(angle * 2.0 - 0.3)
            - 13.5 * System.Math.Sin(angle * 3.0 + 0.7)
            - 20.0 * System.Math.Cos(angle * 5.0 - 0.1);
    }

    public double GetIslandWaterlineRadius(string islandId, double angle) =>
        GetIslandCoastRadius(islandId, angle) + WaterlineOffset;

    public bool IsInsideIsland(string islandId, double worldX, double worldZ, double margin = IslandWalkableMargin)
    {
        var p = GetProfile(islandId);
        double dx = worldX - p.CenterX;
        double dz = worldZ - p.CenterZ;
        double angle = System.Math.Atan2(dz, dx);
        double maxR = System.Math.Max(0.0, GetIslandCoastRadius(islandId, angle) - margin);
        return Math2D.Length(dx, dz) <= maxR;
    }

    public Vec2 ClampToIsland(string islandId, double worldX, double worldZ, double margin = IslandWalkableMargin)
    {
        var p = GetProfile(islandId);
        double dx = worldX - p.CenterX;
        double dz = worldZ - p.CenterZ;
        double d = Math2D.Length(dx, dz);
        if (d < 1e-6) return new Vec2(p.CenterX, p.CenterZ);
        double angle = System.Math.Atan2(dz, dx);
        double maxR = System.Math.Max(0.0, GetIslandCoastRadius(islandId, angle) - margin);
        if (d <= maxR) return new Vec2(worldX, worldZ);
        double s = maxR / d;
        return new Vec2(p.CenterX + dx * s, p.CenterZ + dz * s);
    }

    private static (bool inside, double signedMargin) EvaluateArcSignedMargin(double angle, double startAngle, double endAngle)
    {
        double a = Math2D.NormalizeAngle(angle);
        double start = Math2D.NormalizeAngle(startAngle);
        double end = Math2D.NormalizeAngle(endAngle);
        double span = end - start;
        if (span <= 0) span += Math2D.TwoPi;
        double rel = a - start;
        if (rel < 0) rel += Math2D.TwoPi;

        if (rel <= span) return (true, System.Math.Min(rel, span - rel));
        return (false, -System.Math.Min(rel - span, Math2D.TwoPi - rel));
    }

    public string GetCoastKindAtAngle(string islandId, double angle)
    {
        var profile = GetProfile(islandId);
        foreach (var arc in profile.BlockedArcs)
        {
            if (EvaluateArcSignedMargin(angle, arc.StartAngle, arc.EndAngle).inside)
                return arc.Kind;
        }
        return "beach";
    }

    public double GetIslandTerrainHeightLocal(string islandId, double localX, double localZ)
    {
        double r = Math2D.Length(localX, localZ);
        double angle = r < 1e-6 ? 0.0 : System.Math.Atan2(localZ, localX);
        double coastR = GetIslandCoastRadius(islandId, angle);

        double beachY;
        if (r <= coastR) beachY = 0.0;
        else if (r >= coastR + TerrainSlopeWidth) beachY = TerrainSeabedDepth;
        else beachY = TerrainSeabedDepth * Math2D.Smoothstep01((r - coastR) / TerrainSlopeWidth);

        var profile = GetProfile(islandId);
        double bestWeight = 0.0;
        double bestHeight = 0.0;
        foreach (var arc in profile.BlockedArcs)
        {
            var (_, margin) = EvaluateArcSignedMargin(angle, arc.StartAngle, arc.EndAngle);
            double w = Math2D.Smoothstep01((margin + CliffFeatherRad) / (CliffFeatherRad * 2.0));
            if (w > bestWeight) { bestWeight = w; bestHeight = arc.CliffHeight; }
        }
        if (bestWeight <= 1e-4) return beachY;

        double ridgeInner = coastR - 2.15;
        double ridgeCrest = coastR - 0.35;
        double waterlineR = coastR + WaterlineOffset;
        double cliffFootR = coastR + 2.2;

        double cliffY;
        if (r <= ridgeInner) cliffY = 0.0;
        else if (r <= ridgeCrest) cliffY = bestHeight * Math2D.Smoothstep01((r - ridgeInner) / (ridgeCrest - ridgeInner));
        else if (r <= waterlineR) cliffY = bestHeight + (WaterLevelY - bestHeight) * Math2D.Smoothstep01((r - ridgeCrest) / (waterlineR - ridgeCrest));
        else if (r <= cliffFootR) cliffY = WaterLevelY + (TerrainSeabedDepth - WaterLevelY) * Math2D.Smoothstep01((r - waterlineR) / (cliffFootR - waterlineR));
        else cliffY = TerrainSeabedDepth;

        return beachY + (cliffY - beachY) * bestWeight;
    }

    public double GetIslandTerrainHeight(string islandId, double worldX, double worldZ)
    {
        var p = GetProfile(islandId);
        return GetIslandTerrainHeightLocal(islandId, worldX - p.CenterX, worldZ - p.CenterZ);
    }

    private ShorelineSample SampleSingleIslandShoreline(string islandId, double x, double z)
    {
        var profile = GetProfile(islandId);
        double dx = x - profile.CenterX;
        double dz = z - profile.CenterZ;
        double radialDist = Math2D.Length(dx, dz);

        if (radialDist < 1e-6)
        {
            double r0 = GetIslandWaterlineRadius(islandId, 0);
            string k0 = GetCoastKindAtAngle(islandId, 0);
            return new ShorelineSample(-r0, islandId, 1, 0, profile.CenterX + r0, profile.CenterZ, 0, k0, k0 == "beach");
        }

        double theta = System.Math.Atan2(dz, dx);
        double rAtTheta = GetIslandWaterlineRadius(islandId, theta);
        bool isWater = radialDist > rAtTheta;

        double phi = theta;
        if (System.Math.Abs(radialDist - rAtTheta) < 16.0)
        {
            for (int iter = 0; iter < 3; iter++)
            {
                double r = GetIslandWaterlineRadius(islandId, phi);
                double r1 = GetIslandCoastRadiusDerivative(islandId, phi);
                double r2 = GetIslandCoastRadiusSecondDerivative(islandId, phi);
                double cosP = System.Math.Cos(phi);
                double sinP = System.Math.Sin(phi);

                double px = dx - r * cosP;
                double pz = dz - r * sinP;
                double c1x = r1 * cosP - r * sinP;
                double c1z = r1 * sinP + r * cosP;
                double c2x = (r2 - r) * cosP - 2.0 * r1 * sinP;
                double c2z = (r2 - r) * sinP + 2.0 * r1 * cosP;

                double gradDot = px * c1x + pz * c1z;
                double c1LenSq = c1x * c1x + c1z * c1z;
                double denom = System.Math.Max(System.Math.Max(c1LenSq - (px * c2x + pz * c2z), c1LenSq * 0.5), 1e-4);
                double step = Math2D.Clamp(gradDot / denom, -0.25, 0.25);
                phi = Math2D.NormalizeAngle(phi + step);
                if (System.Math.Abs(step) < 1e-5) break;
            }
        }

        double finalR = GetIslandWaterlineRadius(islandId, phi);
        double cosPhi = System.Math.Cos(phi);
        double sinPhi = System.Math.Sin(phi);
        double shoreRelX = finalR * cosPhi;
        double shoreRelZ = finalR * sinPhi;
        double diffX = dx - shoreRelX;
        double diffZ = dz - shoreRelZ;
        double euclidDist = Math2D.Length(diffX, diffZ);

        double normalX, normalZ;
        if (euclidDist > 1e-5)
        {
            double sign = isWater ? 1.0 : -1.0;
            normalX = (sign * diffX) / euclidDist;
            normalZ = (sign * diffZ) / euclidDist;
        }
        else
        {
            double r1 = GetIslandCoastRadiusDerivative(islandId, phi);
            double tx = r1 * cosPhi - finalR * sinPhi;
            double tz = r1 * sinPhi + finalR * cosPhi;
            double tLen = Math2D.Length(tx, tz);
            if (tLen < 1e-6) tLen = 1.0;
            normalX = tz / tLen;
            normalZ = -tx / tLen;
        }

        string kind = GetCoastKindAtAngle(islandId, phi);
        return new ShorelineSample(
            isWater ? euclidDist : -euclidDist,
            islandId,
            normalX,
            normalZ,
            profile.CenterX + shoreRelX,
            profile.CenterZ + shoreRelZ,
            phi,
            kind,
            kind == "beach");
    }

    public ShorelineSample SampleShorelineField(double x, double z)
    {
        int closestIdx = 0;
        double closestApprox = double.PositiveInfinity;

        for (int i = 0; i < _islandIds.Count; i++)
        {
            var p = GetProfile(_islandIds[i]);
            double approx = Math2D.Length(x - p.CenterX, z - p.CenterZ) - p.BaseRadius;
            if (approx < closestApprox) { closestApprox = approx; closestIdx = i; }
        }

        var best = SampleSingleIslandShoreline(_islandIds[closestIdx], x, z);
        for (int i = 0; i < _islandIds.Count; i++)
        {
            if (i == closestIdx) continue;
            string id = _islandIds[i];
            var p = GetProfile(id);
            double lowerBound = Math2D.Length(x - p.CenterX, z - p.CenterZ) - (p.BaseRadius + MaxIslandHarmonicPad);
            if (lowerBound >= best.SignedDistance) continue;
            var candidate = SampleSingleIslandShoreline(id, x, z);
            if (candidate.SignedDistance < best.SignedDistance) best = candidate;
        }

        return best;
    }

    public static void FillHullControlPoints(double x, double z, double angle, ShipHullConfig hull, Span<HullControlPoint> buffer)
    {
        double l = hull.HalfLength;
        double w = hull.HalfWidth;
        double bowW = w * hull.BowTaper;
        double sternW = w * hull.SternTaper;
        double cos = System.Math.Cos(angle);
        double sin = System.Math.Sin(angle);

        HullControlPoint Make(string tag, double r, double a) =>
            new(tag, x + r * cos + a * sin, z - r * sin + a * cos, r, a);

        buffer[0] = Make("bow", 0, -l);
        buffer[1] = Make("bow_starboard", bowW, -l * 0.72);
        buffer[2] = Make("bow_port", -bowW, -l * 0.72);
        buffer[3] = Make("fore_starboard", w * 0.9, -l * 0.25);
        buffer[4] = Make("fore_port", -w * 0.9, -l * 0.25);
        buffer[5] = Make("aft_starboard", w, l * 0.3);
        buffer[6] = Make("aft_port", -w, l * 0.3);
        buffer[7] = Make("stern_starboard", sternW, l * 0.85);
        buffer[8] = Make("stern_port", -sternW, l * 0.85);
        buffer[9] = Make("stern", 0, l);
        buffer[10] = Make("center", 0, 0);
    }

    public bool IsHullEntirelyOnWater(double x, double z, double angle, ShipHullConfig? hullOpt = null, double oceanLimit = 152.0)
    {
        var hull = hullOpt ?? ShipPhysicsConfig.Default.Hull;
        double margin = hull.SafetyMargin - 1e-3;
        Span<HullControlPoint> pts = stackalloc HullControlPoint[11];
        FillHullControlPoints(x, z, angle, hull, pts);
        for (int i = 0; i < 11; i++)
        {
            if (System.Math.Abs(pts[i].X) > oceanLimit - margin || System.Math.Abs(pts[i].Z) > oceanLimit - margin)
                return false;
            if (SampleShorelineField(pts[i].X, pts[i].Z).SignedDistance < margin)
                return false;
        }
        return true;
    }

    private (bool found, double pen, double nx, double nz, string islandId, bool boundary) FindDeepestContact(
        double x, double z, double angle, ShipHullConfig hull, double oceanLimit)
    {
        Span<HullControlPoint> pts = stackalloc HullControlPoint[11];
        FillHullControlPoints(x, z, angle, hull, pts);
        double margin = hull.SafetyMargin;

        double deepestPen = 0;
        double bestNx = 0, bestNz = 0;
        string bestIsland = "felingard";
        bool fromBoundary = false;

        for (int i = 0; i < 11; i++)
        {
            var pt = pts[i];
            var sample = SampleShorelineField(pt.X, pt.Z);
            double islandPen = margin - sample.SignedDistance;
            if (islandPen > deepestPen)
            {
                deepestPen = islandPen;
                bestNx = sample.NormalX;
                bestNz = sample.NormalZ;
                bestIsland = sample.NearestIslandId;
                fromBoundary = false;
            }

            double eastPen = pt.X + margin - oceanLimit;
            if (eastPen > deepestPen) { deepestPen = eastPen; bestNx = -1; bestNz = 0; bestIsland = sample.NearestIslandId; fromBoundary = true; }
            double westPen = -oceanLimit - (pt.X - margin);
            if (westPen > deepestPen) { deepestPen = westPen; bestNx = 1; bestNz = 0; bestIsland = sample.NearestIslandId; fromBoundary = true; }
            double southPen = pt.Z + margin - oceanLimit;
            if (southPen > deepestPen) { deepestPen = southPen; bestNx = 0; bestNz = -1; bestIsland = sample.NearestIslandId; fromBoundary = true; }
            double northPen = -oceanLimit - (pt.Z - margin);
            if (northPen > deepestPen) { deepestPen = northPen; bestNx = 0; bestNz = 1; bestIsland = sample.NearestIslandId; fromBoundary = true; }
        }

        return (deepestPen > 1e-4, deepestPen, bestNx, bestNz, bestIsland, fromBoundary);
    }

    public CoastCollisionResult ResolveShipCoastCollision(
        double x, double z, double angle, double speed, double angularVelocity,
        ShipPhysicsConfig config, double substepDt)
    {
        double curX = x, curZ = z, curAngle = Math2D.NormalizeAngle(angle);
        double curSpeed = speed, curAngVel = angularVelocity;
        double dt = Math2D.Clamp(substepDt, 1e-4, config.MaxFrameDtSec);
        double oceanLimit = config.OceanBoundaryLimit;
        double softStart = oceanLimit - System.Math.Max(0, config.OceanBoundarySoftZone);

        if (System.Math.Abs(curX) > softStart || System.Math.Abs(curZ) > softStart)
        {
            double pushX = curX > softStart ? -Math2D.Clamp((curX - softStart) / config.OceanBoundarySoftZone, 0, 1)
                : curX < -softStart ? Math2D.Clamp((-softStart - curX) / config.OceanBoundarySoftZone, 0, 1) : 0;
            double pushZ = curZ > softStart ? -Math2D.Clamp((curZ - softStart) / config.OceanBoundarySoftZone, 0, 1)
                : curZ < -softStart ? Math2D.Clamp((-softStart - curZ) / config.OceanBoundarySoftZone, 0, 1) : 0;
            double pushLen = Math2D.Length(pushX, pushZ);
            if (pushLen > 1e-4)
            {
                var fwd0 = ShipPhysics.GetShipForward(curAngle);
                double vnSoft = (curSpeed * fwd0.X) * (pushX / pushLen) + (curSpeed * fwd0.Z) * (pushZ / pushLen);
                if (vnSoft < 0) curSpeed *= System.Math.Exp(-3.8 * Math2D.Clamp(pushLen, 0, 1) * dt);
                curX += pushX * 1.2 * dt;
                curZ += pushZ * 1.2 * dt;
            }
        }

        bool collided = false, hitBoundary = false;
        double maxPen = 0, accumNx = 0, accumNz = 0;

        for (int iter = 0; iter < config.MaxCollisionResolveIterations; iter++)
        {
            var c = FindDeepestContact(curX, curZ, curAngle, config.Hull, oceanLimit);
            if (!c.found) break;
            collided = true;
            if (c.boundary) hitBoundary = true;
            if (c.pen > maxPen) maxPen = c.pen;
            double push = c.pen + 1e-4;
            curX += c.nx * push;
            curZ += c.nz * push;
            accumNx += c.nx * c.pen;
            accumNz += c.nz * c.pen;
        }

        var centerSample = SampleShorelineField(curX, curZ);
        if (!collided)
            return new CoastCollisionResult(curX, curZ, curAngle, curSpeed, curAngVel, false, 0, centerSample.NearestIslandId, 0, false);

        double nLen = Math2D.Length(accumNx, accumNz);
        if (nLen < 1e-6) nLen = 1.0;
        double cnx = accumNx / nLen, cnz = accumNz / nLen;
        var fwd = ShipPhysics.GetShipForward(curAngle);
        double vn = (fwd.X * curSpeed) * cnx + (fwd.Z * curSpeed) * cnz;
        double impactIntensity = 0;

        if (vn < 0)
        {
            impactIntensity = Math2D.Clamp(-vn / config.MaxForwardSpeed, 0, 1);
            double normalDot = System.Math.Abs(fwd.X * cnx + fwd.Z * cnz);
            double normalSq = normalDot * normalDot;
            double brakeRate = config.CoastSlideFriction * 6.5 + config.CollisionSpeedDamping * 34.0 * normalSq * normalSq;
            curSpeed *= System.Math.Exp(-brakeRate * dt);
            if (System.Math.Abs(curSpeed) < config.StopSpeedEpsilon && normalDot > 0.85) curSpeed = 0;

            if (normalDot > 0.08 && normalDot < 0.9 && System.Math.Abs(curSpeed) > 0.5)
            {
                double travelSign = curSpeed >= 0 ? 1.0 : -1.0;
                double dx = fwd.X * travelSign, dz = fwd.Z * travelSign;
                double dDotN = dx * cnx + dz * cnz;
                double tanX = dx - dDotN * cnx, tanZ = dz - dDotN * cnz;
                double tanLen = Math2D.Length(tanX, tanZ);
                if (tanLen > 1e-4)
                {
                    var left = ShipPhysics.GetShipLeft(curAngle);
                    double alignSign = ((tanX / tanLen) * left.X + (tanZ / tanLen) * left.Z) * travelSign;
                    double deltaA = Math2D.Clamp(alignSign * System.Math.Abs(vn) * (config.CollisionAngularBounce * 1.8) * dt, -0.06, 0.06);
                    curAngle = Math2D.NormalizeAngle(curAngle + deltaA);
                    curAngVel *= System.Math.Exp(-2.5 * dt);

                    var post = FindDeepestContact(curX, curZ, curAngle, config.Hull, oceanLimit);
                    if (post.found)
                    {
                        curX += post.nx * (post.pen + 1e-4);
                        curZ += post.nz * (post.pen + 1e-4);
                    }
                }
            }
        }

        return new CoastCollisionResult(curX, curZ, curAngle, curSpeed, curAngVel, true, impactIntensity, centerSample.NearestIslandId, maxPen, hitBoundary);
    }

    public ShipDisembarkStatus FindSafeDisembarkSpot(double shipX, double shipZ, double shipAngle, string zoneId)
    {
        if (zoneId != "overworld")
            return new ShipDisembarkStatus { CanDisembark = false, Reason = "not_in_overworld" };

        Span<HullControlPoint> pts = stackalloc HullControlPoint[11];
        FillHullControlPoints(shipX, shipZ, shipAngle, ShipPhysicsConfig.Default.Hull, pts);

        var closest = SampleShorelineField(pts[0].X, pts[0].Z);
        for (int i = 1; i < 11; i++)
        {
            var s = SampleShorelineField(pts[i].X, pts[i].Z);
            if (s.SignedDistance < closest.SignedDistance) closest = s;
        }

        double coastDist = System.Math.Max(0.0, closest.SignedDistance);
        string islandId = closest.NearestIslandId;
        var shorePt = new Vec2(closest.ShoreX, closest.ShoreZ);

        if (coastDist > ShipPhysics.DisembarkMaxWaterDist)
            return new ShipDisembarkStatus { CanDisembark = false, NearestIslandId = islandId, CoastDistance = coastDist, CoastKind = closest.CoastKind, Reason = "too_far_from_shore", ShorePoint = shorePt };

        if (!closest.IsAccessibleShore)
            return new ShipDisembarkStatus { CanDisembark = false, NearestIslandId = islandId, CoastDistance = coastDist, CoastKind = closest.CoastKind, Reason = "inaccessible_cliff", ShorePoint = shorePt };

        var profile = GetProfile(islandId);
        double[] angleOffsets = { 0, 0.05, -0.05, 0.10, -0.10, 0.16, -0.16 };
        double[] inlandDepths = { 2.65, 3.3, 4.1, 5.2 };

        foreach (double dA in angleOffsets)
        {
            double testAngle = Math2D.NormalizeAngle(closest.IslandAngle + dA);
            if (GetCoastKindAtAngle(islandId, testAngle) != "beach") continue;
            double coastR = GetIslandCoastRadius(islandId, testAngle);
            double cosA = System.Math.Cos(testAngle);
            double sinA = System.Math.Sin(testAngle);

            foreach (double depth in inlandDepths)
            {
                double r = coastR - depth;
                if (r <= 1.0) continue;
                double cx = profile.CenterX + cosA * r;
                double cz = profile.CenterZ + sinA * r;
                if (!IsInsideIsland(islandId, cx, cz, IslandWalkableMargin + GameConstants.PlayerRadius + 0.15))
                    continue;
                if (System.Math.Abs(GetIslandTerrainHeight(islandId, cx, cz)) > MaxDisembarkElevation)
                    continue;
                return new ShipDisembarkStatus
                {
                    CanDisembark = true,
                    NearestIslandId = islandId,
                    CoastDistance = coastDist,
                    CoastKind = "beach",
                    LandingPos = new Vec2(cx, cz),
                    ShorePoint = shorePt,
                };
            }
        }

        return new ShipDisembarkStatus { CanDisembark = false, NearestIslandId = islandId, CoastDistance = coastDist, CoastKind = "beach", Reason = "no_safe_spot", ShorePoint = shorePt };
    }

    public BoatAnchorage GetDefaultAnchorageForIsland(string islandId)
    {
        var profile = GetProfile(islandId);
        var hull = ShipPhysicsConfig.Default.Hull;
        double shoreAngle = profile.DefaultAnchorageAngle;
        double angle = ShipPhysics.HeadingFromDirection(System.Math.Sin(shoreAngle), -System.Math.Cos(shoreAngle));
        double cosA = System.Math.Cos(shoreAngle);
        double sinA = System.Math.Sin(shoreAngle);
        double wlR = GetIslandWaterlineRadius(islandId, shoreAngle);

        double minOffset = hull.HalfWidth + hull.SafetyMargin + 0.65;
        for (double offset = minOffset; offset <= minOffset + 4.0; offset += 0.25)
        {
            double px = profile.CenterX + cosA * (wlR + offset);
            double pz = profile.CenterZ + sinA * (wlR + offset);
            if (IsHullEntirelyOnWater(px, pz, angle, hull))
                return new BoatAnchorage(new Vec2(px, pz), angle);
        }

        double fallback = hull.HalfLength + hull.SafetyMargin + 0.6;
        return new BoatAnchorage(new Vec2(profile.CenterX + cosA * (wlR + fallback), profile.CenterZ + sinA * (wlR + fallback)), angle);
    }
}
