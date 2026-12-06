using Felingard.Core.Data;
using Felingard.Core.Math;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public static class EnemyAISystem
{
    private static int _nextTelegraphId = 1;

    public static void StepEnemies(
        GameState state, GameDatabase db, ShorelineNavigation shoreline,
        double dt, List<GameEvent> events, Random rng)
    {
        var p = state.Player;
        var safeZone = db.Overworld.VillageSafeZone;

        // Tick telegraphs first
        for (int i = state.Telegraphs.Count - 1; i >= 0; i--)
        {
            var t = state.Telegraphs[i];
            t.Elapsed += dt;
            if (t.Elapsed >= t.Duration && !t.Resolved)
            {
                t.Resolved = true;
                if (!state.Ship.IsSailing && Math2D.IsTargetInTelegraph(t, p.X, p.Z, GameConstants.PlayerRadius))
                    CombatSystem.DamagePlayer(state, t.Damage, t.X, t.Z, t.StatusProc, events, rng);

                events.Add(new GameEvent
                {
                    Type = "telegraph_impact",
                    X = t.X,
                    Z = t.Z,
                    Angle = t.Angle,
                    Radius = t.Radius,
                    Color = t.Color,
                    EnemyTypeId = t.OwnerTypeId,
                    SfxId = ResolveMonsterAttackSfx(t.OwnerTypeId, t.Element, t.Shape),
                });
                state.Telegraphs.RemoveAt(i);
            }
        }

        // Update each enemy FSM
        foreach (var e in state.Enemies)
        {
            if (e.HitFlashTimer > 0) e.HitFlashTimer = System.Math.Max(0, e.HitFlashTimer - dt);
            if (e.SlowTimer > 0) e.SlowTimer = System.Math.Max(0, e.SlowTimer - dt);
            if (e.AttackCooldown > 0) e.AttackCooldown = System.Math.Max(0, e.AttackCooldown - dt);

            if (e.State == "dead")
            {
                e.DeathTimer += dt;
                if (state.ZoneId == "overworld" && !e.IsBoss && double.IsFinite(e.RespawnTimer))
                {
                    e.RespawnTimer -= dt;
                    if (e.RespawnTimer <= 0 && Math2D.Dist(e.HomeX, e.HomeZ, p.X, p.Z) > 14.0)
                    {
                        e.X = e.HomeX;
                        e.Z = e.HomeZ;
                        e.Hp = e.MaxHp;
                        e.Stagger = 0;
                        e.State = "idle";
                        e.Aggroed = false;
                        e.Phase = 1;
                    }
                }
                continue;
            }

            if (!db.Enemies.TryGetValue(e.TypeId, out var def)) continue;

            // Tick status effects on enemy
            int hpRef = e.Hp;
            int dotDmg = StatusEffects.TickList(e.ActiveStatuses, ref hpRef, e.X, e.Z, e.Vx, e.Vz, dt, events, e.Id, e.TypeId);
            if (dotDmg > 0)
            {
                e.Hp = hpRef;
                if (e.Hp <= 0)
                {
                    CombatSystem.HandleEnemyDeath(state, db, e, events, rng);
                    continue;
                }
            }

            // Boss phase 2 transition
            if (def.HasPhaseTwo && e.Phase == 1 && e.Hp <= e.MaxHp * (def.PhaseTwoThreshold ?? 0.5))
            {
                e.Phase = 2;
                events.Add(new GameEvent
                {
                    Type = "boss_phase_two",
                    X = e.X,
                    Z = e.Z,
                    EnemyId = e.Id,
                    EnemyTypeId = e.TypeId,
                    Text = def.PhaseTwoDialogue ?? $"{e.Name} entre en Phase 2 !",
                    SfxId = "boss_dragon_roar",
                });
            }

            // Stagger decay
            if (e.StaggerDecayDelay > 0) e.StaggerDecayDelay -= dt;
            else if (e.Stagger > 0 && e.State != "staggered")
                e.Stagger = System.Math.Max(0, e.Stagger - 12.0 * dt);

            // Apply knockback velocity decay
            if (e.KnockbackVx * e.KnockbackVx + e.KnockbackVz * e.KnockbackVz > 0.01)
            {
                e.X += e.KnockbackVx * dt;
                e.Z += e.KnockbackVz * dt;
                double decay = System.Math.Exp(-10.0 * dt);
                e.KnockbackVx *= decay;
                e.KnockbackVz *= decay;
            }

            if (e.State == "staggered")
            {
                e.StaggeredTimer -= dt;
                if (e.StaggeredTimer <= 0) e.State = "chase";
                continue;
            }

            if (e.State == "windup")
            {
                e.StateTimer -= dt;
                if (e.StateTimer <= 0)
                {
                    // Execute lunge or projectile on windup completion
                    var pat = def.Patterns.FirstOrDefault(pt => pt.Id == e.ActivePatternId);
                    if (pat != null)
                    {
                        if (pat.LungeOnImpact)
                        {
                            e.KnockbackVx += System.Math.Cos(e.ActiveLungeAngle) * 10.5;
                            e.KnockbackVz += System.Math.Sin(e.ActiveLungeAngle) * 10.5;
                        }
                        if (pat.SkillBehavior is "projectile" or "boomerang_bone" or "goblin_dagger_throw" or "cheese_wheel" or "homing_orb" or "spectral_scythe"
                            || pat.ProjectileCount > 0 || pat.ProjectileSpeed > 0)
                        {
                            int count = System.Math.Max(1, pat.ProjectileCount ?? 1);
                            double spd = pat.ProjectileSpeed ?? 11.5;
                            double baseAng = Math2D.AngleBetween(e.X, e.Z, p.X, p.Z);
                            int projDmg = System.Math.Max(1, (int)System.Math.Round(def.Atk * pat.DamageMultiplier));
                            for (int k = 0; k < count; k++)
                            {
                                double spread = count > 1 ? ((k / (double)(count - 1)) - 0.5) * 0.45 : 0;
                                double a = baseAng + spread;
                                state.EnemyProjectiles.Add(new EnemyProjectile
                                {
                                    Id = $"eproj_{_nextTelegraphId++}",
                                    OwnerId = e.Id,
                                    OwnerTypeId = e.TypeId,
                                    Kind = pat.SkillBehavior ?? "dagger",
                                    X = e.X,
                                    Z = e.Z,
                                    Vx = System.Math.Cos(a) * spd,
                                    Vz = System.Math.Sin(a) * spd,
                                    Speed = spd,
                                    MaxRange = pat.ProjectileRange ?? 14.0,
                                    Damage = projDmg,
                                    Color = pat.Color ?? def.AccentColor,
                                    StatusProc = pat.StatusProc,
                                });
                            }
                        }
                        if (pat.HazardDurationSec > 0)
                        {
                            state.HazardZones.Add(new HazardZone
                            {
                                Id = $"hz_{_nextTelegraphId++}",
                                X = p.X,
                                Z = p.Z,
                                Radius = pat.HazardRadius ?? 2.2,
                                Duration = pat.HazardDurationSec.Value,
                                DamagePerTick = System.Math.Max(3, (int)System.Math.Round((pat.HazardDamagePerSec ?? 8) * 0.6)),
                                Color = pat.Color ?? "#4ade80",
                                StatusProc = pat.StatusProc,
                            });
                        }
                    }

                    e.State = "recover";
                    e.StateTimer = pat?.RecoverDuration ?? 0.55;
                }
                continue;
            }

            if (e.State == "recover")
            {
                e.StateTimer -= dt;
                if (e.StateTimer <= 0) e.State = "chase";
                continue;
            }

            double distToPlayer = Math2D.Dist(e.X, e.Z, p.X, p.Z);
            double distToHome = Math2D.Dist(e.X, e.Z, e.HomeX, e.HomeZ);
            bool playerInSafe = state.ZoneId == "overworld" && state.IslandId == "felingard"
                && p.X >= safeZone.MinX && p.X <= safeZone.MaxX && p.Z >= safeZone.MinZ && p.Z <= safeZone.MaxZ;

            if (state.Ship.IsSailing || playerInSafe)
                e.Aggroed = false;
            else if (!e.Aggroed && distToPlayer <= def.AggroRange)
                e.Aggroed = true;
            else if (e.Aggroed && !e.IsBoss && distToHome > def.LeashRange && distToPlayer > def.AggroRange * 1.1)
                e.Aggroed = false;

            double speedMult = (e.Phase >= 2 ? (def.PhaseTwoSpeedMult ?? 1.25) : 1.0)
                * (1.0 - StatusEffects.GetChillSlowFactor(e.ActiveStatuses))
                * (e.SlowTimer > 0 ? 0.65 : 1.0);
            double moveSpeed = def.Speed * speedMult;

            if (!e.Aggroed)
            {
                e.State = e.TypeId == "mimic" ? "disguised" : "idle";
                if (distToHome > 0.6)
                {
                    var dir = Math2D.Normalize(e.HomeX - e.X, e.HomeZ - e.Z);
                    e.Vx = dir.X * moveSpeed * 0.6;
                    e.Vz = dir.Z * moveSpeed * 0.6;
                    e.X += e.Vx * dt;
                    e.Z += e.Vz * dt;
                    e.FacingAngle = System.Math.Atan2(dir.Z, dir.X);
                    if (System.Math.Abs(dir.X) > 0.1) e.FacingX = dir.X >= 0 ? 1 : -1;
                }
                else { e.Vx = 0; e.Vz = 0; }
                continue;
            }

            // Try starting an attack pattern
            if (e.AttackCooldown <= 0 && def.Patterns.Count > 0)
            {
                EnemyAttackPatternDef? chosen = null;
                for (int k = 0; k < def.Patterns.Count; k++)
                {
                    var cand = def.Patterns[(e.AttackPatternIndex + k) % def.Patterns.Count];
                    if ((cand.PhaseMin ?? 1) > e.Phase) continue;
                    if (distToPlayer <= cand.TriggerRange && distToPlayer >= (cand.MinRange ?? 0))
                    {
                        chosen = cand;
                        e.AttackPatternIndex = (e.AttackPatternIndex + k + 1) % def.Patterns.Count;
                        break;
                    }
                }

                if (chosen != null)
                {
                    StartAttackTelegraph(state, e, def, chosen, p, events, rng);
                    continue;
                }
            }

            // Chase player
            e.State = "chase";
            if (distToPlayer > e.Radius + GameConstants.PlayerRadius + 0.35)
            {
                var dir = Math2D.Normalize(p.X - e.X, p.Z - e.Z);
                e.Vx = dir.X * moveSpeed;
                e.Vz = dir.Z * moveSpeed;
                e.X += e.Vx * dt;
                e.Z += e.Vz * dt;
                e.FacingAngle = System.Math.Atan2(dir.Z, dir.X);
                if (System.Math.Abs(dir.X) > 0.1) e.FacingX = dir.X >= 0 ? 1 : -1;
            }
            else
            {
                e.Vx = 0;
                e.Vz = 0;
            }
        }

        // Linear-pass inter-enemy separation + boundary clamp (zero O(n^2) jitter)
        int n = state.Enemies.Count;
        for (int i = 0; i < n; i++)
        {
            var a = state.Enemies[i];
            if (a.State == "dead") continue;

            for (int j = i + 1; j < n; j++)
            {
                var b = state.Enemies[j];
                if (b.State == "dead") continue;
                var sep = Math2D.ResolveCircleCircle(a.X, a.Z, a.Radius, b.X, b.Z, b.Radius);
                if (sep.X != 0 || sep.Z != 0)
                {
                    a.X += sep.X * 0.5;
                    a.Z += sep.Z * 0.5;
                    b.X -= sep.X * 0.5;
                    b.Z -= sep.Z * 0.5;
                }
            }

            if (state.ZoneId == "overworld")
            {
                var clamped = shoreline.ClampToIsland(state.IslandId, a.X, a.Z, ShorelineNavigation.IslandWalkableMargin + a.Radius);
                a.X = clamped.X;
                a.Z = clamped.Z;
                if (state.IslandId == "felingard"
                    && a.X > safeZone.MinX - a.Radius && a.X < safeZone.MaxX + a.Radius
                    && a.Z > safeZone.MinZ - a.Radius && a.Z < safeZone.MaxZ + a.Radius)
                {
                    var pushed = Math2D.ResolveCircleAABB(a.X, a.Z, a.Radius, safeZone.MinX, safeZone.MaxX, safeZone.MinZ, safeZone.MaxZ);
                    a.X = pushed.X;
                    a.Z = pushed.Z;
                }
            }
            else if (db.DungeonsFile.Dungeons.TryGetValue(state.ZoneId, out var dDef))
            {
                foreach (var w in dDef.Walls)
                {
                    var pushed = Math2D.ResolveCircleAABB(a.X, a.Z, a.Radius, w.MinX, w.MaxX, w.MinZ, w.MaxZ);
                    a.X = pushed.X;
                    a.Z = pushed.Z;
                }
            }
        }
    }

    private static void StartAttackTelegraph(
        GameState state, EnemyInstance e, EnemyDef def, EnemyAttackPatternDef pat, PlayerState p, List<GameEvent> events, Random rng)
    {
        double angle = Math2D.AngleBetween(e.X, e.Z, p.X, p.Z);
        double windup = e.Phase >= 2 ? pat.WindupDuration * 0.85 : pat.WindupDuration;
        int dmg = System.Math.Max(1, (int)System.Math.Round(def.Atk * pat.DamageMultiplier * StatusEffects.GetOutgoingDamageMultiplier(e.ActiveStatuses)));

        e.State = "windup";
        e.StateTimer = windup;
        e.AttackCooldown = pat.Cooldown;
        e.ActivePatternId = pat.Id;
        e.ActiveLungeAngle = angle;
        e.FacingAngle = angle;
        e.FacingX = System.Math.Cos(angle) >= 0 ? 1 : -1;

        events.Add(new GameEvent
        {
            Type = "enemy_telegraph",
            X = e.X,
            Z = e.Z,
            EnemyId = e.Id,
            EnemyTypeId = e.TypeId,
            SfxId = ResolveMonsterTelegraphSfx(e.TypeId),
        });

        // Handle sequential directional wave attacks (e.g. Frost Golem golem_ice_spikes & Frost Colossus colossus_spike_wave)
        int seqCount = pat.SequentialCount ?? 0;
        if (seqCount > 1 || pat.SkillBehavior == "ice_spikes_wave")
        {
            int steps = System.Math.Max(3, seqCount);
            double stepDist = pat.SequentialStepDist ?? 2.35;
            double stepDelay = pat.SequentialStepDelay ?? 0.18;
            double cosA = System.Math.Cos(angle);
            double sinA = System.Math.Sin(angle);

            for (int s = 1; s <= steps; s++)
            {
                double dist = s * stepDist;
                double tx = e.X + cosA * dist;
                double tz = e.Z + sinA * dist;
                state.Telegraphs.Add(new TelegraphZone
                {
                    Id = $"tel_{_nextTelegraphId++}",
                    OwnerId = e.Id,
                    OwnerTypeId = e.TypeId,
                    PatternId = pat.Id,
                    Shape = pat.Shape,
                    X = tx,
                    Z = tz,
                    Angle = angle,
                    Radius = pat.Radius,
                    InnerRadius = pat.InnerRadius ?? 0,
                    Width = pat.Width ?? 2.0,
                    ArcAngle = pat.ArcAngle ?? (System.Math.PI * 0.55),
                    Duration = windup + (s - 1) * stepDelay,
                    Damage = dmg,
                    Color = pat.Color ?? "#38bdf8",
                    Element = pat.Element ?? "frost",
                    StatusProc = pat.StatusProc,
                });
            }
            return;
        }

        int count = e.Phase >= 2 && pat.MultiCountPhase2.HasValue
            ? pat.MultiCountPhase2.Value
            : System.Math.Max(1, pat.MultiCount ?? 1);

        for (int i = 0; i < count; i++)
        {
            double tx = pat.TargetAtPlayer ? p.X : e.X;
            double tz = pat.TargetAtPlayer ? p.Z : e.Z;

            // Project close-range heavy slams forward toward the player so the golem's fist/hammer lands on the target in front of it
            if (!pat.TargetAtPlayer && pat.Shape == "circle" && (pat.Id is "seismic_slam" or "colossus_glacier_slam"))
            {
                double distToPlayer = Math2D.Dist(e.X, e.Z, p.X, p.Z);
                double forwardOffset = System.Math.Min(distToPlayer * 0.65, 1.45);
                tx += System.Math.Cos(angle) * forwardOffset;
                tz += System.Math.Sin(angle) * forwardOffset;
            }

            if (i > 0 && pat.SpreadRadius.HasValue)
            {
                double a = rng.NextDouble() * Math2D.TwoPi;
                double r = (0.45 + rng.NextDouble() * 0.55) * pat.SpreadRadius.Value;
                tx += System.Math.Cos(a) * r;
                tz += System.Math.Sin(a) * r;
            }

            state.Telegraphs.Add(new TelegraphZone
            {
                Id = $"tel_{_nextTelegraphId++}",
                OwnerId = e.Id,
                OwnerTypeId = e.TypeId,
                PatternId = pat.Id,
                Shape = pat.Shape,
                X = tx,
                Z = tz,
                Angle = angle,
                Radius = pat.Radius,
                InnerRadius = pat.InnerRadius ?? 0,
                Width = pat.Width ?? 2.0,
                ArcAngle = pat.ArcAngle ?? (System.Math.PI * 0.55),
                Duration = windup,
                Damage = dmg,
                Color = pat.Color ?? "#ff3b30",
                Element = pat.Element ?? "physical",
                StatusProc = pat.StatusProc,
            });
        }
    }

    private static string ResolveMonsterTelegraphSfx(string? typeId) => typeId switch
    {
        "boss_dragon_claw" => "boss_dragon_telegraph",
        "boss_rat_king" => "boss_rat_telegraph",
        "slime_yarn" or "swamp_toad" or "boss_swamp_hydra" => "monster_slime_telegraph",
        "mouse_goblin" or "mimic" => "monster_goblin_telegraph",
        "thorn_wolf" or "dune_viper" or "boss_sand_sphinx" or "boss_corsair_captain" => "monster_wolf_telegraph",
        "fishbone_skeleton" or "lava_knight" => "monster_skeleton_telegraph",
        _ => "monster_golem_telegraph",
    };

    private static string ResolveMonsterAttackSfx(string? typeId, string? element, string? shape)
    {
        if (typeId == "boss_dragon_claw")
            return element == "fire" || shape == "cone" ? "boss_dragon_flame" : "boss_dragon_slam";
        return typeId switch
        {
            "boss_rat_king" => "boss_rat_attack",
            "slime_yarn" or "swamp_toad" or "boss_swamp_hydra" => "monster_slime_attack",
            "mouse_goblin" or "mimic" => "monster_goblin_attack",
            "thorn_wolf" or "dune_viper" or "boss_sand_sphinx" or "boss_corsair_captain" => "monster_wolf_attack",
            "fishbone_skeleton" or "lava_knight" => "monster_skeleton_attack",
            "frost_golem" or "boss_frost_colossus" or "corsair_crab" or "obsidian_spider" => "monster_golem_attack",
            _ => "impact_stone_ice",
        };
    }
}
