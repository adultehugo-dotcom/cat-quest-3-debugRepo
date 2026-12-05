using Felingard.Core.Data;
using Felingard.Core.Models;

namespace Felingard.Core.Simulation;

public static class QuestSystem
{
    public static void InitializeQuests(GameState state, GameDatabase db)
    {
        state.Quests.Clear();
        foreach (var q in db.QuestList)
        {
            state.Quests[q.Id] = new QuestProgress
            {
                Id = q.Id,
                Status = q.IsMain ? "active" : "available",
                StepIndex = 0,
                Counter = 0,
            };
        }
        state.TrackedQuestId = db.QuestList.FirstOrDefault(q => q.IsMain)?.Id ?? db.QuestList.FirstOrDefault()?.Id;
        UpdateQuestMarker(state, db);
    }

    public static bool AcceptQuest(GameState state, GameDatabase db, string questId, List<GameEvent> events)
    {
        if (!state.Quests.TryGetValue(questId, out var qp) || qp.Status != "available") return false;
        if (!db.Quests.TryGetValue(questId, out var qDef)) return false;

        qp.Status = "active";
        qp.StepIndex = 0;
        qp.Counter = 0;
        state.TrackedQuestId = questId;
        UpdateQuestMarker(state, db);

        events.Add(new GameEvent
        {
            Type = "quest_accepted",
            Text = $"Quête acceptée : {qDef.Title}",
            SfxId = "quest_accept",
        });

        if (qDef.AcceptDialogue is { Count: > 0 })
        {
            state.Dialogue = new DialogueState
            {
                Active = true,
                Lines = qDef.AcceptDialogue.ToList(),
                CurrentIndex = 0,
                OnCompleteAction = "none",
            };
        }
        return true;
    }

    public static void OnTalkNpc(GameState state, GameDatabase db, string npcId, List<GameEvent> events) =>
        AdvanceMatchingObjectives(state, db, "talk_npc", npcId, events);

    public static void OnEnemyKilled(GameState state, GameDatabase db, string enemyTypeId, List<GameEvent> events) =>
        AdvanceMatchingObjectives(state, db, "kill_enemy", enemyTypeId, events);

    public static void OnBossDefeated(GameState state, GameDatabase db, string bossTypeId, List<GameEvent> events) =>
        AdvanceMatchingObjectives(state, db, "defeat_boss", bossTypeId, events);

    public static void OnChestOpened(GameState state, GameDatabase db, string chestId, List<GameEvent> events) =>
        AdvanceMatchingObjectives(state, db, "open_chest", chestId, events);

    private static void AdvanceMatchingObjectives(GameState state, GameDatabase db, string objectiveType, string targetId, List<GameEvent> events)
    {
        foreach (var qDef in db.QuestList)
        {
            if (!state.Quests.TryGetValue(qDef.Id, out var qp) || qp.Status != "active") continue;
            if (qp.StepIndex < 0 || qp.StepIndex >= qDef.Steps.Count) continue;

            var step = qDef.Steps[qp.StepIndex];
            if (step.ObjectiveType != objectiveType) continue;
            if (step.TargetId != targetId && step.TargetId != "*") continue;

            qp.Counter++;
            if (qp.Counter >= step.RequiredCount)
            {
                if (step.StepReward != null)
                    GrantReward(state, db, step.StepReward, events);

                if (step.OnCompleteDialogue is { Count: > 0 } && !state.Dialogue.Active)
                {
                    state.Dialogue = new DialogueState
                    {
                        Active = true,
                        Lines = step.OnCompleteDialogue.ToList(),
                        CurrentIndex = 0,
                        OnCompleteAction = "none",
                    };
                }

                qp.StepIndex++;
                qp.Counter = 0;

                if (qp.StepIndex >= qDef.Steps.Count)
                {
                    qp.Status = "completed";
                    GrantReward(state, db, qDef.CompletionReward, events);
                    events.Add(new GameEvent
                    {
                        Type = "quest_completed",
                        Text = $"Quête terminée : {qDef.Title} !",
                        SfxId = "quest_complete",
                    });
                    if (state.TrackedQuestId == qDef.Id)
                    {
                        state.TrackedQuestId = state.Quests.Values.FirstOrDefault(x => x.Status == "active")?.Id;
                    }
                }
                else
                {
                    var nextStep = qDef.Steps[qp.StepIndex];
                    events.Add(new GameEvent
                    {
                        Type = "quest_step",
                        Text = $"Nouvel objectif : {nextStep.Title}",
                        SfxId = "quest_step",
                    });
                }
            }
        }
        UpdateQuestMarker(state, db);
    }

    private static void GrantReward(GameState state, GameDatabase db, QuestRewardDef reward, List<GameEvent> events)
    {
        if (reward.Gold > 0) state.Player.Gold += reward.Gold;
        if (reward.Xp > 0) ProgressionSystem.GrantXp(state.Player, db, reward.Xp, events);
        if (!string.IsNullOrEmpty(reward.ItemId))
            ProgressionSystem.GrantEquipment(state.Player, db, reward.ItemId, events, autoEquipIfBetter: true);
    }

    public static void UpdateQuestMarker(GameState state, GameDatabase db)
    {
        if (string.IsNullOrEmpty(state.TrackedQuestId)
            || !state.Quests.TryGetValue(state.TrackedQuestId, out var qp)
            || qp.Status != "active"
            || !db.Quests.TryGetValue(state.TrackedQuestId, out var qDef)
            || qp.StepIndex < 0 || qp.StepIndex >= qDef.Steps.Count)
        {
            state.QuestMarker = null;
            return;
        }

        var step = qDef.Steps[qp.StepIndex];
        if (step.TargetZoneId == state.ZoneId)
        {
            state.QuestMarker = new QuestTargetMarker
            {
                QuestId = qDef.Id,
                Label = step.Title,
                ZoneId = state.ZoneId,
                X = step.TargetPos.X,
                Z = step.TargetPos.Z,
                IsPortalRedirect = false,
            };
        }
        else if (state.ZoneId == "overworld" && step.OverworldPortalPos != null)
        {
            state.QuestMarker = new QuestTargetMarker
            {
                QuestId = qDef.Id,
                Label = step.Title,
                ZoneId = "overworld",
                X = step.OverworldPortalPos.X,
                Z = step.OverworldPortalPos.Z,
                IsPortalRedirect = true,
            };
        }
        else if (state.ZoneId != "overworld" && db.DungeonsFile.Dungeons.TryGetValue(state.ZoneId, out var dDef))
        {
            state.QuestMarker = new QuestTargetMarker
            {
                QuestId = qDef.Id,
                Label = "Sortir du donjon",
                ZoneId = state.ZoneId,
                X = dDef.ExitPortal.X,
                Z = dDef.ExitPortal.Z,
                IsPortalRedirect = true,
            };
        }
        else
        {
            state.QuestMarker = null;
        }
    }
}
