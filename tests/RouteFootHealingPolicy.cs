using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Fund an otherwise usable learned HP cure through the ordinary Item command.</summary>
public static class RouteFootHealingPolicy
{
    public static bool CureReaches(int descriptor,int healer,int crisis)
    {
        if(healer is <0 or >2 || crisis is <0 or >2 || (descriptor&~0xf001)!=0 || (descriptor&0x9000)!=0)return false;
        if((descriptor&0x4000)!=0)return healer==crisis;
        // Mixed-side groups would also heal opponents; a single both-side selector is safe.
        if((descriptor&0x2000)!=0)return (descriptor&1)==0;
        return (descriptor&0x1000)==0;
    }
    public static bool ItemFunds(BattleItem item,long ep,long maxEp,int cost)
    {
        // Only a single party/self EP restorative: no HP replacement, group or opponent selection.
        if(!item.Supported || (item.Flags&0xc000)!=0x4000 || item.Factor<=0 ||
           item.Descriptor is not (0 or 0x4000) || ep<0 || maxEp<=ep || cost<=ep)return false;
        long restored=System.Math.Min(unchecked((ushort)(ep+item.Factor*10)),maxEp);
        return restored>=cost;
    }
    public static bool TrySelect(BattleEncounter encounter,int crisis,out int itemIndex)
    {
        itemIndex=-1;var state=encounter.State;int slot=state.Cycle.Slot;
        if(slot is <0 or >2 || crisis is <0 or >2)return false;
        var actor=state[slot];var patient=state[crisis];
        if(!actor.Filled || !patient.Filled || actor.Mounted || patient.Mounted || actor.Hp<=0 || patient.Hp<=0 || !state.AbilityTargets.Candidate(actor,false) || !state.AbilityTargets.Candidate(patient,false) ||
           (actor.CommandTable&0x30)!=0 || !state.Controls.ItemsEnabled)return false;
        int cost=int.MaxValue;var techniques=encounter.Techniques;
        for(int ability=0;ability<techniques.Length;ability++)
            if(techniques[ability] is { } cure && (actor.Character.Abilities1&(0x8000>>ability))!=0 &&
               CureReaches(cure.Descriptor,slot,crisis) && encounter.TechniqueRestoresHp(ability))
            {
                if(cure.Cost<=actor.Character.Ep)return false;
                cost=System.Math.Min(cost,cure.Cost);
            }
        if(cost==int.MaxValue)return false;
        var bag=encounter.World.Inventory.Categories.Length>0?encounter.World.Inventory.Categories[0]:[];
        for(int bagSlot=0,index=0;bagSlot<bag.Length && index<48;bagSlot++)
        {
            var stock=bag[bagSlot];if(stock.Item<=0 || stock.Item>48 || stock.Quantity<=0)continue;
            var definition=encounter.ItemDefinition(stock.Item);
            if(definition.Supported && (definition.Flags&0x8000)!=0){itemIndex=-1;return false;}
            if(itemIndex<0 && ItemFunds(definition,actor.Character.Ep,actor.Character.CombatMaxEp,cost))itemIndex=index;
            index++;
        }
        return itemIndex>=0;
    }
    public static bool ExactHealerTarget(int healer,int target,int mask)=>healer is >=0 and <3 && target==healer && mask==(1<<healer);
}
