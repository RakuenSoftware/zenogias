// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>
/// The cockpit decoration (80088b80) runs on its own generator (project owner decision 2026-11-11, docs/BOOT_RUNTIME.md):
/// drawing it never reads or advances <c>XenoWorld.RandomSeed</c>, so battle results do not depend on how long a player
/// stays in the command menu. Each run fights the same battle three ways with the route qualifier's Gear policy
/// (Xeno.Tests.GearPlayer.Command, ordinary button edges only): without the cockpit, with the cockpit presented every tick
/// as the HUD frame does (DiscBattleView.PrepareCockpit, BattleCockpitFrame: turn reset, Update while +adh, GearCockpit.Append), and with the cockpit plus
/// <c>wait</c> idle ticks in the menu before every press. The battle seed must be unchanged by every presented frame, and
/// all three must end identically (phase, every slot's HP, fuel and status words, the battle seed). A control fight
/// advances the battle seed once per decorated frame instead (as retail's shared 8005a1fc would, with fewer rolls) and
/// must change at least one run's result, so the comparison can see menu time leaking into the battle.
/// Argument: save.json|battle.combat.json|runs|wait
/// </summary>
internal static class GearDecorationIsolationContracts
{
    public static void Run(string argument)
    {
        var parts=argument.Split('|');using var save=JsonDocument.Parse(File.ReadAllText(parts[0]));using var combat=JsonDocument.Parse(File.ReadAllText(parts[1]));
        int runs=int.Parse(parts[2]),wait=int.Parse(parts[3]),leaked=0;long frames=0,decorated=0,waited=0,ignored=0;
        for(int run=0;run<runs;run++)
        {
            string plain=Fight(save.RootElement,combat.RootElement,run,false,0,ref frames,ref decorated,ref waited);
            string drawn=Fight(save.RootElement,combat.RootElement,run,true,0,ref frames,ref decorated,ref waited);
            string menu=Fight(save.RootElement,combat.RootElement,run,true,wait,ref frames,ref decorated,ref waited);
            if(drawn!=plain)throw new Exception($"Drawing the cockpit decoration changed the battle (run {run}):\n plain={plain}\n drawn={drawn}");
            if(menu!=plain)throw new Exception($"Menu time with the cockpit decoration changed the battle (run {run}):\n plain={plain}\n menu={menu}");
            if(Fight(save.RootElement,combat.RootElement,run,true,wait,ref ignored,ref ignored,ref ignored,shared:true)!=plain)leaked++;
            Console.WriteLine($"XENO_GEAR_DECORATION_ISOLATION run={run} {plain}");
        }
        if(decorated==0)throw new Exception("No decorated cockpit frame was presented.");
        if(leaked==0)throw new Exception("The shared-seed control never changed a result: the comparison cannot see menu time.");
        Console.WriteLine($"XENO_GEAR_DECORATION_ISOLATION_PASS runs={runs} presented={frames} decorated={decorated} menu_wait={wait} waited_ticks={waited} battle_seed_untouched=1 shared_seed_control_changed={leaked}/{runs}");
    }

    private static string Fight(JsonElement save,JsonElement combat,int run,bool present,int wait,ref long frames,ref long decoratedFrames,ref long waited,bool shared=false)
    {
        var world=XenoWorld.ReadSave(save);world.RandomSeed=unchecked(world.RandomSeed+(uint)run*2654435761u);
        var encounter=new BattleEncounter(world,combat,new(new XenogearsCombatRules()));var state=encounter.State;
        var decoration=new GearCockpitDecoration();var glyphs=new CockpitGlyph[GearCockpit.Capacity];long turn=-1;
        var feedback=new Xeno.Tests.GearPlayer.Feedback();
        bool released=true;int idle=0;
        for(int tick=0;tick<400000 && state.Phase is not (BattlePhase.Victory or BattlePhase.Defeat);tick++)
        {
            feedback.Observe(encounter);
            if(encounter.PlayerCanAct)
            {
                if(!released){encounter.SetButtons(0);released=true;idle=0;}
                else if(idle<wait){idle++;waited++;}
                else{encounter.SetButtons(Xeno.Tests.GearPlayer.Command(encounter,feedback:feedback));released=false;}
            }
            var advanced=encounter.AdvanceTick();if(!advanced.Succeeded)throw new Exception(advanced.Error);
            if(present)
            {
                uint before=world.RandomSeed;
                GearCockpit.Flags(encounter,out bool shown,out bool decorated);
                if(shown && state[state.Cycle.Slot].Mounted)
                {
                    if(turn!=state.Cycle.Requested){turn=state.Cycle.Requested;decoration.BeginTurn();}
                    if(decorated){decoration.Update();decoratedFrames++;}
                    int count=0;if(!GearCockpit.Append(glyphs,ref count,true,decorated,null,default,decoration))throw new Exception("Cockpit frame failed.");
                    frames++;
                }
                if(shared){if(decorated)world.RandomSeed=unchecked(world.RandomSeed*1103515245u+12345u);}
                else if(world.RandomSeed!=before)throw new Exception($"Presenting the cockpit decoration moved the battle seed at tick {tick}: {before:x8} -> {world.RandomSeed:x8}");
            }
            var drawing=state.Queue.Playback;
            if(drawing.AwaitingPlayback && !encounter.CompletePlayback(drawing.Requested))throw new Exception("Playback receipt failed.");
        }
        var text=new System.Text.StringBuilder($"result={state.Phase} seed={world.RandomSeed:x8}");
        for(int slot=0;slot<BattleState.SlotCount;slot++)
        {
            var participant=state[slot];if(!participant.Filled)continue;var gear=participant.Character.Gear;
            text.Append($" s{slot}=hp{participant.Hp}/fuel{gear.Fuel}/st{gear.Status7c:x}.{gear.Status80:x}.{participant.Character.Status84:x}");
        }
        world.EndBattle();return text.ToString();
    }
}
