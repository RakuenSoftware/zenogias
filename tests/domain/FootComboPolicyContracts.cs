// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Numerics;
using Xeno.Combat;
using Xeno.Disc;
using Wol.Engine.Combat;

namespace Xeno.Tests.Domain;
internal static class FootComboPolicyContracts
{
    public static void Run(string image)
    {
        int checks=0;void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
        RouteFootComboPolicy.Choice[] choices=[new(0,4,true),new(1,5,true),new(2,6,false),new(3,0,true),new(7,1,true)];
        Span<int> rows=stackalloc int[7];
        Check(RouteFootComboPolicy.Plan(choices,0x8000,7,rows)==0,"Only one affordable Deathblow became Combo.");
        int count=RouteFootComboPolicy.Plan(choices,0x8000,17,rows);
        Check(count==4 && rows[..count].IndexOfAnyExcept(0)<0,"Earned17 AP did not select four learned Hagan rows.");
        Check(RouteFootComboPolicy.Plan(choices,0x8000,28,rows)==7,"Native seven-row queue bound.");
        Check(RouteFootComboPolicy.Plan(choices,0,28,rows)==0,"Unlearned rows selected.");
        Check(RouteFootComboPolicy.Plan(choices,0xffff,28,rows[..1])==0,"One-cell destination became Combo.");
        count=RouteFootComboPolicy.Plan(choices,0xffff,28,rows);
        foreach(int row in rows[..count])Check(row is 0 or 1,"Learned but uninstalled/zero-cost/out-of-range rows selected.");
        for(int stock=0;stock<=255;stock++)
        {
            count=RouteFootComboPolicy.Plan(choices,0xc000,stock,rows);int spent=0;
            Check(count==0 || count is >=2 and <=7,"Queue cardinality.");
            foreach(int row in rows[..count]){Check(row is 0 or 1,"Invalid/uninstalled/zero-cost row selected.");spent+=row==0?4:5;}
            Check(spent<=stock,"Policy planned more AP than actually owned.");
        }
        using var disc=XenoDisc.OpenImage(image);var world=XenoNewGame.Create(disc);var bart=world.Roster.Get(3);
        bart.Available=true;bart.Mounted=false;bart.Hp=bart.MaxHp=170;bart.Ep=0;bart.Abilities0=0x8000;bart.Abilities1=0;bart.ApPerTurn=5;
        world.Roster.SetActive([3]);var fight=BattleEncounter.FromDisc(world,disc,152,13);var state=fight.State;state.Script!.CombatActive=true;
        // Explicit isolated already-earned command-state fixture, never a campaign/card AP grant or battle result.
        bart.ApStock=17;state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Kind=TurnKind.Command;
        state.Cycle.Slot=0;state.Cycle.Requested=1;state.Cycle.Completed=0;state.Controls.TurnSeen=1;state.Controls.Ready=true;
        state.Controls.Menu=1;state.Controls.TargetMask=16;state.SelectedTarget=4;state.RemainingAp=5;state[0].CommandTable=0;
        state[3].Position=new Vector3(5,0,5);state[4].Position=new Vector3(3,0,6);state[5].Position=new Vector3(9,0,10);
        var player=new RouteBattlePlayer(message=>Console.WriteLine("COMBO_INPUT "+message));bool committed=false;
        for(int tick=0;tick<700;tick++)
        {
            string? action=player.Step(fight);fight.SetButtons(action==null?0:RouteBattlePlayer.Mask(action));
            if(state.Queue.Requested!=state.Queue.Completed)
            {
                Check(state.Queue.ExpectedProgram==BattleProgram.PlayerCombo && state.Queue.ExpectedActor==state[0],"Ordinary Combo input fell back to another command.");
                committed=true;break;
            }
            Check(bart.ApStock==17,"Draft list/target input debited actual banked AP.");
            Check(fight.AdvanceTick().Succeeded,"Combo list UI tick failed.");
        }
        Check(committed && bart.ApStock==1 && state.ComboSelection.Count==4 && state.Selection.CommittedMask==16,"Actual native Combo target confirm did not debit16 once.");
        int attacks=0;foreach(var action in state.PlayerPlan)if(action.Kind==BattleActionKind.Attack)
        {Check(action.DamageRecord==7 && action.TargetMask==16,"Queued Combo row/target differs from displayed learned selection.");attacks++;}
        Check(attacks==4 && state.RemainingAp==5 && !state.FormationCommitted,"Native queued Combo/AP ownership.");
        for(int tick=0;tick<100 && state.Queue.Requested!=state.Queue.Completed;tick++)
        {
            Check(player.Step(fight)==null,"Combo playback leaked held confirm.");fight.SetButtons(0);
            var result=fight.AdvanceTick();Check(result.Succeeded,"Native Combo playback tick failed: "+result.Error);
            if(state.Queue.Playback.Phase==SequencePhase.Playing)Check(state.Queue.Playback.Acknowledge(state.Queue.Playback.Requested),"Combo playback receipt lost.");
        }
        Check(state.Queue.Completed==state.Queue.Requested && state.Cycle.Completed==state.Cycle.Requested && bart.ApStock==1,"Completed native Combo refunded AP or failed to end its phase.");
        Console.WriteLine($"FOOT_COMBO_POLICY checks={checks} PASS actual_pad_queue=PlayerCombo rows=7,7,7,7 bank=17->1 unit_fixture=true");
    }
}
