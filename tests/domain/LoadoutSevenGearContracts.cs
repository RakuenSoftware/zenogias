// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>
/// Giant Chu-Chu's Gear in battle: setup 80097d5c (800986d8..800987b8) rebuilds a command-loadout-7 entity's Gear from the
/// entity after the part fold (8009824c..800982d0), and the return handlers 8009be0c (8009bea4..8009beec) / 801e2888
/// (801e2914..801e2968) give a mounted one's Gear HP back as (HP + 1) / 50; Gear 7 itself is never written back.
/// </summary>
internal static class LoadoutSevenGearContracts
{
    public static void Run()
    {
        int checks = 0;
        void Check(bool value, string why) { if (!value) throw new Exception("Loadout-7 Gear: " + why); checks++; }
        var world = new XenoWorld();
        var chuchu = new CharacterState(7) { Hp = 300, MaxHp = 351, Attack = 37, AttackBonus = 2, Defence = 43, Agility = 12, EtherDefence = 30, CommandLoadout = 7 };
        var other = new CharacterState(0) { Hp = 400, MaxHp = 400 };
        world.Roster.AddInactive(chuchu); world.Roster.AddInactive(other); world.Roster.SetActive(new[] { 7, 0 });
        foreach (var actor in world.Roster.Active) actor.Available = true;
        // A stale record as a card holds it (8006e488..: HP 8000, output 2, armour 10) with part bonuses the fold would add.
        var gear = chuchu.Gear; gear.Hp = gear.MaxHp = 8000; gear.EngineOutput = 2; gear.Armour = 10; gear.EtherDefence = 10; gear.Agility = 3;
        gear.ArmourBonus = 7; gear.EtherDefenceBonus = 5; gear.Attribute4e = 4;
        var othersGear = other.Gear; othersGear.Armour = 100; othersGear.ArmourBonus = 7;
        for (int battle = 0; battle < 2; battle++)
        {
            var b = world.BeginBattle(); Check(ReferenceEquals(b[0].Character, chuchu) && ReferenceEquals(b[1].Character, other), "party seating"); b[0].SetBody(true); b[1].SetBody(true);
            XenogearsCombatRules.RebuildLoadoutSevenGear(b[0].Character);
            long hp = battle == 0 ? 300 : 43;
            Check(gear.Hp == hp * 50 && gear.MaxHp == 351 * 50, $"battle {battle} HP {gear.Hp}/{gear.MaxHp}, expected {hp * 50}/{351 * 50} (+4ch / +4eh x 50)");
            Check(gear.EngineOutput == 39, $"output {gear.EngineOutput}, expected the folded attack byte 39 (+58h)");
            Check(gear.Armour == 43 * 12 && gear.EtherDefence == 30 * 6 && gear.Agility == 12, $"armour/ether defence/agility {gear.Armour}/{gear.EtherDefence}/{gear.Agility}");
            Check(XenogearsCombatRules.GearArmour(b[0]) == 516 && XenogearsCombatRules.GearEtherDefence(b[0]) == 180 && XenogearsCombatRules.GearAgility(b[0]) == 12,
                "the rebuild must replace the folded +70h / +72h / +98h");
            Check(XenogearsCombatRules.GearArmour(b[1]) == 107, "another party Gear lost its part fold");
            Check((gear.Status7e & 0x13c4) == 0x3c4, $"+7eh {gear.Status7e:x}, expected 3c4h without +82h bit 2000h");
            // The battle's Gear damage returns to the character: (2171 + 1) / 50 = 43.
            gear.Hp = 2171;
            XenogearsCombatRules.ReturnLoadoutSevenHp(b[0]);
            Check(chuchu.Hp == 43, $"returned HP {chuchu.Hp}, expected 43");
            world.EndBattle();
            Check(gear.Status7e == 0, "+7eh 3c4h outlived the encounter");
        }
        {
            var b = world.BeginBattle(); b[0].SetBody(true);
            chuchu.Status82 = 0x2000; XenogearsCombatRules.RebuildLoadoutSevenGear(b[0].Character);
            Check((gear.Status7e & 0x13c4) == 0x13c4, $"+7eh {gear.Status7e:x}, expected 13c4h with +82h bit 2000h");
            gear.Hp = 10; XenogearsCombatRules.ReturnLoadoutSevenHp(b[0]);
            Check(chuchu.Hp == 1, $"returned HP {chuchu.Hp}, expected the floor 1");
            b[0].SetBody(false); gear.Hp = 5000; XenogearsCombatRules.ReturnLoadoutSevenHp(b[0]);
            Check(chuchu.Hp == 1, "an on-foot loadout-7 fighter took the Gear HP back");
            world.EndBattle();
        }
        Console.WriteLine($"XENO_LOADOUT_SEVEN_GEAR checks={checks} failed=0");
    }
}
