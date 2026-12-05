using Felingard.Core.Data;
using Felingard.Core.Math;
using Felingard.Core.Models;
using Felingard.Core.Simulation;
using Xunit;

namespace Felingard.Tests;

public sealed class CoreSimulationTests
{
    private static GameDatabase LoadDatabase()
    {
        // Locate native/Felingard.Godot/data relative to test assembly output
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 6; i++)
        {
            string candidate = Path.Combine(dir, "Felingard.Godot", "data");
            if (Directory.Exists(candidate)) return GameDatabase.LoadFromDirectory(candidate);
            string alt = Path.Combine(dir, "native", "Felingard.Godot", "data");
            if (Directory.Exists(alt)) return GameDatabase.LoadFromDirectory(alt);
            dir = Path.GetFullPath(Path.Combine(dir, ".."));
        }
        throw new DirectoryNotFoundException("Could not locate native/Felingard.Godot/data directory.");
    }

    [Fact]
    public void Database_LoadsAllExportedContent()
    {
        var db = LoadDatabase();
        Assert.True(db.Enemies.Count >= 10);
        Assert.True(db.EquipmentList.Count >= 20);
        Assert.Equal(7, db.SpellList.Count);
        Assert.True(db.QuestList.Count >= 4);
        Assert.True(db.IslandsFile.CoastProfiles.Count == 8);
        Assert.True(db.DungeonsFile.Dungeons.Count >= 2);
    }

    [Fact]
    public void Math2D_TelegraphShapesWorkCorrectly()
    {
        Assert.True(Math2D.IsPointInCircle(1, 0, 0, 0, 2.0));
        Assert.False(Math2D.IsPointInCircle(3, 0, 0, 0, 2.0));
        Assert.True(Math2D.IsPointInCone(2, 0, 0, 0, 0, 3.0, System.Math.PI * 0.5));
        Assert.False(Math2D.IsPointInCone(-2, 0, 0, 0, 0, 3.0, System.Math.PI * 0.5));
        Assert.True(Math2D.IsPointInLine(4, 0.5, 0, 0, 0, 6.0, 2.0));
        Assert.True(Math2D.IsPointInRing(3.0, 0, 0, 0, 2.0, 4.0));
        Assert.False(Math2D.IsPointInRing(0.5, 0, 0, 0, 2.0, 4.0));
    }

    [Fact]
    public void Shoreline_DefaultAnchoragesAreEntirelyOnWater()
    {
        var db = LoadDatabase();
        var shoreline = new ShorelineNavigation(db);
        foreach (string islandId in GameConstants.AllIslandIds)
        {
            var anch = shoreline.GetDefaultAnchorageForIsland(islandId);
            Assert.True(shoreline.IsHullEntirelyOnWater(anch.Position.X, anch.Position.Z, anch.Angle),
                $"Anchorage for island '{islandId}' should be entirely on water.");
        }
    }

    [Fact]
    public void ShipPhysics_AcceleratesSteersAndRespectsCoastlines()
    {
        var db = LoadDatabase();
        var shoreline = new ShorelineNavigation(db);
        var anch = shoreline.GetDefaultAnchorageForIsland("felingard");
        var ship = new ShipState
        {
            Mode = "sailing",
            IsSailing = true,
            X = anch.Position.X,
            Z = anch.Position.Z,
            Angle = anch.Angle,
        };

        for (int i = 0; i < 120; i++)
            ShipPhysics.Step(ship, throttleInput: 1.0, steerInput: 0.25, rawDt: 1.0 / 60.0, shoreline: shoreline);

        Assert.True(ship.Speed > 2.0);
        Assert.True(shoreline.IsHullEntirelyOnWater(ship.X, ship.Z, ship.Angle));
    }

    [Fact]
    public void StatusEffects_BurnTicksAndDodgeExtinguishes()
    {
        var player = new PlayerState { Hp = 100, MaxHp = 100 };
        var events = new List<GameEvent>();
        var rng = new Random(42);

        StatusEffects.Apply(player.ActiveStatuses, player.Hp, 0, 0,
            new WeaponStatusProc { StatusId = "burn", Chance = 1.0, DurationSec = 2.0, Potency = 5 }, events, rng, force: true);
        Assert.True(StatusEffects.HasStatus(player.ActiveStatuses, "burn"));

        int hp = player.Hp;
        int dmg = StatusEffects.TickList(player.ActiveStatuses, ref hp, 0, 0, 0, 0, 0.8, events);
        Assert.Equal(5, dmg);
        Assert.Equal(95, hp);

        bool extinguished = StatusEffects.ReduceBurnOnDodge(player, events);
        Assert.True(extinguished);
        Assert.False(StatusEffects.HasStatus(player.ActiveStatuses, "burn"));
    }

    [Fact]
    public void Progression_LevelUpForgeAndMysteryChest()
    {
        var db = LoadDatabase();
        var player = new PlayerState { Gold = 1000 };
        var events = new List<GameEvent>();
        var rng = new Random(7);

        ProgressionSystem.InitializeStarterEquipment(player, db);
        int baseAtk = player.Stats.Atk;

        int gained = ProgressionSystem.GrantXp(player, db, 500, events);
        Assert.True(gained >= 2);
        Assert.True(player.Stats.Atk > baseAtk);

        string weaponId = player.Equipped["weapon"];
        var (ok, _) = ProgressionSystem.ForgeUpgradeItem(player, db, weaponId, events);
        Assert.True(ok);
        Assert.Equal(1, player.Inventory[weaponId].UpgradeLevel);

        var chestRes = ProgressionSystem.OpenMysteryChest(player, db, rng, events);
        Assert.True(chestRes.ok);
        Assert.NotNull(chestRes.item);
    }

    [Fact]
    public void GameEngine_FullLoopCombatQuestAndSaveLoad()
    {
        var db = LoadDatabase();
        var storage = new MemorySaveStorage();
        var engine = new GameEngine(db, storage, seed: 123);

        engine.StartNewGame();
        // Close intro dialogue
        while (engine.State.Dialogue.Active) engine.AdvanceDialogue();

        Assert.Equal("playing", engine.State.ScreenMode);
        Assert.Equal("overworld", engine.State.ZoneId);
        Assert.True(engine.State.Enemies.Count > 0);

        // Move player right for 1 second
        for (int i = 0; i < 60; i++)
            engine.Step(1.0 / 60.0, new InputState { MoveX = 1.0 });

        // Cast flamepurr spell
        var spellInput = new InputState();
        spellInput.SpellPressed["flamepurr"] = true;
        int mpBefore = engine.State.Player.Mp;
        engine.Step(1.0 / 60.0, spellInput);
        Assert.True(engine.State.Player.Mp < mpBefore);

        // Save and reload into fresh engine
        engine.State.Player.Gold = 777;
        Assert.True(engine.SaveGame());

        var engine2 = new GameEngine(db, storage, seed: 123);
        Assert.True(engine2.LoadSavedGame());
        Assert.Equal(777, engine2.State.Player.Gold);
    }
}
