// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using Wol.Engine.Flow;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// The Gear's Ether amplifier (+54h) through a Gear merchant visit. The main menu's Gear Equip sums the accessories' byte +1bh
/// into it (801e44d8); the merchant's only write is its recalculation 801d6150 zeroing it (801d6428), which retail calls from
/// the list entry (801d4a4c), the Tune-up return (801d5800) and the part preview (801d3870 / 801d3a0c) alone. Opening the
/// merchant (801cdd74), cycling its pilot (801d0398) and Fuel / Repair (801d57a8 option 3 -> 801d5398) keep it.
/// </summary>
internal static class GearShopAmplifierContracts
{
    public static void Run(string image)
    {
        using var disc=XenoDisc.OpenImage(image);var catalogs=DiscMenuCatalogs.For(disc);var equipment=catalogs.GearEquipment;
        int Accessory(string name){for(int id=0;id<equipment.Accessories.Length;id++)if(equipment.Accessories[id].Name==name)return id;throw new Exception("No Gear accessory "+name+".");}
        int powerMagic=Accessory("Power Magic"),circuit=Accessory("E Circuit");
        var world=XenoNewGame.Create(disc);world.Gold=10000;
        foreach(var member in world.Roster.Active.Concat(world.Roster.Inactive))member.Available=member.Id is 0 or 2;
        var pilot=world.Roster.Get(0);var gear=pilot.Gear;
        // Fitted in the main menu's Gear Equip (801e3ecc).
        gear.Accessories[0]=powerMagic;gear.Accessories[1]=circuit;gear.Accessories[2]=0;
        equipment.RecalculateMenu(world,gear,false);
        int amplifier=gear.Attribute54,expected=(byte)(equipment.Accessories[powerMagic].EtherAmp+equipment.Accessories[circuit].EtherAmp);
        if(amplifier==0 || amplifier!=expected)throw new Exception($"Gear Equip did not sum the Ether amplifier: {amplifier}, expected {expected}.");
        int checks=0;
        void Keep(string step){checks++;if(gear.Attribute54!=amplifier)throw new Exception($"{step} changed the Ether amplifier {amplifier} -> {gear.Attribute54}.");}
        gear.Hp=gear.MaxHp/2;gear.Fuel=gear.MaxFuel-500;
        var shop=new GearShopState(equipment,catalogs.GearMerchants);var receipt=new PresentationReceipt(730,0,1);
        if(!shop.Request(world,receipt,2) || shop.Pilot!=pilot)throw new Exception("The Gear merchant did not open on Fei.");
        Keep("Opening the Gear merchant (801cdd74)");
        if(!shop.CyclePilot(9) || !shop.CyclePilot(10) || shop.Pilot!=pilot)throw new Exception("R1 / L1 did not cycle the merchant's pilots.");
        Keep("Cycling the merchant's pilot (801d0398)");
        // Tune-up, its fourth option (Fuel / Repair), each question answered Yes (Left, Confirm).
        shop.Move(3);if(!shop.OpenOptions(4) || shop.Option!=3 || !shop.OpenFuel())throw new Exception("Fuel / Repair did not open.");
        for(int guard=0;shop.Question!=null && guard<8;guard++){if(shop.Question.Cursor)shop.QuestionPress(2);shop.QuestionPress(4);}
        if(gear.Hp!=gear.MaxHp || gear.Fuel!=gear.MaxFuel)throw new Exception($"Fuel / Repair did not service the Gear: hp {gear.Hp}/{gear.MaxHp} fuel {gear.Fuel}/{gear.MaxFuel}.");
        Keep("Fuel / Repair (801d5398)");
        // A list's entry recalculates every held Gear (801d4a2c..801d4aa8): retail's own loss of the amplifier.
        shop.Move(5);shop.Move(1);if(shop.Selection!=2 || !shop.OpenOptions(2) || !shop.OpenList())throw new Exception("Buy's list did not open.");
        checks++;if(gear.Attribute54!=0)throw new Exception("Buy's list entry kept the amplifier 801d6428 zeroes.");
        if(!shop.Cancel(receipt))throw new Exception("The Gear merchant did not close.");
        equipment.RecalculateMenu(world,gear,false);checks++;
        if(gear.Attribute54!=amplifier)throw new Exception("Gear Equip did not restore the Ether amplifier.");
        Console.WriteLine($"XENO_GEAR_SHOP_AMPLIFIER checks={checks} amplifier={amplifier} open_kept=1 cycle_kept=1 service_kept=1 list_entry_zeroed=1 PASS");
    }
}
