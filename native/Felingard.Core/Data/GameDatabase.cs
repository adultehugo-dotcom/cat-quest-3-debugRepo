using System.Text.Json;
using System.Text.Json.Serialization;
using Felingard.Core.Models;

namespace Felingard.Core.Data;

// --- DTOs matching the exact schema exported by scripts/export-native-data.ts ---

public sealed class OverworldFileDto
{
    [JsonPropertyName("halfSize")] public double HalfSize { get; set; } = 60;
    [JsonPropertyName("villageSafeZone")] public SafeZoneRect VillageSafeZone { get; set; } = new();
    [JsonPropertyName("roads")] public List<List<Vec2Dto>> Roads { get; set; } = new();
    [JsonPropertyName("overworld")] public OverworldDataDto Overworld { get; set; } = new();
}

public sealed class OverworldDataDto
{
    [JsonPropertyName("halfSize")] public double HalfSize { get; set; } = 60;
    [JsonPropertyName("playerStart")] public Vec2Dto PlayerStart { get; set; } = new();
    [JsonPropertyName("villageSafeZone")] public SafeZoneRect VillageSafeZone { get; set; } = new();
    [JsonPropertyName("buildings")] public List<BuildingDef> Buildings { get; set; } = new();
    [JsonPropertyName("npcs")] public List<NpcDef> Npcs { get; set; } = new();
    [JsonPropertyName("dungeonPortals")] public List<DungeonPortalDef> DungeonPortals { get; set; } = new();
    [JsonPropertyName("camps")] public List<EnemyCampDef> Camps { get; set; } = new();
    [JsonPropertyName("chests")] public List<ChestDef> Chests { get; set; } = new();
    [JsonPropertyName("props")] public List<WorldPropDef> Props { get; set; } = new();
    [JsonPropertyName("mapLabels")] public List<MapLabelDef> MapLabels { get; set; } = new();
}

public sealed class BuildingDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "house";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("interactX")] public double InteractX { get; set; }
    [JsonPropertyName("interactZ")] public double InteractZ { get; set; }
    [JsonPropertyName("colliderRadius")] public double ColliderRadius { get; set; }
    [JsonPropertyName("interactableType")] public string? InteractableType { get; set; }
    [JsonPropertyName("interactLabel")] public string? InteractLabel { get; set; }
}

public sealed class NpcDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("portraitId")] public string PortraitId { get; set; } = "mayor_moustache";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("radius")] public double Radius { get; set; } = 0.6;
    [JsonPropertyName("interactLabel")] public string InteractLabel { get; set; } = "Parler";
}

public sealed class DungeonPortalDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("shortLabel")] public string ShortLabel { get; set; } = "";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("radius")] public double Radius { get; set; } = 2.5;
    [JsonPropertyName("targetZoneId")] public string TargetZoneId { get; set; } = "overworld";
    [JsonPropertyName("targetSpawn")] public Vec2Dto TargetSpawn { get; set; } = new();
    [JsonPropertyName("recommendedLevel")] public int? RecommendedLevel { get; set; }
    [JsonPropertyName("requiresRunicKey")] public bool RequiresRunicKey { get; set; }
}

public sealed class EnemySpawnDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("typeId")] public string TypeId { get; set; } = "slime_yarn";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("levelOverride")] public int? LevelOverride { get; set; }
}

public sealed class EnemyCampDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("biome")] public string Biome { get; set; } = "plains";
    [JsonPropertyName("centerX")] public double CenterX { get; set; }
    [JsonPropertyName("centerZ")] public double CenterZ { get; set; }
    [JsonPropertyName("spawns")] public List<EnemySpawnDef> Spawns { get; set; } = new();
}

public sealed class ChestLootConfigDef
{
    [JsonPropertyName("gold")] public int Gold { get; set; }
    [JsonPropertyName("guaranteedItemId")] public string? GuaranteedItemId { get; set; }
    [JsonPropertyName("rarityWeights")] public Dictionary<string, double>? RarityWeights { get; set; }
    [JsonPropertyName("grantsRunicKey")] public bool GrantsRunicKey { get; set; }
    [JsonPropertyName("questId")] public string? QuestId { get; set; }
}

public sealed class ChestDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("zoneId")] public string ZoneId { get; set; } = "overworld";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("tier")] public string Tier { get; set; } = "wood";
    [JsonPropertyName("label")] public string Label { get; set; } = "Ouvrir le coffre";
    [JsonPropertyName("lockedUntilBossDefeated")] public string? LockedUntilBossDefeated { get; set; }
    [JsonPropertyName("loot")] public ChestLootConfigDef Loot { get; set; } = new();
}

public sealed class WorldPropDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "oak_tree";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("scale")] public double Scale { get; set; } = 1.0;
    [JsonPropertyName("collidable")] public bool Collidable { get; set; }
    [JsonPropertyName("colliderRadius")] public double? ColliderRadius { get; set; }
}

public sealed class MapLabelDef
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("size")] public string? Size { get; set; }
    [JsonPropertyName("style")] public string? Style { get; set; }
}

public sealed class BlockedCoastArcDef
{
    [JsonPropertyName("startAngle")] public double StartAngle { get; set; }
    [JsonPropertyName("endAngle")] public double EndAngle { get; set; }
    [JsonPropertyName("kind")] public string Kind { get; set; } = "cliff";
    [JsonPropertyName("cliffHeight")] public double CliffHeight { get; set; } = 2.4;
}

public sealed class IslandCoastProfileDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "felingard";
    [JsonPropertyName("name")] public string Name { get; set; } = "Félingard";
    [JsonPropertyName("centerX")] public double CenterX { get; set; }
    [JsonPropertyName("centerZ")] public double CenterZ { get; set; }
    [JsonPropertyName("baseRadius")] public double BaseRadius { get; set; } = 52.5;
    [JsonPropertyName("defaultAnchorageAngle")] public double DefaultAnchorageAngle { get; set; }
    [JsonPropertyName("blockedArcs")] public List<BlockedCoastArcDef> BlockedArcs { get; set; } = new();
}

public sealed class IslandDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("biome")] public string Biome { get; set; } = "plains";
    [JsonPropertyName("centerX")] public double CenterX { get; set; }
    [JsonPropertyName("centerZ")] public double CenterZ { get; set; }
    [JsonPropertyName("radius")] public double Radius { get; set; } = 22.0;
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("props")] public List<WorldPropDef> Props { get; set; } = new();
    [JsonPropertyName("camps")] public List<EnemyCampDef> Camps { get; set; } = new();
    [JsonPropertyName("chests")] public List<ChestDef> Chests { get; set; } = new();
    [JsonPropertyName("dungeonPortals")] public List<DungeonPortalDef>? DungeonPortals { get; set; }
}

public sealed class IslandsFileDto
{
    [JsonPropertyName("allIslandIds")] public List<string> AllIslandIds { get; set; } = new();
    [JsonPropertyName("newIslandIds")] public List<string> NewIslandIds { get; set; } = new();
    [JsonPropertyName("coastProfiles")] public Dictionary<string, IslandCoastProfileDef> CoastProfiles { get; set; } = new();
    [JsonPropertyName("newIslands")] public Dictionary<string, IslandDef> NewIslands { get; set; } = new();
}

public sealed class DungeonRoomDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("minX")] public double MinX { get; set; }
    [JsonPropertyName("maxX")] public double MaxX { get; set; }
    [JsonPropertyName("minZ")] public double MinZ { get; set; }
    [JsonPropertyName("maxZ")] public double MaxZ { get; set; }
    [JsonPropertyName("isBossArena")] public bool IsBossArena { get; set; }
}

public sealed class TrapDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("radius")] public double Radius { get; set; } = 1.1;
    [JsonPropertyName("interval")] public double Interval { get; set; } = 4.0;
    [JsonPropertyName("initialDelay")] public double InitialDelay { get; set; } = 1.0;
    [JsonPropertyName("windupDuration")] public double WindupDuration { get; set; } = 1.0;
    [JsonPropertyName("damage")] public int Damage { get; set; } = 15;
}

public sealed class HealingCrystalDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }
    [JsonPropertyName("label")] public string Label { get; set; } = "Cristal de soin";
}

public sealed class DungeonDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("subtitle")] public string Subtitle { get; set; } = "";
    [JsonPropertyName("recommendedLevel")] public int RecommendedLevel { get; set; } = 1;
    [JsonPropertyName("width")] public double Width { get; set; } = 36;
    [JsonPropertyName("depth")] public double Depth { get; set; } = 60;
    [JsonPropertyName("theme")] public string Theme { get; set; } = "ghost_cave";
    [JsonPropertyName("floorColor")] public string FloorColor { get; set; } = "#303645";
    [JsonPropertyName("floorAccentColor")] public string FloorAccentColor { get; set; } = "#485266";
    [JsonPropertyName("wallColor")] public string WallColor { get; set; } = "#222633";
    [JsonPropertyName("playerSpawn")] public Vec2Dto PlayerSpawn { get; set; } = new();
    [JsonPropertyName("exitPortal")] public DungeonPortalDef ExitPortal { get; set; } = new();
    [JsonPropertyName("rooms")] public List<DungeonRoomDef> Rooms { get; set; } = new();
    [JsonPropertyName("walls")] public List<WallRect> Walls { get; set; } = new();
    [JsonPropertyName("torches")] public List<Vec2Dto> Torches { get; set; } = new();
    [JsonPropertyName("pillars")] public List<Vec2Dto> Pillars { get; set; } = new();
    [JsonPropertyName("spawns")] public List<EnemySpawnDef> Spawns { get; set; } = new();
    [JsonPropertyName("chests")] public List<ChestDef> Chests { get; set; } = new();
    [JsonPropertyName("traps")] public List<TrapDef> Traps { get; set; } = new();
    [JsonPropertyName("healingCrystals")] public List<HealingCrystalDef> HealingCrystals { get; set; } = new();
    [JsonPropertyName("bossTypeId")] public string BossTypeId { get; set; } = "";
    [JsonPropertyName("bossArenaCenter")] public Vec2Dto BossArenaCenter { get; set; } = new();
    [JsonPropertyName("musicTrack")] public string MusicTrack { get; set; } = "dungeon";
}

public sealed class DungeonsFileDto
{
    [JsonPropertyName("pillarRadius")] public double PillarRadius { get; set; } = 0.9;
    [JsonPropertyName("dungeons")] public Dictionary<string, DungeonDef> Dungeons { get; set; } = new();
}

public sealed class EnemyAttackPatternDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("shape")] public string Shape { get; set; } = "circle";
    [JsonPropertyName("radius")] public double Radius { get; set; } = 2.2;
    [JsonPropertyName("innerRadius")] public double? InnerRadius { get; set; }
    [JsonPropertyName("width")] public double? Width { get; set; }
    [JsonPropertyName("arcAngle")] public double? ArcAngle { get; set; }
    [JsonPropertyName("windupDuration")] public double WindupDuration { get; set; } = 0.85;
    [JsonPropertyName("recoverDuration")] public double RecoverDuration { get; set; } = 0.55;
    [JsonPropertyName("cooldown")] public double Cooldown { get; set; } = 1.6;
    [JsonPropertyName("damageMultiplier")] public double DamageMultiplier { get; set; } = 1.0;
    [JsonPropertyName("triggerRange")] public double TriggerRange { get; set; } = 3.0;
    [JsonPropertyName("minRange")] public double? MinRange { get; set; }
    [JsonPropertyName("targetAtPlayer")] public bool TargetAtPlayer { get; set; }
    [JsonPropertyName("multiCount")] public int? MultiCount { get; set; }
    [JsonPropertyName("multiCountPhase2")] public int? MultiCountPhase2 { get; set; }
    [JsonPropertyName("spreadRadius")] public double? SpreadRadius { get; set; }
    [JsonPropertyName("lungeOnImpact")] public bool LungeOnImpact { get; set; }
    [JsonPropertyName("phaseMin")] public int? PhaseMin { get; set; }
    [JsonPropertyName("color")] public string? Color { get; set; }
    [JsonPropertyName("element")] public string? Element { get; set; }
    [JsonPropertyName("statusProc")] public WeaponStatusProc? StatusProc { get; set; }
    [JsonPropertyName("skillBehavior")] public string? SkillBehavior { get; set; }
    [JsonPropertyName("projectileSpeed")] public double? ProjectileSpeed { get; set; }
    [JsonPropertyName("projectileRange")] public double? ProjectileRange { get; set; }
    [JsonPropertyName("projectileCount")] public int? ProjectileCount { get; set; }
    [JsonPropertyName("sequentialCount")] public int? SequentialCount { get; set; }
    [JsonPropertyName("sequentialStepDelay")] public double? SequentialStepDelay { get; set; }
    [JsonPropertyName("sequentialStepDist")] public double? SequentialStepDist { get; set; }
    [JsonPropertyName("hazardDurationSec")] public double? HazardDurationSec { get; set; }
    [JsonPropertyName("hazardRadius")] public double? HazardRadius { get; set; }
    [JsonPropertyName("hazardDamagePerSec")] public double? HazardDamagePerSec { get; set; }
}

public sealed class EnemyDef
{
    [JsonPropertyName("typeId")] public string TypeId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("maxHp")] public int MaxHp { get; set; } = 60;
    [JsonPropertyName("atk")] public int Atk { get; set; } = 10;
    [JsonPropertyName("speed")] public double Speed { get; set; } = 3.2;
    [JsonPropertyName("xpReward")] public int XpReward { get; set; } = 25;
    [JsonPropertyName("goldReward")] public int GoldReward { get; set; } = 15;
    [JsonPropertyName("radius")] public double Radius { get; set; } = 0.65;
    [JsonPropertyName("aggroRange")] public double AggroRange { get; set; } = 9.0;
    [JsonPropertyName("leashRange")] public double LeashRange { get; set; } = 14.0;
    [JsonPropertyName("isBoss")] public bool IsBoss { get; set; }
    [JsonPropertyName("maxStagger")] public double? MaxStagger { get; set; }
    [JsonPropertyName("hasPhaseTwo")] public bool HasPhaseTwo { get; set; }
    [JsonPropertyName("phaseTwoThreshold")] public double? PhaseTwoThreshold { get; set; }
    [JsonPropertyName("phaseTwoSpeedMult")] public double? PhaseTwoSpeedMult { get; set; }
    [JsonPropertyName("phaseTwoDialogue")] public string? PhaseTwoDialogue { get; set; }
    [JsonPropertyName("primaryColor")] public string PrimaryColor { get; set; } = "#e74c3c";
    [JsonPropertyName("accentColor")] public string AccentColor { get; set; } = "#f39c12";
    [JsonPropertyName("spriteScale")] public double SpriteScale { get; set; } = 1.0;
    [JsonPropertyName("materialSound")] public string MaterialSound { get; set; } = "flesh_fur";
    [JsonPropertyName("patterns")] public List<EnemyAttackPatternDef> Patterns { get; set; } = new();
}

public sealed class EnemiesFileDto
{
    [JsonPropertyName("enemies")] public Dictionary<string, EnemyDef> Enemies { get; set; } = new();
}

public sealed class EquipmentStatBonusesDef
{
    [JsonPropertyName("atk")] public int Atk { get; set; }
    [JsonPropertyName("mag")] public int Mag { get; set; }
    [JsonPropertyName("def")] public int Def { get; set; }
    [JsonPropertyName("hp")] public int Hp { get; set; }
    [JsonPropertyName("mp")] public int Mp { get; set; }
    [JsonPropertyName("critChance")] public double CritChance { get; set; }
}

public sealed class WeaponCombatProfileDef
{
    [JsonPropertyName("weaponId")] public string WeaponId { get; set; } = "";
    [JsonPropertyName("weaponFamily")] public string WeaponFamily { get; set; } = "sword";
    [JsonPropertyName("range")] public double Range { get; set; } = 2.6;
    [JsonPropertyName("attackCooldown")] public double AttackCooldown { get; set; } = 0.34;
    [JsonPropertyName("arcAngleDeg")] public double ArcAngleDeg { get; set; } = 110;
    [JsonPropertyName("attackShape")] public string AttackShape { get; set; } = "arc";
    [JsonPropertyName("comboMultipliers")] public List<double> ComboMultipliers { get; set; } = new() { 1.0, 1.15, 1.45 };
    [JsonPropertyName("critBonus")] public double CritBonus { get; set; }
    [JsonPropertyName("knockback")] public double Knockback { get; set; } = 4.5;
    [JsonPropertyName("hitstopSec")] public double HitstopSec { get; set; } = 0.04;
    [JsonPropertyName("staggerPower")] public double StaggerPower { get; set; } = 18;
    [JsonPropertyName("projectileSpeed")] public double? ProjectileSpeed { get; set; }
    [JsonPropertyName("statusProc")] public WeaponStatusProc? StatusProc { get; set; }
    [JsonPropertyName("slashColor")] public string SlashColor { get; set; } = "#ffe98a";
    [JsonPropertyName("slashAccent")] public string SlashAccent { get; set; } = "#f59e42";
    [JsonPropertyName("sparkColor")] public string SparkColor { get; set; } = "#ffe099";
    [JsonPropertyName("materialSound")] public string MaterialSound { get; set; } = "steel";
    [JsonPropertyName("swingSfx")] public string SwingSfx { get; set; } = "swing_steel";
    [JsonPropertyName("animStyle")] public string AnimStyle { get; set; } = "wood_slash";
    [JsonPropertyName("animDuration")] public double AnimDuration { get; set; } = 0.24;
}

public sealed class EquipmentDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("slot")] public string Slot { get; set; } = "weapon";
    [JsonPropertyName("rarity")] public string Rarity { get; set; } = "common";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("baseStats")] public EquipmentStatBonusesDef BaseStats { get; set; } = new();
    [JsonPropertyName("combatProfile")] public WeaponCombatProfileDef? CombatProfile { get; set; }
    [JsonPropertyName("statusProc")] public WeaponStatusProc? StatusProc { get; set; }
    [JsonPropertyName("shopPrice")] public int? ShopPrice { get; set; }
}

public sealed class EquipmentFileDto
{
    [JsonPropertyName("mysteryChestWeights")] public Dictionary<string, double> MysteryChestWeights { get; set; } = new();
    [JsonPropertyName("weaponCombatProfiles")] public Dictionary<string, WeaponCombatProfileDef> WeaponCombatProfiles { get; set; } = new();
    [JsonPropertyName("items")] public List<EquipmentDef> Items { get; set; } = new();
}

public sealed class SpellDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("shortDesc")] public string ShortDesc { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("hotkeyLabel")] public string HotkeyLabel { get; set; } = "1";
    [JsonPropertyName("geometry")] public string Geometry { get; set; } = "circle_aoe";
    [JsonPropertyName("mpCost")] public int MpCost { get; set; } = 20;
    [JsonPropertyName("cooldown")] public double Cooldown { get; set; } = 3.0;
    [JsonPropertyName("maxLevel")] public int MaxLevel { get; set; } = 5;
    [JsonPropertyName("radius")] public double Radius { get; set; } = 3.5;
    [JsonPropertyName("width")] public double? Width { get; set; }
    [JsonPropertyName("castRange")] public double? CastRange { get; set; }
    [JsonPropertyName("baseMagMult")] public double BaseMagMult { get; set; } = 1.6;
    [JsonPropertyName("magMultPerLevel")] public double MagMultPerLevel { get; set; } = 0.35;
    [JsonPropertyName("upgradeBaseCost")] public int UpgradeBaseCost { get; set; } = 100;
    [JsonPropertyName("slowFactor")] public double? SlowFactor { get; set; }
    [JsonPropertyName("slowDuration")] public double? SlowDuration { get; set; }
    [JsonPropertyName("instantHealPct")] public double? InstantHealPct { get; set; }
    [JsonPropertyName("regenTicks")] public int? RegenTicks { get; set; }
    [JsonPropertyName("regenTickPct")] public double? RegenTickPct { get; set; }
    [JsonPropertyName("regenDuration")] public double? RegenDuration { get; set; }
    [JsonPropertyName("shieldHpPct")] public double? ShieldHpPct { get; set; }
    [JsonPropertyName("shieldDuration")] public double? ShieldDuration { get; set; }
    [JsonPropertyName("dashIframes")] public double? DashIframes { get; set; }
    [JsonPropertyName("color")] public string Color { get; set; } = "#ff6b1a";
    [JsonPropertyName("secondaryColor")] public string SecondaryColor { get; set; } = "#ffd166";
}

public sealed class SpellsFileDto
{
    [JsonPropertyName("order")] public List<string> Order { get; set; } = new();
    [JsonPropertyName("spells")] public List<SpellDef> Spells { get; set; } = new();
}

public sealed class QuestRewardDef
{
    [JsonPropertyName("xp")] public int Xp { get; set; }
    [JsonPropertyName("gold")] public int Gold { get; set; }
    [JsonPropertyName("itemId")] public string? ItemId { get; set; }
}

public sealed class QuestStepDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("objectiveType")] public string ObjectiveType { get; set; } = "talk_npc";
    [JsonPropertyName("targetId")] public string TargetId { get; set; } = "";
    [JsonPropertyName("requiredCount")] public int RequiredCount { get; set; } = 1;
    [JsonPropertyName("targetZoneId")] public string TargetZoneId { get; set; } = "overworld";
    [JsonPropertyName("targetPos")] public Vec2Dto TargetPos { get; set; } = new();
    [JsonPropertyName("overworldPortalPos")] public Vec2Dto? OverworldPortalPos { get; set; }
    [JsonPropertyName("stepReward")] public QuestRewardDef? StepReward { get; set; }
    [JsonPropertyName("onCompleteDialogue")] public List<DialogueLine>? OnCompleteDialogue { get; set; }
}

public sealed class QuestDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("isMain")] public bool IsMain { get; set; }
    [JsonPropertyName("recommendedLevel")] public int RecommendedLevel { get; set; } = 1;
    [JsonPropertyName("summary")] public string Summary { get; set; } = "";
    [JsonPropertyName("steps")] public List<QuestStepDef> Steps { get; set; } = new();
    [JsonPropertyName("completionReward")] public QuestRewardDef CompletionReward { get; set; } = new();
    [JsonPropertyName("acceptDialogue")] public List<DialogueLine>? AcceptDialogue { get; set; }
}

public sealed class QuestDialoguesDto
{
    [JsonPropertyName("intro")] public List<DialogueLine> Intro { get; set; } = new();
    [JsonPropertyName("mayor")] public Dictionary<string, List<DialogueLine>> Mayor { get; set; } = new();
    [JsonPropertyName("sealedDragonLair")] public List<DialogueLine> SealedDragonLair { get; set; } = new();
    [JsonPropertyName("bossDragonPhase2")] public List<DialogueLine> BossDragonPhase2 { get; set; } = new();
    [JsonPropertyName("victory")] public List<DialogueLine> Victory { get; set; } = new();
    [JsonPropertyName("innRestMessage")] public string InnRestMessage { get; set; } = "Vous vous êtes reposé à l'auberge !";
}

public sealed class QuestsFileDto
{
    [JsonPropertyName("quests")] public List<QuestDef> Quests { get; set; } = new();
    [JsonPropertyName("dialogues")] public QuestDialoguesDto Dialogues { get; set; } = new();
}

public sealed class GameDatabase
{
    public OverworldFileDto OverworldFile { get; }
    public OverworldDataDto Overworld => OverworldFile.Overworld;
    public IslandsFileDto IslandsFile { get; }
    public DungeonsFileDto DungeonsFile { get; }
    public Dictionary<string, EnemyDef> Enemies { get; }
    public Dictionary<string, EquipmentDef> Equipment { get; }
    public List<EquipmentDef> EquipmentList { get; }
    public Dictionary<string, List<EquipmentDef>> EquipmentByRarity { get; }
    public Dictionary<string, double> MysteryChestWeights { get; }
    public Dictionary<string, WeaponCombatProfileDef> WeaponProfiles { get; }
    public Dictionary<string, SpellDef> Spells { get; }
    public List<SpellDef> SpellList { get; }
    public Dictionary<string, QuestDef> Quests { get; }
    public List<QuestDef> QuestList { get; }
    public QuestDialoguesDto Dialogues { get; }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private GameDatabase(
        OverworldFileDto overworldFile,
        IslandsFileDto islandsFile,
        DungeonsFileDto dungeonsFile,
        EnemiesFileDto enemiesFile,
        EquipmentFileDto equipmentFile,
        SpellsFileDto spellsFile,
        QuestsFileDto questsFile)
    {
        OverworldFile = overworldFile;
        IslandsFile = islandsFile;
        DungeonsFile = dungeonsFile;
        Enemies = enemiesFile.Enemies;
        EquipmentList = equipmentFile.Items;
        Equipment = EquipmentList.ToDictionary(e => e.Id, StringComparer.Ordinal);
        EquipmentByRarity = new Dictionary<string, List<EquipmentDef>>
        {
            ["common"] = EquipmentList.Where(e => e.Rarity == "common").ToList(),
            ["rare"] = EquipmentList.Where(e => e.Rarity == "rare").ToList(),
            ["epic"] = EquipmentList.Where(e => e.Rarity == "epic").ToList(),
        };
        MysteryChestWeights = equipmentFile.MysteryChestWeights.Count > 0
            ? equipmentFile.MysteryChestWeights
            : new Dictionary<string, double> { ["common"] = 0.55, ["rare"] = 0.35, ["epic"] = 0.10 };
        WeaponProfiles = equipmentFile.WeaponCombatProfiles;
        SpellList = spellsFile.Spells;
        Spells = SpellList.ToDictionary(s => s.Id, StringComparer.Ordinal);
        QuestList = questsFile.Quests;
        Quests = QuestList.ToDictionary(q => q.Id, StringComparer.Ordinal);
        Dialogues = questsFile.Dialogues;
    }

    public static GameDatabase LoadFromDirectory(string dataDirectory)
    {
        T Read<T>(string fileName)
        {
            string full = Path.Combine(dataDirectory, fileName);
            string json = File.ReadAllText(full);
            return JsonSerializer.Deserialize<T>(json, JsonOpts)
                ?? throw new InvalidDataException($"Failed to deserialize {fileName}");
        }

        return new GameDatabase(
            Read<OverworldFileDto>("overworld.json"),
            Read<IslandsFileDto>("islands.json"),
            Read<DungeonsFileDto>("dungeons.json"),
            Read<EnemiesFileDto>("enemies.json"),
            Read<EquipmentFileDto>("equipment.json"),
            Read<SpellsFileDto>("spells.json"),
            Read<QuestsFileDto>("quests.json"));
    }

    public static GameDatabase LoadFromJsonStrings(
        string overworldJson,
        string islandsJson,
        string dungeonsJson,
        string enemiesJson,
        string equipmentJson,
        string spellsJson,
        string questsJson)
    {
        T Parse<T>(string json, string name) =>
            JsonSerializer.Deserialize<T>(json, JsonOpts)
            ?? throw new InvalidDataException($"Failed to deserialize {name}");

        return new GameDatabase(
            Parse<OverworldFileDto>(overworldJson, "overworld.json"),
            Parse<IslandsFileDto>(islandsJson, "islands.json"),
            Parse<DungeonsFileDto>(dungeonsJson, "dungeons.json"),
            Parse<EnemiesFileDto>(enemiesJson, "enemies.json"),
            Parse<EquipmentFileDto>(equipmentJson, "equipment.json"),
            Parse<SpellsFileDto>(spellsJson, "spells.json"),
            Parse<QuestsFileDto>(questsJson, "quests.json"));
    }

    public WeaponCombatProfileDef GetWeaponProfile(string? weaponId)
    {
        if (!string.IsNullOrEmpty(weaponId))
        {
            if (WeaponProfiles.TryGetValue(weaponId, out var p)) return p;
            if (Equipment.TryGetValue(weaponId, out var eq) && eq.CombatProfile != null) return eq.CombatProfile;
        }
        return WeaponProfiles.Values.FirstOrDefault() ?? new WeaponCombatProfileDef();
    }

    public int GetSpellUpgradeCost(string spellId, int currentLevel)
    {
        if (!Spells.TryGetValue(spellId, out var def)) return 100 * currentLevel;
        return def.UpgradeBaseCost * System.Math.Max(1, currentLevel);
    }

    public double GetSpellPower(string spellId, int level, int mag)
    {
        if (!Spells.TryGetValue(spellId, out var def)) return mag;
        double mult = def.BaseMagMult + def.MagMultPerLevel * System.Math.Max(0, level - 1);
        return mag * mult;
    }
}
