// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class EscapeContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));int cases=0,assertions=0;long bytes=0;
        var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        Span<int> party=stackalloc int[3];
        foreach (var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var source=test.GetProperty("world");var world=new XenoWorld { Gold=source.GetProperty("gold").GetUInt32(),RandomSeed=source.GetProperty("random_seed").GetUInt32() };
            world.Inventory.Categories=[new ItemStack[150]];world.Inventory.Add(0,1,3);
            var original=source.GetProperty("actors");int count=0;
            foreach (var entry in original.EnumerateObject()) world.Roster.AddInactive(new(int.Parse(entry.Name)));
            foreach (var entry in source.GetProperty("battle_slots").EnumerateObject())
            {
                if (!entry.Value.TryGetProperty("$ref",out var reference)) continue;
                int id=int.Parse(reference[1].GetString()!);party[count++]=id;
            }
            // Persistent conditions are loaded before encounter modifiers. Every
            // field and battle address then refers to the same canonical record.
            var input=source.GetProperty("battle");
            foreach (var entry in input.GetProperty("entry_conditions").EnumerateObject())
            {
                var actor=world.Roster.Get(party[int.Parse(entry.Name)]);
                foreach (var condition in entry.Value.EnumerateObject())
                {
                    string name=string.Concat(condition.Name.Split('_').Select(static word=>char.ToUpperInvariant(word[0])+word[1..]));
                    typeof(CharacterState).GetProperty(name)!.SetValue(actor,condition.Value.GetInt32());
                }
            }
            world.Roster.SetActive(party[..count]);foreach(var fielded in world.Roster.Active)fielded.Available=true;var state=world.BeginBattle();
            foreach (var entry in original.EnumerateObject())
            {
                var actor=world.Roster.Get(int.Parse(entry.Name));
                foreach (var field in entry.Value.EnumerateObject())
                {
                    if (field.Name.StartsWith("proficiency_",StringComparison.Ordinal)) { actor.Proficiency[int.Parse(field.Name[12..])]=field.Value.GetInt32();continue; }
                    string name=string.Concat(field.Name.Split('_').Select(static word=>char.ToUpperInvariant(word[0])+word[1..]));
                    if (typeof(CharacterState).GetField(name) is { } target && target.FieldType.IsPrimitive)
                        target.SetValue(actor,target.FieldType==typeof(long)?(object)field.Value.GetInt64():target.FieldType==typeof(uint)?(object)field.Value.GetUInt32():target.FieldType==typeof(bool)?(object)field.Value.GetBoolean():field.Value.GetInt32());
                    else if (typeof(CharacterState).GetProperty(name) is { CanWrite:true } property && property.PropertyType==typeof(int)) property.SetValue(actor,field.Value.GetInt32());
                }
            }
            // The fixture's mounted flag is the encounter body (retail entity byte), written above on the record.
            for(int body=0;body<BattleState.SlotCount;body++)if(state[body].Filled)state[body].SetBody(state[body].Character.Mounted);
            state.Phase=input.GetProperty("phase").GetString()=="player"?BattlePhase.Player:BattlePhase.Waiting;
            state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=input.GetProperty("active_slot").GetInt32();
            state.Cycle.Requested=input.GetProperty("cycle").GetProperty("turn_requested").GetInt64();state.Cycle.Completed=input.GetProperty("cycle").GetProperty("turn_completed").GetInt64();
            state.FormationCommitted=input.GetProperty("formation_committed").GetBoolean();
            state.Queue.Requested=input.GetProperty("action_queue").GetProperty("sequence_requested").GetInt64();state.Queue.Completed=input.GetProperty("action_queue").GetProperty("sequence_completed").GetInt64();state.Rewards.ResultCode=1;
            int slot=int.Parse(test.GetProperty("action").GetString()!.Split('.')[2]);var owner=state[slot].Character;
            var command=new CombatCommand(CombatOperation.AttemptEscape,state[slot]);
            long allocated=GC.GetAllocatedBytesForCurrentThread();
            var result=executor.ExecuteImmediate(world,command);
            if (result.Succeeded && state.EscapeSucceeded)
            {
                var finalize=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinalizeResults));if (!finalize.Succeeded) throw new Exception(finalize.Error);
            }
            bytes+=GC.GetAllocatedBytesForCurrentThread()-allocated;
            bool rejected=test.TryGetProperty("rejected",out var reject) && reject.GetBoolean();
            if (result.Succeeded==rejected) throw new Exception("Escape admission differs from source: "+test.GetProperty("name").GetString());
            if (test.TryGetProperty("expected",out var expectations)) foreach (var expectation in expectations.EnumerateArray())
            {
                var path=expectation.GetProperty("path");var expected=expectation.GetProperty("value");object actual;
                switch (path[0].GetString())
                {
                    case "random_seed":actual=world.RandomSeed;break;
                    case "gold":actual=world.Gold;break;
                    case "inventory":
                        if (world.Inventory.Quantity(1)!=expected.GetProperty("1").GetInt32()) throw new Exception("Escape awarded or consumed an item.");assertions++;continue;
                    case "actors":
                        var actor=world.Roster.Get(int.Parse(path[1].GetString()!));string field=path[2].GetString()!;
                        if (field.StartsWith("proficiency_",StringComparison.Ordinal)) actual=actor.Proficiency[int.Parse(field[12..])];
                        else
                        {
                            string name=string.Concat(field.Split('_').Select(static word=>char.ToUpperInvariant(word[0])+word[1..]));
                            actual=typeof(CharacterState).GetField(name)?.GetValue(actor)??typeof(CharacterState).GetProperty(name)?.GetValue(actor)??throw new Exception("Unknown source character assertion.");
                        }
                        break;
                    case "battle":
                        actual=path[1].GetString() switch
                        {
                            "phase"=>state.Phase==BattlePhase.Escaped?"escaped":"player",
                            "escape"=>path[2].GetString() switch { "roll"=>state.EscapeRoll,"succeeded"=>state.EscapeSucceeded,"actor"=>state.Cycle.Slot,_=>throw new Exception("Unknown source escape assertion.") },
                            "cycle"=>state.Cycle.Completed,
                            "results"=>path[2].GetString()=="finalized"?state.Rewards.Finalized:state.Rewards.ResultCode,
                            _=>throw new Exception("Unknown escape result assertion.")
                        };break;
                    default:throw new Exception("Unknown source escape expectation.");
                }
                bool equal=expected.ValueKind switch { JsonValueKind.String=>actual is string text && text==expected.GetString(),JsonValueKind.True or JsonValueKind.False=>actual is bool flag && flag==expected.GetBoolean(),_=>Convert.ToInt64(actual)==expected.GetInt64() };
                if (!equal) throw new Exception($"{test.GetProperty("name").GetString()} {path}: expected {expected}, actual {actual}.");assertions++;
            }
            if (!ReferenceEquals(owner,world.Roster.Active[slot]) || !ReferenceEquals(owner,state[slot].Character)) throw new Exception("Escape merged or replaced its canonical party record.");
            if (rejected && world.RandomSeed!=source.GetProperty("random_seed").GetUInt32()) throw new Exception("A rejected escape consumed RNG.");
            world.EndBattle();cases++;
        }
        if (bytes!=0) throw new Exception("Native escape allocated "+bytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_ESCAPE_PASS cases={cases} assertions={assertions} runtime_bytes={bytes} retail_rng=1 retail_persistence=1 canonical_roster=1 no_rewards=1 guarded=1");
    }
}
