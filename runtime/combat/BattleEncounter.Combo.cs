// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    /// <summary>800820a4 -> 8008c4a8 -> 8008c81c: open the ordinary banked-AP selector on ring page 7.</summary>
    public bool OpenCombo()
    {
        if(!PlayerCanAct || !State.Controls.Ready || !State.Controls.ComboCommand || State.Selection.Stage!=BattleSelectionStage.Idle || State.FormationCommitted)return false;
        var actor=State[State.Cycle.Slot];
        if(actor.Mounted || (uint)actor.CurrentTarget>=BattleState.SlotCount || (actor.CommandTable&0x400)!=0 || FootDeathblows.Length!=7)return false;
        State.ComboSelection.Open(actor.Character,FootDeathblows);
        var selection=State.Selection;selection.Kind=BattleSelectionKind.Combo;selection.Stage=BattleSelectionStage.List;
        selection.Cursor=selection.Scroll=selection.Counter=0;selection.Pointer=4;selection.Target=-1;selection.Revision++;State.Controls.Ready=false;return true;
    }

    private bool ComboSelectionButtons(int direction,bool confirm,bool cancel,bool end)
    {
        var selection=State.Selection;var controls=State.Controls;var combo=State.ComboSelection;var actor=State[State.Cycle.Slot];
        if(!ReferenceEquals(combo.Character,actor.Character) || actor.Mounted)return false;
        if(selection.Stage==BattleSelectionStage.List)
        {
            if(direction>=0)
            {
                int delta=direction switch {0=>1,1=>2,2=>-1,_=>-2};int next=selection.Cursor+delta;
                if((uint)next>7)return false;selection.Cursor=next;selection.Revision++;return true;
            }
            if(end){selection.Cursor=7;selection.Revision++;return true;}
            if(cancel)
            {
                if(combo.Undo()){selection.Revision++;return true;}
                return CancelCombo();
            }
            if(!confirm)return false;
            if(selection.Cursor!=7)
            {
                if(!combo.Append(selection.Cursor))return false;
                selection.Revision++;return true;
            }
            if(combo.Count==0)return CancelCombo();
            var result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.SelectAbilityTargets,actor,Mask:0x1000));
            if(!result.Succeeded)throw new InvalidOperationException(result.Error);
            selection.Descriptor=0x1000;selection.Target=State.AbilityTargets.Default;
            if(selection.Target<0)return false;
            selection.Stage=BattleSelectionStage.Targeting;selection.Revision++;
        }
        else if(selection.Stage==BattleSelectionStage.Targeting)
        {
            if(cancel){selection.Stage=BattleSelectionStage.List;selection.Revision++;return true;}
            if(direction>=0)
            {
                var navigation=State.Navigation;navigation.Order=State.AbilityTargets.Order;navigation.Current=selection.Target;navigation.Direction=direction;navigation.Requested=checked(navigation.Requested+1);
                var result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.NavigateTarget));if(!result.Succeeded)throw new InvalidOperationException(result.Error);
                if((uint)navigation.Selected<BattleState.SlotCount && (State.AbilityTargets.Mask&(1<<navigation.Selected))!=0)selection.Target=navigation.Selected;
            }
            else if(confirm)return CommitCombo();
            else return false;
        }
        else return false;
        controls.CameraActor=-1;controls.CameraTarget=selection.Target;controls.TargetMask=selection.Target>=0?1<<selection.Target:0;return true;
    }

    private bool CancelCombo()
    {
        State.Selection.Stage=BattleSelectionStage.Idle;State.Selection.Revision++;State.Controls.Ready=true;State.Controls.Menu=7;return true;
    }

    private bool CommitCombo()
    {
        var selection=State.Selection;var actor=State[State.Cycle.Slot];var combo=State.ComboSelection;int target=selection.Target;
        if(combo.Count==0 || !ReferenceEquals(combo.Character,actor.Character) || actor.Mounted || target is <3 or >=BattleState.SlotCount ||
            (State.AbilityTargets.Mask&(1<<target))==0 || !State.AbilityTargets.Candidate(State[target],false))return false;
        var rows=FootDeathblows;
        foreach(int row in combo.Queued)if((uint)row>=rows.Length || !rows[row].Installed || (actor.Character.Abilities0&(0x8000>>row))==0)return false;
        combo.Commit(actor.Character);State.Combo=true;State.SelectedTarget=actor.CurrentTarget=target;
        combo.TargetFlagged=(State[target].Character.Status34&0x800)!=0;
        State.PlayerHitMask=1<<target;State.Controls.TargetMask=0;
        foreach(int row in combo.Queued)State.PlayerPlan.Add(new(BattleActionKind.Attack,DamageRecord:rows[row].DamageRecord,Animation:rows[row].Animation,TargetMask:1<<target));
        // 8008c7c4 moves the formation after all selected packets are calculated; it does not set Work+2e3.
        State.PlayerPlan.Add(new(BattleActionKind.Relocate,TargetMask:1<<target));
        selection.CommittedMask=1<<target;selection.Stage=BattleSelectionStage.Committed;selection.Revision++;
        var queue=State.Queue;queue.ExpectedActor=actor;queue.ExpectedProgram=BattleProgram.PlayerCombo;queue.Requested=checked(queue.Requested+1);return true;
    }
}
