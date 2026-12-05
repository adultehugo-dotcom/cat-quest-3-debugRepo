using System.Text.Json;
using System.Text.Json.Serialization;
using Felingard.Core.Data;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public interface ISaveStorage
{
    bool Exists(string key);
    string? Read(string key);
    void Write(string key, string content);
    void Delete(string key);
}

public sealed class MemorySaveStorage : ISaveStorage
{
    private readonly Dictionary<string, string> _store = new();
    public bool Exists(string key) => _store.ContainsKey(key);
    public string? Read(string key) => _store.TryGetValue(key, out var v) ? v : null;
    public void Write(string key, string content) => _store[key] = content;
    public void Delete(string key) => _store.Remove(key);
}

public sealed class SaveDataV3
{
    [JsonPropertyName("version")] public int Version { get; set; } = 3;
    [JsonPropertyName("savedAt")] public long SavedAt { get; set; }
    [JsonPropertyName("zoneId")] public string ZoneId { get; set; } = "overworld";
    [JsonPropertyName("islandId")] public string IslandId { get; set; } = "felingard";
    [JsonPropertyName("playerPos")] public Vec2Dto PlayerPos { get; set; } = new();
    [JsonPropertyName("shipPos")] public Vec2Dto ShipPos { get; set; } = new();
    [JsonPropertyName("shipAngle")] public double ShipAngle { get; set; }
    [JsonPropertyName("shipDockedIslandId")] public string? ShipDockedIslandId { get; set; } = "felingard";
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("xp")] public int Xp { get; set; }
    [JsonPropertyName("gold")] public int Gold { get; set; }
    [JsonPropertyName("hp")] public int Hp { get; set; } = 100;
    [JsonPropertyName("mp")] public int Mp { get; set; } = 100;
    [JsonPropertyName("hasRunicKey")] public bool HasRunicKey { get; set; }
    [JsonPropertyName("equipped")] public Dictionary<string, string> Equipped { get; set; } = new();
    [JsonPropertyName("inventory")] public Dictionary<string, OwnedEquipment> Inventory { get; set; } = new();
    [JsonPropertyName("spellLevels")] public Dictionary<string, int> SpellLevels { get; set; } = new();
    [JsonPropertyName("quests")] public Dictionary<string, QuestProgress> Quests { get; set; } = new();
    [JsonPropertyName("trackedQuestId")] public string? TrackedQuestId { get; set; }
    [JsonPropertyName("openedChestIds")] public List<string> OpenedChestIds { get; set; } = new();
    [JsonPropertyName("defeatedBossIds")] public List<string> DefeatedBossIds { get; set; } = new();
    [JsonPropertyName("bestiary")] public Dictionary<string, BestiaryEntryProgress> Bestiary { get; set; } = new();
    [JsonPropertyName("runStats")] public RunStats RunStats { get; set; } = new();
}

public static class SaveSystem
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static bool HasSave(ISaveStorage storage) => storage.Exists(GameConstants.SaveFileName);

    public static SaveDataV3 CreateSnapshot(GameState state)
    {
        return new SaveDataV3
        {
            Version = 3,
            SavedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ZoneId = state.ZoneId,
            IslandId = state.IslandId,
            PlayerPos = new Vec2Dto { X = state.Player.X, Z = state.Player.Z },
            ShipPos = new Vec2Dto { X = state.Ship.X, Z = state.Ship.Z },
            ShipAngle = state.Ship.Angle,
            ShipDockedIslandId = state.Ship.DockedIslandId,
            Level = state.Player.Level,
            Xp = state.Player.Xp,
            Gold = state.Player.Gold,
            Hp = state.Player.Hp,
            Mp = state.Player.Mp,
            HasRunicKey = state.Player.HasRunicKey,
            Equipped = new Dictionary<string, string>(state.Player.Equipped),
            Inventory = state.Player.Inventory.ToDictionary(
                kv => kv.Key,
                kv => new OwnedEquipment { Id = kv.Value.Id, Level = kv.Value.Level, UpgradeLevel = kv.Value.UpgradeLevel }),
            SpellLevels = new Dictionary<string, int>(state.Player.SpellLevels),
            Quests = state.Quests.ToDictionary(
                kv => kv.Key,
                kv => new QuestProgress { Id = kv.Value.Id, Status = kv.Value.Status, StepIndex = kv.Value.StepIndex, Counter = kv.Value.Counter }),
            TrackedQuestId = state.TrackedQuestId,
            OpenedChestIds = state.OpenedChestIds.ToList(),
            DefeatedBossIds = state.DefeatedBossIds.ToList(),
            Bestiary = state.Bestiary.ToDictionary(
                kv => kv.Key,
                kv => new BestiaryEntryProgress { DefeatedCount = kv.Value.DefeatedCount, Unlocked = kv.Value.Unlocked }),
            RunStats = new RunStats
            {
                PlayTimeSec = state.RunStats.PlayTimeSec,
                EnemiesDefeated = state.RunStats.EnemiesDefeated,
                ChestsOpened = state.RunStats.ChestsOpened,
            },
        };
    }

    public static bool Save(GameState state, ISaveStorage storage)
    {
        try
        {
            var data = CreateSnapshot(state);
            storage.Write(GameConstants.SaveFileName, JsonSerializer.Serialize(data, JsonOpts));
            state.HasSaveFile = true;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static SaveDataV3? Load(ISaveStorage storage)
    {
        try
        {
            string? raw = storage.Read(GameConstants.SaveFileName);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return JsonSerializer.Deserialize<SaveDataV3>(raw, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public static void ApplyToState(SaveDataV3 data, GameState state, GameDatabase db, ShorelineNavigation shoreline)
    {
        var p = state.Player;
        p.Level = System.Math.Clamp(data.Level, 1, GameConstants.MaxPlayerLevel);
        p.Xp = System.Math.Max(0, data.Xp);
        p.Gold = System.Math.Max(0, data.Gold);
        p.HasRunicKey = data.HasRunicKey;
        p.ActiveStatuses.Clear();
        p.ShieldHp = 0;
        p.ShieldTimer = 0;
        p.RegenTimer = 0;

        p.Inventory = data.Inventory.Count > 0 ? new Dictionary<string, OwnedEquipment>(data.Inventory) : new Dictionary<string, OwnedEquipment>();
        p.Equipped = data.Equipped.Count > 0 ? new Dictionary<string, string>(data.Equipped) : new Dictionary<string, string>();
        if (p.Inventory.Count == 0)
            ProgressionSystem.InitializeStarterEquipment(p, db);

        p.SpellLevels.Clear();
        p.SpellCooldowns.Clear();
        foreach (string sId in GameConstants.AllSpellIds)
        {
            p.SpellLevels[sId] = System.Math.Clamp(data.SpellLevels.GetValueOrDefault(sId, 1), 1, GameConstants.MaxSpellLevel);
            p.SpellCooldowns[sId] = 0;
        }

        ProgressionSystem.RecomputePlayerStats(p, db);
        p.Hp = System.Math.Clamp(data.Hp > 0 ? data.Hp : p.MaxHp, 1, p.MaxHp);
        p.Mp = System.Math.Clamp(data.Mp, 0, p.MaxMp);

        state.IslandId = db.IslandsFile.CoastProfiles.ContainsKey(data.IslandId) ? data.IslandId : "felingard";
        state.OpenedChestIds = new HashSet<string>(data.OpenedChestIds);
        state.DefeatedBossIds = new HashSet<string>(data.DefeatedBossIds);
        state.Bestiary = new Dictionary<string, BestiaryEntryProgress>(data.Bestiary);
        state.RunStats = data.RunStats ?? new RunStats();

        QuestSystem.InitializeQuests(state, db);
        foreach (var kv in data.Quests)
        {
            if (state.Quests.ContainsKey(kv.Key))
                state.Quests[kv.Key] = kv.Value;
        }
        state.TrackedQuestId = !string.IsNullOrEmpty(data.TrackedQuestId) ? data.TrackedQuestId : state.TrackedQuestId;

        // Validate ship is on water; fallback to default island anchorage
        if (shoreline.IsHullEntirelyOnWater(data.ShipPos.X, data.ShipPos.Z, data.ShipAngle))
        {
            state.Ship.X = data.ShipPos.X;
            state.Ship.Z = data.ShipPos.Z;
            state.Ship.Angle = data.ShipAngle;
            state.Ship.DockedIslandId = data.ShipDockedIslandId ?? state.IslandId;
        }
        else
        {
            var anch = shoreline.GetDefaultAnchorageForIsland(state.IslandId);
            state.Ship.X = anch.Position.X;
            state.Ship.Z = anch.Position.Z;
            state.Ship.Angle = anch.Angle;
            state.Ship.DockedIslandId = state.IslandId;
        }
        state.Ship.Mode = "parked";
        state.Ship.IsSailing = false;
        state.Ship.Transition = null;
        state.HasSaveFile = true;
    }
}
