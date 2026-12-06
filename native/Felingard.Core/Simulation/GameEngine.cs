using Felingard.Core.Data;
using Felingard.Core.Math;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public sealed class GameEngine
{
    public GameDatabase Db { get; }
    public ShorelineNavigation Shoreline { get; }
    public ISaveStorage Storage { get; }
    public GameState State { get; }

    private readonly List<GameEvent> _events = new();
    private readonly Random _rng;

    public GameEngine(GameDatabase db, ISaveStorage? storage = null, int? seed = null)
    {
        Db = db;
        Shoreline = new ShorelineNavigation(db);
        Storage = storage ?? new MemorySaveStorage();
        _rng = seed.HasValue ? new Random(seed.Value) : new Random();
        State = new GameState
        {
            ScreenMode = "title",
            HasSaveFile = SaveSystem.HasSave(Storage),
        };
        InitializeShipAtIsland("felingard");
        ProgressionSystem.InitializeStarterEquipment(State.Player, Db);
        QuestSystem.InitializeQuests(State, Db);
        LoadZone("overworld", Db.Overworld.PlayerStart.ToVec2(), emitEvent: false);
    }

    public List<GameEvent> ConsumeEvents()
    {
        if (_events.Count == 0) return new List<GameEvent>();
        var copy = new List<GameEvent>(_events);
        _events.Clear();
        return copy;
    }

    public void StartNewGame()
    {
        State.ScreenMode = "playing";
        State.ActiveModal = "none";
        State.ZoneId = "overworld";
        State.IslandId = "felingard";
        State.ElapsedTime = 0;
        State.HitstopTimer = 0;
        State.OpenedChestIds.Clear();
        State.DefeatedBossIds.Clear();
        State.Bestiary.Clear();
        State.RunStats = new RunStats();

        var p = State.Player;
        p.Level = 1;
        p.Xp = 0;
        p.Gold = 50;
        p.HasRunicKey = false;
        p.ActiveStatuses.Clear();
        p.ShieldHp = 0;
        p.ShieldTimer = 0;
        p.RegenTimer = 0;
        p.PerfectDodgeBuffTimer = 0;
        ProgressionSystem.InitializeStarterEquipment(p, Db);
        QuestSystem.InitializeQuests(State, Db);
        InitializeShipAtIsland("felingard");
        LoadZone("overworld", Db.Overworld.PlayerStart.ToVec2());

        if (Db.Dialogues.Intro.Count > 0)
        {
            State.Dialogue = new DialogueState
            {
                Active = true,
                Lines = Db.Dialogues.Intro.ToList(),
                CurrentIndex = 0,
                OnCompleteAction = "none",
            };
        }
        SaveSystem.Save(State, Storage);
    }

    public bool LoadSavedGame()
    {
        var data = SaveSystem.Load(Storage);
        if (data == null)
        {
            StartNewGame();
            return false;
        }
        SaveSystem.ApplyToState(data, State, Db, Shoreline);
        State.ScreenMode = "playing";
        State.ActiveModal = "none";
        State.Dialogue = new DialogueState();
        string targetZone = data.ZoneId == "overworld" || Db.DungeonsFile.Dungeons.ContainsKey(data.ZoneId)
            ? data.ZoneId
            : "overworld";
        LoadZone(targetZone, data.PlayerPos.ToVec2());
        ShowToast("Partie chargée !");
        return true;
    }

    public bool SaveGame()
    {
        bool ok = SaveSystem.Save(State, Storage);
        if (ok) ShowToast("Partie sauvegardée !");
        return ok;
    }

    public void RespawnAtVillage()
    {
        State.ScreenMode = "playing";
        State.ActiveModal = "none";
        State.IslandId = "felingard";
        State.Player.Hp = State.Player.MaxHp;
        State.Player.Mp = State.Player.MaxMp;
        State.Player.ActiveStatuses.Clear();
        State.Player.InvulnTimer = 1.5;
        State.Ship.Mode = "parked";
        State.Ship.IsSailing = false;
        State.Ship.Transition = null;
        LoadZone("overworld", Db.Overworld.PlayerStart.ToVec2());
        ShowToast("De retour à Miaou-bourg !");
    }

    public void ReturnToTitle()
    {
        State.ScreenMode = "title";
        State.ActiveModal = "none";
        State.Dialogue = new DialogueState();
        State.HasSaveFile = SaveSystem.HasSave(Storage);
    }

    public void ToggleModal(string modal)
    {
        if (State.ScreenMode != "playing" && State.ScreenMode != "paused") return;
        if (State.Dialogue.Active) return;

        if (modal == "pause")
        {
            if (State.ActiveModal != "none")
            {
                State.ActiveModal = "none";
                State.ScreenMode = "playing";
            }
            else if (State.ScreenMode == "paused")
            {
                State.ScreenMode = "playing";
            }
            else
            {
                State.ScreenMode = "paused";
                State.ActiveModal = "pause";
            }
            return;
        }

        if (State.ActiveModal == modal)
        {
            State.ActiveModal = "none";
            State.ScreenMode = "playing";
        }
        else
        {
            State.ActiveModal = modal;
            State.ScreenMode = "playing";
        }
    }

    public void AdvanceDialogue()
    {
        if (!State.Dialogue.Active) return;
        State.Dialogue.CurrentIndex++;
        if (State.Dialogue.CurrentIndex >= State.Dialogue.Lines.Count)
        {
            string action = State.Dialogue.OnCompleteAction;
            State.Dialogue.Active = false;
            State.Dialogue.Lines.Clear();
            State.Dialogue.CurrentIndex = 0;
            State.Dialogue.OnCompleteAction = "none";

            if (action == "victory")
                State.ScreenMode = "victory";
        }
    }

    // --- UI Action Helpers ---
    public bool EquipItem(string itemId) => ProgressionSystem.EquipItem(State.Player, Db, itemId);
    public bool UnequipSlot(string slot) => ProgressionSystem.UnequipSlot(State.Player, Db, slot);
    public (bool ok, string msg) ForgeUpgrade(string itemId)
    {
        var res = ProgressionSystem.ForgeUpgradeItem(State.Player, Db, itemId, _events);
        ShowToast(res.message);
        return res;
    }
    public (bool ok, string msg, GrantEquipmentResult? item) BuyArmoryItem(string itemId)
    {
        var res = ProgressionSystem.BuyArmoryItem(State.Player, Db, itemId, _events);
        ShowToast(res.message);
        return res;
    }
    public (bool ok, string msg, GrantEquipmentResult? item) OpenMysteryChest()
    {
        var res = ProgressionSystem.OpenMysteryChest(State.Player, Db, _rng, _events);
        ShowToast(res.message);
        return res;
    }
    public (bool ok, string msg) UpgradeSpell(string spellId)
    {
        var res = ProgressionSystem.UpgradeSpell(State.Player, Db, spellId, _events);
        ShowToast(res.message);
        return res;
    }
    public bool AcceptQuest(string questId) => QuestSystem.AcceptQuest(State, Db, questId, _events);
    public void TrackQuest(string questId)
    {
        if (State.Quests.ContainsKey(questId))
        {
            State.TrackedQuestId = questId;
            QuestSystem.UpdateQuestMarker(State, Db);
        }
    }

    public void InitializeShipAtIsland(string islandId)
    {
        var anch = Shoreline.GetDefaultAnchorageForIsland(islandId);
        State.Ship.Mode = "parked";
        State.Ship.IsSailing = false;
        State.Ship.X = anch.Position.X;
        State.Ship.Z = anch.Position.Z;
        State.Ship.Angle = anch.Angle;
        State.Ship.Vx = 0;
        State.Ship.Vz = 0;
        State.Ship.Speed = 0;
        State.Ship.AngularVelocity = 0;
        State.Ship.Rudder = 0;
        State.Ship.DockedIslandId = islandId;
        State.Ship.NearestCoastIslandId = islandId;
        State.Ship.Transition = null;
    }

    public void LoadZone(string zoneId, Vec2? spawnOpt = null, bool emitEvent = true)
    {
        State.ZoneId = zoneId;
        State.Enemies.Clear();
        State.Telegraphs.Clear();
        State.PlayerProjectiles.Clear();
        State.EnemyProjectiles.Clear();
        State.HazardZones.Clear();
        State.LootDrops.Clear();
        State.ActiveSpellEffects.Clear();
        State.Chests.Clear();
        State.HealingCrystals.Clear();
        State.Traps.Clear();
        State.Interactables.Clear();

        if (zoneId == "overworld")
        {
            var spawn = spawnOpt ?? Db.Overworld.PlayerStart.ToVec2();
            State.Player.X = spawn.X;
            State.Player.Z = spawn.Z;
            State.Player.ElevationY = 0;
            State.Player.OnShipDeck = false;
            PopulateOverworldEntitiesForIsland(State.IslandId);
        }
        else if (Db.DungeonsFile.Dungeons.TryGetValue(zoneId, out var dDef))
        {
            var spawn = spawnOpt ?? dDef.PlayerSpawn.ToVec2();
            State.Player.X = spawn.X;
            State.Player.Z = spawn.Z;
            State.Player.ElevationY = 0;
            State.Player.OnShipDeck = false;

            foreach (var sp in dDef.Spawns)
            {
                if (Db.Enemies.TryGetValue(sp.TypeId, out var eDef))
                {
                    if (eDef.IsBoss && State.DefeatedBossIds.Contains(eDef.TypeId)) continue;
                    State.Enemies.Add(CreateEnemyInstance(sp, eDef));
                }
            }
            foreach (var ch in dDef.Chests) AddChestAndInteractable(ch);
            foreach (var cr in dDef.HealingCrystals)
            {
                State.HealingCrystals.Add(new HealingCrystalInstance { Id = cr.Id, X = cr.X, Z = cr.Z, Label = cr.Label });
                State.Interactables.Add(new Interactable { Id = $"int_{cr.Id}", Type = "healing_crystal", Label = cr.Label, X = cr.X, Z = cr.Z, Radius = 2.4, ZoneId = zoneId, CrystalId = cr.Id });
            }
            foreach (var tr in dDef.Traps)
            {
                State.Traps.Add(new TrapInstance { Id = tr.Id, X = tr.X, Z = tr.Z, Radius = tr.Radius, Interval = tr.Interval, WindupDuration = tr.WindupDuration, Damage = tr.Damage, Timer = tr.InitialDelay });
            }
            var ex = dDef.ExitPortal;
            State.Interactables.Add(new Interactable
            {
                Id = ex.Id,
                Type = "dungeon_exit",
                Label = ex.Label,
                X = ex.X,
                Z = ex.Z,
                Radius = ex.Radius,
                ZoneId = zoneId,
                TargetZoneId = ex.TargetZoneId,
                TargetSpawn = ex.TargetSpawn.ToVec2(),
            });
        }

        State.Companion.X = State.Player.X - 1.2;
        State.Companion.Z = State.Player.Z + 0.8;
        QuestSystem.UpdateQuestMarker(State, Db);

        if (emitEvent)
            _events.Add(new GameEvent { Type = "zone_changed", ZoneId = zoneId, IslandId = State.IslandId, X = State.Player.X, Z = State.Player.Z });
    }

    public void SwitchActiveIsland(string islandId)
    {
        if (State.ZoneId != "overworld" || State.IslandId == islandId) return;
        State.IslandId = islandId;
        State.Enemies.Clear();
        State.Telegraphs.Clear();
        State.Chests.Clear();
        State.Interactables.Clear();
        PopulateOverworldEntitiesForIsland(islandId);
        var profile = Shoreline.GetProfile(islandId);
        ShowToast($"Bienvenue sur {profile.Name} !");
        _events.Add(new GameEvent { Type = "island_changed", IslandId = islandId, ZoneId = "overworld" });
    }

    private void PopulateOverworldEntitiesForIsland(string islandId)
    {
        if (islandId == "felingard")
        {
            foreach (var b in Db.Overworld.Buildings)
            {
                if (!string.IsNullOrEmpty(b.InteractableType))
                {
                    State.Interactables.Add(new Interactable
                    {
                        Id = $"int_{b.Id}",
                        Type = b.InteractableType,
                        Label = b.InteractLabel ?? b.Name,
                        X = b.InteractX,
                        Z = b.InteractZ,
                        Radius = 2.8,
                        ZoneId = "overworld",
                    });
                }
            }
            foreach (var npc in Db.Overworld.Npcs)
            {
                State.Interactables.Add(new Interactable
                {
                    Id = $"npc_{npc.Id}",
                    Type = "npc",
                    Label = npc.InteractLabel,
                    X = npc.X,
                    Z = npc.Z,
                    Radius = 2.6,
                    ZoneId = "overworld",
                    NpcId = npc.Id,
                });
            }
            foreach (var portal in Db.Overworld.DungeonPortals) AddPortalInteractable(portal);
            foreach (var camp in Db.Overworld.Camps)
            {
                foreach (var sp in camp.Spawns)
                    if (Db.Enemies.TryGetValue(sp.TypeId, out var eDef))
                        State.Enemies.Add(CreateEnemyInstance(sp, eDef));
            }
            foreach (var ch in Db.Overworld.Chests) AddChestAndInteractable(ch);
        }
        else if (Db.IslandsFile.NewIslands.TryGetValue(islandId, out var island))
        {
            foreach (var camp in island.Camps)
            {
                foreach (var sp in camp.Spawns)
                    if (Db.Enemies.TryGetValue(sp.TypeId, out var eDef))
                        State.Enemies.Add(CreateEnemyInstance(sp, eDef));
            }
            foreach (var ch in island.Chests) AddChestAndInteractable(ch);
            if (island.DungeonPortals != null)
            {
                foreach (var portal in island.DungeonPortals) AddPortalInteractable(portal);
            }
        }
    }

    private void AddPortalInteractable(DungeonPortalDef portal)
    {
        State.Interactables.Add(new Interactable
        {
            Id = portal.Id,
            Type = "dungeon_portal",
            Label = portal.Label,
            X = portal.X,
            Z = portal.Z,
            Radius = portal.Radius,
            ZoneId = "overworld",
            TargetZoneId = portal.TargetZoneId,
            TargetSpawn = portal.TargetSpawn.ToVec2(),
            RecommendedLevel = portal.RecommendedLevel,
            RequiresRunicKey = portal.RequiresRunicKey,
        });
    }

    private void AddChestAndInteractable(ChestDef ch)
    {
        bool opened = State.OpenedChestIds.Contains(ch.Id);
        bool locked = !string.IsNullOrEmpty(ch.LockedUntilBossDefeated) && !State.DefeatedBossIds.Contains(ch.LockedUntilBossDefeated);
        State.Chests.Add(new ChestInstance
        {
            Id = ch.Id,
            ZoneId = ch.ZoneId,
            X = ch.X,
            Z = ch.Z,
            Tier = ch.Tier,
            Label = ch.Label,
            Opened = opened,
            Locked = locked,
            LockedUntilBossDefeated = ch.LockedUntilBossDefeated,
            Gold = ch.Loot.Gold,
            GuaranteedItemId = ch.Loot.GuaranteedItemId,
            GrantsRunicKey = ch.Loot.GrantsRunicKey,
        });
        if (!opened)
        {
            State.Interactables.Add(new Interactable
            {
                Id = $"int_{ch.Id}",
                Type = "chest",
                Label = ch.Label,
                X = ch.X,
                Z = ch.Z,
                Radius = 2.4,
                ZoneId = ch.ZoneId,
                ChestId = ch.Id,
            });
        }
    }

    private EnemyInstance CreateEnemyInstance(EnemySpawnDef sp, EnemyDef def)
    {
        return new EnemyInstance
        {
            Id = sp.Id,
            TypeId = def.TypeId,
            Name = def.Name,
            Level = sp.LevelOverride ?? def.Level,
            X = sp.X,
            Z = sp.Z,
            HomeX = sp.X,
            HomeZ = sp.Z,
            Hp = def.MaxHp,
            MaxHp = def.MaxHp,
            Radius = def.Radius,
            IsBoss = def.IsBoss,
            MaxStagger = def.MaxStagger ?? (def.IsBoss ? 140 : 60),
            SeedPhase = _rng.NextDouble() * Math2D.TwoPi,
        };
    }

    public void Step(double rawDt, InputState input)
    {
        double dt = Math2D.Clamp(rawDt, 0.0, GameConstants.MaxDeltaSec);
        if (State.LastToastTimer > 0)
        {
            State.LastToastTimer = System.Math.Max(0, State.LastToastTimer - dt);
            if (State.LastToastTimer <= 0) State.LastToastText = null;
        }

        if (input.PausePressed) ToggleModal("pause");
        if (State.ScreenMode != "playing") return;

        if (State.Dialogue.Active)
        {
            if (input.ConfirmPressed || input.InteractPressed || input.AttackPressed)
                AdvanceDialogue();
            return;
        }

        if (input.ToggleInventoryPressed) { ToggleModal("inventory"); return; }
        if (input.ToggleMapPressed) { ToggleModal("map"); return; }
        if (State.ActiveModal != "none") return;

        State.ElapsedTime += dt;
        State.RunStats.PlayTimeSec += dt;

        if (State.HitstopTimer > 0)
        {
            State.HitstopTimer = System.Math.Max(0, State.HitstopTimer - dt);
            return;
        }

        if (State.DungeonTransition != null)
        {
            StepDungeonTransition(dt);
            StepCompanion(dt);
            return;
        }

        StepPlayerTimers(dt);

        if (State.ZoneId == "overworld" && State.Ship.Mode != "parked")
        {
            StepShipModes(dt, input);
        }
        else
        {
            if (State.ZoneId == "overworld")
                ShipPhysics.UpdateIdleBobbing(State.Ship, dt, State.ElapsedTime);
            StepOnFootPlayer(dt, input);
        }

        StepCompanion(dt);
        StepDungeonTraps(dt);
        EnemyAISystem.StepEnemies(State, Db, Shoreline, dt, _events, _rng);
        CombatSystem.UpdateProjectilesAndLoot(State, Db, dt, _events, _rng);
        UpdateNearbyInteractable();

        if (input.InteractPressed)
            HandleInteract();
    }

    private void StepDungeonTransition(double dt)
    {
        var tr = State.DungeonTransition;
        if (tr == null) return;
        var p = State.Player;
        tr.Elapsed += dt;
        double u = Math2D.Clamp(tr.Elapsed / System.Math.Max(0.1, tr.Duration), 0.0, 1.0);

        if (tr.Phase == "entering")
        {
            // Heroic stride toward the portal arch, then descending proudly into the arcane mist & runic lightning
            double walkU = Math2D.Clamp(u / 0.58, 0.0, 1.0);
            double easeWalk = walkU * walkU * (3.0 - 2.0 * walkU);
            p.X = Math2D.Lerp(tr.StartX, tr.PortalX, easeWalk);
            p.Z = Math2D.Lerp(tr.StartZ, tr.PortalZ, easeWalk);
            double dx = tr.PortalX - tr.StartX;
            double dz = tr.PortalZ - tr.StartZ;
            p.Vx = walkU < 0.95 ? dx * 1.4 : 0.0;
            p.Vz = walkU < 0.95 ? dz * 1.4 : 0.0;
            if (System.Math.Abs(dx) > 0.05) p.FacingX = dx >= 0 ? 1 : -1;
            if (System.Math.Abs(dz) > 0.05) p.FacingZ = dz >= 0 ? 1 : -1;
            if (dx * dx + dz * dz > 0.01) p.FacingAngle = System.Math.Atan2(dz, dx);

            double descU = Math2D.Clamp((u - 0.35) / 0.65, 0.0, 1.0);
            double baseY = State.ZoneId == "overworld" ? Shoreline.GetIslandTerrainHeight(State.IslandId, p.X, p.Z) : 0.0;
            p.ElevationY = baseY - descU * descU * 1.55;

            if (u >= 1.0)
            {
                string nextZone = tr.TargetZoneId;
                Vec2? nextSpawn = tr.TargetSpawn;
                LoadZone(nextZone, nextSpawn, emitEvent: true);

                double spawnX = State.Player.X;
                double spawnZ = State.Player.Z;
                double baseAfter = State.ZoneId == "overworld" ? Shoreline.GetIslandTerrainHeight(State.IslandId, spawnX, spawnZ) : 0.0;
                tr.Phase = "exiting";
                tr.Elapsed = 0.0;
                tr.Duration = 1.08;
                tr.StartX = spawnX;
                tr.StartZ = spawnZ;
                tr.PortalX = spawnX;
                tr.PortalZ = spawnZ + 1.15;
                State.Player.ElevationY = baseAfter - 1.15;
                State.Player.InvulnTimer = System.Math.Max(State.Player.InvulnTimer, 1.4);

                _events.Add(new GameEvent
                {
                    Type = "dungeon_transition_exit",
                    X = spawnX,
                    Z = spawnZ,
                    ZoneId = State.ZoneId,
                    Color = tr.AccentColor,
                    SfxId = "ui_portal_vortex",
                });
            }
        }
        else
        {
            // Heroic emergence up from swirling runic mist onto solid ground
            double riseU = Math2D.Clamp(u / 0.72, 0.0, 1.0);
            double easeRise = 1.0 - System.Math.Pow(1.0 - riseU, 3.0);
            double stepU = Math2D.Clamp((u - 0.15) / 0.85, 0.0, 1.0);
            p.X = Math2D.Lerp(tr.StartX, tr.PortalX, stepU);
            p.Z = Math2D.Lerp(tr.StartZ, tr.PortalZ, stepU);
            p.Vx = 0.0;
            p.Vz = stepU < 0.92 ? 2.4 : 0.0;
            double baseY = State.ZoneId == "overworld" ? Shoreline.GetIslandTerrainHeight(State.IslandId, p.X, p.Z) : 0.0;
            p.ElevationY = Math2D.Lerp(baseY - 1.15, baseY, easeRise);
            ResolvePlayerCollisions();

            if (u >= 1.0)
            {
                p.Vx = 0;
                p.Vz = 0;
                p.ElevationY = State.ZoneId == "overworld" ? Shoreline.GetIslandTerrainHeight(State.IslandId, p.X, p.Z) : 0.0;
                State.DungeonTransition = null;
            }
        }
    }

    private void StepPlayerTimers(double dt)
    {
        var p = State.Player;
        if (p.AttackCooldown > 0) p.AttackCooldown = System.Math.Max(0, p.AttackCooldown - dt);
        if (p.AttackAnimTimer > 0) p.AttackAnimTimer = System.Math.Max(0, p.AttackAnimTimer - dt);
        if (p.SpellCastAnimTimer > 0) p.SpellCastAnimTimer = System.Math.Max(0, p.SpellCastAnimTimer - dt);
        if (p.ComboResetTimer > 0) p.ComboResetTimer = System.Math.Max(0, p.ComboResetTimer - dt);
        if (p.DodgeCooldown > 0) p.DodgeCooldown = System.Math.Max(0, p.DodgeCooldown - dt);
        if (p.InvulnTimer > 0) p.InvulnTimer = System.Math.Max(0, p.InvulnTimer - dt);
        if (p.HitFlashTimer > 0) p.HitFlashTimer = System.Math.Max(0, p.HitFlashTimer - dt);
        if (p.PerfectDodgeBuffTimer > 0) p.PerfectDodgeBuffTimer = System.Math.Max(0, p.PerfectDodgeBuffTimer - dt);

        if (p.ShieldTimer > 0)
        {
            p.ShieldTimer = System.Math.Max(0, p.ShieldTimer - dt);
            if (p.ShieldTimer <= 0) p.ShieldHp = 0;
        }

        if (p.RegenTimer > 0)
        {
            p.RegenTimer = System.Math.Max(0, p.RegenTimer - dt);
            p.RegenTickAccum += dt;
            if (p.RegenTickAccum >= 1.0)
            {
                p.RegenTickAccum -= 1.0;
                int heal = System.Math.Max(5, (int)System.Math.Round(p.MaxHp * 0.08));
                p.Hp = System.Math.Min(p.MaxHp, p.Hp + heal);
                _events.Add(new GameEvent { Type = "player_heal", X = p.X, Z = p.Z, Value = heal, Text = $"+{heal}", Color = "#5ce67a" });
            }
        }

        foreach (string sId in GameConstants.AllSpellIds)
        {
            if (p.SpellCooldowns.TryGetValue(sId, out double cd) && cd > 0)
                p.SpellCooldowns[sId] = System.Math.Max(0, cd - dt);
        }

        // Passive MP regen
        if (p.Mp < p.MaxMp && (int)(State.ElapsedTime * 4) != (int)((State.ElapsedTime - dt) * 4))
            p.Mp = System.Math.Min(p.MaxMp, p.Mp + 1);

        // Status DoTs on player
        int hpRef = p.Hp;
        int dot = StatusEffects.TickList(p.ActiveStatuses, ref hpRef, p.X, p.Z, p.Vx, p.Vz, dt, _events);
        if (dot > 0)
        {
            p.Hp = hpRef;
            if (p.Hp <= 0)
            {
                State.ScreenMode = "defeat";
                _events.Add(new GameEvent { Type = "player_defeat", X = p.X, Z = p.Z, SfxId = "defeat" });
            }
        }
    }

    private void StepOnFootPlayer(double dt, InputState input)
    {
        var p = State.Player;
        if (input.UsingPointerAim && input.AimWorldPos.HasValue)
            p.AimAngle = Math2D.AngleBetween(p.X, p.Z, input.AimWorldPos.Value.X, input.AimWorldPos.Value.Z);
        else if (input.MoveX * input.MoveX + input.MoveZ * input.MoveZ > 0.04)
            p.AimAngle = System.Math.Atan2(input.MoveZ, input.MoveX);

        if (input.DodgePressed) CombatSystem.PerformDodge(State, _events);

        foreach (string spellId in GameConstants.AllSpellIds)
        {
            if (input.SpellPressed.TryGetValue(spellId, out bool pressed) && pressed)
            {
                if (CombatSystem.CastSpell(State, Db, spellId, _events, _rng, input.UsingPointerAim ? input.AimWorldPos : null))
                    ResolvePlayerCollisions();
            }
        }

        if (input.AttackPressed || input.AttackHeld)
            CombatSystem.PerformAttack(State, Db, _events, _rng);

        double chillMult = 1.0 - StatusEffects.GetChillSlowFactor(p.ActiveStatuses);
        if (p.DodgeTimer > 0)
        {
            p.DodgeTimer = System.Math.Max(0, p.DodgeTimer - dt);
            p.Vx = p.DodgeDirX * GameConstants.DodgeSpeed;
            p.Vz = p.DodgeDirZ * GameConstants.DodgeSpeed;
        }
        else
        {
            var move = Math2D.Normalize(input.MoveX, input.MoveZ);
            p.Vx = move.X * GameConstants.PlayerMoveSpeed * chillMult;
            p.Vz = move.Z * GameConstants.PlayerMoveSpeed * chillMult;
        }

        p.X += (p.Vx + p.KnockbackVx) * dt;
        p.Z += (p.Vz + p.KnockbackVz) * dt;
        double kbDecay = System.Math.Exp(-11.0 * dt);
        p.KnockbackVx *= kbDecay;
        p.KnockbackVz *= kbDecay;

        ResolvePlayerCollisions();

        p.Dir8 = HeroDirection.Resolve(p.Vx, p.Vz, p.AimAngle, p.AttackAnimTimer > 0, p.Dir8);
        if (System.Math.Abs(p.Vx) > 0.1) p.FacingX = p.Vx >= 0 ? 1 : -1;
        else if (p.AttackAnimTimer > 0) p.FacingX = System.Math.Cos(p.AimAngle) >= 0 ? 1 : -1;

        if (System.Math.Abs(p.Vz) > 0.1) p.FacingZ = p.Vz >= 0 ? 1 : -1;
        else if (p.AttackAnimTimer > 0) p.FacingZ = System.Math.Sin(p.AimAngle) >= 0 ? 1 : -1;

        if (p.Vx * p.Vx + p.Vz * p.Vz > 0.02) p.FacingAngle = System.Math.Atan2(p.Vz, p.Vx);
        else if (p.AttackAnimTimer > 0) p.FacingAngle = p.AimAngle;

        p.ElevationY = State.ZoneId == "overworld" ? Shoreline.GetIslandTerrainHeight(State.IslandId, p.X, p.Z) : 0.0;
    }

    private void ResolvePlayerCollisions()
    {
        var p = State.Player;
        if (State.ZoneId == "overworld")
        {
            var clamped = Shoreline.ClampToIsland(State.IslandId, p.X, p.Z, ShorelineNavigation.IslandWalkableMargin + GameConstants.PlayerRadius);
            p.X = clamped.X;
            p.Z = clamped.Z;

            if (State.IslandId == "felingard")
            {
                foreach (var b in Db.Overworld.Buildings)
                {
                    var sep = Math2D.ResolveCircleCircle(p.X, p.Z, GameConstants.PlayerRadius, b.X, b.Z, b.ColliderRadius);
                    p.X += sep.X;
                    p.Z += sep.Z;
                }
                foreach (var prop in Db.Overworld.Props)
                {
                    if (!prop.Collidable) continue;
                    double r = prop.ColliderRadius ?? 0.65;
                    var sep = Math2D.ResolveCircleCircle(p.X, p.Z, GameConstants.PlayerRadius, prop.X, prop.Z, r);
                    p.X += sep.X;
                    p.Z += sep.Z;
                }
            }
            else if (Db.IslandsFile.NewIslands.TryGetValue(State.IslandId, out var isl))
            {
                foreach (var prop in isl.Props)
                {
                    if (!prop.Collidable) continue;
                    double r = prop.ColliderRadius ?? 0.65;
                    var sep = Math2D.ResolveCircleCircle(p.X, p.Z, GameConstants.PlayerRadius, prop.X, prop.Z, r);
                    p.X += sep.X;
                    p.Z += sep.Z;
                }
            }
        }
        else if (Db.DungeonsFile.Dungeons.TryGetValue(State.ZoneId, out var dDef))
        {
            foreach (var w in dDef.Walls)
            {
                var pos = Math2D.ResolveCircleAABB(p.X, p.Z, GameConstants.PlayerRadius, w.MinX, w.MaxX, w.MinZ, w.MaxZ);
                p.X = pos.X;
                p.Z = pos.Z;
            }
            foreach (var pil in dDef.Pillars)
            {
                var sep = Math2D.ResolveCircleCircle(p.X, p.Z, GameConstants.PlayerRadius, pil.X, pil.Z, Db.DungeonsFile.PillarRadius);
                p.X += sep.X;
                p.Z += sep.Z;
            }
        }
    }

    private void StepShipModes(double dt, InputState input)
    {
        var ship = State.Ship;
        var p = State.Player;

        if (ship.Mode is "boarding" or "disembarking" && ship.Transition != null)
        {
            ShipPhysics.UpdateIdleBobbing(ship, dt, State.ElapsedTime);
            var tr = ship.Transition;
            tr.Elapsed += dt;
            double t = Math2D.Clamp(tr.Elapsed / System.Math.Max(0.05, tr.Duration), 0, 1);

            p.Vx = 0;
            p.Vz = 0;

            if (tr.Kind == "boarding")
            {
                var deck = ShipPhysics.GetHeroDeckAnchor(ship);
                var pt = ShipPhysics.EvaluateParabolicJump(tr.HeroStartPos, new Vec2(deck.X, deck.Z), tr.HeroStartY, deck.Y, tr.ArcHeight, t);
                p.X = pt.X; p.ElevationY = pt.Y; p.Z = pt.Z;
                if (t >= 1.0)
                {
                    ship.Mode = "sailing";
                    ship.IsSailing = true;
                    ship.Transition = null;
                    p.OnShipDeck = true;
                    p.Vx = 0;
                    p.Vz = 0;
                    ShowToast("En mer sur le Grand Galion ! Cap avec le vent, [E] près d'une plage pour accoster.");
                }
            }
            else
            {
                var pt = ShipPhysics.EvaluateParabolicJump(tr.HeroStartPos, tr.HeroTargetPos, tr.HeroStartY, tr.HeroTargetY, tr.ArcHeight, t);
                p.X = pt.X; p.ElevationY = pt.Y; p.Z = pt.Z;
                if (t >= 1.0)
                {
                    ship.Mode = "parked";
                    ship.IsSailing = false;
                    ship.DockedIslandId = tr.TargetIslandId;
                    ship.Transition = null;
                    p.OnShipDeck = false;
                    p.ElevationY = 0;
                    p.Vx = 0;
                    p.Vz = 0;
                    SwitchActiveIsland(tr.TargetIslandId);
                }
            }
            return;
        }

        if (ship.Mode == "sailing")
        {
            var (throttle, steer) = ShipPhysics.MapInputToShipControls(input.MoveX, input.MoveZ);
            ShipPhysics.Step(ship, throttle, steer, dt, Shoreline, null, State.ElapsedTime, _events);
            var deck = ShipPhysics.GetHeroDeckAnchor(ship);
            p.X = deck.X;
            p.ElevationY = deck.Y;
            p.Z = deck.Z;
            // Zero player velocity while at the helm so the walking animation is never triggered
            p.Vx = 0;
            p.Vz = 0;
            p.OnShipDeck = true;
            var fwd = ShipPhysics.GetShipForward(ship.Angle);
            if (System.Math.Abs(fwd.X) > 0.15)
                p.FacingX = fwd.X >= 0 ? 1 : -1;
            if (System.Math.Abs(fwd.Z) > 0.15)
                p.FacingZ = fwd.Z >= 0 ? 1 : -1;
            p.FacingAngle = ship.Angle;
            p.Dir8 = HeroDirection.ResolveFromAngle(System.Math.Atan2(-System.Math.Cos(ship.Angle), -System.Math.Sin(ship.Angle)), p.Dir8);
            ship.DisembarkStatus = Shoreline.FindSafeDisembarkSpot(ship.X, ship.Z, ship.Angle, State.ZoneId);
        }
    }

    private void StepCompanion(double dt)
    {
        var c = State.Companion;
        c.HoverPhase = (c.HoverPhase + dt * 2.8) % Math2D.TwoPi;
        double targetX = State.Player.X - State.Player.FacingX * 1.15;
        double targetZ = State.Player.Z - State.Player.FacingZ * 0.45 + 0.65;
        double follow = 1.0 - System.Math.Exp(-4.5 * dt);
        c.X += (targetX - c.X) * follow;
        c.Z += (targetZ - c.Z) * follow;
        c.Y = State.Player.ElevationY + 1.25 + System.Math.Sin(c.HoverPhase) * 0.16;
    }

    private void StepDungeonTraps(double dt)
    {
        foreach (var tr in State.Traps)
        {
            tr.Timer -= dt;
            if (tr.Timer <= 0)
            {
                tr.Timer = tr.Interval;
                State.Telegraphs.Add(new TelegraphZone
                {
                    Id = $"trap_{tr.Id}_{State.ElapsedTime:F2}",
                    OwnerId = tr.Id,
                    Shape = "circle",
                    X = tr.X,
                    Z = tr.Z,
                    Radius = tr.Radius,
                    Duration = tr.WindupDuration,
                    Damage = tr.Damage,
                    Color = "#ff5522",
                    Element = "fire",
                });
            }
        }
    }

    private void UpdateNearbyInteractable()
    {
        var p = State.Player;
        if (State.ZoneId == "overworld" && State.Ship.Mode == "sailing")
        {
            if (State.Ship.DisembarkStatus.CanDisembark && State.Ship.DisembarkStatus.NearestIslandId != null)
            {
                var prof = Shoreline.GetProfile(State.Ship.DisembarkStatus.NearestIslandId);
                State.NearbyInteractable = new Interactable
                {
                    Id = "disembark_ship",
                    Type = "disembark_ship",
                    Label = $"Débarquer sur {prof.Name} [E]",
                    X = State.Ship.X,
                    Z = State.Ship.Z,
                };
            }
            else
            {
                State.NearbyInteractable = null;
            }
            return;
        }

        Interactable? best = null;
        double bestDist = double.PositiveInfinity;

        foreach (var item in State.Interactables)
        {
            if (item.Disabled) continue;
            double d = Math2D.Dist(p.X, p.Z, item.X, item.Z);
            if (d <= item.Radius && d < bestDist)
            {
                bestDist = d;
                best = item;
            }
        }

        // Check boarding the ship when parked near shore
        if (State.ZoneId == "overworld" && State.Ship.Mode == "parked")
        {
            double shipDist = Math2D.Dist(p.X, p.Z, State.Ship.X, State.Ship.Z);
            if (shipDist <= ShipPhysics.ShipBoardingRadius && shipDist < bestDist)
            {
                best = new Interactable
                {
                    Id = "board_ship",
                    Type = "board_ship",
                    Label = "Embarquer sur le navire [E]",
                    X = State.Ship.X,
                    Z = State.Ship.Z,
                };
            }
        }

        State.NearbyInteractable = best;
    }

    private void HandleInteract()
    {
        var item = State.NearbyInteractable;
        if (item == null) return;

        switch (item.Type)
        {
            case "board_ship":
            {
                var deck = ShipPhysics.GetHeroDeckAnchor(State.Ship);
                State.Ship.Mode = "boarding";
                State.Ship.Transition = new ShipTransitionState
                {
                    Kind = "boarding",
                    Duration = 0.42,
                    HeroStartPos = new Vec2(State.Player.X, State.Player.Z),
                    HeroStartY = State.Player.ElevationY,
                    HeroTargetPos = new Vec2(deck.X, deck.Z),
                    HeroTargetY = deck.Y,
                    ArcHeight = 1.85,
                };
                break;
            }

            case "disembark_ship":
            {
                var status = State.Ship.DisembarkStatus;
                if (!status.CanDisembark || !status.LandingPos.HasValue || string.IsNullOrEmpty(status.NearestIslandId)) return;
                State.Ship.Mode = "disembarking";
                State.Ship.Speed = 0;
                State.Ship.Transition = new ShipTransitionState
                {
                    Kind = "disembarking",
                    Duration = 0.44,
                    TargetIslandId = status.NearestIslandId,
                    HeroStartPos = new Vec2(State.Player.X, State.Player.Z),
                    HeroStartY = State.Player.ElevationY,
                    HeroTargetPos = status.LandingPos.Value,
                    HeroTargetY = 0,
                    ArcHeight = 1.9,
                };
                break;
            }

            case "inn":
                State.Player.Hp = State.Player.MaxHp;
                State.Player.Mp = State.Player.MaxMp;
                State.Player.ActiveStatuses.Clear();
                SaveSystem.Save(State, Storage);
                ShowToast(Db.Dialogues.InnRestMessage);
                _events.Add(new GameEvent { Type = "inn_rest", X = State.Player.X, Z = State.Player.Z, SfxId = "heal" });
                break;

            case "forge":
                ToggleModal("forge");
                break;

            case "quest_board":
                ToggleModal("quests");
                break;

            case "npc":
            {
                string npcId = item.NpcId ?? "mayor_moustache";
                QuestSystem.OnTalkNpc(State, Db, npcId, _events);
                _events.Add(new GameEvent { Type = "npc_talk", X = item.X, Z = item.Z, SfxId = "ui_npc_talk" });
                List<DialogueLine>? lines = null;
                if (Db.Dialogues.Mayor.Count > 0)
                {
                    string key = State.DefeatedBossIds.Contains("boss_dragon_claw") ? "postVictory"
                        : State.Player.HasRunicKey ? "afterKey"
                        : "beforeKey";
                    lines = Db.Dialogues.Mayor.GetValueOrDefault(key) ?? Db.Dialogues.Mayor.Values.FirstOrDefault();
                }
                if (lines is { Count: > 0 })
                {
                    State.Dialogue = new DialogueState { Active = true, Lines = lines.ToList(), CurrentIndex = 0 };
                }
                break;
            }

            case "chest":
                OpenChest(item.ChestId);
                break;

            case "healing_crystal":
            {
                var cr = State.HealingCrystals.FirstOrDefault(c => c.Id == item.CrystalId);
                if (cr != null && !cr.Used)
                {
                    cr.Used = true;
                    item.Disabled = true;
                    State.Player.Hp = State.Player.MaxHp;
                    State.Player.Mp = State.Player.MaxMp;
                    StatusEffects.PurgeAll(State.Player, _events);
                    _events.Add(new GameEvent { Type = "player_heal", X = cr.X, Z = cr.Z, SfxId = "combat_spell_healing_paw" });
                    ShowToast("Cristal de soin : PV et PM restaurés !");
                }
                break;
            }

            case "dungeon_portal":
                if (item.RequiresRunicKey && !State.Player.HasRunicKey)
                {
                    _events.Add(new GameEvent { Type = "portal_locked", X = item.X, Z = item.Z, SfxId = "ui_interact" });
                    State.Dialogue = new DialogueState
                    {
                        Active = true,
                        Lines = Db.Dialogues.SealedDragonLair.ToList(),
                        CurrentIndex = 0,
                    };
                    return;
                }
                if (!string.IsNullOrEmpty(item.TargetZoneId))
                {
                    string accent = item.TargetZoneId == "dragon_lair" ? "#ff5c24"
                        : item.TargetZoneId == "frost_forge" ? "#38bdf8"
                        : item.TargetZoneId == "sphinx_tomb" ? "#f59e0b"
                        : item.TargetZoneId == "sunken_sanctum" ? "#34d399"
                        : "#9b66ff";
                    State.DungeonTransition = new DungeonTransitionState
                    {
                        Phase = "entering",
                        Elapsed = 0.0,
                        Duration = 1.42,
                        TargetZoneId = item.TargetZoneId,
                        TargetSpawn = item.TargetSpawn,
                        StartX = State.Player.X,
                        StartZ = State.Player.Z,
                        PortalX = item.X,
                        PortalZ = item.Z,
                        AccentColor = accent,
                        IsDungeonEntry = true,
                    };
                    _events.Add(new GameEvent
                    {
                        Type = "dungeon_transition_start",
                        X = item.X,
                        Z = item.Z,
                        ZoneId = item.TargetZoneId,
                        Color = accent,
                        SfxId = "ui_portal_vortex",
                    });
                }
                break;

            case "dungeon_exit":
            {
                string exitAccent = "#38bdf8";
                State.DungeonTransition = new DungeonTransitionState
                {
                    Phase = "entering",
                    Elapsed = 0.0,
                    Duration = 1.25,
                    TargetZoneId = item.TargetZoneId ?? "overworld",
                    TargetSpawn = item.TargetSpawn,
                    StartX = State.Player.X,
                    StartZ = State.Player.Z,
                    PortalX = item.X,
                    PortalZ = item.Z,
                    AccentColor = exitAccent,
                    IsDungeonEntry = false,
                };
                _events.Add(new GameEvent
                {
                    Type = "dungeon_transition_start",
                    X = item.X,
                    Z = item.Z,
                    ZoneId = item.TargetZoneId ?? "overworld",
                    Color = exitAccent,
                    SfxId = "ui_portal_vortex",
                });
                break;
            }
        }
    }

    private void OpenChest(string? chestId)
    {
        if (string.IsNullOrEmpty(chestId)) return;
        var ch = State.Chests.FirstOrDefault(c => c.Id == chestId);
        if (ch == null || ch.Opened) return;
        if (ch.Locked)
        {
            _events.Add(new GameEvent { Type = "chest_locked", X = ch.X, Z = ch.Z, SfxId = "loot_chest_creak" });
            ShowToast("Ce coffre est verrouillé jusqu'à la défaite du boss !");
            return;
        }

        ch.Opened = true;
        State.OpenedChestIds.Add(ch.Id);
        State.RunStats.ChestsOpened++;
        var inter = State.Interactables.FirstOrDefault(i => i.ChestId == ch.Id);
        if (inter != null) inter.Disabled = true;

        _events.Add(new GameEvent
        {
            Type = "chest_opened",
            X = ch.X,
            Z = ch.Z,
            Color = ch.Tier == "gold" ? "#ffd700" : "#ffbe76",
            SfxId = "loot_chest_open",
        });

        if (ch.Gold > 0) State.Player.Gold += ch.Gold;
        if (ch.GrantsRunicKey)
        {
            State.Player.HasRunicKey = true;
            _events.Add(new GameEvent { Type = "item_drop", X = ch.X, Z = ch.Z, SfxId = "loot_item_drop" });
            ShowToast("Clé Runique obtenue ! L'Antre du Dragon-Griffe est déverrouillé !");
        }

        if (!string.IsNullOrEmpty(ch.GuaranteedItemId))
        {
            var res = ProgressionSystem.GrantEquipment(State.Player, Db, ch.GuaranteedItemId, _events, autoEquipIfBetter: true);
            if (res != null && !ch.GrantsRunicKey)
            {
                _events.Add(new GameEvent { Type = "item_drop", X = ch.X, Z = ch.Z, SfxId = "loot_item_drop" });
                ShowToast($"Coffre : {res.Name} + {ch.Gold} or !");
            }
        }
        else
        {
            string rolled = ProgressionSystem.RollRandomEquipmentId(Db, null, _rng);
            var res = ProgressionSystem.GrantEquipment(State.Player, Db, rolled, _events, autoEquipIfBetter: true);
            if (res != null && !ch.GrantsRunicKey)
            {
                _events.Add(new GameEvent { Type = "item_drop", X = ch.X, Z = ch.Z, SfxId = "loot_item_drop" });
                ShowToast($"Coffre : {res.Name} + {ch.Gold} or !");
            }
        }

        QuestSystem.OnChestOpened(State, Db, ch.Id, _events);
        SaveSystem.Save(State, Storage);
    }

    public string GetRecommendedMusicTheme()
    {
        if (State.ScreenMode == "title") return "title";
        if (State.ScreenMode == "victory") return "victory";
        if (State.ScreenMode == "defeat") return "defeat";
        var activeBoss = State.Enemies.FirstOrDefault(e => e.IsBoss && e.State != "dead" && e.Aggroed);
        if (activeBoss != null) return activeBoss.Phase >= 2 ? "boss_phase2" : "boss";
        if (State.ZoneId != "overworld") return "dungeon";
        if (State.Ship.IsSailing) return "ocean";
        if (State.Enemies.Any(e => !e.IsBoss && e.State != "dead" && e.Aggroed)) return "combat";
        var sz = Db.Overworld.VillageSafeZone;
        if (State.IslandId == "felingard"
            && State.Player.X >= sz.MinX && State.Player.X <= sz.MaxX
            && State.Player.Z >= sz.MinZ && State.Player.Z <= sz.MaxZ)
            return "village";
        return "overworld";
    }

    public void ShowToast(string message, double durationSec = 3.2)
    {
        State.LastToastText = message;
        State.LastToastTimer = durationSec;
        _events.Add(new GameEvent { Type = "toast", Text = message });
    }
}
