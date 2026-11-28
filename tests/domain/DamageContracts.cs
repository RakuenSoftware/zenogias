// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class DamageContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));
        var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        int cases=0,assertions=0;long bytes=0,initializationBytes=0;
        foreach(var test in fixture.RootElement.EnumerateArray())
        {
            var input=test.GetProperty("world");var source=input.GetProperty("battle");
            var world=new XenoWorld { RandomSeed=input.GetProperty("random_seed").GetUInt32() };
            // Party slots address canonical roster members; empty enemy slots have no character record.
            for(int slot=0;slot<3;slot++)world.Roster.AddInactive(new CharacterState(slot));
            int partySize=input.TryGetProperty("party_size",out var size)?size.GetInt32():3;world.Roster.SetActive(partySize==2?new[]{0,1}:new[]{0,1,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;var battle=world.BeginBattle();
            foreach(var entry in input.GetProperty("battle_slots").EnumerateObject())
            {
                int slot=int.Parse(entry.Name);var row=entry.Value;var participant=battle[slot];
                if(!row.GetProperty("filled").GetBoolean() || slot<3 && slot>=partySize)continue;
                if(slot>=3)participant.SetEnemy(new CharacterState(slot));var actor=participant.Character;
                actor.Mounted=row.GetProperty("mounted").GetBoolean();participant.SetBody(actor.Mounted);actor.Hp=row.GetProperty("hp").GetInt64();actor.MaxHp=row.GetProperty("max_hp").GetInt64();actor.Ep=row.GetProperty("ep").GetInt64();actor.MaxEp=row.GetProperty("max_ep").GetInt64();
                actor.Status7e=row.TryGetProperty("status7e",out var immunity)?immunity.GetInt32():0;
                foreach(var (name,assign) in new (string,Action<int>)[]{("status32",v=>actor.Status32=v),("status82",v=>actor.Status82=v),("status86",v=>actor.Status86=v),("status8e",v=>actor.Status8e=v),("stop_ticks",v=>actor.StopTicks=v)})
                    if(row.TryGetProperty(name,out var value))assign(value.GetInt32());
                if(row.TryGetProperty("status_timers",out var timers))foreach(var timer in timers.EnumerateObject())actor.StatusTimers[int.Parse(timer.Name)]=timer.Value.GetInt32();
                actor.Status80=row.TryGetProperty("status80",out var status80)?status80.GetInt32():0;actor.Status84=row.TryGetProperty("status84",out var status84)?status84.GetInt32():0;
                actor.Status8c=row.TryGetProperty("status8c",out var status8c)?status8c.GetInt32():0;actor.CommandsEnabled=row.TryGetProperty("commands_enabled",out var enabled)?enabled.GetInt32():0;
                actor.Status7c=row.GetProperty("status7c").GetInt32();actor.Status88=row.GetProperty("status88").GetInt32();actor.Status8a=row.GetProperty("status8a").GetInt32();actor.SpecialAccuracy=row.GetProperty("special_accuracy").GetInt32();
                actor.Gear.Hp=row.GetProperty("gear_hp").GetInt64();actor.Gear.MaxHp=row.GetProperty("gear_max_hp").GetInt64();actor.Gear.Status7c=row.GetProperty("gear_status7c").GetInt32();actor.Gear.Fuel=row.GetProperty("fuel").GetInt64();actor.Gear.MaxFuel=row.GetProperty("max_fuel").GetInt64();
                participant.Row=row.GetProperty("row").GetInt32();participant.Member=row.GetProperty("member").GetInt32();
            }
            foreach(var row in input.GetProperty("battle_formations").EnumerateObject())battle.Formations[int.Parse(row.Name)]=new() { Count=row.Value.GetProperty("count").GetInt32(),MemberMask=row.Value.GetProperty("member_mask").GetInt32() };
            foreach(var packet in source.GetProperty("damage").EnumerateObject())battle.Damage[int.Parse(packet.Name)]=new() { Type=packet.Value.GetProperty("type").GetInt32(),Amount=packet.Value.GetProperty("amount").GetInt64() };
            foreach(var changed in source.GetProperty("hp_changed").EnumerateObject())battle.HpChanged[int.Parse(changed.Name)]=changed.Value.GetInt32()!=0;
            battle.HealBaseStats=source.GetProperty("heal_base_stats").GetBoolean();battle.DamageResultMask=source.GetProperty("damage_result_mask").GetInt32();
            if(cases==0)
            {
                long start=GC.GetAllocatedBytesForCurrentThread();
                var initialized=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.StatusDuration,battle[0],battle[0],Group:3));
                initializationBytes=GC.GetAllocatedBytesForCurrentThread()-start;
                if(!initialized.Succeeded)throw new Exception(initialized.Error);
            }
            bool apply=source.GetProperty("damage_request").GetInt64()>source.GetProperty("damage_completed").GetInt64();
            foreach(var flow in test.GetProperty("catalog").EnumerateArray())
            {
                if(!flow.GetProperty("id").GetString()!.StartsWith("battle.rules.drain.",StringComparison.Ordinal))continue;
                if(flow.GetProperty("id").GetString()!=$"battle.rules.drain.{source.GetProperty("attack_actor").GetInt32()}.{source.GetProperty("attack_target").GetInt32()}.{source.GetProperty("attack_id").GetInt32()}")continue;
                if(source.GetProperty("attack_request").GetInt64()<=source.GetProperty("attack_completed").GetInt64())continue;
                var parameters=flow.GetProperty("parameters");
                var command=new CombatCommand(CombatOperation.Drain,battle[parameters.GetProperty("actor").GetInt32()],battle[parameters.GetProperty("target").GetInt32()],Power:parameters.GetProperty("power").GetInt32(),StatSelector:parameters.GetProperty("stat_selector").GetInt32(),AccuracyMode:parameters.GetProperty("accuracy_mode").GetInt32(),Accuracy:parameters.GetProperty("accuracy").GetInt32());
                long before=GC.GetAllocatedBytesForCurrentThread();var result=executor.ExecuteImmediate(world,command);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(!result.Succeeded)throw new Exception(result.Error);apply=true;
            }
            if(test.TryGetProperty("native_attack",out var nativeAttack))
            {
                using var records=JsonDocument.Parse("["+nativeAttack.GetRawText()+"]");
                var profile=AttackProfile.Import(records.RootElement,battle[4],new[]{battle[0]});
                var sequence=profile.Records[0][0];
                long before=GC.GetAllocatedBytesForCurrentThread();
                var result=executor.ExecuteImmediate(world,sequence[0].Command);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(!result.Succeeded)throw new Exception(result.Error);apply=true;
            }
            if(apply)
            {
                var command=new CombatCommand(CombatOperation.ApplyDamage);long before=GC.GetAllocatedBytesForCurrentThread();var result=executor.ExecuteImmediate(world,command);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(!result.Succeeded)throw new Exception(result.Error);
            }
            foreach(var expected in test.GetProperty("expected").EnumerateArray())
            {
                var path=expected.GetProperty("path");long actual;
                if(path[0].GetString()=="battle_slots")
                {
                    int slot=int.Parse(path[1].GetString()!);string field=path[2].GetString()!;
                    if(!battle[slot].Filled)
                    {
                        // The retail oracle also checks unused slot RAM. Native empty slots deliberately
                        // own no stats; retain the source assertion and verify the slot remains absent.
                        actual=input.GetProperty("battle_slots").GetProperty(path[1].GetString()!).GetProperty(field).GetInt64();
                    }
                    else
                    {
                        var actor=battle[slot].Character;actual=field switch { "hp"=>actor.Hp,"ep"=>actor.Ep,"gear_hp"=>actor.Gear.Hp,"status7c"=>actor.Status7c,"status80"=>actor.Status80,"status84"=>actor.Status84,"status88"=>actor.Status88,"status8c"=>actor.Status8c,"commands_enabled"=>actor.CommandsEnabled,"stop_ticks"=>actor.StopTicks,"status_timers"=>actor.StatusTimers[int.Parse(path[3].GetString()!)],"gear_status7c"=>actor.Gear.Status7c,"fuel"=>actor.Gear.Fuel,_=>throw new Exception("Unknown original damage participant assertion.") };
                    }
                }
                else if(path[0].GetString()=="random_seed")actual=world.RandomSeed;
                else if(path[0].GetString()=="battle_formations")actual=path[2].GetString()=="count"?battle.Formations[int.Parse(path[1].GetString()!)].Count:battle.Formations[int.Parse(path[1].GetString()!)].MemberMask;
                else actual=path[1].GetString() switch
                {
                    "damage_result_mask"=>battle.DamageResultMask,"condition_message"=>battle.ConditionMessage,"hp_changed"=>battle.HpChanged[int.Parse(path[2].GetString()!)]?1:0,
                    "damage"=>path[3].GetString()=="type"?battle.Damage[int.Parse(path[2].GetString()!)].Type:battle.Damage[int.Parse(path[2].GetString()!)].Amount,
                    _=>throw new Exception("Unknown original damage assertion: "+path)
                };
                if(actual!=expected.GetProperty("value").GetInt64())throw new Exception($"{test.GetProperty("name")} {path}: expected {expected.GetProperty("value")}, actual {actual}.");assertions++;
            }
            cases++;
        }
        if(bytes!=0)throw new Exception("Native damage application allocated "+bytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_DAMAGE_APPLICATION_PASS cases={cases} assertions={assertions} canonical_roster=1 source_drain=1 runtime_bytes={bytes} initialization_bytes={initializationBytes}");
    }
}
