// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class EncounterContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));using var disc=DiscEncounterFixture.Disc(fixture.RootElement);int formations=0,attacks=0,cycles=0;long totalBytes=0,maxLoadBytes=0,maxAttackTicks=0;
        long frequency=System.Diagnostics.Stopwatch.Frequency;_=System.Diagnostics.Stopwatch.GetTimestamp();
        TurnKindEncounterContracts.Run(fixture.RootElement,disc);
        var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        if(fixture.RootElement.TryGetProperty("gear_encounters",out var gearCases))foreach(var test in gearCases.EnumerateArray())
        {
            var world=new XenoWorld();var fei=CharacterState.ReadDisc(0,test.GetProperty("character"));fei.Gear.Id=test.GetProperty("gear").GetInt32();fei.Mounted=true;
            world.Roster.AddInactive(fei);world.Roster.SetActive(new[]{0});foreach(var fielded in world.Roster.Active)fielded.Available=true;
            var encounter=DiscEncounterFixture.Load(world,disc,test,executor,out var gearDocument);using var gearOwned=gearDocument;var source=gearDocument.RootElement;var state=encounter.State;
            if(!ReferenceEquals(fei,state[0].Character) || !ReferenceEquals(fei.Gear,state[0].Character.Gear) || state[0].Hp!=1800 || state[0].Row!=0 || state.Formations[16].Count!=1)throw new Exception("Mounted encounter detached the pilot's Gear or used an on-foot row.");
            foreach(var enemy in source.GetProperty("enemies").EnumerateArray())
            {
                int slot=enemy.GetProperty("slot").GetInt32();var actor=state[slot];var original=enemy.GetProperty("character");
                if(!actor.Mounted || actor.Hp!=original.GetProperty("gear_hp").GetInt64() || actor.Character.Gear.Fuel!=original.GetProperty("gear_fuel").GetInt64() || actor.Character.Gear.Armour!=original.GetProperty("gear_armour").GetInt32() || actor.Member!=0 || actor.Home!=state.GearPositions[actor.Row,1] || state.Formations[actor.Row+24].Count!=1)throw new Exception("Mounted enemy lost source Gear resources, armour or placement.");
                var decided=encounter.Decide(slot,BattleProgram.Turn);if(!decided.Succeeded)throw new Exception(decided.Error);
            }
            state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=0;state.Cycle.Requested=1;
            int originalRow=state[4].Row;
            foreach(var target in fixture.RootElement.GetProperty("gear_targets").EnumerateArray())
            {
                state[4].Row=target.GetProperty("row").GetInt32();state[4].Character.Gear.Status7c=target.GetProperty("status").GetInt32();
                if(encounter.IsPlayerTarget(4)!=target.GetProperty("accepted").GetBoolean())throw new Exception("Gear targeting differs from original isTargetValid: "+target);
            }
            state[4].Row=originalRow;state[4].Character.Gear.Status7c=0;state.Phase=BattlePhase.Initializing;state.Cycle.Stage=TurnStage.Start;state.Cycle.Slot=-1;state.Cycle.Requested=0;
            for(int index=0;index<7;index++)
            {
                state.Formations[state[4].Row+24]=new() { Count=1,MemberMask=1 };
                state[4].Character.Gear.Hp=150;state[4].Character.Status7c=state[4].Character.Gear.Status7c=0;
                var queue=state.Queue;state.PlayerPlan.Add(new(BattleActionKind.Attack,DamageRecord:index,TargetMask:1<<4));
                queue.ExpectedActor=state[0];queue.ExpectedProgram=BattleProgram.PlayerAttack;queue.Requested++;
                var begun=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.BeginSequence,state[0]));if(!begun.Succeeded)throw new Exception(begun.Error);
                var calculated=encounter.Calculate(0);if(!calculated.Succeeded)throw new Exception(calculated.Error);
                var advanced=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));if(!advanced.Succeeded)throw new Exception(advanced.Error);
                while(queue.Playback.Phase==SequencePhase.Playing)
                {
                    if(!queue.Playback.Acknowledge(queue.Playback.Requested))throw new Exception("Gear sequence rejected its exact playback receipt.");
                    advanced=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));if(!advanced.Succeeded)throw new Exception(advanced.Error);
                }
                var finished=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinishSequence));if(!finished.Succeeded)throw new Exception(finished.Error);
                if(fei.Hp!=test.GetProperty("character").GetProperty("hp").GetInt64() || state[4].Character.Hp!=0 || state[4].Hp>=150)throw new Exception("Gear attack changed pilot HP or used the pilot's attack records.");
            }
            int enemyHits=0;
            for(int seed=0;seed<16;seed++)
            {
                world.RandomSeed=(uint)seed;fei.Gear.Hp=1800;fei.Status7c=fei.Gear.Status7c=0;
                state[4].Character.Gear.Hp=150;state[4].Character.Status7c=state[4].Character.Gear.Status7c=0;
                var decided=encounter.Decide(4,BattleProgram.Turn);if(!decided.Succeeded)throw new Exception(decided.Error);
                var queue=state.Queue;queue.ExpectedActor=state[4];queue.ExpectedProgram=BattleProgram.Turn;queue.Requested++;
                var begun=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.BeginSequence,state[4]));if(!begun.Succeeded)throw new Exception(begun.Error);
                var calculated=encounter.Calculate(4);if(!calculated.Succeeded)throw new Exception(calculated.Error);
                var advanced=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));if(!advanced.Succeeded)throw new Exception(advanced.Error);
                while(queue.Playback.Phase==SequencePhase.Playing)
                {
                    if(!queue.Playback.Acknowledge(queue.Playback.Requested))throw new Exception("Original Gear enemy rejected its playback receipt.");
                    advanced=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));if(!advanced.Succeeded)throw new Exception(advanced.Error);
                }
                var finished=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinishSequence));if(!finished.Succeeded)throw new Exception(finished.Error);
                if(fei.Hp!=test.GetProperty("character").GetProperty("hp").GetInt64())throw new Exception("Enemy Gear turn changed pilot HP.");
                if(fei.Gear.Hp<1800)enemyHits++;
            }
            if(enemyHits==0)throw new Exception("Original enemy Gear turns never damaged Weltall.");
            foreach(int proficiency in fei.Proficiency)if(proficiency!=0)throw new Exception("Gear combat advanced on-foot Deathblow proficiency.");
            foreach(var win in fixture.RootElement.GetProperty("gear_wins").EnumerateArray())
            {
                fei.Gear.Hp=1800;fei.Status7c=win.GetProperty("party_status").GetInt32();
                for(int slot=3;slot<11;slot++)if(state[slot].Filled)state[slot].Hidden=true;
                state[4].Hidden=win.GetProperty("hidden").GetBoolean();state[4].Character.Gear.Hp=150;state[4].Character.Gear.Status7c=win.GetProperty("enemy_status").GetInt32();
                state.Cycle.Stage=TurnStage.Check;state.Cycle.Slot=-1;
                var checkedWin=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceTurn));if(!checkedWin.Succeeded)throw new Exception(checkedWin.Error);
                int result=state.Cycle.Stage==TurnStage.Finished?(state.Phase==BattlePhase.Defeat?0x81:1):0;
                if(result!=win.GetProperty("result").GetInt32())throw new Exception("Gear victory counted hidden or incapacitated combatants: "+win);
            }
            Console.WriteLine("XENO_NATIVE_GEAR_PREPARATION_PASS original_field=2 formation=2 canonical_gear=1 source_enemy_decisions=5 weltall_attack_records=7 exact_receipts=1");
            world.EndBattle();
        }
        if(fixture.RootElement.TryGetProperty("recipient_encounters",out var recipientCases))
        {
            int recipientPlans=0;
            foreach(var reference in recipientCases.EnumerateArray())
            {
                var world=new XenoWorld();var fei=new CharacterState(0){Hp=100,MaxHp=100,Attack=21,Hit=85,Agility=10,ApPerTurn=3};var citan=new CharacterState(2){Hp=120,MaxHp=120,Attack=24,Hit=90,Agility=12,ApPerTurn=3,CommandLoadout=2};
                world.Roster.AddInactive(fei);world.Roster.AddInactive(citan);world.Roster.SetActive(new[]{0,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;var encounter=DiscEncounterFixture.Load(world,disc,reference,executor,out var recipientDocument);using var recipientOwned=recipientDocument;var source=recipientDocument.RootElement;var state=encounter.State;
                int mask=0;for(int slot=0;slot<11;slot++)if(state[slot].Filled)mask|=1<<slot;
                foreach(int actor in state.Cycle.Enemies)for(int record=0;record<source.GetProperty("enemy_attacks").GetArrayLength();record++)
                {
                    var definition=source.GetProperty("enemy_attacks")[record];if(definition.ValueKind==JsonValueKind.Null || definition.GetProperty("operation").GetString() is not ("physical" or "healing"))continue;
                    for(int slot=0;slot<11;slot++)if(state[slot].Filled){state[slot].Character.Hp=state[slot].MaxHp;state[slot].Character.Status7c=0;}
                    state.Decisions.Plan.Add(new(BattleActionKind.Attack,DamageRecord:record,TargetMask:mask));state.Queue.ExpectedProgram=BattleProgram.Turn;state.Queue.Requested++;
                    var begun=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.BeginSequence,state[actor]));if(!begun.Succeeded)throw new Exception(begun.Error);
                    var calculated=encounter.Calculate(actor);if(!calculated.Succeeded)throw new Exception($"Original field {encounter.Field} formation {encounter.Formation}, record {record}: {calculated.Error}");
                    var advance=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));if(!advance.Succeeded)throw new Exception(advance.Error);
                    while(state.Queue.Playback.Phase==SequencePhase.Playing){if(!state.Queue.Playback.Acknowledge(state.Queue.Playback.Requested))throw new Exception("Recipient playback was not owned.");advance=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));if(!advance.Succeeded)throw new Exception(advance.Error);}
                    var finished=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinishSequence));if(!finished.Succeeded)throw new Exception(finished.Error);
                    if(!ReferenceEquals(state[0].Character,fei) || !ReferenceEquals(state[1].Character,citan))throw new Exception("A same-side attack replaced a canonical pilot.");recipientPlans++;
                }
                world.EndBattle();
            }
            Console.WriteLine($"XENO_NATIVE_SAME_SIDE_TARGETS_PASS encounters={recipientCases.GetArrayLength()} plans={recipientPlans} self=1 allies=1 opponents=1 canonical_records=1");
        }
        foreach (var reference in fixture.RootElement.GetProperty("encounters").EnumerateArray()) for (int size=1;size<=2;size++)
        {
            var world=new XenoWorld();world.Inventory.Categories=[new ItemStack[150],new ItemStack[100],new ItemStack[200],new ItemStack[100],new ItemStack[150]];var fei=new CharacterState(0) { Hp=100,MaxHp=100,Attack=21,Hit=85,Agility=10,ApPerTurn=3,LearningRate=2 };
            var citan=new CharacterState(2) { Hp=120,MaxHp=120,Attack=24,Hit=90,Agility=12,ApPerTurn=3,CommandLoadout=2 };
            world.Roster.AddInactive(fei);world.Roster.AddInactive(citan);world.Roster.SetActive(size==1?new[]{0}:new[]{0,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;
            long beforeLoad=GC.GetAllocatedBytesForCurrentThread();
            var encounter=DiscEncounterFixture.Load(world,disc,reference,executor,out var encounterDocument);using var encounterOwned=encounterDocument;var source=encounterDocument.RootElement;
            maxLoadBytes=Math.Max(maxLoadBytes,GC.GetAllocatedBytesForCurrentThread()-beforeLoad);
            var state=encounter.State;
            if (!ReferenceEquals(state[0].Character,fei) || size==2 && !ReferenceEquals(state[1].Character,citan) || fei.Hp!=100 || citan.Hp!=120 || world.Roster.Active.Count!=size || world.Roster.Inactive.Count!=2-size) throw new Exception("Encounter import replaced or modified campaign character records.");
            foreach (var enemy in source.GetProperty("enemies").EnumerateArray())
            {
                int slot=enemy.GetProperty("slot").GetInt32();var actor=state[slot];var record=enemy.GetProperty("character");
                if (actor.EnemyType!=enemy.GetProperty("type").GetInt32() || actor.Character.Hp!=record.GetProperty("hp").GetInt64() || actor.Character.MaxHp!=record.GetProperty("max_hp").GetInt64() || actor.ExpReward!=enemy.GetProperty("exp").GetUInt32() || actor.GoldReward!=enemy.GetProperty("gold").GetUInt32()) throw new Exception("Native import changed an original enemy record.");
                if (!encounter.Decide(slot,BattleProgram.Turn).Succeeded || state.Decisions.ReadySlot!=slot || state.Decisions.ReadyProgram!=BattleProgram.Turn) throw new Exception("Native encounter did not dispatch its exact enemy turn.");
            }
            if (encounter.Formation==0)
            {
                var cycle=state.Cycle;var phase=state.Phase;int originalRow=state[0].Row,enemyRow=state[3].Row;
                state.Phase=BattlePhase.Player;cycle.Stage=TurnStage.Active;cycle.Slot=0;cycle.Requested=1;
                foreach (var targetCase in fixture.RootElement.GetProperty("targets").EnumerateArray())
                {
                    state[0].Row=targetCase.GetProperty("origin").GetInt32();state[3].Row=targetCase.GetProperty("destination").GetInt32();state[3].Character.Status7c=targetCase.GetProperty("status").GetInt32();state[3].Character.Status84=32;
                    if (encounter.IsPlayerTarget(3)!=targetCase.GetProperty("accepted").GetBoolean()) throw new Exception("Native player target admission differs from original isTargetValid: "+targetCase);
                }
                state[0].Row=originalRow;state[3].Row=enemyRow;state[3].Character.Status7c=state[3].Character.Status84=0;state.Phase=phase;cycle.Stage=TurnStage.Start;cycle.Slot=-1;cycle.Requested=0;
            }
            // Exercise both sides' complete command, calculation, and playback receipts.
            for (int slot=0;slot<11;slot++)
            {
                var actor=state[slot];if (!actor.Filled) continue;
                long bytes=0;
                for (int pass=0;pass<2;pass++)
                {
                    long start=0,time=0;
                    for (int iteration=0;iteration<1032;iteration++)
                    {
                        if (iteration==32) { time=System.Diagnostics.Stopwatch.GetTimestamp();start=GC.GetAllocatedBytesForCurrentThread(); }
                        for (int index=0;index<11;index++) if (state[index].Filled) { state[index].Character.Hp=state[index].Character.MaxHp;state[index].Character.Status7c=0; }
                        world.RandomSeed=unchecked((uint)iteration);
                        if (slot>=3)
                        {
                            var decision=encounter.Decide(slot,BattleProgram.Turn);if (!decision.Succeeded) throw new Exception(decision.Error);
                            state.Queue.ExpectedProgram=BattleProgram.Turn;
                        }
                        else
                        {
                            state.PlayerPlan.Add(new(BattleActionKind.Attack,DamageRecord:iteration%7,TargetMask:1<<state.Cycle.Enemies[0]));
                            state.Queue.ExpectedProgram=BattleProgram.PlayerAttack;
                        }
                        state.Queue.Requested++;
                        var begin=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.BeginSequence,actor));if (!begin.Succeeded) throw new Exception(begin.Error);
                        var calculate=encounter.Calculate(slot);if (!calculate.Succeeded) throw new Exception($"Formation {encounter.Formation}, slot {slot}: {calculate.Error}");
                        var advance=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));if (!advance.Succeeded) throw new Exception(advance.Error);
                        int remaining=32;
                        while (state.Queue.Playback.Phase==SequencePhase.Playing)
                        {
                            if (--remaining<0 || !state.Queue.Playback.Acknowledge(state.Queue.Playback.Requested)) throw new Exception("Invalid native playback receipt.");
                            advance=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));if (!advance.Succeeded) throw new Exception(advance.Error);
                        }
                        var finish=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinishSequence));if (!finish.Succeeded) throw new Exception(finish.Error);
                    }
                    bytes=GC.GetAllocatedBytesForCurrentThread()-start;maxAttackTicks=Math.Max(maxAttackTicks,System.Diagnostics.Stopwatch.GetTimestamp()-time);
                }
                totalBytes+=bytes;attacks+=1000;
            }
            // Drive the same native scheduler through a complete victory. The renderer
            // acknowledges each exact action; a test player chooses a basic attack.
            foreach (var member in world.Roster.Active) { member.Hp=member.MaxHp=50000;member.Attack=240;member.Hit=255;member.Agility=100; }
            long lastReceipt=state.Queue.Playback.Requested;
            long cycleAllocated=GC.GetAllocatedBytesForCurrentThread();
            for (int tick=0;tick<30000 && state.Cycle.Stage!=TurnStage.Finished;tick++)
            {
                var step=encounter.AdvanceTick();if (!step.Succeeded) throw new Exception(step.Error);
                if (state.Queue.Playback.AwaitingPlayback)
                {
                    long receipt=state.Queue.Playback.Requested;
                    if (encounter.CompletePlayback(receipt-1) || !encounter.CompletePlayback(receipt) || encounter.CompletePlayback(receipt)) throw new Exception("Native playback accepted a stale or duplicate receipt.");
                    lastReceipt=receipt;
                }
                else if (encounter.PlayerCanAct)
                {
                    int target=-1;foreach (int enemy in state.Cycle.Enemies) if (encounter.IsPlayerTarget(enemy)) { target=enemy;break; }
                    if (target<0) throw new Exception("The scheduler offered a player turn without an eligible enemy.");
                    if (!encounter.Attack(1,target)) throw new Exception("The native basic attack rejected a valid player command.");
                    if (encounter.Attack(1,target) || encounter.Defend()) throw new Exception("A pending action accepted another player command.");
                }
            }
            if (state.Cycle.Result!=BattlePhase.Victory || state.Cycle.Stage!=TurnStage.Finished || lastReceipt==0) throw new Exception("The complete native encounter did not reach victory.");
            long cycleBytes=GC.GetAllocatedBytesForCurrentThread()-cycleAllocated;
            if (cycleBytes!=0) throw new Exception("Native turn progression allocated "+cycleBytes+" bytes.");
            uint expectedGold=0;foreach (int slot in state.Cycle.Enemies) expectedGold+=state[slot].GoldReward;
            if (encounter.DeliverResults().Succeeded || encounter.FinalizeResults().Succeeded) throw new Exception("Results bypassed their preparation or delivery boundary.");
            var prepared=encounter.PrepareResults();if (!prepared.Succeeded) throw new Exception(prepared.Error);
            if (world.Gold!=expectedGold || !state.Rewards.GoldCommitted || !state.Rewards.Ready || !ReferenceEquals(state[0].Character,fei)) throw new Exception("Victory did not award original gold to the actual campaign.");
            uint physical=fei.PhysicalExp,ether=fei.EtherExp,seedAfterResults=world.RandomSeed;
            prepared=encounter.PrepareResults();if (!prepared.Succeeded || world.Gold!=expectedGold || fei.PhysicalExp!=physical || fei.EtherExp!=ether || world.RandomSeed!=seedAfterResults) throw new Exception("Repeated result preparation duplicated progression or RNG draws.");
            var delivered=encounter.DeliverResults();if (!delivered.Succeeded) throw new Exception(delivered.Error);
            foreach (var item in state.Rewards.Items) if (world.Inventory.Quantity(item.Category*256+item.Item)!=item.Quantity) throw new Exception("Original drops did not reach the canonical ordered inventory.");
            delivered=encounter.DeliverResults();if (!delivered.Succeeded || world.Gold!=expectedGold) throw new Exception("Repeated delivery duplicated gold.");
            var finalized=encounter.FinalizeResults();if (!finalized.Succeeded || fei.InEncounter || size==2 && citan.InEncounter) throw new Exception("Result finalization did not retire actual character effects.");
            cycles++;
            world.EndBattle();
            if (encounter.Calculate(0).Succeeded || encounter.Decide(state.Cycle.Enemies[0],BattleProgram.Turn).Succeeded || !ReferenceEquals(world.Roster.Active[0],fei)) throw new Exception("A retired encounter retained command authority or merged party stats.");
            formations++;
        }
        if (totalBytes!=0) throw new Exception("Native formation attacks allocated "+totalBytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_ENCOUNTERS_PASS formations={formations} party_sizes=1,2 attacks={attacks} runtime_bytes={totalBytes} max_load_bytes={maxLoadBytes} canonical_roster=1 local_enemies=1 released_json=1 exact_playback_receipts=1 retired_rejected=1 runtime_graphs=0 victory_cycles={cycles} retail_player_target_cases=192 reward_delivery=1 idempotent_rewards=1 max_batch_mean_attack_us={maxAttackTicks*1000000d/frequency/1000}");
    }
}
