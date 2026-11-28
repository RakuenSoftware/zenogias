// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Owned, supported revival consumables through the ordinary foot Item command.</summary>
public static class RouteFootRevivalPolicy
{
    public static bool DeadTarget(BattleState state,int slot)
    {
        if(slot is <0 or >2)return false;
        var target=state[slot];
        return target.Filled && !target.Mounted && target.Hp==0 && (target.Character.EntityFlags&0x80)==0 && (target.Status7c&0x8000)!=0 && state.AbilityTargets.Candidate(target,true);
    }
    public static bool Supported(BattleItem item,long maxHp)=>maxHp>0 && item.Supported && item.Descriptor==0x8000 &&
        (item.Flags&0xc100)==0x100 && item.Factor>0 && unchecked((ushort)(unchecked((int)maxHp*item.Factor)/10))>0;
    public static bool TrySelect(BattleEncounter encounter,out int itemIndex,out int target)
    {
        itemIndex=target=-1;var state=encounter.State;int slot=state.Cycle.Slot;
        if(slot is <0 or >2)return false;
        var actor=state[slot];
        if(!actor.Filled || actor.Mounted || actor.Hp<=0 || !state.AbilityTargets.Candidate(actor,false) ||
           !state.Controls.ItemsEnabled || (actor.CommandTable&0x10)!=0)return false;
        var bag=encounter.World.Inventory.Categories.Length>0?encounter.World.Inventory.Categories[0]:[];
        for(int patient=0;patient<3;patient++)
        {
            if(!DeadTarget(state,patient))continue;
            for(int bagSlot=0,index=0;bagSlot<bag.Length && index<48;bagSlot++)
            {
                var stock=bag[bagSlot];if(stock.Item<=0 || stock.Item>48 || stock.Quantity<=0)continue;
                if(Supported(encounter.ItemDefinition(stock.Item),state[patient].MaxHp))
                {itemIndex=index;target=patient;return true;}
                index++;
            }
        }
        return false;
    }
    public static bool ExactDeadTarget(BattleEncounter encounter,int wanted,int selected,int mask)=>
        selected==wanted && mask==(1<<wanted) && DeadTarget(encounter.State,wanted);
}
