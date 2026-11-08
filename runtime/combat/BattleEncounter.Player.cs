using Wol.Engine.Combat;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    public bool PlayerCanAct=>ReferenceEquals(World.Battle,State) && State.Script is not {CombatActive:false} && State.Phase==BattlePhase.Player && State.Cycle.Stage==TurnStage.Active && State.Cycle.Slot is >=0 and <3 && State.Cycle.Requested!=State.Cycle.Completed && State.Queue.Requested==State.Queue.Completed;

    /// <summary>Use the player target policy, distinct from enemy script target selection.</summary>
    public bool IsPlayerTarget(int target)
    {
        if (!PlayerCanAct || target is <3 or >10) return false;
        var actor=State[State.Cycle.Slot];var enemy=State[target];
        return actor.Filled && actor.Hp>0 && (actor.Status7c&0xc002)==0 && enemy.Filled && !enemy.Hidden && enemy.Hp>0 && (enemy.Status7c&0xc001)==0 && (actor.Mounted || enemy.Mounted || (uint)actor.Row<4 && (uint)enemy.Row<4 && State.AccessibleRows[actor.Row,enemy.Row]);
    }
    public bool Approach(int target)
    {
        if (!IsPlayerTarget(target) || State.FormationCommitted || State.RemainingAp<=0 || (State[State.Cycle.Slot].Character.CommandsEnabled&0x40)!=0) return false;
        State.Controls.Menu=5;State.SelectedTarget=target;State.PlayerPlan.Add(new(BattleActionKind.Approach,TargetMask:1<<target));
        var queue=State.Queue;queue.ExpectedActor=State[State.Cycle.Slot];queue.ExpectedProgram=BattleProgram.PlayerApproach;queue.Requested=checked(queue.Requested+1);return true;
    }
    public bool Attack(int cost,int target)
    {
        if(cost is <1 or >3 || !PlayerCanAct || !IsPlayerTarget(target) || (uint)State.Chain>=8 || State.FormationCommitted && State.SelectedTarget!=target) return false;
        var actor=State[State.Cycle.Slot];ref readonly var input=ref _playerAttacks[actor.Slot,actor.Mounted?1:0,State.Chain,cost-1];
        int points=input.ActionPoints<0?actor.Character.ApPerTurn:input.ActionPoints;
        if(points<=0 || State.RemainingAp<points || actor.Character.Gear.Fuel<input.Fuel || (actor.Character.CommandsEnabled&(0x8000>>(cost-1)))!=0)return false;
        actor.Character.Gear.Fuel-=input.Fuel;State.Chain=input.NextChain;State.RemainingAp=(State.RemainingAp-points)&255;
        State.SelectedTarget=target;actor.CurrentTarget=target;State.PlayerHitMask=1<<target;State.Controls.TargetMask=0;
        if(input.Relocate && !State.FormationCommitted) {State.PlayerPlan.Add(new(BattleActionKind.Relocate,TargetMask:1<<target));State.FormationCommitted=true;}
        State.PlayerPlan.Add(new(BattleActionKind.Attack,DamageRecord:input.DamageRecord,Animation:input.Animation,TargetMask:1<<target));
        var queue=State.Queue;queue.ExpectedActor=State[State.Cycle.Slot];queue.ExpectedProgram=BattleProgram.PlayerAttack;queue.Requested=checked(queue.Requested+1);return true;
    }
    public bool Defend()
    {
        if (!PlayerCanAct || State.FormationCommitted) return false;
        var actor=State[State.Cycle.Slot];if (!actor.Filled || actor.Hp<=0 || (actor.Status7c&0x8000)!=0) return false;
        actor.Character.EntityFlags=(actor.Character.EntityFlags|1)&255;State.Cycle.Completed=State.Cycle.Requested;return true;
    }
    public bool EndAttack()
    {
        if (!PlayerCanAct || !State.FormationCommitted || State.RemainingAp<=0) return false;
        var actor=State[State.Cycle.Slot];if (!actor.Filled || actor.Hp<=0) return false;
        State.PlayerPlan.Add(new BattleAction(BattleActionKind.Return) { Home=actor.Home });
        var queue=State.Queue;queue.ExpectedActor=actor;queue.ExpectedProgram=BattleProgram.PlayerReturn;queue.Requested=checked(queue.Requested+1);return true;
    }
}
