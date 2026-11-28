// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>On-foot status records of result kind 2 (retail 80095a78 -> 80097964, 800995a0).</summary>
internal static class StatusRecordContracts
{
    public static void Run()
    {
        var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
        (XenoWorld world,BattleState battle) Fresh(uint seed)
        {
            var world=new XenoWorld { RandomSeed=seed };
            for(int slot=0;slot<3;slot++)world.Roster.AddInactive(new CharacterState(slot));
            world.Roster.SetActive(new[]{0,1,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;var battle=world.BeginBattle();
            battle[3].SetEnemy(new CharacterState(3));battle[3].SetBody(false);battle[0].SetBody(false);
            return (world,battle);
        }
        // Group 5 8000h: clears 1000h of +7c, sets +84, and the record power (3) is the timer at +160 (status_timers[3]),
        // doubled by the target's +88 tier bit 1.
        var (world,battle)=Fresh(1);var target=battle[0].Character;target.Status7c=0x1000;target.Status88=1;
        var result=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.Status,battle[3],battle[0],Power:3,Accuracy:100,Group:5,Mask:0x8000));
        if(!result.Succeeded)throw new Exception(result.Error);
        if(target.Status84!=0x8000 || target.Status7c!=0 || target.StatusTimers[3]!=6 || battle.Damage[0].Type!=-1 || world.RandomSeed==1)throw new Exception("Group 5 status did not follow 80097a90/80097cb8/800995a0.");
        // Bit 1 of +7c refuses group 5 (a miss notice), but 800995a0 still stores the timer.
        (world,battle)=Fresh(1);target=battle[0].Character;target.Status7c=1;
        executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.Status,battle[3],battle[0],Power:4,Accuracy:100,Group:5,Mask:0x4000));
        if(target.Status84!=0 || battle.Damage[0].Type!=6 || target.StatusTimers[4]!=4)throw new Exception("A refused group 5 status changed the wrong state.");
        // Entity flag 80h refuses every status before the draw.
        (world,battle)=Fresh(7);target=battle[0].Character;target.EntityFlags=0x80;
        executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.Status,battle[3],battle[0],Power:4,Accuracy:100,Group:0,Mask:0x400));
        if(target.Status7c!=0 || world.RandomSeed!=7 || battle.Damage[0].Type!=6)throw new Exception("Entity flag 80h did not refuse the status before the draw.");
        Console.WriteLine("XENO_STATUS_RECORD_PASS group5=1 refusal_timer=1 entity_refusal=1");
    }
}
