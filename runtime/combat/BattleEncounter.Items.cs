using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

public sealed partial class BattleEncounter
{
    public bool OpenItems()
    {
        if (!PlayerCanAct || !State.Controls.ItemsEnabled || !State.Controls.Ready || State.Controls.Menu!=4 || State.Items.Stage!=BattleItemStage.Idle || (State[State.Cycle.Slot].Character.CommandsEnabled&0x20)!=0) return false;
        var result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.BuildItemInventory));if (!result.Succeeded) throw new InvalidOperationException(result.Error);
        var items=State.Items;items.Stage=BattleItemStage.List;items.Cursor=items.Scroll=items.Counter=0;items.Pointer=4;items.Target=-1;items.Revision++;
        State.Controls.Ready=false;return true;
    }
    private bool SetItemButtons(int pressed)
    {
        var items=State.Items;var controls=State.Controls;int actor=State.Cycle.Slot;
        int direction=(pressed&0x2000)!=0?0:(pressed&0x4000)!=0?1:(pressed&0x8000)!=0?2:(pressed&0x1000)!=0?3:-1;
        bool cancel=(pressed&0x40)!=0 && (pressed&0xf020)==0,confirm=(pressed&0x20)!=0 && (pressed&0xf000)==0;
        if (items.Stage==BattleItemStage.List)
        {
            int index=items.Scroll*2+items.Cursor;
            if (direction>=0)
            {
                int delta=direction switch { 0 when index<47=>1,1 when index<46=>2,2 when index>0=>-1,3 when index>=2=>-2,_=>0 };
                if (delta==0) return false;
                items.Cursor+=delta;
                if (items.Cursor>=16) { items.Cursor-=2;items.Scroll++; } else if (items.Cursor<0) { items.Cursor+=2;items.Scroll--; }
                items.Revision++;return true;
            }
            if (cancel) { items.Stage=BattleItemStage.Idle;controls.Ready=true;items.Revision++;return true; }
            if (!confirm) return false;
            items.Item=items.Order[index];if (items.Item is <1 or >47 || !items.Presentable[items.Item]) return false;
            var definition=_items[items.Item];items.Descriptor=definition.Descriptor;
            var result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.SelectAbilityTargets,State[actor],Item:definition));if (!result.Succeeded) throw new InvalidOperationException(result.Error);
            items.Target=State.AbilityTargets.Default;
            if (items.Target<0) return false;
            items.Stage=BattleItemStage.Targeting;items.Revision++;
        }
        else
        {
            if (cancel)
            {
                items.Stage=BattleItemStage.List;items.Revision++;
                controls.CameraActor=actor;controls.CameraTarget=State[actor].CurrentTarget;
                if ((uint)controls.CameraTarget<11) controls.TargetMask=1<<controls.CameraTarget;
                return true;
            }
            if (direction>=0)
            {
                var navigation=State.Navigation;navigation.Order=State.AbilityTargets.Order;navigation.Current=items.Target;navigation.Direction=direction;navigation.Requested=checked(navigation.Requested+1);
                var result=Commands.ExecuteImmediate(World,new CombatCommand(CombatOperation.NavigateTarget));if (!result.Succeeded) throw new InvalidOperationException(result.Error);
                if ((State.AbilityTargets.Mask&(1<<navigation.Selected))!=0) items.Target=navigation.Selected;
            }
            else if (confirm)
            {
                var definition=_items[items.Item];if (!definition.Supported || World.Inventory.Quantity(items.Item)<=0) return false;
                int mask=(items.Descriptor&7)!=0?State.AbilityTargets.Mask:1<<items.Target;
                if (mask==0) return false;
                items.CommittedMask=mask;items.ResultMask=items.Message=0;items.Stage=BattleItemStage.Committed;items.Revision++;controls.TargetMask=0;
                State.PlayerPlan.Add(new BattleAction(BattleActionKind.Item,Argument:items.Item,TargetMask:mask) { Target=items.Target,Item=definition,Animation=definition.Effect });
                var queue=State.Queue;queue.ExpectedActor=State[actor];queue.ExpectedProgram=BattleProgram.PlayerItem;queue.Requested=checked(queue.Requested+1);return true;
            }
            else return false;
        }
        controls.CameraActor=-1;controls.CameraTarget=items.Target;controls.TargetMask=(items.Descriptor&7)!=0?State.AbilityTargets.Mask:1<<items.Target;
        return true;
    }
}
