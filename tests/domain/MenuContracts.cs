// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class MenuContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));
        var world=new XenoWorld();var fei=new CharacterState(0) { Hp=40,MaxHp=40,ApPerTurn=3 };
        fei.Gear.Id=0;world.Roster.AddInactive(fei);world.Roster.SetActive(new[]{0});foreach(var fielded in world.Roster.Active)fielded.Available=true;
        var encounter=new BattleEncounter(world,fixture.RootElement.GetProperty("encounter"),new(new XenogearsCombatRules()));
        var state=encounter.State;state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=0;state.Cycle.Requested=1;state.RemainingAp=3;
        int count=0;long allocated=0;
        foreach (var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            state.Controls.Menu=test.GetProperty("menu").GetInt32();state.Controls.Buttons=0;state.Controls.Ready=true;
            state.Controls.NavigationArmed=test.TryGetProperty("armed",out var armed)?armed.GetInt32():0;
            fei.CommandsEnabled=test.TryGetProperty("disabled",out var disabled)?disabled.GetInt32():0;
            fei.EntityFlags=test.TryGetProperty("flags",out var flags)?flags.GetInt32():0;
            state.Cycle.Completed=0;int buttons=test.GetProperty("buttons").GetInt32();
            long before=GC.GetAllocatedBytesForCurrentThread();encounter.SetButtons(buttons);allocated+=GC.GetAllocatedBytesForCurrentThread()-before;
            if (test.TryGetProperty("selected",out var selected))
            {
                if (state.Controls.Menu!=selected.GetInt32() || state.Controls.NavigationArmed!=test.GetProperty("latch").GetInt32() || state.RemainingAp!=3 || state.Cycle.Completed!=0)
                    throw new Exception("Native circle navigation differs from original handler: "+test.GetProperty("name").GetString());
            }
            else if (fei.EntityFlags!=test.GetProperty("entity_flags").GetInt32() || state.Cycle.Completed!=test.GetProperty("completed").GetInt64() || state.RemainingAp!=3 || state.Queue.Requested!=0)
                throw new Exception("Native Defend differs from original handler: "+test.GetProperty("name").GetString());
            // Held input must not re-run a command on the next render frame.
            long completed=state.Cycle.Completed;int menu=state.Controls.Menu,latch=state.Controls.NavigationArmed;
            if (encounter.SetButtons(buttons) || completed!=state.Cycle.Completed || menu!=state.Controls.Menu || latch!=state.Controls.NavigationArmed)
                throw new Exception("Held input repeated a native command.");
            count++;
        }
        // Exercise the selector, canonical stock, calculation and exact playback
        // barriers as one command; confirming an item must not apply it twice.
        fei.Hp=40;fei.MaxHp=100;fei.CommandsEnabled=0;fei.Status7c=0;
        world.Inventory.Categories=[new ItemStack[150]];world.Inventory.Add(0,1,2);
        state.Controls.ItemsEnabled=true;state.Controls.Ready=true;state.Controls.Menu=2;state.Controls.Buttons=0;state.Controls.TurnSeen=1;
        state.Cycle.Completed=0;state.Cycle.Stage=TurnStage.Active;
        if (!encounter.SetButtons(0x20) || state.Selection.Stage!=BattleSelectionStage.List || state.Items.Order[0]!=1) throw new Exception("Native item selector did not open the actual ordered stock.");
        encounter.SetButtons(0);if (!encounter.SetButtons(0x20) || state.Selection.Stage!=BattleSelectionStage.Targeting || state.Selection.Target!=0) throw new Exception("Native item selection lost its original ally target.");
        encounter.SetButtons(0);if (!encounter.SetButtons(0x40) || state.Selection.Stage!=BattleSelectionStage.List || world.Inventory.Quantity(1)!=2) throw new Exception("Cancelling a provisional target spent an item.");
        encounter.SetButtons(0);encounter.SetButtons(0x20);encounter.SetButtons(0);
        if (!encounter.SetButtons(0x20) || state.Selection.Stage!=BattleSelectionStage.Committed || world.Inventory.Quantity(1)!=2) throw new Exception("Item confirmation must await calculation before consumption.");
        long start=GC.GetAllocatedBytesForCurrentThread();int playback=0;
        for (int tick=0;tick<32 && state.Cycle.Completed==0;tick++)
        {
            var step=encounter.AdvanceTick();if (!step.Succeeded) throw new Exception(step.Error);
            if (state.Queue.Playback.AwaitingPlayback) { if (!encounter.CompletePlayback(state.Queue.Playback.Requested)) throw new Exception("Item playback receipt failed.");playback++; }
        }
        long itemBytes=GC.GetAllocatedBytesForCurrentThread()-start;
        if (fei.Hp!=90 || world.Inventory.Quantity(1)!=1 || state.Cycle.Completed!=1 || state.Queue.Requested!=state.Queue.Completed || playback<1 || itemBytes!=0) throw new Exception($"Native item turn failed: HP={fei.Hp} stock={world.Inventory.Quantity(1)} completed={state.Cycle.Completed} bytes={itemBytes}.");
        int techniqueCases=0;
        foreach(bool mounted in new[]{false,true})
        foreach(int ep in new[]{0,1,2,19})
        foreach(int learned in new[]{0,0x8000,0xc000})
        {
            state.Selection.Stage=BattleSelectionStage.Idle;state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Completed=0;
            state.Queue.Requested=state.Queue.Completed=0;state.PlayerPlan.Clear();state.RemainingAp=3;state.FormationCommitted=false;
            fei.Mounted=mounted;state[0].SetBody(mounted);fei.Ep=ep;fei.Abilities1=fei.Abilities3=learned;fei.CommandsEnabled=0;
            state.Controls.Menu=4;state.Controls.Ready=true;state.Controls.Buttons=0;
            bool usable=ep>=2 && learned!=0;
            if(encounter.TechniqueAvailable(0)!=usable || encounter.TechniqueAvailable(1))throw new Exception("Technique admission ignored the source ability bank or canonical pilot EP.");
            long startBytes=GC.GetAllocatedBytesForCurrentThread();
            if(!encounter.SetButtons(0x20) || state.Selection.Kind!=BattleSelectionKind.Techniques || state.Selection.Stage!=BattleSelectionStage.List)throw new Exception("The source Chi/Ether command failed to open.");
            encounter.SetButtons(0);encounter.SetButtons(0x20);
            if(!usable)
            {
                if(state.Selection.Stage!=BattleSelectionStage.List || fei.Ep!=ep || state.Queue.Requested!=0)throw new Exception("An unavailable technique entered targeting or spent EP.");
            }
            else
            {
                if(state.Selection.Stage!=BattleSelectionStage.Targeting || fei.Ep!=ep)throw new Exception("Provisional Ether targeting spent EP.");
                encounter.SetButtons(0);encounter.SetButtons(0x40);
                if(state.Selection.Stage!=BattleSelectionStage.List || fei.Ep!=ep)throw new Exception("Cancelled Ether targeting spent EP.");
                encounter.SetButtons(0);encounter.SetButtons(0x20);encounter.SetButtons(0);encounter.SetButtons(0x20);
                if(state.Selection.Stage!=BattleSelectionStage.Committed || fei.Ep!=ep-2 || state.Queue.Requested!=1 || state.Queue.ExpectedProgram!=BattleProgram.PlayerTechnique || state.PlayerPlan.Count!=(mounted?1:2) || state.PlayerPlan[^1].Animation!=(mounted?48:30) || state.PlayerPlan[^1].DamageRecord!=(mounted?21:22))throw new Exception("Ether confirmation bypassed the ordinary attack queue or charged another owner.");
                encounter.SetButtons(0x20);
                if(fei.Ep!=ep-2 || state.Queue.Requested!=1 || !ReferenceEquals(world.Roster.Get(0),state[0].Character))throw new Exception("Held Ether confirmation repeated the transaction or replaced the canonical pilot.");
            }
            allocated+=GC.GetAllocatedBytesForCurrentThread()-startBytes;techniqueCases++;
        }
        if (allocated!=0) throw new Exception("Native menu controls allocated managed memory: "+allocated);
        Console.WriteLine($"XENO_NATIVE_MENU_PASS cases={count} source_handlers=8 disabled_routes=1 navigation_latch=1 defend=1 held_edges=1 native_item_turn=1 technique_cases={techniqueCases} canonical_pilot_ep=1 both_forms=1 canonical_stock=1 item_turn_bytes=0 runtime_bytes={allocated}");
    }
}
