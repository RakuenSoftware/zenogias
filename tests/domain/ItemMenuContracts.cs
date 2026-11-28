// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class ItemMenuContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));
        var world=new XenoWorld();var emptyWorld=new XenoWorld();
        for(int character=0;character<3;character++)world.Roster.AddInactive(new CharacterState(character));
        world.Roster.SetActive(new[]{0,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;world.Inventory.Categories=[new ItemStack[150]];emptyWorld.Inventory.Categories=[new ItemStack[150]];
        var encounter=new BattleEncounter(world,fixture.RootElement.GetProperty("encounter"),new(new XenogearsCombatRules()));
        // Selector admission must cover all three source party addresses independently
        // of the two currently converted attack kits. These cases never calculate an attack.
        world.Roster.SetActive(new[]{0,1,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;encounter.State[1].BindParty(1);encounter.State[2].BindParty(2);
        var emptyEncounter=new BattleEncounter(emptyWorld,fixture.RootElement.GetProperty("empty_encounter"),new(new XenogearsCombatRules()));
        for(int slot=3;slot<11;slot++)if(!encounter.State[slot].Filled)encounter.State[slot].SetEnemy(new CharacterState(slot));
        int cases=0,assertions=0;long bytes=0;
        foreach(var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name=test.GetProperty("name").GetString()!;var input=test.GetProperty("world");var battle=input.GetProperty("battle");var menu=battle.GetProperty("items").GetProperty("menu");
            bool occupied=input.GetProperty("battle_slots").GetProperty("0").GetProperty("filled").GetBoolean();
            var owner=occupied?encounter:emptyEncounter;var state=owner.State;var items=state.Items;var selection=state.Selection;var controls=state.Controls;
            state.PlayerPlan.Clear();state.Queue.Requested=state.Queue.Completed=state.Queue.Running=0;
            state.Cycle.Stage=TurnStage.Active;state.Cycle.Requested=1;state.Cycle.Completed=0;state.Phase=BattlePhase.Player;
            state.Cycle.Slot=menu.GetProperty("actor").GetInt32();state.RemainingAp=3;state.FormationCommitted=false;
            controls.Buttons=0;controls.Ready=battle.TryGetProperty("controls",out var controlInput) && controlInput.GetProperty("ready").GetBoolean();controls.Menu=2;controls.ItemsEnabled=true;controls.CameraActor=controls.CameraTarget=-1;controls.TargetMask=0;
            selection.Stage=Enum.Parse<BattleSelectionStage>(menu.GetProperty("stage").GetString()!,true);
            selection.Cursor=menu.GetProperty("cursor").GetInt32();selection.Scroll=menu.GetProperty("scroll").GetInt32();selection.Pointer=menu.GetProperty("pointer").GetInt32();selection.Counter=menu.GetProperty("counter").GetInt32();
            items.Item=menu.GetProperty("item").GetInt32();selection.Descriptor=menu.GetProperty("descriptor").GetInt32();selection.Target=menu.GetProperty("target").GetInt32();selection.CommittedMask=0;
            var inventory=battle.GetProperty("items").GetProperty("inventory");items.Count=inventory.GetProperty("count").GetInt32();int index=0;
            foreach(var item in inventory.GetProperty("order").EnumerateArray())items.Order[index++]=item.GetInt32();
            Array.Clear(owner.World.Inventory.Categories[0]);if(input.TryGetProperty("inventory",out var quantities))foreach(var quantity in quantities.EnumerateObject())owner.World.Inventory.Add(0,int.Parse(quantity.Name),quantity.Value.GetInt32());
            state.Navigation.Requested=state.Navigation.Completed=0;Array.Fill(state.AbilityTargets.Order,-1);state.AbilityTargets.Count=state.AbilityTargets.CandidateCount=state.AbilityTargets.Mask=0;state.AbilityTargets.Default=-1;
            if(battle.TryGetProperty("ability_targeting",out var targeting))state.AbilityTargets.Mask=targeting.GetProperty("mask").GetInt32();
            foreach(var row in input.GetProperty("battle_slots").EnumerateObject())
            {
                int slot=int.Parse(row.Name);if(slot>=11 || !state[slot].Filled)continue;var actor=state[slot].Character;
                actor.Hp=row.Value.GetProperty("hp").GetInt64();actor.MaxHp=row.Value.GetProperty("max_hp").GetInt64();actor.Status7c=row.Value.GetProperty("status7c").GetInt32();actor.Mounted=row.Value.GetProperty("mounted").GetBoolean();state[slot].SetBody(actor.Mounted);actor.Gear.Status7c=row.Value.GetProperty("gear_status7c").GetInt32();actor.CommandsEnabled=row.Value.GetProperty("commands_enabled").GetInt32();
                state[slot].Hidden=row.Value.GetProperty("hidden").GetBoolean();state[slot].CurrentTarget=row.Value.TryGetProperty("current_target",out var remembered)?remembered.GetInt32():-1;
            }
            if(input.TryGetProperty("battle_positions",out var positions))foreach(var point in positions.EnumerateObject())state[int.Parse(point.Name)].Position=new((float)point.Value.GetProperty("x").GetDouble(),0,(float)point.Value.GetProperty("z").GetDouble());
            long clock=menu.GetProperty("shown").GetBoolean()?menu.GetProperty("clock_seen").GetInt64():-1;
            if(name.StartsWith("target_camera.",StringComparison.Ordinal))
            {
                long before=GC.GetAllocatedBytesForCurrentThread();owner.SetButtons(0x2000);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
            }
            else if(name.StartsWith("cancel_camera.",StringComparison.Ordinal))
            {
                selection.Stage=BattleSelectionStage.Targeting;
                long before=GC.GetAllocatedBytesForCurrentThread();owner.SetButtons(0x40);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
            }
            else
            {
                int steps=1+(test.TryGetProperty("dispatches",out var dispatches)?dispatches.GetArrayLength():0);
                for(int step=0;step<steps;step++)
                {
                    var action=step==0?test:dispatches[step-1];string kind=action.GetProperty("action").GetString()!;
                    if(kind=="battle.tick")
                    {
                        long tick=action.GetProperty("facts").GetProperty("actor_tick").GetInt64();
                        long before=GC.GetAllocatedBytesForCurrentThread();while(clock<tick) { clock++;selection.AdvanceTick(); }bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                    }
                    else if(kind.StartsWith("battle.items.open.",StringComparison.Ordinal))
                    {
                        long before=GC.GetAllocatedBytesForCurrentThread();bool opened=owner.OpenItems();bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                        if(opened==(test.TryGetProperty("rejected",out var rejected) && rejected.GetBoolean()))throw new Exception("Native item entry gate differs: "+name);
                    }
                    else if(kind=="input.buttons" || kind=="battle.items.cancel_target")
                    {
                        int buttons=kind=="input.buttons"?action.GetProperty("facts").GetProperty("buttons").GetInt32():0x40;
                        if(kind=="battle.items.cancel_target")owner.SetButtons(0);
                        var previous=selection.Stage;int pressed=buttons&~controls.Buttons;
                        long before=GC.GetAllocatedBytesForCurrentThread();owner.SetButtons(buttons);
                        // The selector resumes its draw callback once on return to the list.
                        if(selection.Stage==BattleSelectionStage.List && (previous==BattleSelectionStage.Targeting || previous==BattleSelectionStage.List && (pressed&0x20)!=0))selection.AdvanceTick();
                        bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                        if(selection.Stage==BattleSelectionStage.Targeting && (controls.CameraActor!=-1 || controls.CameraTarget!=selection.Target || controls.TargetMask!=((selection.Descriptor&7)!=0?state.AbilityTargets.Mask:1<<selection.Target)))throw new Exception("Target feedback bypassed the native camera selection: "+name);
                    }
                    else throw new Exception("Unknown selector fixture input: "+kind);
                }
            }
            if(test.TryGetProperty("rejected",out var rejection) && rejection.GetBoolean()) { if(state.Queue.Requested!=0 || state.PlayerPlan.Count!=0)throw new Exception("A rejected item request queued a command.");cases++;continue; }
            foreach(var expectation in test.GetProperty("expected").EnumerateArray())
            {
                var path=expectation.GetProperty("path");var expected=expectation.GetProperty("value");string area=path[1].GetString()!,field=path[path.GetArrayLength()-1].GetString()!;long actual;
                if(field=="stage") { if(selection.Stage.ToString().ToLowerInvariant()!=expected.GetString())throw new Exception(name+": wrong native selector stage "+selection.Stage);assertions++;continue; }
                if(area=="controls")actual=field switch {"ready"=>controls.Ready?1:0,"menu"=>controls.Menu,_=>throw new Exception("Unknown selector control assertion.")};
                else if(area=="phase") { if(state.Phase.ToString().ToLowerInvariant()!=expected.GetString())throw new Exception("Item selection changed battle phase.");assertions++;continue; }
                else if(area=="target_navigation")actual=state.Navigation.Completed;
                else if(area=="ability_targeting")actual=field switch {"candidate_count"=>state.AbilityTargets.CandidateCount,"count"=>state.AbilityTargets.Count,_=>throw new Exception("Unknown native target assertion.")};
                else actual=field switch
                {
                    "cursor"=>selection.Cursor,"scroll"=>selection.Scroll,"item"=>items.Item,"descriptor"=>selection.Descriptor,"target"=>selection.Target,"target_ready"=>selection.Stage==BattleSelectionStage.Targeting?1:0,
                    "committed_mask"=>selection.CommittedMask,"commit_requested"=>state.Queue.Requested,"pointer"=>selection.Pointer,"counter"=>selection.Counter,"feedback_mask"=>controls.TargetMask,
                    _=>throw new Exception("Unknown native selector assertion: "+path)
                };
                long value=expected.ValueKind==JsonValueKind.True?1:expected.ValueKind==JsonValueKind.False?0:expected.GetInt64();
                if(actual!=value)throw new Exception($"{name} {path}: expected {expected}, actual {actual}.");assertions++;
            }
            if(test.TryGetProperty("expected_command_args",out var commands) && commands.TryGetProperty("camera.fit",out var camera) && name.Contains("_camera.",StringComparison.Ordinal))
            {
                int expected=0;foreach(var actor in camera.GetProperty("actors").EnumerateObject())expected|=1<<actor.Value.GetInt32();
                int actual=controls.CameraMask;
                if(actual!=expected)throw new Exception("Original selector camera mask differs: "+name);assertions++;
            }
            cases++;
        }
        if(bytes!=0)throw new Exception("Native item selector allocated "+bytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_ITEM_MENU_PASS cases={cases} assertions={assertions} canonical_inventory=1 exact_input_edges=1 original_pointer=1 runtime_bytes={bytes}");
    }
}
