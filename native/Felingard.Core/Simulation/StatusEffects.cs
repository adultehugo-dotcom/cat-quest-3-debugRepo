using Felingard.Core.Math;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public static class StatusEffects
{
    private static double GetTickInterval(string id) => id switch
    {
        "burn" => 0.75,
        "poison" => 0.85,
        "bleed" => 0.80,
        _ => 0.0,
    };

    private static double GetDefaultPotency(string id) => id switch
    {
        "burn" => 5.0,
        "chill" => 0.35,
        "poison" => 4.0,
        "bleed" => 4.0,
        _ => 1.0,
    };

    public static bool HasStatus(List<ActiveStatusEffect> list, string statusId)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].Id == statusId && list[i].RemainingSec > 0) return true;
        return false;
    }

    public static double GetChillSlowFactor(List<ActiveStatusEffect> list)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].Id == "chill" && list[i].RemainingSec > 0)
                return Math2D.Clamp(list[i].Potency > 0 ? list[i].Potency : 0.35, 0.1, 0.65);
        return 0.0;
    }

    public static double GetIncomingDamageMultiplier(List<ActiveStatusEffect> list)
    {
        double mult = 1.0;
        if (HasStatus(list, "shock")) mult *= 1.15;
        if (HasStatus(list, "curse")) mult *= 1.15;
        return mult;
    }

    public static double GetOutgoingDamageMultiplier(List<ActiveStatusEffect> list) =>
        HasStatus(list, "curse") ? 0.8 : 1.0;

    public static bool Apply(
        List<ActiveStatusEffect> list, int currentHp, double x, double z,
        WeaponStatusProc proc, List<GameEvent> events, Random rng,
        bool force = false, string? enemyId = null, string? enemyTypeId = null)
    {
        if (currentHp <= 0 || proc.DurationSec <= 0) return false;
        if (!force && proc.Chance < 1.0 && rng.NextDouble() >= proc.Chance) return false;

        double potency = proc.Potency ?? GetDefaultPotency(proc.StatusId);
        var existing = list.Find(s => s.Id == proc.StatusId);
        if (existing != null)
        {
            existing.RemainingSec = System.Math.Max(existing.RemainingSec, proc.DurationSec);
            existing.DurationSec = System.Math.Max(existing.DurationSec, proc.DurationSec);
            existing.Potency = System.Math.Max(existing.Potency, potency);
        }
        else
        {
            list.Add(new ActiveStatusEffect
            {
                Id = proc.StatusId,
                RemainingSec = proc.DurationSec,
                DurationSec = proc.DurationSec,
                Potency = potency,
            });
        }

        events.Add(new GameEvent
        {
            Type = "status_applied",
            X = x,
            Z = z,
            StatusId = proc.StatusId,
            Value = proc.DurationSec,
            EnemyId = enemyId,
            EnemyTypeId = enemyTypeId,
        });
        return true;
    }

    public static int TickList(
        List<ActiveStatusEffect> list, ref int hp, double x, double z, double vx, double vz,
        double dt, List<GameEvent> events, string? enemyId = null, string? enemyTypeId = null)
    {
        if (list.Count == 0 || dt <= 0 || hp <= 0) return 0;
        int totalDmg = 0;
        bool isMoving = Math2D.Length(vx, vz) > 0.25;

        for (int i = list.Count - 1; i >= 0; i--)
        {
            var st = list[i];
            double stepDt = System.Math.Min(dt, st.RemainingSec);
            st.RemainingSec = System.Math.Max(0, st.RemainingSec - stepDt);

            double interval = GetTickInterval(st.Id);
            if (interval > 0 && stepDt > 0 && hp > 0)
            {
                st.TickAccum += stepDt;
                while (st.TickAccum >= interval - 1e-6 && hp > 0)
                {
                    st.TickAccum = System.Math.Max(0, st.TickAccum - interval);
                    double raw = st.Potency > 0 ? st.Potency : GetDefaultPotency(st.Id);
                    double moveBonus = st.Id == "bleed" && isMoving ? 1.35 : 1.0;
                    int dmg = System.Math.Max(1, (int)System.Math.Round(raw * moveBonus));
                    hp = System.Math.Max(0, hp - dmg);
                    totalDmg += dmg;
                    events.Add(new GameEvent
                    {
                        Type = "status_tick",
                        X = x,
                        Z = z,
                        StatusId = st.Id,
                        Value = dmg,
                        Text = dmg.ToString(),
                        EnemyId = enemyId,
                        EnemyTypeId = enemyTypeId,
                    });
                }
            }

            if (st.RemainingSec <= 1e-6) list.RemoveAt(i);
        }

        return totalDmg;
    }

    public static bool ReduceBurnOnDodge(PlayerState player, List<GameEvent> events)
    {
        int idx = player.ActiveStatuses.FindIndex(s => s.Id == "burn" && s.RemainingSec > 0);
        if (idx < 0) return false;
        var burn = player.ActiveStatuses[idx];
        burn.RemainingSec = System.Math.Max(0, System.Math.Min(burn.RemainingSec * 0.35, burn.RemainingSec - 1.2));
        bool extinguished = burn.RemainingSec <= 0.5;
        if (extinguished) player.ActiveStatuses.RemoveAt(idx);
        events.Add(new GameEvent
        {
            Type = "status_purged",
            X = player.X,
            Z = player.Z,
            StatusId = "burn",
            Text = extinguished ? "FLAMMES ÉTEINTES !" : "BRÛLURE RÉDUITE !",
        });
        return extinguished;
    }

    public static int PurgeAll(PlayerState player, List<GameEvent> events)
    {
        int count = player.ActiveStatuses.Count;
        if (count == 0) return 0;
        player.ActiveStatuses.Clear();
        events.Add(new GameEvent { Type = "status_purged", X = player.X, Z = player.Z, Value = count, Text = "PURIFIÉ !" });
        return count;
    }
}
