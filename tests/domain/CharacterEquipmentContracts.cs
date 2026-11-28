// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The native equipment recalculation and displayed stats against the original routines (tests/validate_character_equipment.py).</summary>
internal static class CharacterEquipmentContracts
{
    internal static CharacterState Load(JsonElement state,int id=0)
    {
        int Read(string name) => state.GetProperty(name).GetInt32();
        var member=new CharacterState(id)
        {
            Attack=Read("Attack"),Defence=Read("Defence"),Agility=Read("Agility"),Ether=Read("Ether"),EtherDefence=Read("EtherDefence"),Hit=Read("Hit"),Evade=Read("Evade"),Armour=Read("Armour"),CommandLoadout=Read("CommandLoadout"),WeaponId=Read("WeaponId"),
            AttackBonus=Read("AttackBonus"),DefenceBonus=Read("DefenceBonus"),AgilityBonus=Read("AgilityBonus"),EtherBonus=Read("EtherBonus"),EtherDefenceBonus=Read("EtherDefenceBonus"),HitBonus=Read("HitBonus"),EvadeBonus=Read("EvadeBonus"),Bonus30=Read("Bonus30"),Bonus31=Read("Bonus31"),
            WeaponTrait0=Read("WeaponTrait0"),WeaponTrait2=Read("WeaponTrait2"),WeaponTrait3=Read("WeaponTrait3"),SecondWeaponTrait0=Read("SecondWeaponTrait0"),SecondWeaponTrait2=Read("SecondWeaponTrait2"),SecondWeaponTrait3=Read("SecondWeaponTrait3"),
            PowerTrait0=Read("PowerTrait0"),PowerTrait3=Read("PowerTrait3"),LearningModifier=Read("LearningModifier"),Status32=Read("Status32"),Status7e=Read("Status7e"),Status82=Read("Status82"),Status86=Read("Status86"),Status8a=Read("Status8a"),Status8e=Read("Status8e"),
            WeightBase=Read("WeightBase"),WeightExtra=Read("WeightExtra"),WeightTenths=Read("WeightTenths")
        };
        member.Accessories[0]=Read("Accessory0");member.Accessories[1]=Read("Accessory1");member.Accessories[2]=Read("Accessory2");member.Ammunition[0]=Read("Ammunition0");member.Ammunition[1]=Read("Ammunition1");member.Ammunition[2]=Read("Ammunition2");member.Ammunition[3]=Read("Ammunition3");
        for(int gun=0;gun<4;gun++)member.ExtraGuns[gun]=Read("ExtraGun"+gun);
        return member;
    }
    internal static int[] Values(CharacterState member) =>
    [
        member.Attack,member.Defence,member.Agility,member.Ether,member.EtherDefence,member.Hit,member.Evade,member.Armour,member.CommandLoadout,member.WeaponId,
        member.AttackBonus,member.DefenceBonus,member.AgilityBonus,member.EtherBonus,member.EtherDefenceBonus,member.HitBonus,member.EvadeBonus,member.Bonus30,member.Bonus31,
        member.WeaponTrait0,member.WeaponTrait2,member.WeaponTrait3,member.SecondWeaponTrait0,member.SecondWeaponTrait2,member.SecondWeaponTrait3,
        member.PowerTrait0,member.PowerTrait3,member.LearningModifier,member.Status32,member.Status7e,member.Status82,member.Status86,member.Status8a,member.Status8e,
        member.WeightBase,member.WeightExtra,member.WeightTenths,member.Accessories[0],member.Accessories[1],member.Accessories[2],member.Ammunition[0],member.Ammunition[1],member.Ammunition[2],member.Ammunition[3],member.ExtraGuns[0],member.ExtraGuns[1],member.ExtraGuns[2],member.ExtraGuns[3]
    ];
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));var root=fixture.RootElement;
        var equipment=MenuCatalogSource.MainMenu.Equipment;int cases=0;
        foreach(var test in root.GetProperty("cases").EnumerateArray())
        {
            string name=test.GetProperty("name").GetString()!;var member=Load(test.GetProperty("before"));
            equipment.Recalculate(member);
            if(!Values(member).SequenceEqual(Values(Load(test.GetProperty("after")))))throw new Exception("The stored recalculation differs from 801e36d4: "+name);
            var shown=CharacterEquipmentCatalog.Display(member);
            int[] expected=test.GetProperty("shown").EnumerateArray().Select(static value=>value.GetInt32()).ToArray();
            if(!new[]{shown.Attack,shown.Hit,shown.Defence,shown.Evade,shown.Ether,shown.EtherDefence,shown.Agility}.SequenceEqual(expected))throw new Exception("The displayed stats differ from 801e3a80: "+name);
            var weight=CharacterEquipmentCatalog.Weight(member);
            if(weight.Whole!=test.GetProperty("weight")[0].GetInt32() || weight.Tenth!=test.GetProperty("weight")[1].GetInt32())throw new Exception("The displayed weight differs from 801d78b8: "+name);
            cases++;
        }
        Console.WriteLine($"XENO_NATIVE_CHARACTER_EQUIPMENT_PASS cases={cases}");
    }
}
