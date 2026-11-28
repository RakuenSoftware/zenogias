// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;
using Wol.Engine.Combat;

namespace Xeno.Tests.Domain;

internal static class FootResourceAdmissionContracts
{
    public static void Run()
    {
        int checks=0;
        void Check(bool ok,string why) { if(!ok)throw new Exception(why);checks++; }
        long[] Live(CharacterState c)=>[c.Hp,c.CombatMaxHp,c.Ep,c.CombatMaxEp];
        void Equal(long[] actual,long[] expected,string why)=>Check(actual.AsSpan().SequenceEqual(expected),why+": "+string.Join(',',actual));
        // Original 80097d5c admission, 8009be0c escape and 801e2888 result return all executed.
        var cases=new (string Name,long[] Before,int HpBonus,int EpBonus,long[] Admitted,int Damage,long[] Returned)[] {
            ("baseline",[51,170,24,25],0,0,[51,170,24,25],0,[51,170,24,25]),
            ("unit5percent",[51,170,24,25],1,1,[59,178,25,26],0,[59,170,25,25]),
            ("half",[51,170,24,25],10,10,[136,255,36,37],0,[136,170,25,25]),
            ("zero_hp",[0,170,0,25],1,1,[8,178,1,26],0,[8,170,1,25]),
            ("full",[170,170,25,25],10,10,[255,255,37,37],0,[170,170,25,25]),
            ("damage_over_grant",[51,170,24,25],10,10,[136,255,36,37],100,[36,170,0,25]),
            ("caps",[900,999,90,99],10,10,[999,999,99,99],0,[999,999,99,99]),
            ("wrap",[65530,65535,65530,65535],255,255,[999,999,99,99],0,[999,65535,99,65535]),
            ("fraction",[1,19,1,19],1,1,[1,19,1,19],0,[1,19,1,19]),
            ("hp_only",[51,170,24,25],1,0,[59,178,24,25],0,[59,170,24,25]),
            ("ep_only",[51,170,24,25],0,1,[51,170,25,26],0,[51,170,25,25]),
            ("wrap_below_caps",[62500,62500,62500,62500],1,1,[89,89,89,89],0,[89,62500,89,62500]),
        };
        foreach(var row in cases)
        {
            var c=new CharacterState(3) { Hp=row.Before[0],MaxHp=row.Before[1],Ep=row.Before[2],MaxEp=row.Before[3],Bonus30=row.HpBonus,Bonus31=row.EpBonus };
            Equal(Live(c),row.Before,row.Name+" field resources changed");
            c.BeginEncounter(true);
            Equal(Live(c),row.Admitted,row.Name+" native resource admission");
            Check(c.MaxHp==row.Before[1] && c.MaxEp==row.Before[3],row.Name+" persistent maxima mutated");
            c.BeginEncounter(true);
            Equal(Live(c),row.Admitted,row.Name+" repeated seating granted resources twice");
            Check(EntityRecordFields.ReadWord(c,0x4e)==row.Admitted[1],row.Name+" native entity maximum read used persistent base");
            EntityRecordFields.WriteWord(c,0x4e,65535);c.CombatMaxEp=65535;
            Check(c.CombatMaxHp==65535 && c.CombatMaxEp==65535,row.Name+" subsequent maximum write was recapped");
            Check(c.MaxHp==row.Before[1] && c.MaxEp==row.Before[3],row.Name+" native maximum write persisted");
            EntityRecordFields.WriteWord(c,0x4e,(int)row.Admitted[1]);c.CombatMaxEp=row.Admitted[3];
            Equal(Live(c),row.Admitted,row.Name+" repeated maximum writes lost byte coordinate");
            c.Hp=Math.Max(0,c.Hp-row.Damage);c.Ep=Math.Max(0,c.Ep-row.Damage);
            c.EndEncounter();
            Equal(Live(c),row.Returned,row.Name+" native return did not retain/clamp current resource");
            c.EndEncounter();Equal(Live(c),row.Returned,row.Name+" second retirement changed resources");
            c.BeginEncounter(false);
            Equal(Live(c),row.Returned,row.Name+" enemy received a party grant/cap or retained max delta");
            c.EndEncounter();
        }
        var next=new CharacterState(3) {Hp=51,MaxHp=170,Ep=24,MaxEp=25,Bonus30=1,Bonus31=1};
        next.BeginEncounter(true);next.EndEncounter();next.BeginEncounter(true);
        Equal(Live(next),[67,178,26,26],"Next encounter did not grant exactly once from saved maxima and retained resources");next.EndEncounter();
        var enemy=new CharacterState(1) {Hp=5000,MaxHp=6000,Ep=400,MaxEp=500,Bonus30=255,Bonus31=255};
        enemy.BeginEncounter(false);Equal(Live(enemy),[5000,6000,400,500],"Enemy resources were folded/capped");
        enemy.CombatMaxHp=65000;enemy.CombatMaxEp=64000;enemy.EndEncounter();
        Equal(Live(enemy),[5000,6000,400,500],"Enemy maximum writes survived retirement");
        foreach(bool finalize in new[]{false,true})
        {
            var world=new XenoWorld();var member=new CharacterState(3) {Available=true,Hp=51,MaxHp=170,Ep=24,MaxEp=25,Bonus30=10,Bonus31=10};
            world.Roster.AddInactive(member);world.Roster.SetActive(new[]{3});var battle=world.BeginBattle();
            Check(ReferenceEquals(member,battle[0].Character) && battle[0].MaxHp==255,"Participant maximum/resource owner diverged");
            var executor=new CommandExecutor<XenoWorld,CombatCommand>(new XenogearsCombatRules());
            battle.Damage[0]=new(){Type=2,Amount=1000};
            Check(executor.ExecuteImmediate(world,new(CombatOperation.ApplyDamage)).Succeeded && member.Hp==255,"Combat HP healing clamped to raw capacity");
            battle.Damage[0]=new(){Type=3,Amount=1000};
            Check(executor.ExecuteImmediate(world,new(CombatOperation.ApplyDamage)).Succeeded && member.Ep==37,"Combat EP healing clamped to raw capacity");
            if(finalize)Check(executor.ExecuteImmediate(world,new(CombatOperation.FinalizeResults)).Succeeded,"Result retirement refused");
            world.EndBattle();Equal(Live(member),[170,170,25,25],"Normal encounter exit did not clamp same owned resources");
        }
        Console.WriteLine($"XENO_FOOT_RESOURCE_ADMISSION checks={checks} failed=0 native_cases={cases.Length}");
    }
}
