using Felingard.Core.Data;
using Felingard.Core.Math;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public static class CombatSystem
{
    private static int _nextId = 1;
    private static string NextId(string prefix) => $"{prefix}_{_nextId++}";

    public static void PerformAttack(GameState state, GameDatabase db, List<GameEvent> events, Random rng)
    {
        var p = state.Player;
        if (p.AttackCooldown > 0 || p.DodgeTimer > 0 || state.Ship.IsSailing) return;

        string weaponId = p.Equipped.GetValueOrDefault("weapon", "sword_wood");
        var profile = db.GetWeaponProfile(weaponId);

        if (p.ComboResetTimer <= 0) p.ComboStep = 0;
        int stepIdx = p.ComboStep % System.Math.Max(1, profile.ComboMultipliers.Count);
        double comboMult = profile.ComboMultipliers.Count > 0 ? profile.ComboMultipliers[stepIdx] : 1.0;

        p.ComboStep = (p.ComboStep + 1) % 3;
        p.ComboResetTimer = 0.78;
        p.AttackCooldown = System.Math.Max(0.14, profile.AttackCooldown);
        p.AttackAnimTimer = System.Math.Max(0.18, profile.AttackCooldown * 0.95);
        p.LastMeleeAngle = p.AimAngle;
        p.LastMeleeWeaponId = weaponId;

        double perfectMult = p.PerfectDodgeBuffTimer > 0 ? 1.35 : 1.0;
        if (p.PerfectDodgeBuffTimer > 0) p.PerfectDodgeBuffTimer = 0;

        double curseMult = StatusEffects.GetOutgoingDamageMultiplier(p.ActiveStatuses);
        bool isCrit = rng.NextDouble() < p.Stats.CritChance;
        double critMult = isCrit ? 1.55 : 1.0;
        int baseDmg = System.Math.Max(1, (int)System.Math.Round(p.Stats.Atk * comboMult * perfectMult * curseMult * critMult));

        string swingSfx = ResolveWeaponSwingSfx(profile);

        if (profile.WeaponFamily == "bow_crossbow" || profile.AttackShape == "projectile")
        {
            double speed = profile.ProjectileSpeed ?? 19.0;
            state.PlayerProjectiles.Add(new PlayerProjectile
            {
                Id = NextId("pproj"),
                WeaponId = weaponId,
                X = p.X + System.Math.Cos(p.AimAngle) * 0.65,
                Z = p.Z + System.Math.Sin(p.AimAngle) * 0.65,
                Vx = System.Math.Cos(p.AimAngle) * speed,
                Vz = System.Math.Sin(p.AimAngle) * speed,
                Speed = speed,
                Radius = 0.45,
                MaxRange = System.Math.Max(9.0, profile.Range),
                Damage = baseDmg,
                IsCrit = isCrit,
                Knockback = profile.Knockback,
                StaggerPower = profile.StaggerPower,
                MpGain = 6,
                StatusProc = profile.StatusProc,
                Color = profile.SlashColor,
            });
            events.Add(new GameEvent
            {
                Type = "player_attack",
                X = p.X,
                Z = p.Z,
                Angle = p.AimAngle,
                Radius = profile.Range,
                ComboStep = stepIdx + 1,
                Color = profile.SlashColor,
                SfxId = swingSfx,
            });
            return;
        }

        // Melee lunge step
        double lunge = stepIdx == 2 ? 0.55 : 0.25;
        p.Vx += System.Math.Cos(p.AimAngle) * lunge * 4.5;
        p.Vz += System.Math.Sin(p.AimAngle) * lunge * 4.5;

        double arcRad = profile.ArcAngleDeg * System.Math.PI / 180.0;
        if (stepIdx == 2) arcRad = System.Math.Min(Math2D.TwoPi, arcRad * 1.25);
        double reach = profile.Range + (stepIdx == 2 ? 0.35 : 0.0);

        events.Add(new GameEvent
        {
            Type = "player_attack",
            X = p.X,
            Z = p.Z,
            Angle = p.AimAngle,
            Radius = reach,
            ComboStep = stepIdx + 1,
            Color = profile.SlashColor,
            SfxId = swingSfx,
        });

        int hits = 0;
        foreach (var enemy in state.Enemies)
        {
            if (enemy.State == "dead" || enemy.Hp <= 0) continue;
            bool inHit = profile.AttackShape is "thrust" or "thrust_line"
                ? Math2D.IsPointInLine(enemy.X, enemy.Z, p.X, p.Z, p.AimAngle, reach, 1.45, enemy.Radius)
                : Math2D.IsPointInCone(enemy.X, enemy.Z, p.X, p.Z, p.AimAngle, reach, arcRad, enemy.Radius);

            if (!inHit) continue;
            hits++;

            double angle = Math2D.AngleBetween(p.X, p.Z, enemy.X, enemy.Z);
            ApplyDamageToEnemy(state, db, enemy, baseDmg, isCrit, profile.Knockback, angle, profile.StaggerPower, profile.StatusProc, events, rng);
        }

        if (hits > 0)
        {
            p.Mp = System.Math.Min(p.MaxMp, p.Mp + System.Math.Min(18, hits * 7));
            state.HitstopTimer = System.Math.Max(state.HitstopTimer, isCrit ? profile.HitstopSec * 1.35 : profile.HitstopSec);
        }
    }

    private static string ResolveWeaponSwingSfx(WeaponCombatProfileDef profile)
    {
        if (profile.WeaponFamily == "bow_crossbow") return "weapon_bow_release";
        if (profile.WeaponFamily == "staff") return "weapon_staff_cast";
        if (profile.WeaponFamily == "dagger_claws") return "weapon_swing_dagger";
        if (profile.WeaponFamily == "spear") return "weapon_swing_spear";
        return profile.MaterialSound switch
        {
            "wood" => "weapon_swing_wood",
            "iron_heavy" => "weapon_swing_iron_heavy",
            "bone" => "weapon_swing_bone",
            "arcane" => "weapon_swing_arcane",
            "draconic" => "weapon_swing_draconic",
            "flame" => "weapon_swing_flame",
            "frost" => "weapon_swing_frost",
            _ => "weapon_swing_steel",
        };
    }

    public static void PerformDodge(GameState state, List<GameEvent> events)
    {
        var p = state.Player;
        if (p.DodgeCooldown > 0 || p.DodgeTimer > 0 || state.Ship.IsSailing) return;

        double dirX = p.Vx;
        double dirZ = p.Vz;
        if (dirX * dirX + dirZ * dirZ < 0.05)
        {
            dirX = System.Math.Cos(p.AimAngle);
            dirZ = System.Math.Sin(p.AimAngle);
        }
        var norm = Math2D.Normalize(dirX, dirZ);
        p.DodgeDirX = norm.X;
        p.DodgeDirZ = norm.Z;
        p.DodgeTimer = GameConstants.DodgeDuration;
        p.InvulnTimer = System.Math.Max(p.InvulnTimer, GameConstants.DodgeInvulnDuration);
        p.DodgeCooldown = GameConstants.DodgeCooldown;

        StatusEffects.ReduceBurnOnDodge(p, events);

        // Perfect dodge check against active telegraphs close to detonation
        foreach (var t in state.Telegraphs)
        {
            if (t.Resolved || t.PerfectDodged) continue;
            double progress = t.Duration > 0 ? t.Elapsed / t.Duration : 1.0;
            if (progress >= 0.55 && Math2D.IsTargetInTelegraph(t, p.X, p.Z, GameConstants.PlayerRadius))
            {
                t.PerfectDodged = true;
                p.PerfectDodgeBuffTimer = 3.5;
                p.Mp = System.Math.Min(p.MaxMp, p.Mp + 15);
                events.Add(new GameEvent
                {
                    Type = "perfect_dodge",
                    X = p.X,
                    Z = p.Z,
                    Text = "ESQUIVE PARFAITE ! +35% ATQ",
                    SfxId = "perfect_dodge",
                });
                break;
            }
        }

        events.Add(new GameEvent
        {
            Type = "player_dodge",
            X = p.X,
            Z = p.Z,
            Angle = System.Math.Atan2(norm.Z, norm.X),
            SfxId = "dodge_roll",
        });
    }

    public static bool CastSpell(GameState state, GameDatabase db, string spellId, List<GameEvent> events, Random rng, Vec2? aimWorldPos = null)
    {
        var p = state.Player;
        if (state.Ship.IsSailing || !db.Spells.TryGetValue(spellId, out var def)) return false;

        double cd = p.SpellCooldowns.GetValueOrDefault(spellId, 0);
        if (cd > 0 || p.Mp < def.MpCost) return false;

        int lv = System.Math.Max(1, p.SpellLevels.GetValueOrDefault(spellId, 1));
        p.Mp -= def.MpCost;
        p.SpellCooldowns[spellId] = def.Cooldown;
        p.SpellCastAnimTimer = 0.44;
        p.LastSpellCastId = spellId;

        double power = db.GetSpellPower(spellId, lv, p.Stats.Mag) * StatusEffects.GetOutgoingDamageMultiplier(p.ActiveStatuses);
        bool isCrit = rng.NextDouble() < p.Stats.CritChance;
        int dmg = System.Math.Max(1, (int)System.Math.Round(power * (isCrit ? 1.5 : 1.0)));

        var effect = new ActiveSpellEffect
        {
            Id = NextId("vfx"),
            SpellId = spellId,
            X = p.X,
            Z = p.Z,
            Angle = p.AimAngle,
            Radius = def.Radius,
            Width = def.Width ?? 2.0,
            Duration = 0.65,
        };

        switch (spellId)
        {
            case "flamepurr":
                foreach (var e in state.Enemies)
                {
                    if (e.State == "dead" || e.Hp <= 0) continue;
                    if (!Math2D.IsPointInCircle(e.X, e.Z, p.X, p.Z, def.Radius, e.Radius)) continue;
                    double ang = Math2D.AngleBetween(p.X, p.Z, e.X, e.Z);
                    ApplyDamageToEnemy(state, db, e, dmg, isCrit, 5.5, ang, 22,
                        new WeaponStatusProc { StatusId = "burn", Chance = 0.85, DurationSec = 3.5, Potency = 5 + lv * 2 }, events, rng);
                }
                break;

            case "lightnyan":
                foreach (var e in state.Enemies)
                {
                    if (e.State == "dead" || e.Hp <= 0) continue;
                    if (!Math2D.IsPointInLine(e.X, e.Z, p.X, p.Z, p.AimAngle, def.Radius, def.Width ?? 2.2, e.Radius)) continue;
                    ApplyDamageToEnemy(state, db, e, dmg, isCrit, 3.8, p.AimAngle, 26,
                        new WeaponStatusProc { StatusId = "shock", Chance = 0.9, DurationSec = 4.0 }, events, rng);
                }
                break;

            case "freezepaw":
                foreach (var e in state.Enemies)
                {
                    if (e.State == "dead" || e.Hp <= 0) continue;
                    if (!Math2D.IsPointInCircle(e.X, e.Z, p.X, p.Z, def.Radius, e.Radius)) continue;
                    e.SlowTimer = System.Math.Max(e.SlowTimer, def.SlowDuration ?? 3.5);
                    double ang = Math2D.AngleBetween(p.X, p.Z, e.X, e.Z);
                    ApplyDamageToEnemy(state, db, e, dmg, isCrit, 3.0, ang, 20,
                        new WeaponStatusProc { StatusId = "chill", Chance = 1.0, DurationSec = def.SlowDuration ?? 3.5, Potency = def.SlowFactor ?? 0.4 }, events, rng);
                }
                break;

            case "healing_paw":
            {
                int healAmt = System.Math.Max(15, (int)System.Math.Round(p.MaxHp * (def.InstantHealPct ?? 0.25) + power * 0.45));
                p.Hp = System.Math.Min(p.MaxHp, p.Hp + healAmt);
                p.RegenTimer = def.RegenDuration ?? 3.0;
                p.RegenTickAccum = 0;
                StatusEffects.PurgeAll(p, events);
                events.Add(new GameEvent { Type = "player_heal", X = p.X, Z = p.Z, Value = healAmt, Text = $"+{healAmt} PV", Color = "#5ce67a" });
                break;
            }

            case "aegis_purr":
            {
                double shieldVal = System.Math.Round(p.MaxHp * (def.ShieldHpPct ?? 0.35) + power * 0.65);
                p.ShieldHp = shieldVal;
                p.ShieldMaxHp = shieldVal;
                p.ShieldTimer = def.ShieldDuration ?? 5.5;
                events.Add(new GameEvent { Type = "toast", X = p.X, Z = p.Z, Text = $"Égide active ({(int)shieldVal} PV) !", Color = "#ffd166" });
                break;
            }

            case "pounce_dash":
            {
                double dist = def.CastRange ?? def.Radius;
                double endX = p.X + System.Math.Cos(p.AimAngle) * dist;
                double endZ = p.Z + System.Math.Sin(p.AimAngle) * dist;
                effect.TargetX = endX;
                effect.TargetZ = endZ;
                p.InvulnTimer = System.Math.Max(p.InvulnTimer, def.DashIframes ?? 0.42);
                foreach (var e in state.Enemies)
                {
                    if (e.State == "dead" || e.Hp <= 0) continue;
                    if (Math2D.IsPointInLine(e.X, e.Z, p.X, p.Z, p.AimAngle, dist + 1.2, 2.2, e.Radius))
                    {
                        ApplyDamageToEnemy(state, db, e, dmg, isCrit, 6.2, p.AimAngle, 32,
                            new WeaponStatusProc { StatusId = "bleed", Chance = 0.75, DurationSec = 4.0, Potency = 5 + lv }, events, rng);
                    }
                }
                p.X = endX;
                p.Z = endZ;
                break;
            }

            case "meteor_paw":
            {
                double maxRange = def.CastRange ?? 12.0;
                double tx, tz;
                if (aimWorldPos.HasValue)
                {
                    double dx = aimWorldPos.Value.X - p.X;
                    double dz = aimWorldPos.Value.Z - p.Z;
                    double dist = Math2D.Length(dx, dz);
                    if (dist > maxRange && dist > 1e-4)
                    {
                        tx = p.X + (dx / dist) * maxRange;
                        tz = p.Z + (dz / dist) * maxRange;
                    }
                    else
                    {
                        tx = aimWorldPos.Value.X;
                        tz = aimWorldPos.Value.Z;
                    }
                }
                else
                {
                    double fallbackDist = System.Math.Min(maxRange, 6.2);
                    tx = p.X + System.Math.Cos(p.AimAngle) * fallbackDist;
                    tz = p.Z + System.Math.Sin(p.AimAngle) * fallbackDist;
                }

                effect.X = tx;
                effect.Z = tz;
                effect.TargetX = tx;
                effect.TargetZ = tz;
                effect.Radius = def.Radius;
                effect.Duration = 2.55;
                effect.TotalWaves = 6;
                effect.WavesRemaining = 6;
                effect.WaveInterval = 0.36;
                effect.NextWaveTimer = 0.24;
                effect.WaveDamage = System.Math.Max(1, (int)System.Math.Round(dmg * 0.42));
                effect.IsCrit = isCrit;
                effect.SpellLevel = lv;
                break;
            }
        }

        state.ActiveSpellEffects.Add(effect);
        events.Add(new GameEvent
        {
            Type = "spell_cast",
            X = effect.X,
            Z = effect.Z,
            Angle = effect.Angle,
            Radius = effect.Radius,
            SpellId = spellId,
            Color = def.Color,
            SfxId = $"combat_spell_{spellId}",
        });
        return true;
    }

    public static void ApplyDamageToEnemy(
        GameState state, GameDatabase db, EnemyInstance enemy, int rawDamage, bool isCrit,
        double knockback, double hitAngle, double staggerPower, WeaponStatusProc? proc,
        List<GameEvent> events, Random rng)
    {
        if (enemy.State == "dead" || enemy.Hp <= 0) return;

        double incomingMult = StatusEffects.GetIncomingDamageMultiplier(enemy.ActiveStatuses);
        if (enemy.State == "staggered") incomingMult *= 1.35;
        int dmg = System.Math.Max(1, (int)System.Math.Round(rawDamage * incomingMult));

        enemy.Hp = System.Math.Max(0, enemy.Hp - dmg);
        enemy.HitFlashTimer = 0.14;
        enemy.Aggroed = true;
        if (enemy.State == "disguised") enemy.State = "chase";

        double kbResist = enemy.IsBoss ? 0.25 : 1.0;
        enemy.KnockbackVx += System.Math.Cos(hitAngle) * knockback * kbResist;
        enemy.KnockbackVz += System.Math.Sin(hitAngle) * knockback * kbResist;

        string impactSfx = "impact_generic";
        if (isCrit)
        {
            impactSfx = "impact_crit";
        }
        else if (db.Enemies.TryGetValue(enemy.TypeId, out var eDef) && !string.IsNullOrEmpty(eDef.MaterialSound))
        {
            impactSfx = $"impact_{eDef.MaterialSound}";
        }

        events.Add(new GameEvent
        {
            Type = "damage_enemy",
            X = enemy.X,
            Z = enemy.Z,
            Value = dmg,
            IsCrit = isCrit,
            Text = isCrit ? $"{dmg}!" : dmg.ToString(),
            EnemyId = enemy.Id,
            EnemyTypeId = enemy.TypeId,
            SfxId = impactSfx,
        });

        if (proc != null && enemy.Hp > 0)
            StatusEffects.Apply(enemy.ActiveStatuses, enemy.Hp, enemy.X, enemy.Z, proc, events, rng, enemyId: enemy.Id, enemyTypeId: enemy.TypeId);

        // Very spectacular AAA hit-stop freeze frames on impacts, crits, finishers & enemy deaths
        bool isFinisherHit = state.Player.ComboStep == 0 && state.Player.AttackAnimTimer > 0.05;
        double hitstopDur = enemy.Hp <= 0
            ? (enemy.IsBoss ? 0.11 : 0.072)
            : (isCrit ? 0.074 : (isFinisherHit ? 0.068 : 0.026));
        state.HitstopTimer = System.Math.Max(state.HitstopTimer, hitstopDur);

        if (enemy.Hp > 0 && enemy.State != "staggered" && staggerPower > 0)
        {
            enemy.Stagger += staggerPower;
            enemy.StaggerDecayDelay = 2.6;
            if (enemy.Stagger >= enemy.MaxStagger)
            {
                enemy.Stagger = 0;
                enemy.State = "staggered";
                enemy.StaggeredTimer = enemy.IsBoss ? 2.4 : 1.8;
                state.HitstopTimer = System.Math.Max(state.HitstopTimer, 0.088);
                state.Telegraphs.RemoveAll(t => t.OwnerId == enemy.Id);
                events.Add(new GameEvent
                {
                    Type = "enemy_staggered",
                    X = enemy.X,
                    Z = enemy.Z,
                    EnemyId = enemy.Id,
                    Text = "ÉTOURDI !",
                    SfxId = "stagger_break",
                });
            }
        }

        if (enemy.Hp <= 0)
            HandleEnemyDeath(state, db, enemy, events, rng);
    }

    public static void HandleEnemyDeath(GameState state, GameDatabase db, EnemyInstance enemy, List<GameEvent> events, Random rng)
    {
        if (enemy.State == "dead") return;
        enemy.State = "dead";
        enemy.DeathTimer = 0;
        enemy.DeathDuration = enemy.IsBoss ? 2.4 : 0.65;
        enemy.RespawnTimer = state.ZoneId == "overworld" && !enemy.IsBoss ? GameConstants.OverworldRespawnTime : double.PositiveInfinity;
        enemy.ActiveStatuses.Clear();
        state.Telegraphs.RemoveAll(t => t.OwnerId == enemy.Id);

        state.RunStats.EnemiesDefeated++;
        if (!state.Bestiary.TryGetValue(enemy.TypeId, out var bEntry))
        {
            bEntry = new BestiaryEntryProgress();
            state.Bestiary[enemy.TypeId] = bEntry;
        }
        bEntry.Unlocked = true;
        bEntry.DefeatedCount++;

        var def = db.Enemies.GetValueOrDefault(enemy.TypeId);
        int xpReward = def?.XpReward ?? 25;
        int goldReward = def?.GoldReward ?? 15;

        SpawnLootDrop(state, "gold", goldReward, enemy.X, enemy.Z, rng);
        SpawnLootDrop(state, "xp", xpReward, enemy.X, enemy.Z, rng);

        if (enemy.IsBoss)
        {
            state.DefeatedBossIds.Add(enemy.TypeId);
            foreach (var chest in state.Chests)
            {
                if (chest.Locked && chest.LockedUntilBossDefeated == enemy.TypeId)
                    chest.Locked = false;
            }
            events.Add(new GameEvent
            {
                Type = "boss_defeated",
                X = enemy.X,
                Z = enemy.Z,
                EnemyId = enemy.Id,
                EnemyTypeId = enemy.TypeId,
                Text = $"{enemy.Name} vaincu !",
                SfxId = "boss_defeated",
            });
            QuestSystem.OnBossDefeated(state, db, enemy.TypeId, events);
            if (enemy.TypeId == "boss_dragon_claw")
            {
                state.Dialogue = new DialogueState
                {
                    Active = true,
                    Lines = db.Dialogues.Victory.ToList(),
                    CurrentIndex = 0,
                    OnCompleteAction = "victory",
                };
            }
        }
        else
        {
            QuestSystem.OnEnemyKilled(state, db, enemy.TypeId, events);
        }

        string deathSfx = enemy.TypeId switch
        {
            "boss_dragon_claw" => "boss_dragon_death",
            "boss_rat_king" => "boss_rat_death",
            _ => "monster_death",
        };
        events.Add(new GameEvent
        {
            Type = "enemy_death",
            X = enemy.X,
            Z = enemy.Z,
            EnemyId = enemy.Id,
            EnemyTypeId = enemy.TypeId,
            SfxId = deathSfx,
        });
    }

    public static void DamagePlayer(
        GameState state, int rawDamage, double sourceX, double sourceZ,
        WeaponStatusProc? proc, List<GameEvent> events, Random rng)
    {
        var p = state.Player;
        if (p.Hp <= 0 || p.InvulnTimer > 0 || state.ScreenMode != "playing" || state.Dialogue.Active) return;

        double incomingMult = StatusEffects.GetIncomingDamageMultiplier(p.ActiveStatuses);
        int mitigated = System.Math.Max(1, (int)System.Math.Round(rawDamage * incomingMult) - p.Stats.Def / 2);

        if (p.ShieldHp > 0 && p.ShieldTimer > 0)
        {
            double absorbed = System.Math.Min(p.ShieldHp, mitigated);
            p.ShieldHp -= absorbed;
            mitigated -= (int)System.Math.Round(absorbed);
            if (p.ShieldHp <= 0) { p.ShieldHp = 0; p.ShieldTimer = 0; }
            if (mitigated <= 0)
            {
                events.Add(new GameEvent { Type = "shield_absorb", X = p.X, Z = p.Z, Value = absorbed, Text = "BLOQUÉ !", Color = "#ffd166", SfxId = "impact_blocked" });
                return;
            }
        }

        p.Hp = System.Math.Max(0, p.Hp - mitigated);
        p.HitFlashTimer = 0.24;
        p.InvulnTimer = 0.44;
        state.HitstopTimer = System.Math.Max(state.HitstopTimer, 0.056);

        double kbAngle = Math2D.AngleBetween(sourceX, sourceZ, p.X, p.Z);
        p.KnockbackVx += System.Math.Cos(kbAngle) * 5.2;
        p.KnockbackVz += System.Math.Sin(kbAngle) * 5.2;

        if (proc != null && p.Hp > 0)
            StatusEffects.Apply(p.ActiveStatuses, p.Hp, p.X, p.Z, proc, events, rng);

        events.Add(new GameEvent
        {
            Type = "damage_player",
            X = p.X,
            Z = p.Z,
            Value = mitigated,
            Text = $"-{mitigated}",
            Color = "#ff4d4d",
            SfxId = "player_hit",
        });

        if (p.Hp <= 0)
        {
            state.ScreenMode = "defeat";
            events.Add(new GameEvent { Type = "player_defeat", X = p.X, Z = p.Z, SfxId = "defeat" });
        }
    }

    public static void SpawnLootDrop(GameState state, string kind, int amount, double x, double z, Random rng)
    {
        if (amount <= 0) return;
        double ang = rng.NextDouble() * Math2D.TwoPi;
        double spd = 1.6 + rng.NextDouble() * 1.8;
        state.LootDrops.Add(new LootDrop
        {
            Id = NextId("loot"),
            Kind = kind,
            Amount = amount,
            X = x,
            Y = 0.35,
            Z = z,
            Vx = System.Math.Cos(ang) * spd,
            Vy = 4.2 + rng.NextDouble() * 1.4,
            Vz = System.Math.Sin(ang) * spd,
        });
    }

    public static void UpdateProjectilesAndLoot(GameState state, GameDatabase db, double dt, List<GameEvent> events, Random rng)
    {
        var p = state.Player;

        // Player projectiles
        for (int i = state.PlayerProjectiles.Count - 1; i >= 0; i--)
        {
            var proj = state.PlayerProjectiles[i];
            double stepX = proj.Vx * dt;
            double stepZ = proj.Vz * dt;
            proj.X += stepX;
            proj.Z += stepZ;
            proj.DistanceTraveled += Math2D.Length(stepX, stepZ);

            bool hit = false;
            foreach (var e in state.Enemies)
            {
                if (e.State == "dead" || e.Hp <= 0) continue;
                if (!Math2D.CirclesOverlap(proj.X, proj.Z, proj.Radius, e.X, e.Z, e.Radius)) continue;
                double ang = System.Math.Atan2(proj.Vz, proj.Vx);
                ApplyDamageToEnemy(state, db, e, proj.Damage, proj.IsCrit, proj.Knockback, ang, proj.StaggerPower, proj.StatusProc, events, rng);
                p.Mp = System.Math.Min(p.MaxMp, p.Mp + proj.MpGain);
                hit = true;
                break;
            }

            if (hit || proj.DistanceTraveled >= proj.MaxRange)
                state.PlayerProjectiles.RemoveAt(i);
        }

        // Enemy projectiles
        for (int i = state.EnemyProjectiles.Count - 1; i >= 0; i--)
        {
            var proj = state.EnemyProjectiles[i];
            proj.Age += dt;
            double stepX = proj.Vx * dt;
            double stepZ = proj.Vz * dt;
            proj.X += stepX;
            proj.Z += stepZ;
            proj.DistanceTraveled += Math2D.Length(stepX, stepZ);

            bool remove = proj.Age >= proj.MaxAge || proj.DistanceTraveled >= proj.MaxRange;
            if (!remove && !state.Ship.IsSailing && Math2D.CirclesOverlap(proj.X, proj.Z, proj.Radius, p.X, p.Z, GameConstants.PlayerRadius))
            {
                DamagePlayer(state, proj.Damage, proj.X, proj.Z, proj.StatusProc, events, rng);
                remove = true;
            }
            if (remove) state.EnemyProjectiles.RemoveAt(i);
        }

        // Hazard zones
        for (int i = state.HazardZones.Count - 1; i >= 0; i--)
        {
            var hz = state.HazardZones[i];
            hz.Elapsed += dt;
            if (hz.Elapsed >= hz.Duration)
            {
                state.HazardZones.RemoveAt(i);
                continue;
            }
            hz.TickAccum += dt;
            if (hz.TickAccum >= hz.TickInterval)
            {
                hz.TickAccum -= hz.TickInterval;
                if (!state.Ship.IsSailing && Math2D.IsPointInCircle(p.X, p.Z, hz.X, hz.Z, hz.Radius, GameConstants.PlayerRadius))
                    DamagePlayer(state, hz.DamagePerTick, hz.X, hz.Z, hz.StatusProc, events, rng);
            }
        }

        // Active spell VFX lifetimes & multi-wave Meteor Rain impacts!
        for (int i = state.ActiveSpellEffects.Count - 1; i >= 0; i--)
        {
            var sp = state.ActiveSpellEffects[i];
            sp.Elapsed += dt;

            if (sp.SpellId == "meteor_paw" && sp.WavesRemaining > 0)
            {
                sp.NextWaveTimer -= dt;
                if (sp.NextWaveTimer <= 0)
                {
                    int waveIdx = sp.TotalWaves - sp.WavesRemaining;
                    sp.WavesRemaining--;
                    sp.NextWaveTimer = sp.WaveInterval;

                    double offsetR = waveIdx == 0 ? 0.35 : (0.28 + rng.NextDouble() * 0.54) * sp.Radius;
                    double offsetA = waveIdx * 1.18 + rng.NextDouble() * 0.55;
                    double ix = sp.X + System.Math.Cos(offsetA) * offsetR;
                    double iz = sp.Z + System.Math.Sin(offsetA) * offsetR;
                    double hitR = System.Math.Max(2.6, sp.Radius * 0.62);

                    events.Add(new GameEvent
                    {
                        Type = "meteor_impact",
                        X = ix,
                        Z = iz,
                        Radius = hitR,
                        SpellId = "meteor_paw",
                        Color = "#c95bff",
                        SfxId = "combat_spell_meteor_fall",
                    });

                    foreach (var e in state.Enemies)
                    {
                        if (e.State == "dead" || e.Hp <= 0) continue;
                        if (!Math2D.IsPointInCircle(e.X, e.Z, ix, iz, hitR, e.Radius)) continue;
                        double ang = Math2D.AngleBetween(ix, iz, e.X, e.Z);
                        ApplyDamageToEnemy(state, db, e, sp.WaveDamage, sp.IsCrit, 5.2, ang, 18,
                            new WeaponStatusProc { StatusId = "burn", Chance = 0.85, DurationSec = 4.0, Potency = 6 + sp.SpellLevel * 2 }, events, rng);
                    }
                }
            }

            if (sp.Elapsed >= sp.Duration)
                state.ActiveSpellEffects.RemoveAt(i);
        }

        // Loot drops bounce & magnet pickup
        for (int i = state.LootDrops.Count - 1; i >= 0; i--)
        {
            var drop = state.LootDrops[i];
            drop.Age += dt;
            if (drop.Y > 0.05 || drop.Vy > 0)
            {
                drop.Vy -= 15.0 * dt;
                drop.X += drop.Vx * dt;
                drop.Z += drop.Vz * dt;
                drop.Y = System.Math.Max(0.0, drop.Y + drop.Vy * dt);
                if (drop.Y <= 0.01) { drop.Vx *= 0.4; drop.Vz *= 0.4; drop.Vy = 0; }
            }

            if (drop.Age >= drop.CollectDelay)
            {
                double dist = Math2D.Dist(drop.X, drop.Z, p.X, p.Z);
                if (dist < drop.MagnetRange)
                {
                    var dir = Math2D.Normalize(p.X - drop.X, p.Z - drop.Z);
                    double pull = Math2D.Lerp(12.0, 5.0, dist / drop.MagnetRange);
                    drop.X += dir.X * pull * dt;
                    drop.Z += dir.Z * pull * dt;
                }
                if (dist < 0.85)
                {
                    if (drop.Kind == "gold")
                    {
                        p.Gold += drop.Amount;
                        events.Add(new GameEvent { Type = "pickup_gold", X = p.X, Z = p.Z, Value = drop.Amount, Text = $"+{drop.Amount} or", Color = "#ffd166", SfxId = "loot_coin_pickup" });
                    }
                    else
                    {
                        events.Add(new GameEvent { Type = "pickup_xp", X = p.X, Z = p.Z, Value = drop.Amount, SfxId = "loot_xp_pickup" });
                        ProgressionSystem.GrantXp(p, db, drop.Amount, events);
                    }
                    state.LootDrops.RemoveAt(i);
                }
            }
        }
    }
}
