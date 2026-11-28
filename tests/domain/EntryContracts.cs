// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class EntryContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));int cases=0,assertions=0;long bytes=0;
        var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        foreach(var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var input=test.GetProperty("world");var world=new XenoWorld { RandomSeed=0 };string name=test.GetProperty("name").GetString()!;
            if(test.GetProperty("action").GetString()=="battle.frames")
            {
                var bounds=world.BeginBattle()[0];bounds.SourceScale=input.GetProperty("battle_slots").GetProperty("0").GetProperty("source_scale").GetInt32();
                var facts=test.GetProperty("facts");int extent=facts.GetProperty("frame_extents").GetProperty("0").GetInt32(),height=facts.GetProperty("frame_heights").GetProperty("0").GetInt32();
                int scaledExtent=0,scaledHeight=0;bool invalid=false;
                try { scaledExtent=bounds.ScaleFrameBound(extent);scaledHeight=bounds.ScaleFrameBound(height); }catch(ArgumentOutOfRangeException) { invalid=true; }
                bool rejected=test.TryGetProperty("rejected",out var invalidExpected) && invalidExpected.GetBoolean();
                if(invalid!=rejected)throw new Exception("Drawing-header validation differs: "+name);
                if(!invalid)foreach(var expectation in test.GetProperty("expected").EnumerateArray())
                {
                    string field=expectation.GetProperty("path")[2].GetString()!;int actual=field switch {"frame_header_extent"=>extent,"frame_header_height"=>height,"frame_extent_scale"=>bounds.SourceScale,"frame_extent"=>scaledExtent,"frame_height"=>scaledHeight,_=>throw new Exception("Unknown drawing bound assertion.")};
                    if(actual!=expectation.GetProperty("value").GetInt32())throw new Exception("Original fixed drawing bound differs: "+name);assertions++;
                }
                cases++;continue;
            }
            foreach(var record in input.GetProperty("actors").EnumerateObject())
            {
                var actor=CharacterState.ReadDisc(int.Parse(record.Name),record.Value);
                world.Roster.AddInactive(actor);
            }
            int[] party=input.GetProperty("party").EnumerateArray().Select(static value=>value.GetInt32()).ToArray();
            world.Roster.SetActive(name=="rejected_actor_missing"?Array.Empty<int>():party);foreach(var fielded in world.Roster.Active)fielded.Available=true;
            var encounter=new BattleEncounter(world,fixture.RootElement.GetProperty("encounter"),executor);var state=encounter.State;
            for(int slot=0;slot<world.Roster.Active.Count;slot++)if(!ReferenceEquals(state[slot].Character,world.Roster.Active[slot]))throw new Exception("Encounter entry detached an active roster record.");
            if(name!="live_campaign_battle_entry")
            {
                var battle=input.GetProperty("battle");state.Phase=battle.GetProperty("phase").GetString()=="player"?BattlePhase.Player:BattlePhase.Enemy;
                state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=battle.GetProperty("active_slot").GetInt32();state.Cycle.Requested=1;state.RemainingAp=battle.GetProperty("remaining_ap").GetInt32();state.Chain=battle.GetProperty("chain").GetInt32();
                foreach(var entry in input.GetProperty("battle_slots").EnumerateObject())
                {
                    int slot=int.Parse(entry.Name);if(slot>=BattleState.SlotCount || !state[slot].Filled)continue;var row=entry.Value;var actor=state[slot].Character;
                    actor.Hp=row.GetProperty("hp").GetInt64();actor.Status7c=row.GetProperty("status7c").GetInt32();actor.Mounted=row.GetProperty("mounted").GetBoolean();state[slot].SetBody(actor.Mounted);
                    state[slot].Hidden=row.GetProperty("hidden").GetBoolean();state[slot].Row=row.GetProperty("row").GetInt32();
                }
                string[] action=test.GetProperty("action").GetString()!.Split('.');int actorSlot=int.Parse(action[2]),cost=int.Parse(action[3]);
                int target=test.GetProperty("facts").GetProperty("target").GetInt32();
                long before=GC.GetAllocatedBytesForCurrentThread();bool accepted=state.Cycle.Slot==actorSlot && encounter.Attack(cost,target);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(test.TryGetProperty("rejected",out var rejected) && rejected.GetBoolean())
                {
                    if(accepted || state.Queue.Requested!=0 || state.PlayerPlan.Count!=0 || state.RemainingAp!=battle.GetProperty("remaining_ap").GetInt32() || state.Chain!=battle.GetProperty("chain").GetInt32())throw new Exception("Invalid native attack mutated state: "+name);
                    cases++;continue;
                }
                if(!accepted || encounter.PlayerCanAct || state.Queue.Requested!=1 || state.Queue.Completed!=0)throw new Exception("Native basic attack lost its pending calculation boundary: "+name);
            }
            foreach(var expected in test.GetProperty("expected").EnumerateArray())
            {
                var path=expected.GetProperty("path");var value=expected.GetProperty("value");long actual;
                if(path[0].GetString()=="battle_slots")
                {
                    var actor=state[int.Parse(path[1].GetString()!)].Character;string raw=path[2].GetString()!;
                    if(raw.StartsWith("accessory_",StringComparison.Ordinal))actual=actor.Accessories[int.Parse(raw[10..])];
                    else if(raw.StartsWith("proficiency_",StringComparison.Ordinal))actual=actor.Proficiency[int.Parse(raw[12..])];
                    else if(raw.StartsWith("ammunition_",StringComparison.Ordinal))actual=actor.Ammunition[int.Parse(raw[11..])];
                    else if(raw.StartsWith("extra_gun_",StringComparison.Ordinal))actual=actor.ExtraGuns[int.Parse(raw[10..])];
                    else if(raw.StartsWith("gear_accessory_",StringComparison.Ordinal) && int.TryParse(raw[15..],out int gearAccessory))actual=actor.Gear.Accessories[gearAccessory];
                    else if(raw.StartsWith("gear_status_duration_",StringComparison.Ordinal))actual=actor.Gear.StatusDurations[int.Parse(raw[21..])];
                    else if(raw=="gear_command_flags")actual=actor.GearCommandFlags;
                    else if(raw.StartsWith("gear_",StringComparison.Ordinal))
                    {
                        string member=string.Concat(raw[5..].Split('_').Select(static word=>char.ToUpperInvariant(word[0])+word[1..]));
                        actual=Convert.ToInt64(typeof(GearState).GetField(member)?.GetValue(actor.Gear)??typeof(GearState).GetProperty(member)?.GetValue(actor.Gear)??throw new Exception("Unbound Gear entry assertion: "+raw));
                    }
                    else
                    {
                        string member=string.Concat(raw.Split('_').Select(static word=>char.ToUpperInvariant(word[0])+word[1..]));
                        object? result=typeof(CharacterState).GetField(member)?.GetValue(actor)??typeof(CharacterState).GetProperty(member)?.GetValue(actor);
                        actual=Convert.ToInt64(result??throw new Exception("Unbound native entry assertion: "+raw));
                    }
                }
                else if(path[0].GetString()=="battle_formations")actual=state.Formations[int.Parse(path[1].GetString()!)].Count;
                else
                {
                    string field=path[1].GetString()!;
                    if(field=="phase") { if(state.Phase!=BattlePhase.Player || state.Queue.Requested==state.Queue.Completed)throw new Exception("An accepted attack did not block further input.");assertions++;continue; }
                    actual=field switch { "remaining_ap"=>state.RemainingAp,"chain"=>state.Chain,"attack_id"=>state.PlayerPlan[^1].DamageRecord,"attack_actor"=>state.Queue.ExpectedActor!.Slot,"attack_target"=>state.SelectedTarget,"attack_request"=>state.Queue.Requested,"attack_completed"=>state.Queue.Completed,_=>throw new Exception("Unknown native attack assertion.") };
                    // The command queues calculation; the exact playback receipt retires it later.
                    if(field=="attack_completed") { if(actual!=0)throw new Exception("Unplayed attack completed early.");assertions++;continue; }
                }
                long expectedValue=value.ValueKind is JsonValueKind.True or JsonValueKind.False?(value.GetBoolean()?1:0):value.GetInt64();
                if(actual!=expectedValue)throw new Exception($"{name} {path}: expected {value}, actual {actual}.");assertions++;
            }
            cases++;
        }
        if(bytes!=0)throw new Exception("Native entry commands allocated "+bytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_BATTLE_ENTRY_PASS cases={cases} assertions={assertions} canonical_roster=1 empty_actor_rejected=1 pending_calculation=1 runtime_bytes={bytes}");
    }
}
