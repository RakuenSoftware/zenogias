// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class StatusContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));
        var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        int cases=0,assertions=0,barriers=0;long bytes=0,initializationBytes=0;
        foreach(var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var source=test.GetProperty("world");var world=new XenoWorld();
            string name=test.GetProperty("name").GetString()!;bool turn=name.StartsWith("turn.",StringComparison.Ordinal);
            // Import once into actual roster records. Enemy records belong only to this encounter.
            for(int slot=0;slot<3;slot++)world.Roster.AddInactive(new CharacterState(slot));
            world.Roster.SetActive(turn?new[]{0}:new[]{0,1,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;var battle=world.BeginBattle();
            int target=turn?0:source.GetProperty("battle").GetProperty(name.StartsWith("duration.",StringComparison.Ordinal)?"status_duration":"status_expiration").GetProperty("target").GetInt32();
            for(int slot=0;slot<11;slot++)
            {
                var row=source.GetProperty("battle_slots").GetProperty(slot.ToString());
                if(row.TryGetProperty("$ref",out _))row=source.GetProperty("actors").GetProperty("recipient");
                if(row.TryGetProperty("filled",out var filled) && !filled.GetBoolean())continue;
                if(slot>=3)battle[slot].SetEnemy(new CharacterState(slot));
                var actor=battle[slot].Character;
                foreach(var property in row.EnumerateObject())
                {
                    if(property.Name=="status_timers") { foreach(var timer in property.Value.EnumerateObject())actor.StatusTimers[int.Parse(timer.Name)]=timer.Value.GetInt32();continue; }
                    if(property.Value.ValueKind!=JsonValueKind.Number)continue;
                    int value=property.Value.GetInt32();
                    switch(property.Name)
                    {
                        case "status32":actor.Status32=value;break;case "status7c":actor.Status7c=value;break;
                        case "status80":actor.Status80=value;break;case "status84":actor.Status84=value;break;
                        case "status86":actor.Status86=value;break;case "status88":actor.Status88=value;break;
                        case "status8a":actor.Status8a=value;break;case "status8c":actor.Status8c=value;break;
                        case "status8e":actor.Status8e=value;break;case "stop_ticks":actor.StopTicks=value;break;
                        case "commands_enabled":actor.CommandsEnabled=value;break;case "entity_flags":actor.EntityFlags=value;break;
                        case "hp":actor.Hp=value;break;case "agility":actor.Agility=value;break;case "ap_per_turn":actor.ApPerTurn=value;break;
                        // The fixtures' action modifier is byte 27h of record 0 (800d2caa = 0) of the slot's banks.
                        case "action_modifier":if(slot<3){battle.RecordDelays[slot*BattleState.FootRecords]=battle.RecordDelays[3*BattleState.FootRecords+slot*BattleState.GearRecords]=(short)value;}break;
                    }
                }
            }
            if(cases==0)
            {
                // Initialize the command executor before measuring gameplay. An unsupported status
                // group is a retail no-op and must leave every imported source value untouched.
                long start=GC.GetAllocatedBytesForCurrentThread();
                var initialized=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.StatusDuration,battle[0],battle[target],Group:3));
                initializationBytes=GC.GetAllocatedBytesForCurrentThread()-start;
                if(!initialized.Succeeded)throw new Exception(initialized.Error);
            }
            if(turn)
            {
                // Exercise both dependency orders without a generated gameplay graph. In particular,
                // selecting an actor cannot expose its turn before expiration acknowledges the request.
                bool reverse=name.EndsWith("True",StringComparison.Ordinal);
                for(int tick=0;tick<150;tick++)
                {
                    for(int phase=0;phase<5;phase++)
                    {
                        int index=reverse?4-phase:phase;CombatCommand command;
                        if(index==0)command=new(CombatOperation.AdvanceTurn);
                        else if(index==1)command=new(CombatOperation.InitializeReadiness);
                        else if(index==2)command=new(CombatOperation.TickReadiness);
                        else if(index==3)command=new(CombatOperation.SelectReady);
                        else
                        {
                            if(battle.StatusExpiration.Requested==battle.StatusExpiration.Completed)continue;
                            if(battle.Phase==BattlePhase.Player || battle.Cycle.Requested!=0)throw new Exception("A player turn bypassed pending status expiration.");
                            command=new(CombatOperation.ExpireStatus,Target:battle.StatusExpiration.Target);barriers++;
                        }
                        if(command.Operation==CombatOperation.InitializeReadiness && battle.Timing.InitializeRequested==battle.Timing.InitializeCompleted)continue;
                        if(command.Operation==CombatOperation.SelectReady && battle.Timing.SelectRequested==battle.Timing.SelectCompleted)continue;
                        if(command.Operation==CombatOperation.TickReadiness) { if(!battle.Timing.Enabled)continue;battle.Timing.Requested++; }
                        long before=GC.GetAllocatedBytesForCurrentThread();var result=executor.ExecuteImmediate(world,command);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;if(!result.Succeeded)throw new Exception(name+": "+result.Error);
                    }
                }
            }
            else
            {
                bool duration=name.StartsWith("duration.",StringComparison.Ordinal);
                var request=source.GetProperty("battle").GetProperty(duration?"status_duration":"status_expiration");
                battle.StatusExpiration.Requested=request.GetProperty("requested").GetInt64();
                var command=duration?new CombatCommand(CombatOperation.StatusDuration,battle[request.GetProperty("attacker").GetInt32()],battle[target],Group:request.GetProperty("group").GetInt32(),Mask:request.GetProperty("mask").GetInt32(),Duration:request.GetProperty("duration").GetInt32(),ModifierTarget:battle[request.GetProperty("modifier_target").GetInt32()],Completion:battle.StatusExpiration):new CombatCommand(CombatOperation.ExpireStatus,Target:battle[target]);
                long before=GC.GetAllocatedBytesForCurrentThread();var result=executor.ExecuteImmediate(world,command);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;if(!result.Succeeded)throw new Exception(name+": "+result.Error);
            }
            var recipient=battle[target].Character;
            foreach(var expected in test.GetProperty("expected").EnumerateArray())
            {
                var path=expected.GetProperty("path");var value=expected.GetProperty("value");long actual;
                if(path[0].GetString()=="actors")actual=path[2].GetString() switch
                {
                    "stop_ticks"=>recipient.StopTicks,"status_timers"=>recipient.StatusTimers[int.Parse(path[3].GetString()!)],
                    "commands_enabled"=>recipient.CommandsEnabled,"status7c"=>recipient.Status7c,"status80"=>recipient.Status80,
                    "status84"=>recipient.Status84,"status86"=>recipient.Status86,"status88"=>recipient.Status88,
                    "status8a"=>recipient.Status8a,"status8c"=>recipient.Status8c,"status8e"=>recipient.Status8e,
                    _=>throw new Exception("Unknown status assertion: "+path)
                };
                else if(path[1].GetString()=="phase")
                {
                    if(battle.Phase.ToString().ToLowerInvariant()!=value.GetString())throw new Exception(name+" "+path+": "+battle.Phase);
                    assertions++;continue;
                }
                else actual=path[1].GetString() switch
                {
                    "status_duration"=>battle.StatusExpiration.Completed,
                    "status_expiration"=>path[2].GetString() switch { "requested"=>battle.StatusExpiration.Requested,"completed"=>battle.StatusExpiration.Completed,"expired_mask"=>battle.StatusExpiration.ExpiredMask,_=>throw new Exception("Unknown expiration assertion.") },
                    "active_slot"=>battle.Timing.ActiveSlot,"cycle"=>battle.Cycle.Requested,
                    _=>throw new Exception("Unknown battle status assertion: "+path)
                };
                if(actual!=value.GetInt64())throw new Exception($"{name} {path}: expected {value}, actual {actual}.");
                assertions++;
            }
            cases++;
        }
        if(bytes!=0)throw new Exception("Native status commands allocated "+bytes+" bytes.");
        if(barriers!=2)throw new Exception("Both native turn dependency orders must reach the expiration barrier.");
        Console.WriteLine($"XENO_TYPED_STATUS_PASS cases={cases} assertions={assertions} expiration_barriers={barriers} canonical_roster=1 native_commands=1 runtime_bytes={bytes} initialization_bytes={initializationBytes}");
    }
}
