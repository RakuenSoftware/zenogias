// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class BattleContracts
{
    public static void Run()
    {
        var world = new XenoWorld();
        var fei = new CharacterState(0) { Hp = 100, MaxHp = 100, Attack = 21, Hit = 85, LearningRate = 2, LearningModifier = 1, Status7e = 0x55, Status82 = 0x77, CommandsEnabled = 0x10 };
        world.Roster.AddInactive(fei); world.Roster.SetActive(new[] { 0 });foreach(var fielded in world.Roster.Active)fielded.Available=true;
        var battle = world.BeginBattle();
        var enemy = new CharacterState(20) { Hp = 40, MaxHp = 100, Defence = 11, Armour = 3, Evade = 10 };
        battle[3].SetEnemy(enemy); battle.Formations[8] = new() { Count = 1, MemberMask = 1 };
        var executor = new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules());
        var physical = new CombatCommand(CombatOperation.Physical, battle[0], battle[3], Power: 5, Party: true);
        var post = new CombatCommand(CombatOperation.PostAttack, battle[0], battle[3], Party: true, Distinct: true);
        var profiles = new AttackProfile[] { new() { Records = new CommandStep<XenoWorld, CombatCommand>[][][] { new CommandStep<XenoWorld, CombatCommand>[11][] } } };
        profiles[0].Records[0][3] = [new(physical), new(post)];
        var begin = new CombatCommand(CombatOperation.BeginSequence, battle[0]);
        var calculate = new CombatCommand(CombatOperation.CalculatePlan, battle[0], Targets: new[] { battle[3] }, Profiles: profiles);
        var advance = new CombatCommand(CombatOperation.AdvanceSequence); var finish = new CombatCommand(CombatOperation.FinishSequence);
        battle.Queue.Requested = 1;
        battle.PlayerPlan.Add(new(BattleActionKind.Attack, TargetMask: 8));
        if (!executor.ExecuteImmediate(world, begin).Succeeded || executor.ExecuteImmediate(world, advance).Succeeded) throw new Exception("An uncalculated plan advanced.");
        if (!executor.ExecuteImmediate(world, calculate).Succeeded || enemy.Hp != 29 || fei.Proficiency[0] != 3 || battle.Queue.Playback.Preparation[0].Impact[3].Amount != 11 || world.RandomSeed != 2802067423) throw new Exception("Typed plan calculation changed retail arithmetic or canonical proficiency.");
        if (!executor.ExecuteImmediate(world,calculate).Succeeded || enemy.Hp!=29 || fei.Proficiency[0]!=3) throw new Exception("A prepared attack recalculated its already committed damage.");
        if (executor.ExecuteImmediate(world, finish).Succeeded) throw new Exception("Sequence finished before playback.");
        executor.ExecuteImmediate(world, advance);
        if (battle.Queue.Playback.Current.Impact[3].Amount != 11 || !battle.Queue.Playback.Acknowledge(battle.Queue.Playback.Requested)) throw new Exception("Impact lost its ordered receipt.");
        executor.ExecuteImmediate(world, advance);
        if (!executor.ExecuteImmediate(world, finish).Succeeded || battle.Queue.Completed != 1) throw new Exception("Sequence did not complete.");
        // Repeated real attacks exercise arithmetic, roster writes, owned plan storage and receipts.
        long allocation = 0, bytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            for (int i = 0; i < 10032; i++)
            {
                if (i == 32) allocation = GC.GetAllocatedBytesForCurrentThread();
                enemy.Hp = 40; enemy.Status7c = 0; world.RandomSeed = 0;
                battle.Queue.Requested++; battle.PlayerPlan.Add(new(BattleActionKind.Attack, TargetMask: 8));
                if (!executor.ExecuteImmediate(world, begin).Succeeded || !executor.ExecuteImmediate(world, calculate).Succeeded || enemy.Hp != 29) throw new Exception("Repeated attack failed.");
                executor.ExecuteImmediate(world, advance); battle.Queue.Playback.Acknowledge(battle.Queue.Playback.Requested);
                executor.ExecuteImmediate(world, advance); executor.ExecuteImmediate(world, finish);
            }
            bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
        }
        if (bytes != 0 || !ReferenceEquals(battle[0].Character, fei)) throw new Exception($"Complete attacks allocate or replace their roster actor: {bytes} bytes, canonical={ReferenceEquals(battle[0].Character, fei)}.");

        fei.Status8a = 0x2000;
        var duration = new CombatCommand(CombatOperation.StatusDuration, battle[0], battle[3], Group: 0, Mask: 0x2000, Duration: 5);
        if (!executor.ExecuteImmediate(world, duration).Succeeded || enemy.StopTicks != 10) throw new Exception("Status duration modifier changed.");
        enemy.Status80 = 0x800; enemy.StatusTimers[2] = 1; enemy.CommandsEnabled = 65535; battle.StatusExpiration.Requested = 23;
        var expire = new CombatCommand(CombatOperation.ExpireStatus, Target: battle[3]);
        executor.ExecuteImmediate(world, expire);
        if (enemy.Status80 != 0 || enemy.CommandsEnabled != 0xffdf || battle.StatusExpiration.ExpiredMask != 4096 || battle.StatusExpiration.Completed != 23) throw new Exception("Status expiry did not mutate its real owner.");
        world.RandomSeed = 0;
        var choose = new CombatCommand(CombatOperation.ChooseTarget, battle[3], Variable: 1, AllowProtected: true);
        if (!executor.ExecuteImmediate(world, choose).Succeeded || battle.Decisions.Enemies[0].Words[1] != 1 || world.RandomSeed != 12345) throw new Exception("Enemy selection changed its draw sequence.");
        var count = new CombatCommand(CombatOperation.CountRow, battle[3], Variable: 3, WordVariable: 1);
        if (!executor.ExecuteImmediate(world, count).Succeeded || battle.Decisions.Enemies[0].Bytes[3] != 1) throw new Exception("Enemy row count used the wrong bank.");
        battle.AccessibleRows[0, 0] = true;
        var priority = new CombatCommand(CombatOperation.PrioritizeTargets, battle[0], Targets: new[] { battle[3] });
        if (!executor.ExecuteImmediate(world, priority).Succeeded || battle.Priority.Default != 3 || battle.Priority.Count != 1) throw new Exception("Target priority failed.");
        fei.Status7e = 0xaa; fei.Status82 = 0xbb; fei.CommandsEnabled = 0x20; fei.Status7c = 0x8000;
        fei.Hp = 110; fei.Ep = 80; fei.MaxEp = 60; fei.KillTracker = 7; fei.EntityFlags = 0x81;
        int proficiency = fei.Proficiency[0];
        var finalize = new CombatCommand(CombatOperation.FinalizeResults);
        if (!executor.ExecuteImmediate(world, finalize).Succeeded || fei.InEncounter || fei.Hp != 1 || fei.Ep != 60 || fei.Status7c != 0 || fei.Status7e != 0x55 || fei.Status82 != 0x77 || fei.CommandsEnabled != 0x10 || fei.KillTracker != 7 || fei.Proficiency[0] != proficiency || fei.EntityFlags != 0x80)
            throw new Exception("Encounter cleanup lost persistent state or retained temporary effects.");
        if (!executor.ExecuteImmediate(world, finalize).Succeeded || fei.Hp != 1) throw new Exception("Finalization was not idempotent.");
        world.EndBattle();
        if (!ReferenceEquals(world.Roster.Active[0], fei)) throw new Exception("Result cleanup copied a roster member.");
        Console.WriteLine($"XENO_TYPED_BATTLE_PASS complete_attack_bytes={bytes} authoritative_proficiency=1 ordered_impact=1 status=1 enemy_memory=1 targeting=1");
    }
}
