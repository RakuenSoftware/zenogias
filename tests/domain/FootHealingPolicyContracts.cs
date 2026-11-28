// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;
using Xeno.Disc;
using Wol.Engine.Combat;

namespace Xeno.Tests.Domain;
internal static class FootHealingPolicyContracts
{
    public static void Run(string image)
    {
        int checks=0;void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
        Check(RouteFootHealingPolicy.CureReaches(0x2000,0,1),"Single both-side cure cannot reach party.");
        Check(RouteFootHealingPolicy.CureReaches(0,0,1) && RouteFootHealingPolicy.CureReaches(1,0,1),"Party cure excluded.");
        Check(RouteFootHealingPolicy.CureReaches(0x4000,0,0) && !RouteFootHealingPolicy.CureReaches(0x4000,0,1),"Self cure target.");
        foreach(int descriptor in new[]{0x1000,0x3000,0x5000,0x8000,0x2001,0x3001,2,0x10000})
            Check(!RouteFootHealingPolicy.CureReaches(descriptor,0,1),"Unsafe cure descriptor admitted.");
        var ep=new BattleItem(0,1,0x4000,0,0);
        Check(RouteFootHealingPolicy.ItemFunds(ep,1,30,2),"EP item does not fund cost2 cure.");
        Check(!RouteFootHealingPolicy.ItemFunds(ep,1,1,2) && !RouteFootHealingPolicy.ItemFunds(ep,1,3,4),"Clamp ignored.");
        Check(!RouteFootHealingPolicy.ItemFunds(ep,2,30,2),"Already affordable cure replenished.");
        Check(!RouteFootHealingPolicy.ItemFunds(ep with {Factor=0},1,30,2),"Zero EP item admitted.");
        foreach(var item in new[]{ep with {Flags=0},ep with {Flags=0x8000},ep with {Flags=0xc000},ep with {Descriptor=1},ep with {Descriptor=0x1000},ep with {Descriptor=0x2000}})
            Check(!RouteFootHealingPolicy.ItemFunds(item,1,30,2),"Unsafe EP item admitted.");
        Check(RouteFootHealingPolicy.ExactHealerTarget(1,1,2) && !RouteFootHealingPolicy.ExactHealerTarget(1,0,1) && !RouteFootHealingPolicy.ExactHealerTarget(1,1,3),"Healer item target mask.");
        using var disc=XenoDisc.OpenImage(image);var world=XenoNewGame.Create(disc);
        var fight=BattleEncounter.FromDisc(world,disc,135,2);var state=fight.State;state.Cycle.Slot=0;
        // Isolated policy/transaction fixture; no playing campaign/card or outcomes are changed.
        var actor=state[0].Character;actor.Abilities1=0xe000;actor.Ep=1;actor.CommandsEnabled=0;state[0].CommandTable=0;
        state.Controls.ItemsEnabled=true;world.Inventory.Categories=[new ItemStack[150]];
        world.Inventory.Categories[0][0]=new(){Item=63,Quantity=2};
        world.Inventory.Categories[0][1]=new(){Item=10,Quantity=2};
        world.Inventory.Categories[0][2]=new(){Item=6,Quantity=3};
        Check(fight.Techniques[1] is {Record:23,Cost:2,Descriptor:0x2000} && fight.TechniqueRestoresHp(1),"Original Fei learned HP cure metadata.");
        Check(!fight.TechniqueRestoresHp(2),"Self buff became HP cure.");
        Check(!fight.TechniqueAvailable(1),"Fixture cure was not EP-starved.");
        Check(RouteFootHealingPolicy.TrySelect(fight,0,out int index) && index==1,"Actual stocked EP item/list index not selected.");
        world.Inventory.Categories[0][3]=new(){Item=1,Quantity=1};Check(!RouteFootHealingPolicy.TrySelect(fight,0,out _),"Direct HP item after EP stock did not retain priority.");world.Inventory.Categories[0][3]=default;
        foreach(int status in new[]{1,0x4000,0x8000}){actor.Status7c=status;Check(!RouteFootHealingPolicy.TrySelect(fight,0,out _),"Native excluded self target admitted.");}actor.Status7c=0;
        state[0].SetBody(true);Check(!RouteFootHealingPolicy.TrySelect(fight,0,out _),"Gear target/actor changed EP strategy.");state[0].SetBody(false);
        Check(!RouteFootHealingPolicy.TrySelect(fight,2,out _),"Empty crisis body was admitted.");
        actor.Abilities1=0xa000;Check(!RouteFootHealingPolicy.TrySelect(fight,0,out _),"Unlearned cure funded.");actor.Abilities1=0xe000;
        state[0].CommandTable=0x20;Check(!RouteFootHealingPolicy.TrySelect(fight,0,out _),"Disabled Ether command funded.");actor.CommandsEnabled=0;state[0].CommandTable=0;
        state[0].CommandTable=0x10;Check(!RouteFootHealingPolicy.TrySelect(fight,0,out _),"Disabled Item command admitted.");actor.CommandsEnabled=0;state[0].CommandTable=0;
        var definition=fight.ItemDefinition(6);
        Check(definition is {Flags:0x4000,Factor:1,Descriptor:0} && definition.Supported,"Original item6 is not single EP+10.");
        long hp=actor.Hp;int quantity=world.Inventory.Quantity(6);var result=fight.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.ItemTransaction,state[0],state[0],Mask:1,Variable:6,Item:definition));
        Check(result.Succeeded && actor.Ep==Math.Min(11,actor.CombatMaxEp) && actor.Hp==hp && world.Inventory.Quantity(6)==quantity-1,"Original native item transaction EP gain/stock/HP.");
        Check(fight.TechniqueAvailable(1) && !RouteFootHealingPolicy.TrySelect(fight,0,out _),"Funded cure did not retire EP admission.");
        actor.Ep=actor.CombatMaxEp-1;result=fight.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.ItemTransaction,state[0],state[0],Mask:1,Variable:6,Item:definition));
        Check(result.Succeeded && actor.Ep==actor.CombatMaxEp && actor.Hp==hp && world.Inventory.Quantity(6)==quantity-2,"Actual EP item clamp/second stock consumption.");
        Console.WriteLine($"FOOT_HEALING_POLICY checks={checks} PASS native_item6=true");
    }
}
