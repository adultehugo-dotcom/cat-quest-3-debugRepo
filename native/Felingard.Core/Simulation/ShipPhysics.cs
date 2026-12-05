using Felingard.Core.Math;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public sealed record ShipHullConfig(
    double HalfLength = 2.55,
    double HalfWidth = 1.40,
    double BowTaper = 0.44,
    double SternTaper = 0.74,
    double SafetyMargin = 0.45);

public sealed record ShipPhysicsConfig
{
    public static readonly ShipPhysicsConfig Default = new();

    public double FixedSubstepSec { get; init; } = 1.0 / 120.0;
    public double MaxFrameDtSec { get; init; } = 0.05;
    public double MaxSubstepDisplacement { get; init; } = 0.30;

    public double MaxForwardSpeed { get; init; } = 13.5;
    public double MaxReverseSpeed { get; init; } = 4.2;
    public double ForwardAcceleration { get; init; } = 9.5;
    public double ReverseAcceleration { get; init; } = 5.0;
    public double BrakeDeceleration { get; init; } = 16.0;
    public double ReverseEngageDelaySec { get; init; } = 0.18;
    public double StopSpeedEpsilon { get; init; } = 0.06;

    public double LinearWaterDrag { get; init; } = 0.24;
    public double QuadraticWaterDrag { get; init; } = 0.034;
    public double CoastLinearDrag { get; init; } = 0.52;
    public double TurnSpeedDragFactor { get; init; } = 0.22;

    public double MaxTurnRateRad { get; init; } = 2.25;
    public double LowSpeedTurnFactor { get; init; } = 0.62;
    public double OptimalTurnSpeedRatio { get; init; } = 0.55;
    public double HighSpeedTurnFactor { get; init; } = 0.86;
    public double ReverseTurnFactor { get; init; } = 0.68;
    public double RudderResponseRate { get; init; } = 9.5;
    public double RudderCenteringRate { get; init; } = 11.0;
    public double AngularAccelRate { get; init; } = 8.5;
    public double AngularDampingRate { get; init; } = 9.0;

    public double MaxRollRad { get; init; } = 0.18;
    public double RollResponseRate { get; init; } = 6.5;
    public double MaxPitchRad { get; init; } = 0.09;
    public double PitchResponseRate { get; init; } = 5.5;
    public double BobAmplitude { get; init; } = 0.075;
    public double BobFrequencyRad { get; init; } = 2.15;
    public double SpeedBobSuppression { get; init; } = 0.35;

    public ShipHullConfig Hull { get; init; } = new();
    public double CollisionSpeedDamping { get; init; } = 0.78;
    public double CoastSlideFriction { get; init; } = 0.12;
    public double CollisionAngularBounce { get; init; } = 0.35;
    public int MaxCollisionResolveIterations { get; init; } = 4;
    public double OceanBoundaryLimit { get; init; } = 152.0;
    public double OceanBoundarySoftZone { get; init; } = 6.0;
}

public static class ShipPhysics
{
    public const double ShipDeckHeightY = 0.56;
    public const double ShipBoardingRadius = 8.4;
    public const double DisembarkMaxWaterDist = 5.5;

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

    public static WorldPoint3D GetHeroDeckAnchor(ShipState ship)
    {
        var xz = ShipLocalToWorld(ship.X, ship.Z, ship.Angle, 0.0, 0.55);
        return new WorldPoint3D(xz.X, ShorelineNavigation.WaterLevelY + ship.BobY + ShipDeckHeightY, xz.Z);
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

    private static double ComputeBobOffset(double bobPhase, double speedNorm, ShipPhysicsConfig config)
    {
        double waveAmp = config.BobAmplitude * (1.0 - config.SpeedBobSuppression * speedNorm);
        return System.Math.Sin(bobPhase) * waveAmp + System.Math.Sin(bobPhase * 1.67 + 0.8) * (waveAmp * 0.35);
    }

    public static void UpdateIdleBobbing(ShipState ship, double rawDt, ShipPhysicsConfig? cfg = null)
    {
        var config = cfg ?? ShipPhysicsConfig.Default;
        double dt = Math2D.Clamp(rawDt, 0.0, config.MaxFrameDtSec);
        if (dt <= 0) return;

        ship.BobPhase = (ship.BobPhase + config.BobFrequencyRad * dt) % Math2D.TwoPi;
        ship.BobY = ComputeBobOffset(ship.BobPhase, 0, config);

        double settle = 1.0 - System.Math.Exp(-config.RollResponseRate * dt);
        ship.Roll += (System.Math.Sin(ship.BobPhase * 0.73 + 1.1) * 0.025 - ship.Roll) * settle;
        ship.Pitch += (System.Math.Cos(ship.BobPhase * 0.91) * 0.015 - ship.Pitch) * settle;
        ship.Rudder += (0 - ship.Rudder) * (1.0 - System.Math.Exp(-config.RudderCenteringRate * dt));
        if (System.Math.Abs(ship.Rudder) < 1e-3) ship.Rudder = 0;

        ship.Speed = 0;
        ship.AngularVelocity = 0;
        ship.Vx = 0;
        ship.Vz = 0;
        ship.WakeIntensity = 0;
        ship.ReverseEngageTimer = 0;
        ship.IsCollidingShore = false;
    }

    public static (bool collided, double impactIntensity, int substeps) Step(
        ShipState ship, double throttleInput, double steerInput, double rawDt,
        ShorelineNavigation? shoreline = null, ShipPhysicsConfig? cfg = null)
    {
        var config = cfg ?? ShipPhysicsConfig.Default;
        double dt = Math2D.Clamp(rawDt, 0.0, config.MaxFrameDtSec);
        double throttle = Math2D.Clamp(throttleInput, -1.0, 1.0);
        double steer = Math2D.Clamp(steerInput, -1.0, 1.0);
        if (dt <= 0) return (false, 0, 0);

        double upperSpeed = System.Math.Abs(ship.Speed) + System.Math.Max(config.ForwardAcceleration, config.BrakeDeceleration) * dt;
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
                    double drag = config.LinearWaterDrag * absV + config.QuadraticWaterDrag * absV * absV + config.TurnSpeedDragFactor * absV * turnNorm * turnNorm;
                    ship.Speed = Math2D.Clamp(ship.Speed + (config.ForwardAcceleration * throttle - drag) * h, 0, config.MaxForwardSpeed);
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

            var fwd = GetShipForward(ship.Angle);
            double nextX = ship.X + fwd.X * ship.Speed * h;
            double nextZ = ship.Z + fwd.Z * ship.Speed * h;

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
                    anyCollided = true;
                    if (res.ImpactIntensity > maxImpact) maxImpact = res.ImpactIntensity;
                }
            }
            else
            {
                ship.X = nextX;
                ship.Z = nextZ;
            }

            double speedNorm = Math2D.Clamp(System.Math.Abs(ship.Speed) / config.MaxForwardSpeed, 0, 1);
            ship.BobPhase = (ship.BobPhase + config.BobFrequencyRad * h) % Math2D.TwoPi;
            ship.BobY = ComputeBobOffset(ship.BobPhase, speedNorm, config);

            double turnRatio = Math2D.Clamp(ship.AngularVelocity / config.MaxTurnRateRad, -1, 1);
            double targetRoll = -turnRatio * config.MaxRollRad * (0.45 + 0.55 * speedNorm) + System.Math.Sin(ship.BobPhase * 0.73 + 1.1) * 0.025;
            ship.Roll += (targetRoll - ship.Roll) * (1.0 - System.Math.Exp(-config.RollResponseRate * h));

            double accelNorm = Math2D.Clamp(((ship.Speed - prevSpeed) / System.Math.Max(h, 1e-5)) / config.ForwardAcceleration, -1, 1);
            double cruiseBow = ship.Speed > 0 ? speedNorm * (config.MaxPitchRad * 0.34) : 0;
            double targetPitch = Math2D.Clamp(accelNorm * config.MaxPitchRad * 0.72 + cruiseBow, -config.MaxPitchRad, config.MaxPitchRad)
                + System.Math.Cos(ship.BobPhase * 0.91) * 0.015;
            ship.Pitch += (targetPitch - ship.Pitch) * (1.0 - System.Math.Exp(-config.PitchResponseRate * h));
        }

        var finalFwd = GetShipForward(ship.Angle);
        ship.Vx = finalFwd.X * ship.Speed;
        ship.Vz = finalFwd.Z * ship.Speed;
        ship.WakeIntensity = Math2D.Clamp(System.Math.Abs(ship.Speed) / config.MaxForwardSpeed, 0, 1);
        ship.IsCollidingShore = anyCollided;
        return (anyCollided, maxImpact, substeps);
    }
}
