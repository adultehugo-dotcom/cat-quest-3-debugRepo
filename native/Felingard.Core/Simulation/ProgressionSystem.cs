using Felingard.Core.Data;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public sealed record GrantEquipmentResult(
    string ItemId,
    string Name,
    string Rarity,
    string Slot,
    bool IsDuplicate,
    int NewLevel,
    bool AutoEquipped);

public static class ProgressionSystem
{
    public static int GetXpRequiredForLevel(int level)
    {
        int clamped = System.Math.Max(1, level);
        return (int)System.Math.Round(80.0 * System.Math.Pow(clamped, 1.38));
    }

    public static (int maxHp, int maxMp, int atk, int mag, int def, double critChance) GetBaseStatsForLevel(int level)
    {
        int lv = System.Math.Max(1, level);
        return (
            maxHp: 90 + (lv - 1) * 18,
            maxMp: 95 + (lv - 1) * 10,
            atk: 13 + (lv - 1) * 4,
            mag: 12 + (lv - 1) * 4,
            def: 3 + (lv - 1) * 2,
            critChance: System.Math.Min(0.25, 0.08 + (lv - 1) * 0.005));
    }

    public static double GetForgeMultiplier(int upgradeLevel)
    {
        int idx = System.Math.Clamp(upgradeLevel, 0, GameConstants.MaxForgeUpgradeLevel);
        return GameConstants.ForgeUpgradeMultipliers[idx];
    }

    public static int GetForgeUpgradeCost(EquipmentDef def, int currentUpgradeLevel)
    {
        double rarityMult = def.Rarity switch
        {
            "epic" => 2.2,
            "rare" => 1.5,
            _ => 1.0,
        };
        int baseCost = (currentUpgradeLevel + 1) * 90;
        return (int)System.Math.Round(baseCost * rarityMult);
    }

    public static EquipmentStatBonusesDef ComputeEffectiveItemStats(EquipmentDef def, int itemLevel, int upgradeLevel)
    {
        double lvScale = 1.0 + System.Math.Max(0, itemLevel - 1) * 0.14;
        double forgeScale = GetForgeMultiplier(upgradeLevel);
        double total = lvScale * forgeScale;
        return new EquipmentStatBonusesDef
        {
            Atk = (int)System.Math.Round(def.BaseStats.Atk * total),
            Mag = (int)System.Math.Round(def.BaseStats.Mag * total),
            Def = (int)System.Math.Round(def.BaseStats.Def * total),
            Hp = (int)System.Math.Round(def.BaseStats.Hp * total),
            Mp = (int)System.Math.Round(def.BaseStats.Mp * total),
            CritChance = def.BaseStats.CritChance * (1.0 + System.Math.Max(0, upgradeLevel) * 0.1),
        };
    }

    public static void RecomputePlayerStats(PlayerState player, GameDatabase db, bool preserveHpRatio = false)
    {
        double hpRatio = player.MaxHp > 0 ? (double)player.Hp / player.MaxHp : 1.0;
        double mpRatio = player.MaxMp > 0 ? (double)player.Mp / player.MaxMp : 1.0;

        var b = GetBaseStatsForLevel(player.Level);
        int maxHp = b.maxHp;
        int maxMp = b.maxMp;
        int atk = b.atk;
        int mag = b.mag;
        int def = b.def;
        double crit = b.critChance;

        foreach (string slot in GameConstants.AllEquipSlots)
        {
            if (!player.Equipped.TryGetValue(slot, out string? itemId) || string.IsNullOrEmpty(itemId))
                continue;
            if (!db.Equipment.TryGetValue(itemId, out var eqDef))
                continue;

            int itemLv = 1;
            int upgradeLv = 0;
            if (player.Inventory.TryGetValue(itemId, out var owned))
            {
                itemLv = System.Math.Max(1, owned.Level);
                upgradeLv = System.Math.Clamp(owned.UpgradeLevel, 0, GameConstants.MaxForgeUpgradeLevel);
            }

            var eff = ComputeEffectiveItemStats(eqDef, itemLv, upgradeLv);
            atk += eff.Atk;
            mag += eff.Mag;
            def += eff.Def;
            maxHp += eff.Hp;
            maxMp += eff.Mp;
            crit += eff.CritChance;
        }

        if (player.Equipped.TryGetValue("weapon", out string? weaponId) && !string.IsNullOrEmpty(weaponId))
        {
            var profile = db.GetWeaponProfile(weaponId);
            crit += profile.CritBonus;
        }

        player.MaxHp = System.Math.Max(50, maxHp);
        player.MaxMp = System.Math.Max(50, maxMp);
        player.Stats = new PlayerStats
        {
            Atk = System.Math.Max(5, atk),
            Mag = System.Math.Max(5, mag),
            Def = System.Math.Max(0, def),
            CritChance = System.Math.Clamp(crit, 0.05, 0.75),
        };
        player.XpToNext = GetXpRequiredForLevel(player.Level);

        if (preserveHpRatio)
        {
            player.Hp = System.Math.Clamp((int)System.Math.Round(player.MaxHp * hpRatio), 1, player.MaxHp);
            player.Mp = System.Math.Clamp((int)System.Math.Round(player.MaxMp * mpRatio), 0, player.MaxMp);
        }
        else
        {
            player.Hp = System.Math.Min(player.Hp, player.MaxHp);
            player.Mp = System.Math.Min(player.Mp, player.MaxMp);
        }
    }

    public static void InitializeStarterEquipment(PlayerState player, GameDatabase db)
    {
        player.Inventory.Clear();
        player.Equipped.Clear();

        void AddStarter(string preferredId, string slot)
        {
            EquipmentDef? def = db.Equipment.TryGetValue(preferredId, out var found)
                ? found
                : db.EquipmentList.FirstOrDefault(e => e.Slot == slot && e.Rarity == "common")
                  ?? db.EquipmentList.FirstOrDefault(e => e.Slot == slot);
            if (def == null) return;
            player.Inventory[def.Id] = new OwnedEquipment { Id = def.Id, Level = 1, UpgradeLevel = 0 };
            player.Equipped[def.Slot] = def.Id;
        }

        AddStarter("sword_wood", "weapon");
        AddStarter("helm_leather", "helmet");
        AddStarter("armor_tunic", "armor");

        player.SpellLevels.Clear();
        player.SpellCooldowns.Clear();
        foreach (string spellId in GameConstants.AllSpellIds)
        {
            player.SpellLevels[spellId] = 1;
            player.SpellCooldowns[spellId] = 0.0;
        }

        RecomputePlayerStats(player, db);
        player.Hp = player.MaxHp;
        player.Mp = player.MaxMp;
    }

    public static int GrantXp(PlayerState player, GameDatabase db, int amount, List<GameEvent> events)
    {
        if (amount <= 0) return 0;
        player.Xp += amount;
        int levelsGained = 0;

        while (player.Level < GameConstants.MaxPlayerLevel && player.Xp >= player.XpToNext)
        {
            player.Xp -= player.XpToNext;
            player.Level++;
            levelsGained++;
            RecomputePlayerStats(player, db);
            player.Hp = player.MaxHp;
            player.Mp = player.MaxMp;
            events.Add(new GameEvent
            {
                Type = "level_up",
                X = player.X,
                Z = player.Z,
                Value = player.Level,
                Text = $"NIVEAU {player.Level} !",
                SfxId = "level_up",
            });
        }

        if (player.Level >= GameConstants.MaxPlayerLevel)
            player.Xp = System.Math.Min(player.Xp, player.XpToNext);

        return levelsGained;
    }

    public static GrantEquipmentResult? GrantEquipment(
        PlayerState player, GameDatabase db, string itemId, List<GameEvent> events, bool autoEquipIfBetter = true)
    {
        if (!db.Equipment.TryGetValue(itemId, out var def)) return null;

        bool isDuplicate;
        int newLevel;
        if (player.Inventory.TryGetValue(itemId, out var existing))
        {
            existing.Level++;
            isDuplicate = true;
            newLevel = existing.Level;
        }
        else
        {
            player.Inventory[itemId] = new OwnedEquipment { Id = itemId, Level = 1, UpgradeLevel = 0 };
            isDuplicate = false;
            newLevel = 1;
        }

        bool autoEquipped = false;
        if (autoEquipIfBetter && (!player.Equipped.TryGetValue(def.Slot, out string? curId) || string.IsNullOrEmpty(curId)))
        {
            player.Equipped[def.Slot] = itemId;
            autoEquipped = true;
        }

        RecomputePlayerStats(player, db, preserveHpRatio: true);
        events.Add(new GameEvent
        {
            Type = "loot_item",
            X = player.X,
            Z = player.Z,
            ItemId = itemId,
            ItemLevel = newLevel,
            Text = isDuplicate ? $"{def.Name} +{newLevel} !" : $"{def.Name} obtenu !",
            SfxId = "chest_open",
        });

        return new GrantEquipmentResult(itemId, def.Name, def.Rarity, def.Slot, isDuplicate, newLevel, autoEquipped);
    }

    public static bool EquipItem(PlayerState player, GameDatabase db, string itemId)
    {
        if (!player.Inventory.ContainsKey(itemId)) return false;
        if (!db.Equipment.TryGetValue(itemId, out var def)) return false;
        player.Equipped[def.Slot] = itemId;
        RecomputePlayerStats(player, db, preserveHpRatio: true);
        return true;
    }

    public static bool UnequipSlot(PlayerState player, GameDatabase db, string slot)
    {
        if (!GameConstants.OptionalEquipSlots.Contains(slot)) return false;
        if (!player.Equipped.Remove(slot)) return false;
        RecomputePlayerStats(player, db, preserveHpRatio: true);
        return true;
    }

    public static (bool ok, string message) ForgeUpgradeItem(PlayerState player, GameDatabase db, string itemId, List<GameEvent> events)
    {
        if (!player.Inventory.TryGetValue(itemId, out var owned))
            return (false, "Objet introuvable dans l'inventaire.");
        if (!db.Equipment.TryGetValue(itemId, out var def))
            return (false, "Définition d'objet introuvable.");
        if (owned.UpgradeLevel >= GameConstants.MaxForgeUpgradeLevel)
            return (false, $"{def.Name} est déjà au niveau de forge maximum (+{GameConstants.MaxForgeUpgradeLevel}).");

        int cost = GetForgeUpgradeCost(def, owned.UpgradeLevel);
        if (player.Gold < cost)
            return (false, $"Or insuffisant ({cost} or requis).");

        player.Gold -= cost;
        owned.UpgradeLevel++;
        RecomputePlayerStats(player, db, preserveHpRatio: true);
        events.Add(new GameEvent
        {
            Type = "forge_upgrade",
            X = player.X,
            Z = player.Z,
            ItemId = itemId,
            ItemLevel = owned.UpgradeLevel,
            Text = $"{def.Name} forgé (+{owned.UpgradeLevel}) !",
            SfxId = "forge_hammer",
        });
        return (true, $"{def.Name} amélioré à +{owned.UpgradeLevel} !");
    }

    public static (bool ok, string message, GrantEquipmentResult? item) BuyArmoryItem(
        PlayerState player, GameDatabase db, string itemId, List<GameEvent> events)
    {
        if (!db.Equipment.TryGetValue(itemId, out var def))
            return (false, "Objet introuvable.", null);
        int price = def.ShopPrice ?? (def.Rarity switch { "epic" => 450, "rare" => 240, _ => 110 });
        if (player.Gold < price)
            return (false, $"Or insuffisant ({price} or requis).", null);

        player.Gold -= price;
        var res = GrantEquipment(player, db, itemId, events, autoEquipIfBetter: true);
        return (true, $"Acheté : {def.Name} !", res);
    }

    public static (bool ok, string message, GrantEquipmentResult? item) OpenMysteryChest(
        PlayerState player, GameDatabase db, Random rng, List<GameEvent> events)
    {
        if (player.Gold < GameConstants.MysteryChestCost)
            return (false, $"Il faut {GameConstants.MysteryChestCost} pièces d'or.", null);

        player.Gold -= GameConstants.MysteryChestCost;
        string itemId = RollRandomEquipmentId(db, db.MysteryChestWeights, rng);
        var res = GrantEquipment(player, db, itemId, events, autoEquipIfBetter: true);
        return (true, res != null ? $"Coffre Mystère : {res.Name} !" : "Coffre ouvert !", res);
    }

    public static string RollRandomEquipmentId(GameDatabase db, Dictionary<string, double>? weights, Random rng)
    {
        var w = weights ?? db.MysteryChestWeights;
        double commonW = w.GetValueOrDefault("common", 0.55);
        double rareW = w.GetValueOrDefault("rare", 0.35);
        double epicW = w.GetValueOrDefault("epic", 0.10);
        double total = commonW + rareW + epicW;
        double r = rng.NextDouble() * (total > 0 ? total : 1.0);

        string rarity = r < epicW ? "epic" : r < epicW + rareW ? "rare" : "common";
        if (db.EquipmentByRarity.TryGetValue(rarity, out var pool) && pool.Count > 0)
            return pool[rng.Next(pool.Count)].Id;
        return db.EquipmentList[rng.Next(db.EquipmentList.Count)].Id;
    }

    public static (bool ok, string message) UpgradeSpell(PlayerState player, GameDatabase db, string spellId, List<GameEvent> events)
    {
        if (!db.Spells.TryGetValue(spellId, out var def))
            return (false, "Sort inconnu.");
        int curLv = player.SpellLevels.GetValueOrDefault(spellId, 1);
        if (curLv >= def.MaxLevel)
            return (false, $"{def.Name} est déjà au niveau maximum ({def.MaxLevel}).");

        int cost = db.GetSpellUpgradeCost(spellId, curLv);
        if (player.Gold < cost)
            return (false, $"Or insuffisant ({cost} or requis).");

        player.Gold -= cost;
        player.SpellLevels[spellId] = curLv + 1;
        events.Add(new GameEvent
        {
            Type = "spell_upgrade",
            X = player.X,
            Z = player.Z,
            SpellId = spellId,
            Value = curLv + 1,
            Text = $"{def.Name} Niv. {curLv + 1} !",
            SfxId = "level_up",
        });
        return (true, $"{def.Name} amélioré au niveau {curLv + 1} !");
    }
}
