// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Numerics;
using Xeno.Combat;
using Xeno.Disc;
using Wol.Engine.Combat;

namespace Xeno.Tests.Domain;
internal static class FootItemInputContracts
{
    public static void Run(string image)
    {
        int checks=0;void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
        var nav=new RouteTargetNavigation();int current=0;
        for(int direction=0;direction<4;direction++)Check(nav.Next(current,1,3)==direction,"Unreachable cursor did not explore each actual direction.");
        Check(nav.Next(0,1,3)==-1,"Unreachable target was not bounded.");
        nav.Reset();Check(nav.Next(0,1,3)==0 && nav.Next(0,1,3)==1,"Native no-op receipt not learned.");
        Check(nav.Next(0,2,3)==-1,"Target outside current public mask admitted.");
        using var disc=XenoDisc.OpenImage(image);var world=XenoNewGame.Create(disc);
        world.Roster.SetActive([3,0]);foreach(var member in world.Roster.Active)member.Available=true;
        var fight=BattleEncounter.FromDisc(world,disc,152,15);var state=fight.State;state.Script!.CombatActive=true;
        var bart=state[0].Character;var fei=state[1].Character;
        // Explicit isolated command-phase fixture. Distinct 2D party positions put Fei above Bart, outside Right's sector.
        bart.Hp=102;bart.MaxHp=176;fei.Hp=53;fei.MaxHp=229;fei.Ep=1;fei.MaxEp=30;fei.Abilities1=0xe000;fei.ApPerTurn=6;
        state[0].Position=new Vector3(2,0,2);state[1].Position=new Vector3(3,0,6);
        world.Inventory.Categories=[new ItemStack[150]];int[] ids=[63,10,62,61,6,32];
        for(int i=0;i<ids.Length;i++)world.Inventory.Categories[0][i]=new(){Item=ids[i],Quantity=ids[i]==6?3:2};
        void OwnTurn(long serial,int actor=1)
        {
            state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Kind=TurnKind.Command;
            state.Cycle.Slot=actor;state.Cycle.Requested=serial;state.Cycle.Completed=serial-1;
            state.Controls.TurnSeen=serial;state.Controls.Menu=1;state.Controls.Ready=true;state.Controls.ItemsEnabled=true;
            state.Controls.Buttons=0;state.Selection.Stage=BattleSelectionStage.Idle;state.SelectedTarget=4;state.RemainingAp=6;state[actor].CommandTable=0;
        }
        OwnTurn(1);var player=new RouteBattlePlayer(message=>Console.WriteLine("ITEM_INPUT "+message));
        int Pad(string? action)=>action==null?0:RouteBattlePlayer.Mask(action);
        BattleProgram PlayCommand()
        {
            for(int tick=0;tick<700;tick++)
            {
                string? action=player.Step(fight);fight.SetButtons(Pad(action));
                if(state.Queue.Requested!=state.Queue.Completed)
                {
                    var program=state.Queue.ExpectedProgram;
                    Check(program is BattleProgram.PlayerItem or BattleProgram.PlayerTechnique,"Ordinary recovery path fell back to Attack/Approach.");
                    for(int playback=0;playback<100;playback++)
                    {
                        Check(player.Step(fight)==null,"Recovery playback leaked held confirm.");fight.SetButtons(0);
                        var result=fight.AdvanceTick();Check(result.Succeeded,"Native playback tick failed: "+result.Error);
                        if(state.Queue.Completed==state.Queue.Requested)return program;
                        if(state.Queue.Playback.Phase==SequencePhase.Playing)
                            Check(state.Queue.Playback.Acknowledge(state.Queue.Playback.Requested),"Playback lost its real action receipt.");
                    }
                    throw new Exception("Recovery playback did not complete.");
                }
                var advanced=fight.AdvanceTick();Check(advanced.Succeeded,"UI input tick failed: "+advanced.Error);
            }
            throw new Exception("Ordinary recovery input did not commit within its bound.");
        }
        Check(XenogearsCombatRules.Navigate(state,[0,1],0,0)==0 && XenogearsCombatRules.Navigate(state,[0,1],0,3)==1,"Fixture does not require a non-Right native direction.");
        Check(PlayCommand()==BattleProgram.PlayerItem && state.Selection.CommittedMask==2,"EP recovery did not commit actual Item targeted at healer.");
        Check(fei.Ep==11 && world.Inventory.Quantity(6)==2 && bart.Hp==102 && fei.Hp==53,"Ordinary Item playback failed actual EP gain/stock debit/HP isolation.");
        OwnTurn(2);
        Check(PlayCommand()==BattleProgram.PlayerTechnique && state.Selection.Technique==1 && state.Selection.CommittedMask==2,"Next ordinary turn did not commit learned HP cure to actual crisis target.");
        Check(fei.Ep==9 && fei.Hp>53 && bart.Hp==102 && world.Inventory.Quantity(6)==2,"Actual cure did not spend EP/restore HP without extra item consumption.");
        long healedHp=fei.Hp;
        // A separate explicit unreachable geometry exceeds native navigation's distance bound in every sector.
        fei.Hp=53;fei.Ep=1;state[1].Position=new Vector3(100,0,100);OwnTurn(3);
        for(int direction=0;direction<4;direction++)Check(XenogearsCombatRules.Navigate(state,[0,1],0,direction)==0,"Unreachable geometry unexpectedly has an edge.");
        bool cancelled=false;player=new RouteBattlePlayer(message=>{if(message.Contains("not reachable"))cancelled=true;});
        for(int tick=0;tick<700 && !cancelled;tick++)
        {
            string? action=player.Step(fight);bool accepted=fight.SetButtons(Pad(action));
            Check(state.Queue.Requested==state.Queue.Completed,"Unreachable target queued a substitute command.");
            if(cancelled)Check(action=="ui_cancel" && accepted && state.Selection.Stage==BattleSelectionStage.List,"Unreachable selection did not actually cancel through native input.");
            else Check(fight.AdvanceTick().Succeeded,"Unreachable UI tick failed.");
        }
        Check(cancelled && fei.Ep==1 && world.Inventory.Quantity(6)==2 && state.Items.ConsumeCompleted==1,"Unreachable target consumed EP stock or confirmed wrong member.");
        // Allied support: Bart owns this real command, but only Fei has the actual learned HP cure.
        state[1].Position=new Vector3(3,0,6);fei.Hp=50;fei.Ep=1;OwnTurn(4,0);
        int owner=state.Cycle.Slot;long requested=state.Cycle.Requested;uint seed=world.RandomSeed;
        Check(fight.TechniquesFor(state[1])[1] is {Record:23,Cost:2,Descriptor:0x2000} && fight.TechniqueRestoresHp(state[1],1),"Read-only ally HP metadata query failed.");
        Check(state.Cycle.Slot==owner && state.Cycle.Requested==requested && world.RandomSeed==seed && fei.Ep==1 && bart.Hp==102,"Ally metadata query mutated command ownership/resources/RNG.");
        Check(fight.TechniquesFor(state[4]).Length==0 && fight.TechniquesFor(state[2]).Length==0,"Nonparty/empty metadata exposed.");
        var foreignWorld=XenoNewGame.Create(disc);var foreign=BattleEncounter.FromDisc(foreignWorld,disc,135,2);
        Check(fight.TechniquesFor(foreign.State[0]).Length==0 && !fight.TechniqueRestoresHp(foreign.State[0],1),"Foreign encounter body metadata admitted.");
        Check(RouteFootHealingPolicy.TrySelect(fight,1,out _,out int recipient) && recipient==1,"Bart cannot fund actual allied healer.");
        fei.Abilities1=0xa000;Check(!RouteFootHealingPolicy.TrySelect(fight,1,out _,out _),"Unlearned allied cure funded.");fei.Abilities1=0xe000;
        fei.Ep=2;Check(!RouteFootHealingPolicy.TrySelect(fight,1,out _,out _),"Already affordable allied cure funded.");fei.Ep=1;
        fei.Status80=0x2000;Check(!RouteFootHealingPolicy.TrySelect(fight,1,out _,out _),"Automatic allied body funded.");fei.Status80=0;
        state[1].CommandTable=0x20;fei.CommandsEnabled=0;
        Check(RouteFootHealingPolicy.TrySelect(fight,1,out _,out _),"Stale allied cached command table suppressed current native permission.");
        state[1].CommandTable=0;fei.CommandsEnabled=0x20;
        Check(!RouteFootHealingPolicy.TrySelect(fight,1,out _,out _),"Current canonical allied Ether disable ignored.");fei.CommandsEnabled=0;
        var selfItem=new BattleItem(0x4000,1,0x4000,0,0);
        Check(RouteFootHealingPolicy.CanFund(selfItem,1,1,1,30,2) && !RouteFootHealingPolicy.CanFund(selfItem,0,1,1,30,2),"Self-only EP item funded another actor.");
        player=new RouteBattlePlayer(message=>Console.WriteLine("ALLY_INPUT "+message));
        Check(PlayCommand()==BattleProgram.PlayerItem && state.Selection.CommittedMask==2 && state.Queue.Actor==state[0],"Bart did not remain actual ordinary Item caster.");
        Check(fei.Ep==11 && world.Inventory.Quantity(6)==1 && fei.Hp==50 && bart.Hp==102,"Allied ordinary Item failed EP debit/gain isolation.");
        OwnTurn(5,1);
        Check(PlayCommand()==BattleProgram.PlayerTechnique && state.Selection.Technique==1 && state.Queue.Actor==state[1] && state.Selection.CommittedMask==2,"Next Fei turn did not ordinarily cast his own learned cure.");
        Check(fei.Ep==9 && fei.Hp==85 && world.Inventory.Quantity(6)==1 && bart.Hp==102,"Allied funded actual cure did not spend EP/restore HP.");
        world.EndBattle();Check(fight.TechniquesFor(state[1]).Length==0 && !fight.TechniqueRestoresHp(state[1],1),"Retired encounter metadata remained exposed.");
        Console.WriteLine($"FOOT_ITEM_INPUT checks={checks} PASS player_item_ep=1->11 stock=3->2 next_cure_ep=9 hp=53->{healedHp} unreachable_cancel=true non_right_geometry=true ally_support=actual_Bart_Item_then_Fei_Cure unit_fixture=true");
    }
}
