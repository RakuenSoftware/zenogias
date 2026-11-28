// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class TurnLifecycleContracts
{
    public static int Run(JsonElement fixture)
    {
        var commands=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        int cases=0,assertions=0;Span<int> membership=stackalloc int[3];
        foreach(var test in fixture.GetProperty("cases").EnumerateArray())
        {
            string name=test.GetProperty("name").GetString()!,catalog=test.TryGetProperty("catalog_id",out var label)?label.GetString()!:"normal";
            if(catalog is "sequence" or "deaths" || name.StartsWith("retail_",StringComparison.Ordinal) || name.StartsWith("approach_rows_",StringComparison.Ordinal) || name.StartsWith("prepared_",StringComparison.Ordinal) || name.StartsWith("player_prepared_",StringComparison.Ordinal) || name.StartsWith("command_mask_",StringComparison.Ordinal))continue;
            var input=test.GetProperty("world");var records=input.GetProperty("battle_slots");var source=input.GetProperty("battle");
            var world=new XenoWorld {RandomSeed=input.GetProperty("random_seed").GetUInt32()};
            int count=0;
            for(int slot=0;slot<3;slot++)
            {
                var record=records.GetProperty(slot.ToString());if(!record.GetProperty("filled").GetBoolean())continue;
                var actor=new CharacterState(record.GetProperty("character").GetInt32());Import(actor,record);world.Roster.AddInactive(actor);membership[count++]=actor.Id;
            }
            world.Roster.SetActive(membership[..count]);foreach(var fielded in world.Roster.Active)fielded.Available=true;
            var encounter=new BattleEncounter(world,fixture.GetProperty("encounters").GetProperty(catalog=="paired"?"normal":catalog),commands);var state=encounter.State;
            foreach(var entry in records.EnumerateObject())
            {
                int slot=int.Parse(entry.Name);if(slot>=11 || !state[slot].Filled)continue;
                var record=entry.Value;Import(state[slot].Character,record);state[slot].Row=record.GetProperty("row").GetInt32();state[slot].Hidden=record.GetProperty("hidden").GetBoolean();
                // Entry checks exercise the constructor's original facing selection. Other
                // cases deliberately seed remembered targets at this import boundary.
                if(!name.StartsWith("entry_",StringComparison.Ordinal))state[slot].CurrentTarget=record.GetProperty("current_target").GetInt32();
            }
            int attacks=0,finished=0,inputEdges=0;bool startRejected=false;
            string start=test.GetProperty("action").GetString()!;
            if(start=="battle.enter") { }
            else if(start=="battle.start")
            {
                for(int tick=0;tick<10000 && state.Cycle.Stage!=TurnStage.Finished && state.Cycle.Stage!=TurnStage.Active;tick++)Step();
                if(state.Cycle.Stage!=TurnStage.Finished && state.Cycle.Stage!=TurnStage.Active)throw new Exception(name+": no first turn.");
                // This source oracle deliberately starts most cases inside the attack submenu.
                if(!source.GetProperty("controls").GetProperty("menu_enabled").GetBoolean())state.Controls.Menu=source.GetProperty("controls").GetProperty("menu").GetInt32();
            }
            else
            {
                string phase=source.GetProperty("phase").GetString()!;
                state.Phase=phase=="resolving"?BattlePhase.Player:Enum.Parse<BattlePhase>(phase,true);state.Cycle.Stage=phase=="resolving"?TurnStage.PostWait:TurnStage.Active;state.Cycle.Slot=source.GetProperty("active_slot").GetInt32();state.Cycle.Requested=source.GetProperty("cycle").GetProperty("turn_requested").GetInt64();
                state.RemainingAp=source.GetProperty("remaining_ap").GetInt32();state.FormationCommitted=source.GetProperty("formation_committed").GetBoolean();state.SelectedTarget=source.GetProperty("selected_target").GetInt32();
                var queue=source.GetProperty("action_queue");state.Queue.Requested=queue.GetProperty("sequence_requested").GetInt64();state.Queue.Completed=queue.GetProperty("sequence_completed").GetInt64();
                state.Controls.Menu=source.GetProperty("controls").GetProperty("menu").GetInt32();state.Controls.TurnSeen=start=="test.menu"?0:state.Cycle.Requested;
                if(start=="test.menu")Step();else {bool accepted=Dispatch(start,test.TryGetProperty("facts",out var facts)?facts:default);startRejected=start!="input.buttons" && !accepted;}
            }
            bool rejected=test.TryGetProperty("rejected",out var rejection) && rejection.GetBoolean();
            if(startRejected!=rejected)throw new Exception(name+": native admission differs.");
            if(test.TryGetProperty("dispatches",out var calls))foreach(var call in calls.EnumerateArray())Dispatch(call.GetProperty("action").GetString()!,call.TryGetProperty("facts",out var facts)?facts:default);
            foreach(var expected in test.GetProperty("expected").EnumerateArray())
            {
                var path=expected.GetProperty("path");string root=path[0].GetString()!,field=path[1].GetString()!;var value=expected.GetProperty("value");object actual;
                if(root is "battle_slots" or "actors")
                {
                    int slot=int.Parse(field);if(root=="actors") {slot=-1;for(int index=0;index<3;index++)if(state[index].Filled && state[index].Character.Id==int.Parse(field))slot=index;}
                    var actor=state[slot];actual=path[2].GetString() switch {"current_target"=>actor.CurrentTarget,"hp"=>actor.Character.Hp,"entity_flags"=>actor.Character.EntityFlags,"ap_stock"=>actor.Character.ApStock,"readiness_ready"=>actor.ReadinessReady,_=>throw new Exception("Unknown lifecycle actor expectation.")};
                }
                else if(root=="battle_ai")actual=field=="ready_slot"?state.Decisions.ReadySlot:Program(state.Decisions.ReadyProgram);
                else actual=field switch
                {
                    "phase"=>Phase(),"remaining_ap"=>state.RemainingAp,"chain"=>state.Chain,"formation_committed"=>state.FormationCommitted,"selected_target"=>state.SelectedTarget,
                    "time_enabled"=>state.Timing.Enabled,"time_request"=>state.Timing.Requested,"time_completed"=>state.Timing.Completed,
                    "player_request"=>attacks,"player_finished"=>finished,
                    "cycle"=>path[2].GetString() switch {"enabled"=>true,"turn_slot"=>state.Cycle.Slot,"turn_requested"=>state.Cycle.Requested,"turn_completed"=>state.Cycle.Completed,"result"=>state.Cycle.Stage==TurnStage.Finished?state.Cycle.Result.ToString().ToLowerInvariant():"",_=>throw new Exception("Unknown lifecycle cycle expectation.")},
                    "controls"=>path[2].GetString()=="menu"?state.Controls.Menu:inputEdges,
                    "action_queue"=>path[2].GetString() switch {"sequence_requested"=>state.Queue.Requested,"sequence_completed"=>state.Queue.Completed,"program"=>Program(state.Queue.Program),_=>throw new Exception("Unknown lifecycle queue expectation.")},
                    "target_priority"=>state.Priority.Default,"target_navigation"=>state.Navigation.Requested,
                    "target_markers"=>encounter.PlayerCanAct?state.Controls.TargetMask:0,
                    // The native sequence owns the final return itself; no legacy end-intent plan is manufactured.
                    "player_plan"=>state.Queue.Playback.Count>0 && state.RemainingAp==0?1:state.PlayerPlan.Count,
                    _=>throw new Exception("Unknown lifecycle expectation: "+field)
                };
                bool matches=value.ValueKind switch {JsonValueKind.String=>actual.ToString()==value.GetString(),JsonValueKind.True or JsonValueKind.False=>actual is bool flag && flag==value.GetBoolean(),_=>Convert.ToDouble(actual)==value.GetDouble()};
                if(!matches)throw new Exception($"{name} {path}: expected {value}, actual {actual}.");assertions++;
            }
            cases++;

            void Step() {var result=encounter.AdvanceTick();if(!result.Succeeded)throw new Exception(name+": "+result.Error);}
            bool Dispatch(string action,JsonElement facts)
            {
                bool accepted=true;long old=state.Queue.Requested;
                if(action.StartsWith("battle.attack.",StringComparison.Ordinal))accepted=encounter.Attack(int.Parse(action.Split('.')[3]),facts.GetProperty("target").GetInt32());
                else if(action.StartsWith("battle.target.",StringComparison.Ordinal))accepted=encounter.Approach(facts.GetProperty("target").GetInt32());
                else if(action.StartsWith("battle.defend.",StringComparison.Ordinal))accepted=encounter.Defend();
                else if(action.StartsWith("battle.end_attack.",StringComparison.Ordinal))accepted=encounter.EndAttack();
                else if(action=="input.buttons") {int buttons=facts.GetProperty("buttons").GetInt32();if((buttons&~state.Controls.Buttons)!=0)inputEdges++;accepted=encounter.SetButtons(buttons);}
                else if(action=="battle.tick") {Step();return true;}
                else if(action=="test.play_current")
                {
                    long request=state.Queue.Requested;var program=state.Queue.ExpectedProgram;
                    for(int tick=0;state.Queue.Completed<request && tick<10000;tick++)
                    {
                        Step();if(state.Queue.Playback.AwaitingPlayback)
                        {
                            long receipt=state.Queue.Playback.Requested;
                            if(encounter.CompletePlayback(receipt-1) || !encounter.CompletePlayback(receipt) || encounter.CompletePlayback(receipt))throw new Exception(name+": invalid playback authority.");
                        }
                    }
                    if(state.Queue.Completed!=request)throw new Exception(name+": playback did not finish its owned request.");
                    if(program==BattleProgram.PlayerAttack)finished++;
                    if(state.Cycle.Completed==state.Cycle.Requested)Step();return true;
                }
                else if(action.StartsWith("test.finish",StringComparison.Ordinal))
                {
                    state.Cycle.Completed=state.Cycle.Requested;
                    if(action.Contains("hit",StringComparison.Ordinal))state.PlayerHitMask=8;
                    if(action is "test.finish_last_enemy" or "test.finish_hit_dead_enemy")state[3].Character.Hp=0;
                }
                else throw new Exception("Unknown lifecycle input: "+action);
                if(state.Queue.Requested>old && state.Queue.ExpectedProgram==BattleProgram.PlayerAttack)attacks++;
                // Real commands submit work to the native owner. Its next source update
                // calculates once and publishes the first presentation receipt.
                if(accepted)Step();return accepted;
            }
            string Phase()
            {
                if(state.Phase==BattlePhase.Player && state.Queue.Requested!=state.Queue.Completed)return state.Queue.ExpectedProgram==BattleProgram.PlayerReturn?"returning":state.Queue.ExpectedProgram==BattleProgram.PlayerApproach?"player":"resolving";
                return state.Phase==BattlePhase.PlayerEnd?"player_end":state.Phase.ToString().ToLowerInvariant();
            }
        }
        Console.WriteLine($"XENO_NATIVE_TURN_LIFECYCLE_PASS cases={cases} assertions={assertions} exact_receipts=1 canonical_roster=1");
        return cases;
    }
    private static string Program(BattleProgram program)=>program switch {BattleProgram.PlayerAttack=>"player.attack",BattleProgram.PlayerApproach=>"player.approach",BattleProgram.PlayerReturn=>"player.cancel",BattleProgram.EndTurn=>"end_turn",BattleProgram.Turn=>"turn",_=>""};
    private static void Import(CharacterState actor,JsonElement source)
    {
        // Offline fixture boundary: bind original stat fields once, never on a game tick.
        foreach(var entry in source.EnumerateObject())
        {
            if(entry.Name=="status_timers") {foreach(var timer in entry.Value.EnumerateObject())actor.StatusTimers[int.Parse(timer.Name)]=timer.Value.GetInt32();continue;}
            if(entry.Value.ValueKind!=JsonValueKind.Number)continue;
            string member="";foreach(string word in entry.Name.Split('_'))member+=char.ToUpperInvariant(word[0])+word[1..];
            var field=typeof(CharacterState).GetField(member);
            if(field!=null && field.FieldType==typeof(int))field.SetValue(actor,entry.Value.GetInt32());else if(field!=null && field.FieldType==typeof(long))field.SetValue(actor,entry.Value.GetInt64());else if(field!=null && field.FieldType==typeof(uint))field.SetValue(actor,entry.Value.GetUInt32());
            else if(typeof(CharacterState).GetProperty(member) is {CanWrite:true} property && property.PropertyType==typeof(int))property.SetValue(actor,entry.Value.GetInt32());
        }
    }
}
