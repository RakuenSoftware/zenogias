// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xeno.Combat;
using Xeno.Disc;
using Wol.Engine.Combat;

namespace Xeno.Tests.Domain;

/// <summary>Explicit isolated input fixtures, including independent original8008c81c expected receipts.
/// No campaign cards or story outcomes are loaded, changed or claimed.</summary>
internal static class FootComboInputContracts
{
    public static void Run(string image,string nativeCases)
    {
        int checks=0,cases=0;void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
        using var disc=XenoDisc.OpenImage(image);
        using var original=BattleEncounterSource.Build(disc,152,13,[new BattleFighter(3,-1,false)]);
        (XenoWorld World,BattleEncounter Fight) Fixture(int learned,int stock,int[]? costs=null)
        {
            var world=XenoNewGame.Create(disc);world.Roster.SetActive([3]);world.Roster.Get(3).Available=true;
            var source=JsonNode.Parse(original.RootElement.GetRawText())!;
            if(costs!=null)foreach(var kit in source["party_attacks"]!.AsArray())
                if(kit!["character"]!.GetValue<int>()==3 && kit["gear"]!.GetValue<int>()<0)
                    for(int row=0;row<7;row++)kit["foot_deathblows"]![row]!["combo_cost"]=costs[row];
            using var document=JsonDocument.Parse(source.ToJsonString());
            var fight=new BattleEncounter(world,document.RootElement,new(new XenogearsCombatRules()));var state=fight.State;
            var actor=state[0];actor.Character.Abilities0=learned;actor.Character.ApStock=stock;actor.CommandTable=0;actor.CurrentTarget=4;
            state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Kind=TurnKind.Command;state.Cycle.Slot=0;
            state.Cycle.Requested=1;state.Cycle.Completed=0;state.Controls.TurnSeen=1;state.Controls.Menu=1;state.Controls.Ready=true;
            state.RemainingAp=actor.Character.ApPerTurn;state.SelectedTarget=4;state.Records.BeginTurn();
            return(world,fight);
        }
        bool Tap(BattleEncounter fight,int mask){fight.SetButtons(0);bool accepted=fight.SetButtons(mask);fight.SetButtons(0);return accepted;}
        void Open(BattleEncounter fight)
        {
            if(fight.State.Controls.Menu!=7)Tap(fight,0x2000);
            Check(fight.State.Controls.Menu==7,"Normal ring Right did not select Combo7.");
            Check(Tap(fight,0x20) && fight.State.Selection.Kind==BattleSelectionKind.Combo && fight.State.Selection.Stage==BattleSelectionStage.List,"Normal Combo confirm did not open its native list.");
        }
        using(var expected=JsonDocument.Parse(File.ReadAllText(nativeCases)))
        foreach(var row in expected.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name=row.GetProperty("case").GetString()!;int initial=row.GetProperty("initialStock").GetInt32();
            int[] costs=row.GetProperty("costs").EnumerateArray().Select(v=>v.GetInt32()).ToArray();
            var (world,fight)=Fixture(row.GetProperty("learned").GetInt32(),initial,costs);Open(fight);
            var answers=row.GetProperty("targetAnswers").EnumerateArray().Select(v=>v.GetInt32()).ToArray();int targetCalls=0;
            foreach(var code in row.GetProperty("inputCodes").EnumerateArray())
            {
                int mask=code.GetInt32() switch {0=>0x2000,1=>0x4000,2=>0x8000,3=>0x1000,4=>0x20,5=>0x40,6=>0x80,7=>0x10,8=>0,_=>throw new Exception("Native fixture contains an unproduced input code.")};
                Tap(fight,mask);
                if(fight.State.Selection.Stage==BattleSelectionStage.Targeting)
                {
                    Check(world.Roster.Get(3).ApStock==initial,name+" debited stock before target confirm.");
                    Check(fight.State.Selection.Descriptor==0x1000,name+" did not use the native single-opponent selector.");
                    Check(targetCalls<answers.Length,name+" unexpectedly called targeting.");
                    Tap(fight,answers[targetCalls++]!=0?0x20:0x40);
                }
            }
            Check(targetCalls==answers.Length,name+" lost a target return.");
            Check(world.Roster.Get(3).ApStock==row.GetProperty("finalStock").GetInt32(),name+" differs from original stock receipt.");
            int[] queued=row.GetProperty("queuedRows").EnumerateArray().Select(v=>v.GetInt32()).Where(v=>v!=255).ToArray();
            int[] cells=row.GetProperty("queuedCompactCells").EnumerateArray().Select(v=>v.GetInt32()).Where(v=>v!=255).ToArray();
            Check(fight.State.ComboSelection.Queued.SequenceEqual(queued),name+" differs from original queued row ids.");
            Check(fight.State.ComboSelection.QueuedCells.SequenceEqual(cells),name+" differs from original compact cell receipt.");
            bool committed=row.GetProperty("nativeReturned").GetInt32()==0;
            Check((fight.State.Selection.Stage==BattleSelectionStage.Committed)==committed,name+" differs from native cancel/commit result.");
            Check(!fight.State.FormationCommitted,name+" set the ordinary-input AP banking flag.");
            world.EndBattle();cases++;
        }
        {
            var (world,fight)=Fixture(0x8000,17);var state=fight.State;var actor=state[0].Character;int perTurn=state.RemainingAp;
            Check(fight.FootDeathblows[0].ComboCost==4,"Actual original Hagan record cost was not imported from byte17h.");
            state.Controls.Menu=7;state[0].CurrentTarget=-1;
            Check(!Tap(fight,0x20) && state.Selection.Stage==BattleSelectionStage.Idle && actor.ApStock==17,"Combo opened without the native current target.");
            state[0].CurrentTarget=4;state[0].CommandTable=0x400;
            Check(!Tap(fight,0x20) && state.Selection.Stage==BattleSelectionStage.Idle,"Disabled Combo accepted its confirm.");state[0].CommandTable=0;
            Open(fight);Check(!Tap(fight,0x1000) && state.Selection.Cursor==0,"Up0 crossed the native cursor boundary.");
            Tap(fight,0x4000);Tap(fight,0x4000);Tap(fight,0x4000);
            Check(state.Selection.Cursor==6 && !Tap(fight,0x4000) && state.Selection.Cursor==6,"Down6 incorrectly clamped to End7.");
            Tap(fight,0x10);Check(state.Selection.Cursor==7,"Triangle did not select native End7.");
            Tap(fight,0x20);Check(state.Selection.Stage==BattleSelectionStage.Idle && actor.ApStock==17,"Empty End did not cancel without a debit.");
            Open(fight);
            Check(Tap(fight,0xa0) && state.ComboSelection.Count==1 && state.Selection.Cursor==0,"Square overrode the native Circle confirm priority.");
            Check(Tap(fight,0xc0) && state.ComboSelection.Count==0 && state.Selection.Cursor==0,"Square overrode the native Cross undo priority.");
            Check(Tap(fight,0x90) && state.Selection.Cursor==7 && state.ComboSelection.Count==0,"Square+Triangle did not select native End.");
            Tap(fight,0x20);Open(fight);
            for(int i=0;i<4;i++)Check(Tap(fight,0x20),"An affordable learned Hagan did not append.");
            Check(state.ComboSelection.Count==4 && state.ComboSelection.Budget==1 && actor.ApStock==17,"The local four-row draft changed the bank early.");
            Check(!Tap(fight,0x20),"An unaffordable fifth row appended.");
            Tap(fight,0x80);Tap(fight,0x20);Tap(fight,0x40);
            Check(state.Selection.Stage==BattleSelectionStage.List && state.ComboSelection.Count==4 && actor.ApStock==17,"Target cancel did not preserve the draft without payment.");
            Tap(fight,0x20);Check(state.Selection.Stage==BattleSelectionStage.Targeting,"Cancelled End did not reopen targeting.");
            Tap(fight,0x20);
            Check(state.Queue.ExpectedProgram==BattleProgram.PlayerCombo && actor.ApStock==1 && state.Combo,"Target confirm did not queue the paid native Combo.");
            Check(state.RemainingAp==perTurn && !state.FormationCommitted,"Combo altered ordinary perturn AP or enabled its stock refund.");
            int attacks=0;
            for(int tick=0;tick<100 && state.Queue.Completed!=state.Queue.Requested;tick++)
            {
                var result=fight.AdvanceTick();Check(result.Succeeded,"Combo native calculation/playback failed: "+result.Error);
                if(state.Queue.Playback.Phase==SequencePhase.Playing)
                {
                    ref readonly var action=ref state.Queue.Playback.Current;
                    if(action.Kind==BattleActionKind.Attack){Check(action.Owner==0 && action.DamageRecord==7,"Combo substituted an unselected attack record.");attacks++;}
                    Check(state.Combo,"Combo effect flag ended before its full playback.");
                    Check(state.Queue.Playback.Acknowledge(state.Queue.Playback.Requested),"Combo lost its actual playback receipt.");
                }
            }
            Check(state.Queue.Completed==state.Queue.Requested && attacks==4,"The four selected attacks did not complete one owned queue.");
            Check(!state.Combo,"Combo flag outlived the native command epilogue into its condition notice.");
            for(int i=0;i<4;i++)Check(state.Records.KindOf(i,"Combo contract")==7,"Combo did not build its native selected record kinds.");
            Check(state.Records.KindOf(4,"Combo contract")==0xfe,"Combo did not append its native return record.");
            Check(state.Cycle.Completed==state.Cycle.Requested && actor.ApStock==1,"Combo completion did not end the command or changed the bank.");
            var returned=fight.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.AdvanceTurn));
            Check(returned.Succeeded && !state.Combo && actor.ApStock==1,"Native phase return left Combo active or refunded unspent perturn AP.");
            world.EndBattle();
        }
        {
            var (world,fight)=Fixture(0,0);Open(fight);
            Check(fight.State.ComboSelection.LearnedCount==0 && !Tap(fight,0x20),"An unlearned row appended in an empty native list.");
            Tap(fight,0x80);Tap(fight,0x20);
            Check(fight.State.Selection.Stage==BattleSelectionStage.Idle && world.Roster.Get(3).ApStock==0,"Zero-bank empty End did not leave the list normally.");world.EndBattle();
        }
        {
            var (world,fight)=Fixture(0x8000,17);var state=fight.State;state.Controls.ItemsEnabled=true;
            Check(Tap(fight,0x2000) && state.Controls.Menu==7 && Tap(fight,0x4000) && state.Controls.Menu==8,"The secondary native Item page was not reachable through the ring.");
            Check(Tap(fight,0x20) && state.Selection.Kind==BattleSelectionKind.Items && state.Selection.Stage==BattleSelectionStage.List,"Page8 did not call the ordinary Item selector.");
            Check(Tap(fight,0x40) && state.Controls.Menu==8 && state.Selection.Stage==BattleSelectionStage.Idle,"Ordinary Item cancel did not restore native page8.");
            Check(world.Roster.Get(3).ApStock==17 && state.Queue.Requested==state.Queue.Completed,"Opening or cancelling secondary Item spent banked AP or committed a command.");world.EndBattle();
        }
        Console.WriteLine($"FOOT_COMBO_INPUT checks={checks} native_cases={cases} PASS normal_ring_list_target=true target_cancel_no_debit=true four_record7=true stock17_to1=true no_perturn_refund=true unit_fixture=true");
    }
}
