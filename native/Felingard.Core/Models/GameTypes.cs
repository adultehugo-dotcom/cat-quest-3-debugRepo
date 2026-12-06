using System.Text.Json.Serialization;

namespace Felingard.Core.Models;

public static class GameConstants
{
    public const string SaveFileName = "felingard_save_v1.json";
    public const string OptionsFileName = "felingard_options_v1.json";
    public const string AudioPrefsFileName = "felingard_audio_v1.json";
    public const int MysteryChestCost = 120;
    public const int MaxPlayerLevel = 20;
    public const int MaxSpellLevel = 5;
    public const int MaxForgeUpgradeLevel = 3;
    public const double PlayerRadius = 0.42;
    public const double PlayerMoveSpeed = 7.4;
    public const double DodgeSpeed = 14.5;
    public const double DodgeDuration = 0.28;
    public const double DodgeInvulnDuration = 0.24;
    public const double DodgeCooldown = 0.62;
    public const double OverworldRespawnTime = 45.0;
    public const double MaxDeltaSec = 0.05;

    public static readonly double[] ForgeUpgradeMultipliers = { 1.0, 1.15, 1.32, 1.55 };

    public static readonly string[] AllEquipSlots = { "weapon", "shield", "helmet", "armor", "cape" };
    public static readonly string[] OptionalEquipSlots = { "shield", "cape" };

    public static readonly string[] AllSpellIds =
    {
        "flamepurr", "lightnyan", "freezepaw", "healing_paw",
        "aegis_purr", "pounce_dash", "meteor_paw"
    };

    public static readonly string[] AllIslandIds =
    {
        "felingard", "tropical", "mountain", "mystic",
        "wild", "archipelago", "desert", "volcanic"
    };
}

public readonly record struct Vec2(double X, double Z)
{
    public static readonly Vec2 Zero = new(0, 0);
}

public readonly record struct WorldPoint3D(double X, double Y, double Z);

public sealed class Vec2Dto
{
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("z")] public double Z { get; set; }

    public Vec2 ToVec2() => new(X, Z);
    public static Vec2Dto From(Vec2 v) => new() { X = v.X, Z = v.Z };
}

public sealed class WallRect
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("minX")] public double MinX { get; set; }
    [JsonPropertyName("maxX")] public double MaxX { get; set; }
    [JsonPropertyName("minZ")] public double MinZ { get; set; }
    [JsonPropertyName("maxZ")] public double MaxZ { get; set; }
    [JsonPropertyName("height")] public double? Height { get; set; }
}

public sealed class SafeZoneRect
{
    [JsonPropertyName("name")] public string Name { get; set; } = "Miaou-bourg";
    [JsonPropertyName("minX")] public double MinX { get; set; }
    [JsonPropertyName("maxX")] public double MaxX { get; set; }
    [JsonPropertyName("minZ")] public double MinZ { get; set; }
    [JsonPropertyName("maxZ")] public double MaxZ { get; set; }
}

public sealed class WeaponStatusProc
{
    [JsonPropertyName("statusId")] public string StatusId { get; set; } = "burn";
    [JsonPropertyName("chance")] public double Chance { get; set; }
    [JsonPropertyName("durationSec")] public double DurationSec { get; set; }
    [JsonPropertyName("potency")] public double? Potency { get; set; }
}

public sealed class ActiveStatusEffect
{
    public string Id { get; set; } = "burn";
    public double RemainingSec { get; set; }
    public double DurationSec { get; set; }
    public double Potency { get; set; }
    public double TickAccum { get; set; }
    public string? SourceId { get; set; }
}

public sealed class OwnedEquipment
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; } = 1;
    [JsonPropertyName("upgradeLevel")] public int UpgradeLevel { get; set; }
}

public sealed class PlayerStats
{
    public int Atk { get; set; }
    public int Mag { get; set; }
    public int Def { get; set; }
    public double CritChance { get; set; }
}

public sealed class PlayerState
{
    public double X { get; set; }
    public double Z { get; set; }
    public double Vx { get; set; }
    public double Vz { get; set; }
    public double FacingX { get; set; } = 1;
    public double FacingZ { get; set; } = 1;
    public string Dir8 { get; set; } = "S";
    public double AimAngle { get; set; } = System.Math.PI * 0.5;
    public int Hp { get; set; } = 100;
    public int MaxHp { get; set; } = 100;
    public int Mp { get; set; } = 100;
    public int MaxMp { get; set; } = 100;
    public int Level { get; set; } = 1;
    public int Xp { get; set; }
    public int XpToNext { get; set; } = 80;
    public int Gold { get; set; }
    public Dictionary<string, string> Equipped { get; set; } = new();
    public Dictionary<string, OwnedEquipment> Inventory { get; set; } = new();
    public Dictionary<string, int> SpellLevels { get; set; } = new();
    public Dictionary<string, double> SpellCooldowns { get; set; } = new();
    public int ComboStep { get; set; }
    public double ComboResetTimer { get; set; }
    public double AttackCooldown { get; set; }
    public double AttackAnimTimer { get; set; }
    public double DodgeTimer { get; set; }
    public double DodgeCooldown { get; set; }
    public double InvulnTimer { get; set; }
    public double HitFlashTimer { get; set; }
    public double RegenTimer { get; set; }
    public double RegenTickAccum { get; set; }
    public double ShieldHp { get; set; }
    public double ShieldMaxHp { get; set; }
    public double ShieldTimer { get; set; }
    public bool HasRunicKey { get; set; }
    public PlayerStats Stats { get; set; } = new() { Atk = 14, Mag = 14, Def = 4, CritChance = 0.1 };
    public double DodgeDirX { get; set; } = 1;
    public double DodgeDirZ { get; set; }
    public double KnockbackVx { get; set; }
    public double KnockbackVz { get; set; }
    public double LastMeleeAngle { get; set; }
    public string? LastMeleeWeaponId { get; set; }
    public double ElevationY { get; set; }
    public double VelocityY { get; set; }
    public bool IsGrounded { get; set; } = true;
    public double FacingAngle { get; set; }
    public bool OnShipDeck { get; set; }
    public List<ActiveStatusEffect> ActiveStatuses { get; set; } = new();
    public double PerfectDodgeBuffTimer { get; set; }
    public double SpellCastAnimTimer { get; set; }
    public string? LastSpellCastId { get; set; }
}

public sealed class ShipTransitionState
{
    public string Kind { get; set; } = "boarding"; // boarding | docking | disembarking
    public double Elapsed { get; set; }
    public double Duration { get; set; } = 0.42;
    public string TargetIslandId { get; set; } = "felingard";
    public Vec2 ShipStartPos { get; set; }
    public Vec2 ShipTargetPos { get; set; }
    public double ShipStartAngle { get; set; }
    public double ShipTargetAngle { get; set; }
    public Vec2 HeroStartPos { get; set; }
    public double HeroStartY { get; set; }
    public Vec2 HeroTargetPos { get; set; }
    public double HeroTargetY { get; set; }
    public double ArcHeight { get; set; } = 1.95;
    public Vec2? LandingPos { get; set; }
}

public sealed class ShipDisembarkStatus
{
    public bool CanDisembark { get; set; }
    public string? NearestIslandId { get; set; }
    public double CoastDistance { get; set; } = double.PositiveInfinity;
    public string CoastKind { get; set; } = "beach";
    public string? Reason { get; set; }
    public Vec2? LandingPos { get; set; }
    public Vec2? ShorePoint { get; set; }
}

public sealed class ShipState
{
    public string Mode { get; set; } = "parked"; // parked | boarding | sailing | docking | disembarking
    public bool IsSailing { get; set; }
    public double X { get; set; }
    public double Z { get; set; }
    public double Angle { get; set; }
    public double Vx { get; set; }
    public double Vz { get; set; }
    public double Speed { get; set; }
    public double AngularVelocity { get; set; }
    public double Rudder { get; set; }
    public double Roll { get; set; }
    public double Pitch { get; set; }
    public double BobPhase { get; set; }
    public double BobY { get; set; }
    public double WakeIntensity { get; set; }
    public double ReverseEngageTimer { get; set; }
    public bool IsCollidingShore { get; set; }
    public string? NearestCoastIslandId { get; set; } = "felingard";
    public string? DockedIslandId { get; set; } = "felingard";
    public ShipTransitionState? Transition { get; set; }
    public ShipDisembarkStatus DisembarkStatus { get; set; } = new();
    public int HullHp { get; set; } = 200;
    public int MaxHullHp { get; set; } = 200;
    public int Ammo { get; set; } = 12;
    public int MaxAmmo { get; set; } = 12;

    // Realistic grand galleon maritime telemetry (wind, sails, leeway drift, wave swell, hull creak)
    public double WindAngle { get; set; } = 0.72;
    public double WindStrength { get; set; } = 0.78;
    public double SailEfficiency { get; set; } = 0.90;
    public double SailYardAngle { get; set; }
    public double SailBillow { get; set; } = 0.45;
    public double LateralDrift { get; set; }
    public double SpeedKnots { get; set; }
    public double HullStress { get; set; }
    public double SailSnapCooldown { get; set; }
    public double HullCreakCooldown { get; set; }
    public double LanternSwingX { get; set; }
    public double LanternSwingZ { get; set; }
}

public sealed class DungeonTransitionState
{
    public string Phase { get; set; } = "entering"; // entering | exiting
    public double Elapsed { get; set; }
    public double Duration { get; set; } = 1.40;
    public string TargetZoneId { get; set; } = "overworld";
    public Vec2? TargetSpawn { get; set; }
    public double StartX { get; set; }
    public double StartZ { get; set; }
    public double PortalX { get; set; }
    public double PortalZ { get; set; }
    public string AccentColor { get; set; } = "#7c3aed";
    public bool IsDungeonEntry { get; set; } = true;
}

public sealed class EnemyInstance
{
    public string Id { get; set; } = "";
    public string TypeId { get; set; } = "slime_yarn";
    public string Name { get; set; } = "";
    public int Level { get; set; } = 1;
    public double X { get; set; }
    public double Z { get; set; }
    public double HomeX { get; set; }
    public double HomeZ { get; set; }
    public double FacingX { get; set; } = 1;
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public double Radius { get; set; } = 0.65;
    public string State { get; set; } = "idle"; // disguised | reveal | idle | chase | windup | recover | staggered | dead
    public double StateTimer { get; set; }
    public double AttackCooldown { get; set; }
    public double SlowTimer { get; set; }
    public double HitFlashTimer { get; set; }
    public int Phase { get; set; } = 1;
    public bool IsBoss { get; set; }
    public double RespawnTimer { get; set; }
    public double Vx { get; set; }
    public double Vz { get; set; }
    public double KnockbackVx { get; set; }
    public double KnockbackVz { get; set; }
    public int AttackPatternIndex { get; set; }
    public string? ActivePatternId { get; set; }
    public double ActiveLungeAngle { get; set; }
    public double ActiveLungeDist { get; set; }
    public bool Aggroed { get; set; }
    public List<ActiveStatusEffect> ActiveStatuses { get; set; } = new();
    public double Stagger { get; set; }
    public double MaxStagger { get; set; } = 100;
    public double StaggeredTimer { get; set; }
    public double StaggerDecayDelay { get; set; }
    public double DeathTimer { get; set; }
    public double DeathDuration { get; set; } = 0.85;
    public double SeedPhase { get; set; }
    public double ElevationY { get; set; }
    public double VelocityY { get; set; }
    public bool IsGrounded { get; set; } = true;
    public double FacingAngle { get; set; }
}

public sealed class TelegraphZone
{
    public string Id { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string Shape { get; set; } = "circle"; // circle | cone | line | ring
    public double X { get; set; }
    public double Z { get; set; }
    public double Angle { get; set; }
    public double Radius { get; set; }
    public double InnerRadius { get; set; }
    public double Width { get; set; } = 2.0;
    public double ArcAngle { get; set; } = System.Math.PI * 0.5;
    public double Elapsed { get; set; }
    public double Duration { get; set; } = 1.0;
    public int Damage { get; set; }
    public string Color { get; set; } = "#ff3b30";
    public string Element { get; set; } = "physical";
    public bool Resolved { get; set; }
    public string? PatternId { get; set; }
    public string? OwnerTypeId { get; set; }
    public WeaponStatusProc? StatusProc { get; set; }
    public bool PerfectDodged { get; set; }
}

public sealed class PlayerProjectile
{
    public string Id { get; set; } = "";
    public string WeaponId { get; set; } = "";
    public double X { get; set; }
    public double Z { get; set; }
    public double Vx { get; set; }
    public double Vz { get; set; }
    public double Speed { get; set; } = 18.0;
    public double Radius { get; set; } = 0.45;
    public double DistanceTraveled { get; set; }
    public double MaxRange { get; set; } = 11.0;
    public int Damage { get; set; }
    public bool IsCrit { get; set; }
    public double Knockback { get; set; }
    public double StaggerPower { get; set; }
    public int MpGain { get; set; } = 6;
    public WeaponStatusProc? StatusProc { get; set; }
    public string Color { get; set; } = "#ffdd55";
}

public sealed class EnemyProjectile
{
    public string Id { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string OwnerTypeId { get; set; } = "";
    public string Kind { get; set; } = "dagger";
    public double X { get; set; }
    public double Z { get; set; }
    public double Vx { get; set; }
    public double Vz { get; set; }
    public double Speed { get; set; } = 11.0;
    public double Radius { get; set; } = 0.45;
    public double DistanceTraveled { get; set; }
    public double MaxRange { get; set; } = 14.0;
    public double Age { get; set; }
    public double MaxAge { get; set; } = 3.5;
    public int Damage { get; set; }
    public string Color { get; set; } = "#ff5e14";
    public WeaponStatusProc? StatusProc { get; set; }
}

public sealed class HazardZone
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "slime_puddle";
    public double X { get; set; }
    public double Z { get; set; }
    public double Radius { get; set; } = 2.0;
    public double Elapsed { get; set; }
    public double Duration { get; set; } = 5.0;
    public double TickInterval { get; set; } = 0.6;
    public double TickAccum { get; set; }
    public int DamagePerTick { get; set; } = 6;
    public double SlowFactor { get; set; }
    public string Color { get; set; } = "#4ade80";
    public WeaponStatusProc? StatusProc { get; set; }
}

public sealed class LootDrop
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "gold"; // gold | xp
    public int Amount { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public double Vx { get; set; }
    public double Vy { get; set; }
    public double Vz { get; set; }
    public double Age { get; set; }
    public double CollectDelay { get; set; } = 0.25;
    public double MagnetRange { get; set; } = 4.6;
}

public sealed class ActiveSpellEffect
{
    public string Id { get; set; } = "";
    public string SpellId { get; set; } = "flamepurr";
    public double X { get; set; }
    public double Z { get; set; }
    public double Angle { get; set; }
    public double Radius { get; set; }
    public double Width { get; set; }
    public double Elapsed { get; set; }
    public double Duration { get; set; } = 0.65;
    public double? TargetX { get; set; }
    public double? TargetZ { get; set; }
    public int WavesRemaining { get; set; }
    public int TotalWaves { get; set; }
    public double WaveInterval { get; set; } = 0.35;
    public double NextWaveTimer { get; set; }
    public int WaveDamage { get; set; }
    public bool IsCrit { get; set; }
    public int SpellLevel { get; set; } = 1;
}

public sealed class ChestInstance
{
    public string Id { get; set; } = "";
    public string ZoneId { get; set; } = "overworld";
    public double X { get; set; }
    public double Z { get; set; }
    public string Tier { get; set; } = "wood";
    public string Label { get; set; } = "Ouvrir le coffre";
    public bool Opened { get; set; }
    public bool Locked { get; set; }
    public string? LockedUntilBossDefeated { get; set; }
    public int Gold { get; set; }
    public string? GuaranteedItemId { get; set; }
    public bool GrantsRunicKey { get; set; }
}

public sealed class HealingCrystalInstance
{
    public string Id { get; set; } = "";
    public double X { get; set; }
    public double Z { get; set; }
    public string Label { get; set; } = "Cristal de soin";
    public bool Used { get; set; }
}

public sealed class TrapInstance
{
    public string Id { get; set; } = "";
    public double X { get; set; }
    public double Z { get; set; }
    public double Radius { get; set; }
    public double Interval { get; set; }
    public double WindupDuration { get; set; }
    public int Damage { get; set; }
    public double Timer { get; set; }
}

public sealed class Interactable
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Label { get; set; } = "";
    public double X { get; set; }
    public double Z { get; set; }
    public double Radius { get; set; } = 2.6;
    public string ZoneId { get; set; } = "overworld";
    public string? TargetZoneId { get; set; }
    public Vec2? TargetSpawn { get; set; }
    public int? RecommendedLevel { get; set; }
    public bool RequiresRunicKey { get; set; }
    public string? NpcId { get; set; }
    public string? ChestId { get; set; }
    public string? CrystalId { get; set; }
    public bool Disabled { get; set; }
}

public sealed class CompanionState
{
    public double X { get; set; }
    public double Y { get; set; } = 1.25;
    public double Z { get; set; }
    public string Mode { get; set; } = "follow";
    public double HoverPhase { get; set; }
    public string? CalloutText { get; set; }
    public double CalloutTimer { get; set; }
}

public sealed class QuestProgress
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "available"; // available | active | completed
    [JsonPropertyName("stepIndex")] public int StepIndex { get; set; }
    [JsonPropertyName("counter")] public int Counter { get; set; }
}

public sealed class DialogueLine
{
    [JsonPropertyName("speaker")] public string Speaker { get; set; } = "";
    [JsonPropertyName("portraitId")] public string PortraitId { get; set; } = "miaou_sprit";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

public sealed class DialogueState
{
    public bool Active { get; set; }
    public List<DialogueLine> Lines { get; set; } = new();
    public int CurrentIndex { get; set; }
    public string OnCompleteAction { get; set; } = "none";
}

public sealed class BestiaryEntryProgress
{
    [JsonPropertyName("defeatedCount")] public int DefeatedCount { get; set; }
    [JsonPropertyName("unlocked")] public bool Unlocked { get; set; }
}

public sealed class RunStats
{
    [JsonPropertyName("playTimeSec")] public double PlayTimeSec { get; set; }
    [JsonPropertyName("enemiesDefeated")] public int EnemiesDefeated { get; set; }
    [JsonPropertyName("chestsOpened")] public int ChestsOpened { get; set; }
}

public sealed class QuestTargetMarker
{
    public string QuestId { get; set; } = "";
    public string Label { get; set; } = "";
    public string ZoneId { get; set; } = "overworld";
    public double X { get; set; }
    public double Z { get; set; }
    public bool IsPortalRedirect { get; set; }
}

public sealed class InputState
{
    public double MoveX { get; set; }
    public double MoveZ { get; set; }
    public bool AttackPressed { get; set; }
    public bool AttackHeld { get; set; }
    public bool DodgePressed { get; set; }
    public bool InteractPressed { get; set; }
    public Dictionary<string, bool> SpellPressed { get; set; } = new();
    public Vec2? AimWorldPos { get; set; }
    public bool UsingPointerAim { get; set; }
    public bool ToggleInventoryPressed { get; set; }
    public bool ToggleMapPressed { get; set; }
    public bool PausePressed { get; set; }
    public bool ConfirmPressed { get; set; }
}

public sealed class GameEvent
{
    public string Type { get; set; } = "";
    public double X { get; set; }
    public double Z { get; set; }
    public double Angle { get; set; }
    public double Radius { get; set; }
    public double Value { get; set; }
    public string? Text { get; set; }
    public bool IsCrit { get; set; }
    public string? SpellId { get; set; }
    public string? ZoneId { get; set; }
    public string? IslandId { get; set; }
    public string? EnemyId { get; set; }
    public string? EnemyTypeId { get; set; }
    public string? ItemId { get; set; }
    public int ItemLevel { get; set; }
    public int ComboStep { get; set; }
    public string? Color { get; set; }
    public string? SfxId { get; set; }
    public string? StatusId { get; set; }
}

public sealed class GameState
{
    public string ScreenMode { get; set; } = "title"; // title | playing | paused | defeat | victory
    public string ActiveModal { get; set; } = "none"; // none | inventory | map | quests | forge | pause | bestiary
    public string ZoneId { get; set; } = "overworld";
    public string IslandId { get; set; } = "felingard";
    public double ElapsedTime { get; set; }
    public double HitstopTimer { get; set; }
    public DungeonTransitionState? DungeonTransition { get; set; }
    public PlayerState Player { get; set; } = new();
    public ShipState Ship { get; set; } = new();
    public CompanionState Companion { get; set; } = new();
    public List<EnemyInstance> Enemies { get; set; } = new();
    public List<TelegraphZone> Telegraphs { get; set; } = new();
    public List<PlayerProjectile> PlayerProjectiles { get; set; } = new();
    public List<EnemyProjectile> EnemyProjectiles { get; set; } = new();
    public List<HazardZone> HazardZones { get; set; } = new();
    public List<LootDrop> LootDrops { get; set; } = new();
    public List<ActiveSpellEffect> ActiveSpellEffects { get; set; } = new();
    public List<ChestInstance> Chests { get; set; } = new();
    public List<HealingCrystalInstance> HealingCrystals { get; set; } = new();
    public List<TrapInstance> Traps { get; set; } = new();
    public List<Interactable> Interactables { get; set; } = new();
    public Interactable? NearbyInteractable { get; set; }
    public Dictionary<string, QuestProgress> Quests { get; set; } = new();
    public string? TrackedQuestId { get; set; } = "main_dragon_blood";
    public QuestTargetMarker? QuestMarker { get; set; }
    public DialogueState Dialogue { get; set; } = new();
    public HashSet<string> OpenedChestIds { get; set; } = new();
    public HashSet<string> DefeatedBossIds { get; set; } = new();
    public Dictionary<string, BestiaryEntryProgress> Bestiary { get; set; } = new();
    public RunStats RunStats { get; set; } = new();
    public bool HasSaveFile { get; set; }
    public string? LastToastText { get; set; }
    public double LastToastTimer { get; set; }
}
