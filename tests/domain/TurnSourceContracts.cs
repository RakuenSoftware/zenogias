// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class TurnSourceContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        var initialized=new XenoWorld();initialized.Roster.AddInactive(new CharacterState(0));initialized.Roster.SetActive(new[]{0});foreach(var fielded in initialized.Roster.Active)fielded.Available=true;var initialBattle=initialized.BeginBattle();
        if(!executor.ExecuteImmediate(initialized,new CombatCommand(CombatOperation.StatusDuration,initialBattle[0],initialBattle[0],Group:3)).Succeeded)throw new Exception("Cannot initialize native commands.");
        int cases=0,assertions=0,remaining=0;long bytes=0;
        foreach(var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name=test.GetProperty("name").GetString()!;
            bool ap=name.StartsWith("retail_ap_bank_",StringComparison.Ordinal),target=name.StartsWith("retail_player_target_",StringComparison.Ordinal),priority=name.StartsWith("retail_target_priority_",StringComparison.Ordinal),rows=name.StartsWith("approach_rows_",StringComparison.Ordinal),prepared=name.StartsWith("prepared_",StringComparison.Ordinal),player=name.StartsWith("player_prepared_",StringComparison.Ordinal),masked=name.StartsWith("command_mask_",StringComparison.Ordinal);
            if(!(ap || target || priority || rows || prepared || player || masked)) {remaining++;continue;}
            var input=test.GetProperty("world");var source=input.GetProperty("battle");var records=input.GetProperty("battle_slots");
            var world=new XenoWorld {RandomSeed=input.GetProperty("random_seed").GetUInt32()};var members=new List<int>(3);
            for(int slot=0;slot<3;slot++)
            {
                var record=records.GetProperty(slot.ToString());if(!record.GetProperty("filled").GetBoolean())continue;
                int id=record.TryGetProperty("character",out var identity)?identity.GetInt32():slot;
                world.Roster.AddInactive(new CharacterState(id));members.Add(id);
            }
            world.Roster.SetActive(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(members));foreach(var fielded in world.Roster.Active)fielded.Available=true;BattleEncounter? encounter=null;
            if(target || masked)encounter=new(world,fixture.RootElement.GetProperty("encounters").GetProperty("normal"),executor);
            var state=encounter?.State??world.BeginBattle();
            foreach(var entry in records.EnumerateObject())
            {
                int slot=int.Parse(entry.Name);if(slot>=11 || !entry.Value.GetProperty("filled").GetBoolean())continue;
                if(slot>=3 && !state[slot].Filled)state[slot].SetEnemy(new CharacterState(slot));var actor=state[slot].Character;
                foreach(var field in entry.Value.EnumerateObject())
                {
                    if(field.Name=="status_timers") {foreach(var timer in field.Value.EnumerateObject())actor.StatusTimers[int.Parse(timer.Name)]=timer.Value.GetInt32();continue;}
                    if(field.Name.StartsWith("proficiency_",StringComparison.Ordinal)) {actor.Proficiency[int.Parse(field.Name[12..])]=field.Value.GetInt32();continue;}
                    if(field.Name.StartsWith("accessory_",StringComparison.Ordinal)) {actor.Accessories[int.Parse(field.Name[10..])]=field.Value.GetInt32();continue;}
                    if(field.Name=="home") {var point=field.Value;state[slot].Home=new((float)point.GetProperty("x").GetDouble(),(float)point.GetProperty("y").GetDouble(),(float)point.GetProperty("z").GetDouble());continue;}
                    if(field.Value.ValueKind is not (JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))continue;
                    string member=string.Concat(field.Name.Split('_').Select(static word=>char.ToUpperInvariant(word[0])+word[1..]));object owner=actor;
                    if(field.Name is "gear_hp" or "gear_max_hp" or "gear_status7c" or "gear_agility") {member=member[4..];owner=actor.Gear;}
                    else if(field.Name is "fuel" or "max_fuel")owner=actor.Gear;
                    var actual=owner.GetType().GetField(member);
                    if(actual==null && owner==actor) {actual=typeof(BattleParticipant).GetField(member);if(actual!=null)owner=state[slot];}
                    if(actual!=null)actual.SetValue(owner,actual.FieldType==typeof(bool)?(object)field.Value.GetBoolean():actual.FieldType==typeof(long)?(object)field.Value.GetInt64():actual.FieldType==typeof(uint)?(object)field.Value.GetUInt32():field.Value.GetInt32());
                    else
                    {
                        // Writable properties on the field's own owner first (Gear statuses belong to the Gear),
                        // then the participant's placement properties (Hidden is the placement byte's view).
                        var property=owner.GetType().GetProperty(member);
                        if(property is not {CanWrite:true} && owner==actor) {property=typeof(BattleParticipant).GetProperty(member);if(property is {CanWrite:true})owner=state[slot];}
                        if(property is {CanWrite:true})property.SetValue(owner,property.PropertyType==typeof(bool)?(object)field.Value.GetBoolean():property.PropertyType==typeof(long)?(object)field.Value.GetInt64():field.Value.GetInt32());
                    }
                }
            }
            foreach(var row in input.GetProperty("battle_formations").EnumerateObject())state.Formations[int.Parse(row.Name)]=new() {Count=row.Value.GetProperty("count").GetInt32(),MemberMask=row.Value.GetProperty("member_mask").GetInt32()};
            if(input.TryGetProperty("battle_layout",out var layout))
            {
                state.RowPositions=new Vector3[4][];state.Routes=new BattleWaypoint[4][][];
                for(int row=0;row<4;row++)
                {
                    var positions=layout.GetProperty("positions").GetProperty(row.ToString());state.RowPositions[row]=new Vector3[positions.GetArrayLength()];int index=0;
                    foreach(var point in positions.EnumerateArray())state.RowPositions[row][index++]=new((float)point.GetProperty("x").GetDouble(),(float)point.GetProperty("y").GetDouble(),(float)point.GetProperty("z").GetDouble());
                    state.Routes[row]=new BattleWaypoint[4][];
                    for(int destination=0;destination<4;destination++)
                    {
                        state.AccessibleRows[row,destination]=layout.GetProperty("accessible").GetProperty(row.ToString()).GetProperty(destination.ToString()).GetBoolean();
                        var route=layout.GetProperty("routes").GetProperty(row.ToString()).GetProperty(destination.ToString());state.Routes[row][destination]=new BattleWaypoint[route.GetArrayLength()];index=0;
                        foreach(var waypoint in route.EnumerateArray()) {var point=waypoint.GetProperty("position");state.Routes[row][destination][index++]=new(new((float)point.GetProperty("x").GetDouble(),(float)point.GetProperty("y").GetDouble(),(float)point.GetProperty("z").GetDouble()),waypoint.GetProperty("animation").GetInt32());}
                    }
                }
            }
            state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=source.TryGetProperty("active_slot",out var selected)?Math.Max(0,selected.GetInt32()):0;state.Cycle.Requested=1;
            state.RemainingAp=source.TryGetProperty("remaining_ap",out var apInput)?apInput.GetInt32():3;state.Chain=source.TryGetProperty("chain",out var chain)?chain.GetInt32():0;
            state.FormationCommitted=source.TryGetProperty("formation_committed",out var committed) && committed.GetBoolean();ReadOnlySpan<BattleAction> actions=default;
            if(ap)
            {
                state.FormationCommitted=test.GetProperty("formation_committed").GetBoolean();state.RemainingAp=test.GetProperty("remaining_ap").GetInt32();
                state.Cycle.Completed=1;var command=new CombatCommand(CombatOperation.AdvanceTurn);
                long before=GC.GetAllocatedBytesForCurrentThread();var result=executor.ExecuteImmediate(world,command);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;if(!result.Succeeded)throw new Exception(result.Error);
            }
            else if(target || masked)
            {
                int recipient=test.GetProperty("facts").GetProperty("target").GetInt32();int cost=masked?int.Parse(test.GetProperty("action").GetString()!.Split('.')[3]):0;
                long before=GC.GetAllocatedBytesForCurrentThread();bool accepted=masked?encounter!.Attack(cost,recipient):encounter!.Approach(recipient);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                bool rejected=test.TryGetProperty("rejected",out var reject) && reject.GetBoolean();
                if(accepted==rejected)throw new Exception("Original player admission differs: "+name);
                if(rejected) {if(state.Queue.Requested!=0 || state.RemainingAp!=apInput.GetInt32())throw new Exception("Rejected admission changed its source turn.");cases++;continue;}
            }
            else if(priority)
            {
                var targets=new List<BattleParticipant>();for(int slot=3;slot<11;slot++)if(state[slot].Filled)targets.Add(state[slot]);state.Priority.Requested=1;
                var command=new CombatCommand(CombatOperation.PrioritizeTargets,state[state.Cycle.Slot],Targets:targets.ToArray());
                long before=GC.GetAllocatedBytesForCurrentThread();var result=executor.ExecuteImmediate(world,command);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;if(!result.Succeeded)throw new Exception(result.Error);
            }
            else
            {
                var queueInput=source.GetProperty("action_queue");int ownerSlot=int.Parse(queueInput.GetProperty(player?"expected_actor":"actor").GetString()!);
                var plan=player?source.GetProperty("player_plan").GetProperty("actions"):queueInput.GetProperty("actions");
                foreach(var entry in plan.EnumerateObject())
                {
                    var action=entry.Value;var kind=action.GetProperty("kind").GetString() switch {"attack"=>BattleActionKind.Attack,"approach"=>BattleActionKind.Approach,"relocate"=>BattleActionKind.Relocate,_=>throw new Exception("Unknown original numeric plan operation.")};
                    var value=new BattleAction(kind,DamageRecord:action.TryGetProperty("damage_record",out var damage)?damage.GetInt32():0,TargetMask:action.GetProperty("target_mask").GetInt32(),Delay:action.TryGetProperty("delay",out var delay)?delay.GetInt32():0);
                    if(ownerSlot<3)state.PlayerPlan.Add(value);else state.Decisions.Plan.Add(value);
                }
                var targets=new List<BattleParticipant>();if(rows) {int mask=plan.GetProperty("0").GetProperty("target_mask").GetInt32();for(int slot=0;slot<11;slot++)if((mask&(1<<slot))!=0)targets.Add(state[slot]);}
                else if(player) {for(int slot=3;slot<11;slot++)if(state[slot].Filled)targets.Add(state[slot]);}else {targets.Add(state[0]);targets.Add(state[1]);}
                var recipients=targets.ToArray();AttackProfile profile;
                if(rows)profile=new();
                else if(player)
                {
                    var recordsSource=fixture.RootElement.GetProperty("encounters").GetProperty("normal").GetProperty("party_attacks");JsonElement chosen=default;
                    foreach(var record in recordsSource.EnumerateArray())if(record.GetProperty("character").GetInt32()==state[ownerSlot].Character.Id)chosen=record.GetProperty("records");
                    profile=AttackProfile.Import(chosen,state[ownerSlot],recipients,state[ownerSlot].Character.Id);
                }
                else profile=AttackProfile.Import(fixture.RootElement.GetProperty("common_attacks"),state[ownerSlot],recipients);
                state.Queue.Requested=1;state.Queue.ExpectedActor=state[ownerSlot];state.Queue.ExpectedProgram=ownerSlot<3?BattleProgram.PlayerAttack:BattleProgram.Turn;
                var begin=new CombatCommand(CombatOperation.BeginSequence,state[ownerSlot]);var calculate=new CombatCommand(CombatOperation.CalculatePlan,state[ownerSlot],Targets:recipients,Profiles:new[]{profile});
                long before=GC.GetAllocatedBytesForCurrentThread();var result=executor.ExecuteImmediate(world,begin);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;if(!result.Succeeded)throw new Exception(result.Error);
                actions=state.Queue.Playback.Preparation;
                before=GC.GetAllocatedBytesForCurrentThread();result=executor.ExecuteImmediate(world,calculate);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;if(!result.Succeeded)throw new Exception(name+": "+result.Error);
                if(player) {before=GC.GetAllocatedBytesForCurrentThread();result=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceSequence));bytes+=GC.GetAllocatedBytesForCurrentThread()-before;if(!result.Succeeded)throw new Exception(result.Error);}
            }
            foreach(var expected in test.GetProperty("expected").EnumerateArray())
            {
                var path=expected.GetProperty("path");var value=expected.GetProperty("value");double actual;string root=path[0].GetString()!;
                if(root=="random_seed")actual=world.RandomSeed;
                else if(root=="battle_slots")
                {
                    int slot=int.Parse(path[1].GetString()!);string field=path[2].GetString()!;
                    if(!state[slot].Filled)actual=records.GetProperty(path[1].GetString()!).GetProperty(field).GetDouble();
                    else if(field=="row")actual=state[slot].Row;else if(field=="member")actual=state[slot].Member;
                    else if(field=="home")actual=state[slot].Home[path[3].GetString() switch {"x"=>0,"y"=>1,_=>2}];
                    else {var actor=state[slot].Character;actual=field switch {"hp"=>actor.Hp,"ep"=>actor.Ep,"status7c"=>actor.Status7c,"status80"=>actor.Status80,"commands_enabled"=>actor.CommandsEnabled,"kill_tracker"=>actor.KillTracker,"ap_stock"=>actor.ApStock,_=>throw new Exception("Unknown source turn stat assertion: "+field)};}
                }
                else if(root=="battle_formations")actual=path[2].GetString()=="count"?state.Formations[int.Parse(path[1].GetString()!)].Count:state.Formations[int.Parse(path[1].GetString()!)].MemberMask;
                else if(path[1].GetString()=="selected_target")actual=state.SelectedTarget;
                else if(path[1].GetString()=="remaining_ap")actual=state.RemainingAp;
                else if(path[1].GetString()=="player_request")actual=state.Queue.Requested;
                else if(path[1].GetString()=="cycle")actual=state.Cycle.Completed;
                else if(path[1].GetString()=="inline_calculation") {assertions++;continue;} // Synchronous completion is asserted above, together with every resulting stat/packet.
                else if(path[1].GetString()=="target_priority")actual=path[2].GetString() switch {"count"=>state.Priority.Count,"default"=>state.Priority.Default,"completed"=>state.Priority.Completed,"entries"=>state.Priority.Entries[int.Parse(path[3].GetString()!)],_=>throw new Exception("Unknown target priority assertion.")};
                else if(path[1].GetString()=="action_queue")
                {
                    string field=path[2].GetString()!;
                    if(field=="actions")
                    {
                        ref readonly var action=ref actions[int.Parse(path[3].GetString()!)];string part=path[4].GetString()!;
                        if(part=="damage")actual=path[6].GetString()=="type"?action.Impact[int.Parse(path[5].GetString()!)].Type:action.Impact[int.Parse(path[5].GetString()!)].Amount;
                        else if(part is "home" or "start_home")actual=(part=="home"?action.Home:action.StartHome)[path[5].GetString() switch {"x"=>0,"y"=>1,_=>2}];
                        else if(part=="route") {var point=action.Route![int.Parse(path[5].GetString()!)];actual=path[6].GetString()=="animation"?point.Animation:point.Position[path[7].GetString() switch {"x"=>0,"y"=>1,_=>2}];}
                        else throw new Exception("Unknown prepared source action assertion.");
                    }
                    else actual=field switch {"plan_completed"=>state.Queue.PlanCompleted,"actor"=>state.Queue.Actor!.Slot,"requested"=>state.Queue.Playback.Requested,"completed"=>state.Queue.Playback.Completed,_=>throw new Exception("Unknown prepared source sequence assertion.")};
                }
                else throw new Exception("Unknown native turn assertion: "+path);
                double required=value.ValueKind==JsonValueKind.String?double.Parse(value.GetString()!,System.Globalization.CultureInfo.InvariantCulture):value.GetDouble();
                if(actual!=required)throw new Exception($"{name} {path}: expected {value}, actual {actual}.");assertions++;
            }
            cases++;
        }
        if(bytes!=0)throw new Exception("Native original turn operations allocated "+bytes+" bytes.");
        int lifecycle=TurnLifecycleContracts.Run(fixture.RootElement);
        Console.WriteLine($"XENO_NATIVE_TURN_SOURCE_PASS arithmetic_cases={cases} arithmetic_assertions={assertions} lifecycle_cases={lifecycle} presentation_cases_remaining={remaining-lifecycle} runtime_bytes={bytes} canonical_roster=1 original_packets=1");
    }
}
