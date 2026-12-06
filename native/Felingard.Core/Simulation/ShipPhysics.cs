using Felingard.Core.Math;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public sealed record ShipHullConfig(
    double HalfLength = 3.95,
    double HalfWidth = 1.95,
    double BowTaper = 0.42,
    double SternTaper = 0.72,
    double SafetyMargin = 0.55);

public sealed record ShipPhysicsConfig
{
    public static readonly ShipPhysicsConfig Default = new();

    public double FixedSubstepSec { get; init; } = 1.0 / 120.0;
    public double MaxFrameDtSec { get; init; } = 0.05;
    public double MaxSubstepDisplacement { get; init; } = 0.30;

    // Realistic grand galleon inertia, sail thrust & sea handling
    public double MaxForwardSpeed { get; init; } = 15.6;
    public double MaxReverseSpeed { get; init; } = 4.6;
    public double ForwardAcceleration { get; init; } = 7.2;
    public double ReverseAcceleration { get; init; } = 4.4;
    public double BrakeDeceleration { get; init; } = 12.5;
    public double ReverseEngageDelaySec { get; init; } = 0.22;
    public double StopSpeedEpsilon { get; init; } = 0.05;

    public double LinearWaterDrag { get; init; } = 0.16;
    public double QuadraticWaterDrag { get; init; } = 0.025;
    public double CoastLinearDrag { get; init; } = 0.30;
    public double TurnSpeedDragFactor { get; init; } = 0.28;

    public double MaxTurnRateRad { get; init; } = 1.78;
    public double LowSpeedTurnFactor { get; init; } = 0.54;
    public double OptimalTurnSpeedRatio { get; init; } = 0.58;
    public double HighSpeedTurnFactor { get; init; } = 0.88;
    public double ReverseTurnFactor { get; init; } = 0.62;
    public double RudderResponseRate { get; init; } = 5.4;
    public double RudderCenteringRate { get; init; } = 6.8;
    public double AngularAccelRate { get; init; } = 4.8;
    public double AngularDampingRate { get; init; } = 5.2;

    public double MaxRollRad { get; init; } = 0.24;
    public double RollResponseRate { get; init; } = 4.2;
    public double MaxPitchRad { get; init; } = 0.14;
    public double PitchResponseRate { get; init; } = 4.0;
    public double BobAmplitude { get; init; } = 0.11;
    public double BobFrequencyRad { get; init; } = 1.85;
    public double SpeedBobSuppression { get; init; } = 0.18;

    public ShipHullConfig Hull { get; init; } = new();
    public double CollisionSpeedDamping { get; init; } = 0.72;
    public double CoastSlideFriction { get; init; } = 0.14;
    public double CollisionAngularBounce { get; init; } = 0.32;
    public int MaxCollisionResolveIterations { get; init; } = 4;
    public double OceanBoundaryLimit { get; init; } = 152.0;
    public double OceanBoundarySoftZone { get; init; } = 6.5;
}

public static class ShipPhysics
{
    public const double ShipDeckHeightY = 1.84;
    public const double ShipBoardingRadius = 11.4;
    public const double DisembarkMaxWaterDist = 7.4;

    public static Vec2 GetShipForward(double angle) => new(-System.Math.Sin(angle), -System.Math.Cos(angle));
    public static Vec2 GetShipRight(double angle) => new(System.Math.Cos(angle), -System.Math.Sin(angle));
    public static Vec2 GetShipLeft(double angle) => new(-System.Math.Cos(angle), System.Math.Sin(angle));

    public static double HeadingFromDirection(double dx, double dz)
    {
        if (Math2D.Length(dx, dz) < 1e-8) return 0.0;
        return Math2D.NormalizeAngle(System.Math.Atan2(-dx, -dz));
    }

    public static Vec2 ShipLocalToWorld(double x, double z, double angle, double localRightX, double localAftZ)
    {
        double cos = System.Math.Cos(angle);
        double sin = System.Math.Sin(angle);
        return new Vec2(x + localRightX * cos + localAftZ * sin, z - localRightX * sin + localAftZ * cos);
    }

    /// <summary>
    /// 6-Wave Directional Trochoidal Gerstner Ocean Swell — synchronized 1:1 with ocean_water.gdshader
    /// so the grand galleon physically rides the exact GPU wave crests and troughs!
    /// </summary>
    public static (double Height, double SlopeX, double SlopeZ) SampleOceanWave(double x, double z, double time, double waveAmp = 1.0)
    {
        static double RawH(double px, double pz, double t, double amp)
        {
            // Wave 1: Primary trade-wind swell (dir = (0.78, 0.62), k = 0.14)
            double phi1 = (px * 0.1092 + pz * 0.0868) + t * 1.25;
            double w1 = (System.Math.Sin(phi1) - 0.18 * System.Math.Cos(2.0 * phi1)) * 0.92;

            // Wave 2: Cross-swell (dir = (0.76, -0.65), k = 0.24)
            double phi2 = (px * 0.1824 - pz * 0.1560) + t * 1.68;
            double w2 = (System.Math.Sin(phi2) - 0.15 * System.Math.Cos(2.0 * phi2)) * 0.58;

            // Wave 3: Long deep-ocean roller (dir = (-0.42, 0.91), k = 0.095)
            double phi3 = (-px * 0.0399 + pz * 0.0865) - t * 0.82;
            double w3 = System.Math.Cos(phi3) * 0.50;

            // Wave 4: Mid-frequency chop (dir = (0.64, 0.77), k = 0.42)
            double phi4 = (px * 0.2688 + pz * 0.3234) + t * 2.35;
            double w4 = System.Math.Sin(phi4) * 0.24;

            // Wave 5: Oblique wind chop (dir = (-0.83, -0.55), k = 0.64)
            double phi5 = (-px * 0.5312 - pz * 0.3520) + t * 3.10;
            double w5 = System.Math.Sin(phi5) * 0.13;

            // Wave 6: Fine surface swell harmonic (dir = (0.31, -0.95), k = 0.88)
            double phi6 = (px * 0.2728 - pz * 0.8360) - t * 3.65;
            double w6 = System.Math.Cos(phi6) * 0.08;

            return (w1 + w2 + w3 + w4 + w5 + w6) * 0.145 * amp;
        }

        double h = RawH(x, z, time, waveAmp);
        const double eps = 0.55;
        double hx = RawH(x + eps, z, time, waveAmp);
        double hz = RawH(x, z + eps, time, waveAmp);
        return (h, (hx - h) / eps, (hz - h) / eps);
    }

    /// <summary>
    /// Evaluates 4-point physical hull buoyancy across Bow (-3.45m), Stern (+3.45m),
    /// Starboard (+1.75m), and Port (-1.75m) to derive natural heave, wave pitch, and wave roll.
    /// </summary>
    public static (double HeaveY, double WavePitch, double WaveRoll) SampleFourPointHullBuoyancy(
        double x, double z, double angle, double time, double waveAmp = 1.0)
    {
        var bowPt = ShipLocalToWorld(x, z, angle, 0.0, -3.45);
        var sternPt = ShipLocalToWorld(x, z, angle, 0.0, 3.45);
        var stbdPt = ShipLocalToWorld(x, z, angle, 1.75, 0.0);
        var portPt = ShipLocalToWorld(x, z, angle, -1.75, 0.0);

        double hBow = SampleOceanWave(bowPt.X, bowPt.Z, time, waveAmp).Height;
        double hStern = SampleOceanWave(sternPt.X, sternPt.Z, time, waveAmp).Height;
        double hStbd = SampleOceanWave(stbdPt.X, stbdPt.Z, time, waveAmp).Height;
        double hPort = SampleOceanWave(portPt.X, portPt.Z, time, waveAmp).Height;

        double heave = (hBow + hStern + hStbd + hPort) * 0.25;
        double pitch = System.Math.Atan2(hBow - hStern, 6.90) * 1.35;
        double roll = System.Math.Atan2(hPort - hStbd, 3.50) * 1.25;
        return (heave, pitch, roll);
    }

    public static WorldPoint3D GetHeroDeckAnchor(ShipState ship)
    {
        // Cat captain stands squarely at the quarterdeck helm wheel (helm is at Z = +0.52, hero stands right behind it at Z = +0.72)!
        const double helmCaptainAftZ = 0.72;
        var xz = ShipLocalToWorld(ship.X, ship.Z, ship.Angle, 0.0, helmCaptainAftZ);
        double pitchDeckDeltaY = -helmCaptainAftZ * System.Math.Sin(ship.Pitch);
        return new WorldPoint3D(xz.X, ShorelineNavigation.WaterLevelY + ship.BobY + ShipDeckHeightY + pitchDeckDeltaY, xz.Z);
    }

    public static WorldPoint3D EvaluateParabolicJump(Vec2 startPos, Vec2 targetPos, double startY, double targetY, double arcHeight, double t)
    {
        double u = Math2D.Clamp(t, 0.0, 1.0);
        double arc = 4.0 * arcHeight * u * (1.0 - u);
        return new WorldPoint3D(Math2D.Lerp(startPos.X, targetPos.X, u), Math2D.Lerp(startY, targetY, u) + arc, Math2D.Lerp(startPos.Z, targetPos.Z, u));
    }

    public static (double throttle, double steer) MapInputToShipControls(double moveX, double moveZ)
    {
        double rx = Math2D.Clamp(moveX, -1, 1);
        double rz = Math2D.Clamp(moveZ, -1, 1);
        double mag = Math2D.Length(rx, rz);
        if (mag < 1e-4) return (0, 0);
        double maxComp = System.Math.Max(System.Math.Abs(rx), System.Math.Abs(rz));
        double expand = maxComp > 1e-6 ? System.Math.Min(System.Math.Sqrt(2.0), mag / maxComp) : 1.0;
        return (Math2D.Clamp(-rz * expand, -1, 1), Math2D.Clamp(rx * expand, -1, 1));
    }

    public static double ComputeTurnSpeedFactor(double speed, ShipPhysicsConfig config)
    {
        if (speed < 0)
        {
            double revRatio = Math2D.Clamp(-speed / config.MaxReverseSpeed, 0, 1);
            return Math2D.Lerp(config.LowSpeedTurnFactor, config.ReverseTurnFactor, revRatio);
        }
        double ratio = Math2D.Clamp(speed / config.MaxForwardSpeed, 0, 1);
        double opt = config.OptimalTurnSpeedRatio;
        if (ratio <= opt)
        {
            double t = ratio / opt;
            return Math2D.Lerp(config.LowSpeedTurnFactor, 1.08, t * t * (3.0 - 2.0 * t));
        }
        double u = (ratio - opt) / (1.0 - opt);
        return Math2D.Lerp(1.08, config.HighSpeedTurnFactor, u * u * (3.0 - 2.0 * u));
    }

    private static void UpdateWindAndSails(ShipState ship, double elapsedTime, double dt, double throttle)
    {
        // Slowly shifting realistic maritime trade wind across the archipelago
        double targetWindAngle = 0.65 + System.Math.Sin(elapsedTime * 0.032) * 0.85 + System.Math.Cos(elapsedTime * 0.017) * 0.55;
        double targetWindStr = 0.68 + 0.34 * (0.5 + 0.5 * System.Math.Sin(elapsedTime * 0.047 + 0.9));
        double windLerp = 1.0 - System.Math.Exp(-0.45 * dt);
        ship.WindAngle = Math2D.NormalizeAngle(ship.WindAngle + Math2D.NormalizeAngle(targetWindAngle - ship.WindAngle) * windLerp);
        ship.WindStrength += (targetWindStr - ship.WindStrength) * windLerp;

        var fwd = GetShipForward(ship.Angle);
        var right = GetShipRight(ship.Angle);
        double windX = System.Math.Cos(ship.WindAngle);
        double windZ = System.Math.Sin(ship.WindAngle);

        double windForwardDot = fwd.X * windX + fwd.Z * windZ;   // +1 = full tailwind, -1 = dead headwind
        double windCrossDot = right.X * windX + right.Z * windZ; // +1 = wind pushing toward starboard

        // Broad reach & running catch maximum wind; close-hauled retains 0.62x speed so navigation always stays fun
        double efficiency;
        if (windForwardDot >= 0.0)
            efficiency = Math2D.Lerp(1.08, 1.34, windForwardDot);
        else
            efficiency = Math2D.Lerp(1.08, 0.62, -windForwardDot);
        ship.SailEfficiency = efficiency * (0.85 + ship.WindStrength * 0.25);

        // Trim square yardarms naturally into the wind direction
        double desiredYard = Math2D.Clamp(-windCrossDot * 0.52, -0.58, 0.58);
        ship.SailYardAngle += (desiredYard - ship.SailYardAngle) * (1.0 - System.Math.Exp(-2.8 * dt));

        double desiredBillow = ship.IsSailing
            ? Math2D.Clamp(0.28 + System.Math.Max(0.0, throttle) * 0.45 + System.Math.Max(0.0, windForwardDot + 0.35) * 0.32 * ship.WindStrength, 0.18, 1.0)
            : 0.14 + ship.WindStrength * 0.12;
        ship.SailBillow += (desiredBillow - ship.SailBillow) * (1.0 - System.Math.Exp(-3.2 * dt));
    }

    public static void UpdateIdleBobbing(ShipState ship, double rawDt, double elapsedTime = 0.0, ShipPhysicsConfig? cfg = null)
    {
        var config = cfg ?? ShipPhysicsConfig.Default;
        double dt = Math2D.Clamp(rawDt, 0.0, config.MaxFrameDtSec);
        if (dt <= 0) return;

        UpdateWindAndSails(ship, elapsedTime, dt, 0.0);
        var (heaveY, wavePitch, waveRoll) = SampleFourPointHullBuoyancy(ship.X, ship.Z, ship.Angle, elapsedTime, 0.85);

        ship.BobPhase = (ship.BobPhase + config.BobFrequencyRad * dt) % Math2D.TwoPi;
        ship.BobY = heaveY * 0.88 + System.Math.Sin(ship.BobPhase) * 0.032;

        double settle = 1.0 - System.Math.Exp(-config.RollResponseRate * dt);
        ship.Roll += (waveRoll + System.Math.Sin(ship.BobPhase * 0.73 + 1.1) * 0.022 - ship.Roll) * settle;
        ship.Pitch += (wavePitch + System.Math.Cos(ship.BobPhase * 0.91) * 0.014 - ship.Pitch) * settle;
        ship.Rudder += (0 - ship.Rudder) * (1.0 - System.Math.Exp(-config.RudderCenteringRate * dt));
        if (System.Math.Abs(ship.Rudder) < 1e-3) ship.Rudder = 0;

        ship.LanternSwingX += (-ship.Roll * 1.45 - ship.LanternSwingX) * (1.0 - System.Math.Exp(-4.5 * dt));
        ship.LanternSwingZ += (-ship.Pitch * 1.35 - ship.LanternSwingZ) * (1.0 - System.Math.Exp(-4.5 * dt));

        ship.Speed = 0;
        ship.SpeedKnots = 0;
        ship.LateralDrift = 0;
        ship.AngularVelocity = 0;
        ship.Vx = 0;
        ship.Vz = 0;
        ship.WakeIntensity = 0;
        ship.HullStress = 0;
        ship.ReverseEngageTimer = 0;
        ship.IsCollidingShore = false;
    }

    public static (bool collided, double impactIntensity, int substeps) Step(
        ShipState ship, double throttleInput, double steerInput, double rawDt,
        ShorelineNavigation? shoreline = null, ShipPhysicsConfig? cfg = null,
        double elapsedTime = 0.0, List<GameEvent>? events = null)
    {
        var config = cfg ?? ShipPhysicsConfig.Default;
        double dt = Math2D.Clamp(rawDt, 0.0, config.MaxFrameDtSec);
        double throttle = Math2D.Clamp(throttleInput, -1.0, 1.0);
        double steer = Math2D.Clamp(steerInput, -1.0, 1.0);
        if (dt <= 0) return (false, 0, 0);

        double prevEff = ship.SailEfficiency;
        UpdateWindAndSails(ship, elapsedTime, dt, throttle);

        if (ship.SailSnapCooldown > 0) ship.SailSnapCooldown = System.Math.Max(0, ship.SailSnapCooldown - dt);
        if (ship.HullCreakCooldown > 0) ship.HullCreakCooldown = System.Math.Max(0, ship.HullCreakCooldown - dt);

        // Emit crisp sail snap audio event when catching wind or tacking sharply!
        if (events != null && ship.SailSnapCooldown <= 0
            && ((System.Math.Abs(ship.SailEfficiency - prevEff) > 0.025 && System.Math.Abs(steer) > 0.45)
                || (throttle > 0.5 && ship.Speed < 2.2)))
        {
            ship.SailSnapCooldown = 2.6;
            events.Add(new GameEvent { Type = "ship_sail_snap", X = ship.X, Z = ship.Z, Value = ship.WindStrength });
        }

        double maxFwdWithWind = config.MaxForwardSpeed * Math2D.Clamp(ship.SailEfficiency, 0.65, 1.32);
        double upperSpeed = System.Math.Abs(ship.Speed) + System.Math.Max(config.ForwardAcceleration * 1.35, config.BrakeDeceleration) * dt;
        int timeSteps = (int)System.Math.Ceiling(dt / config.FixedSubstepSec);
        int dispSteps = (int)System.Math.Ceiling((upperSpeed * dt) / config.MaxSubstepDisplacement);
        int substeps = System.Math.Max(1, System.Math.Max(timeSteps, dispSteps));
        double h = dt / substeps;

        bool anyCollided = false;
        double maxImpact = 0;

        for (int s = 0; s < substeps; s++)
        {
            double prevSpeed = ship.Speed;

            double targetRudder = System.Math.Abs(steer) > 0.02 ? steer : 0.0;
            double rudderRate = targetRudder != 0 ? config.RudderResponseRate : config.RudderCenteringRate;
            ship.Rudder += (targetRudder - ship.Rudder) * (1.0 - System.Math.Exp(-rudderRate * h));
            if (targetRudder == 0 && System.Math.Abs(ship.Rudder) < 1e-3) ship.Rudder = 0;

            double turnFactor = ComputeTurnSpeedFactor(ship.Speed, config);
            double targetAngVel = -ship.Rudder * config.MaxTurnRateRad * turnFactor;
            double angRate = System.Math.Abs(targetRudder) > 0.02 ? config.AngularAccelRate : config.AngularDampingRate;
            ship.AngularVelocity += (targetAngVel - ship.AngularVelocity) * (1.0 - System.Math.Exp(-angRate * h));
            if (targetRudder == 0 && System.Math.Abs(ship.AngularVelocity) < 1e-4) ship.AngularVelocity = 0;
            ship.Angle = Math2D.NormalizeAngle(ship.Angle + ship.AngularVelocity * h);

            double turnNorm = Math2D.Clamp(System.Math.Abs(ship.AngularVelocity) / config.MaxTurnRateRad, 0, 1);
            double absV = System.Math.Abs(ship.Speed);
            double signV = ship.Speed > 0 ? 1.0 : ship.Speed < 0 ? -1.0 : 0.0;

            if (throttle > 0.05)
            {
                ship.ReverseEngageTimer = 0;
                if (ship.Speed < -config.StopSpeedEpsilon)
                {
                    double brake = config.BrakeDeceleration * throttle + config.LinearWaterDrag * absV + config.QuadraticWaterDrag * absV * absV;
                    ship.Speed = System.Math.Min(0.0, ship.Speed + brake * h);
                }
                else
                {
                    double windAccel = config.ForwardAcceleration * Math2D.Clamp(ship.SailEfficiency, 0.65, 1.35);
                    double drag = config.LinearWaterDrag * absV + config.QuadraticWaterDrag * absV * absV + config.TurnSpeedDragFactor * absV * turnNorm * turnNorm;
                    ship.Speed = Math2D.Clamp(ship.Speed + (windAccel * throttle - drag) * h, 0, maxFwdWithWind);
                }
            }
            else if (throttle < -0.05)
            {
                double rev = -throttle;
                if (ship.Speed > config.StopSpeedEpsilon)
                {
                    double brake = config.BrakeDeceleration * rev + config.LinearWaterDrag * absV + config.QuadraticWaterDrag * absV * absV;
                    double nextV = ship.Speed - brake * h;
                    if (nextV <= 0) { ship.Speed = 0; ship.ReverseEngageTimer = config.ReverseEngageDelaySec; }
                    else ship.Speed = nextV;
                }
                else if (ship.ReverseEngageTimer > 0)
                {
                    ship.Speed = 0;
                    ship.ReverseEngageTimer = System.Math.Max(0, ship.ReverseEngageTimer - h);
                }
                else
                {
                    double drag = config.LinearWaterDrag * absV + config.QuadraticWaterDrag * absV * absV + config.TurnSpeedDragFactor * absV * turnNorm * turnNorm;
                    ship.Speed = Math2D.Clamp(ship.Speed + (-config.ReverseAcceleration * rev + drag) * h, -config.MaxReverseSpeed, 0);
                }
            }
            else
            {
                ship.ReverseEngageTimer = 0;
                if (absV <= config.StopSpeedEpsilon) ship.Speed = 0;
                else
                {
                    double coastDrag = config.CoastLinearDrag * absV + config.QuadraticWaterDrag * absV * absV + config.TurnSpeedDragFactor * absV * turnNorm * turnNorm;
                    double nextAbs = absV - coastDrag * h;
                    ship.Speed = nextAbs <= config.StopSpeedEpsilon ? 0 : signV * nextAbs;
                }
            }

            // Realistic keel leeway / lateral slide in sharp turns and beam winds!
            var fwd = GetShipForward(ship.Angle);
            var right = GetShipRight(ship.Angle);
            double windCross = right.X * System.Math.Cos(ship.WindAngle) + right.Z * System.Math.Sin(ship.WindAngle);
            double targetDrift = (ship.AngularVelocity * ship.Speed * 0.14) + windCross * ship.WindStrength * 0.48 * Math2D.Clamp(absV / 6.0, 0.0, 1.0);
            ship.LateralDrift += (Math2D.Clamp(targetDrift, -3.2, 3.2) - ship.LateralDrift) * (1.0 - System.Math.Exp(-3.5 * h));

            double nextX = ship.X + (fwd.X * ship.Speed + right.X * ship.LateralDrift) * h;
            double nextZ = ship.Z + (fwd.Z * ship.Speed + right.Z * ship.LateralDrift) * h;

            if (shoreline != null)
            {
                var res = shoreline.ResolveShipCoastCollision(nextX, nextZ, ship.Angle, ship.Speed, ship.AngularVelocity, config, h);
                ship.X = res.X;
                ship.Z = res.Z;
                ship.Angle = res.Angle;
                ship.Speed = res.Speed;
                ship.AngularVelocity = res.AngularVelocity;
                ship.NearestCoastIslandId = res.NearestIslandId;
                if (res.Collided)
                {
                    ship.LateralDrift *= 0.35;
                    anyCollided = true;
                    if (res.ImpactIntensity > maxImpact) maxImpact = res.ImpactIntensity;
                }
            }
            else
            {
                ship.X = nextX;
                ship.Z = nextZ;
            }

            // Synchronize galleon heave, pitch, and roll directly with 4-point Gerstner hull buoyancy + sail heel!
            double speedNorm = Math2D.Clamp(System.Math.Abs(ship.Speed) / config.MaxForwardSpeed, 0, 1);
            var (heaveY, wavePitch, waveRoll) = SampleFourPointHullBuoyancy(ship.X, ship.Z, ship.Angle, elapsedTime, 1.0 + ship.WindStrength * 0.25);
            ship.BobPhase = (ship.BobPhase + config.BobFrequencyRad * h) % Math2D.TwoPi;
            ship.BobY = heaveY * (1.0 - config.SpeedBobSuppression * speedNorm * 0.45) + System.Math.Sin(ship.BobPhase) * 0.028;

            double turnRatio = Math2D.Clamp(ship.AngularVelocity / config.MaxTurnRateRad, -1, 1);
            double windHeel = windCross * ship.WindStrength * 0.085 * ship.SailBillow;
            double targetRoll = Math2D.Clamp(-turnRatio * config.MaxRollRad * (0.42 + 0.68 * speedNorm) + windHeel + waveRoll, -0.32, 0.32);
            ship.Roll += (targetRoll - ship.Roll) * (1.0 - System.Math.Exp(-config.RollResponseRate * h));

            double accelNorm = Math2D.Clamp(((ship.Speed - prevSpeed) / System.Math.Max(h, 1e-5)) / config.ForwardAcceleration, -1, 1);
            double cruiseBow = ship.Speed > 0 ? speedNorm * (config.MaxPitchRad * 0.36) : 0;
            double targetPitch = Math2D.Clamp(accelNorm * config.MaxPitchRad * 0.68 + cruiseBow + wavePitch, -0.22, 0.22);
            ship.Pitch += (targetPitch - ship.Pitch) * (1.0 - System.Math.Exp(-config.PitchResponseRate * h));

            // Swinging stern lantern pendulum response
            double targetLanX = -ship.Roll * 1.85 - turnRatio * 0.22 + System.Math.Sin(ship.BobPhase * 1.4) * 0.06;
            double targetLanZ = -ship.Pitch * 1.65 - accelNorm * 0.16;
            ship.LanternSwingX += (targetLanX - ship.LanternSwingX) * (1.0 - System.Math.Exp(-5.5 * h));
            ship.LanternSwingZ += (targetLanZ - ship.LanternSwingZ) * (1.0 - System.Math.Exp(-5.5 * h));
        }

        var finalFwd = GetShipForward(ship.Angle);
        var finalRight = GetShipRight(ship.Angle);
        ship.Vx = finalFwd.X * ship.Speed + finalRight.X * ship.LateralDrift;
        ship.Vz = finalFwd.Z * ship.Speed + finalRight.Z * ship.LateralDrift;
        ship.SpeedKnots = System.Math.Sqrt(ship.Vx * ship.Vx + ship.Vz * ship.Vz) * 1.45;
        ship.WakeIntensity = Math2D.Clamp(System.Math.Abs(ship.Speed) / config.MaxForwardSpeed, 0, 1);
        ship.HullStress = Math2D.Clamp(System.Math.Abs(ship.Roll) * 3.2 + System.Math.Abs(ship.Pitch) * 2.5 + ship.WakeIntensity * 0.45, 0, 1);
        ship.IsCollidingShore = anyCollided;

        if (events != null && ship.HullCreakCooldown <= 0 && ship.HullStress > 0.52)
        {
            ship.HullCreakCooldown = 3.2;
            events.Add(new GameEvent { Type = "ship_hull_creak", X = ship.X, Z = ship.Z, Value = ship.HullStress });
        }

        return (anyCollided, maxImpact, substeps);
    }
}
