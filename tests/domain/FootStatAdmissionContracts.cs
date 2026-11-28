// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>Expected bytes executed from original 80097d5c; field bases never become combat copies.</summary>
internal static class FootStatAdmissionContracts
{
    public static void Run()
    {
        int checks=0;
        void Check(bool value,string why) { if(!value) throw new Exception(why); checks++; }
        int[] Raw(CharacterState c) => [c.Attack,c.Defence,c.Agility,c.Ether,c.EtherDefence,c.Hit,c.Evade];
        int[] Live(CharacterState c) => [c.CombatAttack,c.CombatDefence,c.CombatAgility,c.CombatEther,c.CombatEtherDefence,c.CombatHit,c.CombatEvade];
        void Equal(int[] actual,int[] expected,string why) => Check(actual.AsSpan().SequenceEqual(expected),why+": "+string.Join(',',actual));
        CharacterState Make(int[] b,int[] bonus,int trait=0) => new(3) {
            Attack=b[0],Defence=b[1],Agility=b[2],Ether=b[3],EtherDefence=b[4],Hit=b[5],Evade=b[6],
            AttackBonus=bonus[0],DefenceBonus=bonus[1],AgilityBonus=bonus[2],EtherBonus=bonus[3],EtherDefenceBonus=bonus[4],HitBonus=bonus[5],EvadeBonus=bonus[6],Status32=trait,
            WeaponId=16,PowerTrait0=0
        };
        var cases=new (string Name,int[] Base,int[] Bonus,int Trait,int[] Expected)[] {
            ("earned26",[26,25,10,13,16,12,22],[2,2,0,0,0,0,0],0,[28,27,10,13,16,12,22]),
            ("all7_add",[10,11,12,13,14,15,16],[1,2,3,4,5,6,7],0,[11,13,15,17,19,21,23]),
            ("wrap_before_cap",[255,255,255,255,255,255,255],[2,2,2,2,2,2,2],0,[1,1,1,1,1,1,1]),
            ("agility16",[16,16,16,16,16,16,16],[0,0,0,0,0,0,0],0,[16,16,16,16,16,16,16]),
            ("agility17",[17,17,17,17,17,17,17],[0,0,0,0,0,0,0],0,[17,17,16,17,17,17,17]),
            ("agility255",[255,255,255,255,255,255,255],[0,0,0,0,0,0,0],0,[255,255,16,255,255,255,255]),
            ("accuracy_trait100",[250,250,10,250,250,250,255],[10,10,10,10,10,10,10],0x100,[4,4,16,4,4,5,11]),
            ("accuracy_trait100_overflow",[250,250,10,250,250,250,250],[0,0,0,0,0,0,0],0x100,[250,250,10,250,250,56,56])
        };
        int[] offsets=[0x58,0x59,0x5a,0x5b,0x5c,0x5e,0x5f];
        foreach(var row in cases)
        {
            var c=Make(row.Base,row.Bonus,row.Trait);
            Equal(Live(c),row.Base,row.Name+" field view changed");
            for(int encounter=0;encounter<2;encounter++)
            {
                c.BeginEncounter(true);
                Equal(Live(c),row.Expected,row.Name+" native party admission");
                Equal(Raw(c),row.Base,row.Name+" mutated saved base");
                Check(c.WeaponId==16 && c.PowerTrait0==0,row.Name+" recalculated weapon without menu");
                c.Status32=0;
                Equal(Live(c),row.Expected,row.Name+" transient status write reapplied/removed initial accuracy boost");
                for(int i=0;i<offsets.Length;i++)
                {
                    Check(EntityRecordFields.ReadByte(c,offsets[i])==row.Expected[i],row.Name+" AI read missed combat byte");
                    EntityRecordFields.WriteByte(c,offsets[i],255);
                    Check(EntityRecordFields.ReadByte(c,offsets[i])==255,row.Name+" AI write was recapped/reboosted");
                }
                Equal(Live(c),[255,255,255,255,255,255,255],row.Name+" write did not reach combat owner");
                c.BeginEncounter(true);
                Equal(Live(c),[255,255,255,255,255,255,255],row.Name+" repeated seating reset native writes");
                Equal(Raw(c),row.Base,row.Name+" AI write persisted to base");
                c.EndEncounter();
                Equal(Live(c),row.Base,row.Name+" transient stat survived retirement");
                Equal(Raw(c),row.Base,row.Name+" retirement copied combat stats back");
            }
            c.BeginEncounter(false);
            Equal(Live(c),row.Base,row.Name+" enemy acquired party bonus/cap/trait");
            c.EndEncounter();
        }
        var mounted=Make(cases[0].Base,cases[0].Bonus);mounted.Mounted=true;mounted.BeginEncounter(true);
        Equal(Live(mounted),cases[0].Expected,"Mounted party pilot skipped native seven-stat fold");mounted.EndEncounter();
        Console.WriteLine($"XENO_FOOT_STAT_ADMISSION checks={checks} failed=0 native_cases={cases.Length}");
    }
}
