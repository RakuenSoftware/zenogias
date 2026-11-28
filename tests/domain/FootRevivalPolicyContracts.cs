// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;
internal static class FootRevivalPolicyContracts
{
    public static void Run(string image)
    {
        int checks=0;void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
        var original=new BattleItem(0x8000,3,0x100,0,171);
        Check(RouteFootRevivalPolicy.Supported(original,100),"Original revival metadata excluded.");
        foreach(var item in new[]{original with {Descriptor=0},original with {Descriptor=0x8001},original with {Descriptor=0x9000},original with {Flags=0},original with {Flags=0x8100},original with {Flags=0x4100},original with {Factor=0}})
            Check(!RouteFootRevivalPolicy.Supported(item,100),"Unsafe revival effect/target admitted.");
        Check(!RouteFootRevivalPolicy.Supported(original,0),"Zero restoration funded.");
        using var disc=XenoDisc.OpenImage(image);var world=XenoNewGame.Create(disc);
        world.Roster.SetActive([0,3]);foreach(var member in world.Roster.Active)member.Available=true;
        var fight=BattleEncounter.FromDisc(world,disc,135,2);var state=fight.State;state.Cycle.Slot=0;
        // Explicit isolated native-command fixture, never a playing campaign/card.
        var living=state[0].Character;var fallen=state[1].Character;
        fallen.MaxHp=100;fallen.Hp=0;fallen.Status7c=0x8000;fallen.Status80=0x1234;fallen.Status84=0x5678;fallen.Status88=0x4321;fallen.Status8c=0x2468;
        state.Controls.ItemsEnabled=true;state[0].CommandTable=0;
        world.Inventory.Categories=[new ItemStack[150]];world.Inventory.Categories[0][0]=new(){Item=63,Quantity=2};world.Inventory.Categories[0][1]=new(){Item=6,Quantity=3};world.Inventory.Categories[0][2]=new(){Item=10,Quantity=2};
        var definition=fight.ItemDefinition(10);
        Check(definition==original && definition.Supported,"Original installed item10 revival record mismatch.");
        Check(RouteFootRevivalPolicy.TrySelect(fight,out int index,out int target) && index==1 && target==1,"Actual dead party/item list index.");
        Check(RouteFootRevivalPolicy.ExactDeadTarget(fight,1,1,2) && !RouteFootRevivalPolicy.ExactDeadTarget(fight,1,0,1) && !RouteFootRevivalPolicy.ExactDeadTarget(fight,1,1,3) && !RouteFootRevivalPolicy.ExactDeadTarget(fight,3,3,8),"Revival target/mask bounds.");
        var selected=fight.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.SelectAbilityTargets,state[0],Mask:definition.Descriptor));
        Check(selected.Succeeded && state.AbilityTargets.Mask==2 && state.AbilityTargets.Default==1 && state.AbilityTargets.Count==1,"Native revival selector did not exclude living/enemy targets.");
        fallen.Hp=1;Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _),"Living HP with stale KO bit admitted.");fallen.Hp=0;
        fallen.Status7c=0;Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _),"Zero HP without native KO target bit admitted.");fallen.Status7c=0x8000;
        fallen.EntityFlags|=0x80;Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _),"Native item-immune body admitted.");fallen.EntityFlags&=~0x80;
        state[1].Hidden=true;Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _),"Hidden KO admitted.");state[1].Hidden=false;
        state[1].SetBody(true);Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _),"Mounted revival changed Gear strategy.");state[1].SetBody(false);
        state[0].CommandTable=0x10;Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _),"Disabled item command admitted.");state[0].CommandTable=0;
        state.Controls.ItemsEnabled=false;Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _),"Disabled item ring admitted.");state.Controls.ItemsEnabled=true;
        world.Inventory.Categories[0][2].Quantity=0;Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _),"Unowned revival item admitted.");world.Inventory.Categories[0][2].Quantity=2;
        long hp=living.Hp,ep=fallen.Ep;var result=fight.Commands.ExecuteImmediate(world,new CombatCommand(CombatOperation.ItemTransaction,state[0],state[1],Mask:2,Variable:10,Item:definition));
        Check(result.Succeeded && fallen.Hp==30 && fallen.Status7c==0 && fallen.Status80==0 && fallen.Status84==0 && fallen.Status88==0 && fallen.Status8c==0,"Actual native item10 revival HP/status effects.");
        Check(world.Inventory.Quantity(10)==1 && living.Hp==hp && fallen.Ep==ep && state.Items.ConsumeCompleted==1,"Revival stock/resource isolation.");
        Check(!RouteFootRevivalPolicy.TrySelect(fight,out _,out _) && !RouteFootRevivalPolicy.ExactDeadTarget(fight,1,1,2),"Completed revival remained eligible.");
        Console.WriteLine($"FOOT_REVIVAL_POLICY checks={checks} PASS native_item10=true");
    }
}
