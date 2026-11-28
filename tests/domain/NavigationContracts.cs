// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Numerics;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class NavigationContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));
        var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        int cases=0,assertions=0;long bytes=0;
        foreach(var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var source=test.GetProperty("world");var world=new XenoWorld();BattleEncounter? encounter=null;BattleState state;
            bool physical=test.GetProperty("catalog_id").GetString()=="physical";
            if(physical)
            {
                var fei=new CharacterState(0) { Hp=40,MaxHp=100,ApPerTurn=3 };
                world.Roster.AddInactive(fei);world.Roster.SetActive(new[]{0});foreach(var fielded in world.Roster.Active)fielded.Available=true;
                encounter=new(world,fixture.RootElement.GetProperty("encounter"),executor);state=encounter.State;
                state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=0;state.Cycle.Requested=1;
                state.Controls.Menu=5;state.Controls.Ready=true;state.RemainingAp=3;state.SelectedTarget=source.GetProperty("battle").GetProperty("selected_target").GetInt32();
            }
            else state=world.BeginBattle();
            foreach(var point in source.GetProperty("battle_positions").EnumerateObject())state[int.Parse(point.Name)].Position=new((float)point.Value.GetProperty("x").GetDouble(),0,(float)point.Value.GetProperty("z").GetDouble());
            if(physical)
            {
                BattleParticipant[] targets=[state[3],state[4],state[5]];
                var priority=new CombatCommand(CombatOperation.PrioritizeTargets,state[0],Targets:targets);
                long before=GC.GetAllocatedBytesForCurrentThread();var result=executor.ExecuteImmediate(world,priority);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(!result.Succeeded)throw new Exception(result.Error);
                state.Navigation.Order=state.Priority.Entries;
                int buttons=test.GetProperty("dispatches")[0].GetProperty("facts").GetProperty("buttons").GetInt32();
                before=GC.GetAllocatedBytesForCurrentThread();bool accepted=encounter!.SetButtons(buttons);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(!accepted || encounter.SetButtons(buttons))throw new Exception("Native target input lost its edge or repeated held input.");
            }
            else
            {
                var input=source.GetProperty("battle").GetProperty("target_navigation");
                var navigation=state.Navigation;navigation.Requested=input.GetProperty("requested").GetInt64();navigation.Current=input.GetProperty("current").GetInt32();navigation.Direction=input.GetProperty("direction").GetInt32();
                int index=0;foreach(var slot in input.GetProperty("order").EnumerateArray())navigation.Order[index++]=slot.GetInt32();
                var command=new CombatCommand(CombatOperation.NavigateTarget);
                // Repeating this pure selection must preserve the original result and allocate nothing.
                var result=executor.ExecuteImmediate(world,command);
                long before=GC.GetAllocatedBytesForCurrentThread();
                for(int repeat=0;repeat<128;repeat++)result=executor.ExecuteImmediate(world,command);
                bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(!result.Succeeded)throw new Exception(result.Error);
            }
            foreach(var expected in test.GetProperty("expected").EnumerateArray())
            {
                var path=expected.GetProperty("path");var value=expected.GetProperty("value");long actual;
                if(path[1].GetString()=="controls" && path[2].GetString()=="ready")
                {
                    if(state.Controls.Ready!=value.GetBoolean())throw new Exception("Target navigation changed input readiness.");assertions++;continue;
                }
                actual=path[1].GetString() switch
                {
                    "selected_target"=>state.SelectedTarget,"remaining_ap"=>state.RemainingAp,"cycle"=>state.Cycle.Completed,
                    "target_priority"=>state.Priority.Entries[int.Parse(path[3].GetString()!)],
                    "target_navigation"=>path[2].GetString()=="selected"?state.Navigation.Selected:state.Navigation.Completed,
                    "controls"=>path[2].GetString()=="menu"?state.Controls.Menu:path[3].GetString()=="0"?state.Controls.CameraActor:state.Controls.CameraTarget,
                    _=>throw new Exception("Unknown original navigation assertion: "+path)
                };
                if(actual!=value.GetInt64())throw new Exception($"{test.GetProperty("name")} {path}: expected {value}, actual {actual}.");assertions++;
            }
            cases++;
        }
        if(bytes!=0)throw new Exception("Native target navigation allocated "+bytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_NAVIGATION_PASS cases={cases} assertions={assertions} runtime_bytes={bytes} actual_menu_input=1 held_edges=1 canonical_roster=1");
    }
}
