// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno.Tests.Domain;

internal static class GearEquipmentContracts
{
    /// <summary>The option counts of the Gear merchant's entries (801d69a0: Sell and Buy two, Tune-up four).</summary>
    private static int MenuOptionCount(int entry) => entry==3?4:2;

    public static void Run(string path)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(path));var catalog=MenuCatalogSource.GearEquipment;
        int cases=0,assertions=0;long allocated=0;
        foreach(var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            int id=test.GetProperty("pilot").GetInt32();var pilot=new CharacterState(id) { Abilities2=test.GetProperty("abilities").GetInt32(),GearCommandFlags=test.GetProperty("command_flags").GetInt32() };
            pilot.Gear.ReadSave(test.GetProperty("before"));var world=new XenoWorld();world.Roster.AddInactive(pilot);
            if((cases&1)==0)world.Roster.SetActive(new[]{id});
            long start=GC.GetAllocatedBytesForCurrentThread();catalog.Recalculate(world.Roster.Get(id));long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
            if(cases>0)allocated+=bytes;
            if(!ReferenceEquals(pilot,world.Roster.Get(id)) || !ReferenceEquals(pilot.Gear,world.Roster.Get(id).Gear))throw new Exception("Gear recalculation replaced a canonical record.");
            using var memory=new MemoryStream();using(var writer=new Utf8JsonWriter(memory))pilot.Gear.WriteSave(writer);
            using var actual=JsonDocument.Parse(memory.ToArray());
            foreach(var property in test.GetProperty("expected").EnumerateObject())
            {
                string value=actual.RootElement.GetProperty(property.Name).GetRawText();
                if(value!=property.Value.GetRawText())throw new Exception($"Gear source case {cases} {property.Name}: actual={value}, expected={property.Value.GetRawText()}.");
                assertions++;
            }
            if(pilot.Abilities2!=test.GetProperty("expected_abilities").GetInt32() || pilot.GearCommandFlags!=test.GetProperty("expected_command_flags").GetInt32())throw new Exception("Gear equipment changed the wrong pilot ability word.");
            var restored=new GearState();restored.ReadSave(actual.RootElement);
            if(restored.FrameId!=pilot.Gear.FrameId || restored.Accessories[2]!=pilot.Gear.Accessories[2] || restored.StatusDurations[15]!=pilot.Gear.StatusDurations[15])throw new Exception("Gear equipment lost its save boundary.");
            cases++;
        }
        var merchant=MenuCatalogSource.GearMerchant(2);
        var initial=fixture.RootElement.GetProperty("cases")[0].GetProperty("before");
        foreach(var test in fixture.RootElement.GetProperty("services").EnumerateArray())
        {
            var world=new XenoWorld {Gold=test.GetProperty("gold").GetUInt32(),PartyFrameMask=0xffff};var pilot=new CharacterState(0) {Available=true};pilot.Gear.ReadSave(initial);world.Roster.AddInactive(pilot);world.Roster.SetActive(new[]{0});
            // The record's derived fields as 801d6150 leaves them (the merchant's opening recalculates nothing).
            catalog.Recalculate(pilot);
            var shop=new GearShopState(catalog,merchant);if(!shop.Request(world,new PresentationReceipt(900,0,1),2))throw new Exception("The Gear merchant rejected its available canonical pilot.");
            pilot.Gear.Hp=test.GetProperty("hp").GetInt64();pilot.Gear.Fuel=test.GetProperty("fuel").GetInt64();
            // Played as on the console: Up to Tune-up, Confirm (the cursor starts on Fuel), Confirm; Yes (Left, Confirm); "Buy as
            // much as possible?" answered Yes for a partial service, No otherwise.
            shop.Move(3);shop.OpenOptions(4);if(!shop.OpenFuel())throw new Exception("Fuel did not open.");
            if(shop.Question is {Cursor:true}){shop.QuestionPress(2);shop.QuestionPress(4);}else shop.QuestionPress(4);
            if(shop.Question!=null){if(test.GetProperty("partial").GetBoolean())shop.QuestionPress(2);shop.QuestionPress(4);}
            if(world.Gold!=test.GetProperty("expected_gold").GetUInt32() || pilot.Gear.Hp!=test.GetProperty("expected_hp").GetInt64() || pilot.Gear.Fuel!=test.GetProperty("expected_fuel").GetInt64())throw new Exception($"Original Gear service diverged: gold {world.Gold} hp {pilot.Gear.Hp} fuel {pilot.Gear.Fuel}: "+test.GetRawText());
            cases++;assertions+=3;
        }
        {
            var world=new XenoWorld {Gold=10000,PartyFrameMask=0xffff};var pilot=new CharacterState(0) {Available=true};pilot.Gear.ReadSave(initial);world.Roster.AddInactive(pilot);world.Roster.SetActive(new[]{0});
            world.Inventory.Categories=[new ItemStack[150],new ItemStack[100],new ItemStack[200],new ItemStack[100],new ItemStack[150]];
            var unassigned=new CharacterState(2) {Available=true};unassigned.Gear.Id=255;world.Roster.AddInactive(unassigned);
            var shop=new GearShopState(catalog,merchant);shop.Request(world,new PresentationReceipt(901,0,1),2);
            if(shop.SelectPilot(2) || shop.Pilot!=pilot)throw new Exception("The original unassigned Gear sentinel became a selectable workshop pilot.");
            // The list behind an option, played with the pad: entry (Up from Buy for Tune-up, Down for Sell), Confirm, the option,
            // Confirm, Down to the part's row, Right on Buy, Confirm, Yes.
            bool Get(GearPartKind kind,int item)
            {
                int entry=kind<=GearPartKind.Engine?3:2,option=kind<=GearPartKind.Engine?(int)kind:(int)kind-3;
                if(entry==3)shop.Move(3);shop.OpenOptions(MenuOptionCount(entry));while(shop.Option!=option)shop.Move(3);
                if(!shop.OpenList())throw new Exception("The Gear list did not open.");
                int index=Array.IndexOf(shop.List!.Items,item);for(int i=0;i<index;i++)shop.ListPress(1);
                if(kind>GearPartKind.Engine)shop.ListPress(0);
                shop.ListPress(4);bool asked=shop.Question!=null;
                if(asked){if(!shop.Question!.Cursor)shop.ListPress(4);shop.ListPress(2);shop.ListPress(4);}else shop.ListPress(5);
                shop.Move(5);if(entry==3)shop.Move(1);return asked;
            }
            int frame=-1,accessory=-1,foreign=-1;for(int row=0;row<merchant.Stock.Length;row++)
            {
                var item=merchant.Stock[row];if(item.Kind==GearPartKind.Frame){if(shop.Admits(item.Kind,item.Item,pilot.Gear.Id) && frame<0)frame=row;else if(!shop.Admits(item.Kind,item.Item,pilot.Gear.Id))foreign=row;}
                if(item.Kind==GearPartKind.Accessory)accessory=row;
            }
            if(frame<0 || accessory<0 || foreign<0)throw new Exception("Original Balthasar stock lost its categories or Gear compatibility.");
            var stock=merchant.Stock[frame];long cost=shop.Price(stock.Kind,stock.Item)-shop.TradeIn(stock.Kind);var gear=pilot.Gear;uint before=world.Gold;
            if(!Get(stock.Kind,stock.Item) || world.Gold!=before-cost || gear.FrameId!=stock.Item || !ReferenceEquals(pilot.Gear,gear))throw new Exception("Frame upgrade did not trade in the actual equipped frame.");
            before=world.Gold;if(Get(GearPartKind.Frame,merchant.Stock[foreign].Item) || world.Gold!=before || gear.FrameId!=stock.Item)throw new Exception("An incompatible frame changed the pilot or gold.");
            var part=merchant.Stock[accessory];if(!Get(part.Kind,part.Item) || world.Inventory.Quantity(1024+part.Item)!=1)throw new Exception("Gear accessory did not enter its canonical inventory bank.");
            int slot=0;while(world.Inventory.Categories[4][slot].Item!=part.Item)slot++;
            before=world.Gold;shop.Move(1);shop.OpenOptions(2);shop.OpenSale();shop.SalePress(0);shop.SalePress(4);shop.SalePress(2);shop.SalePress(4);
            if(shop.Sale!=null || world.Gold!=before+(shop.Price(part.Kind,part.Item)>>1) || world.Inventory.Categories[4][slot].Item!=0)throw new Exception("Gear accessory sale retained a shadow inventory stack.");
            shop.Move(5);shop.Move(3);
            world.Gold=0;int engine=-1;for(int row=0;row<merchant.Stock.Length;row++)if(merchant.Stock[row].Kind==GearPartKind.Engine)engine=row;
            int old=gear.EngineId;if(Get(GearPartKind.Engine,merchant.Stock[engine].Item) || gear.EngineId!=old || world.Gold!=0)throw new Exception("An unaffordable engine changed the authoritative Gear.");
            Console.WriteLine("XENO_GEAR_SHOP_CONTRACT_PASS trade_in=1 compatibility=1 inventory_bank=4 sale=1 unaffordable_atomic=1 original_service_cases=8");
        }
        foreach(var test in fixture.RootElement.GetProperty("prices").EnumerateArray())
        {
            int gear=test.GetProperty("gear").GetInt32();var world=new XenoWorld {PartyFrameMask=0xffff};var pilot=new CharacterState(gear==0?0:3) {Available=true};
            pilot.Gear.Id=gear;world.Roster.AddInactive(pilot);var shop=new GearShopState(catalog,merchant);shop.Request(world,new PresentationReceipt(902,0,1),2);
            var kind=(GearPartKind)test.GetProperty("kind").GetInt32();int item=test.GetProperty("item").GetInt32();long price=test.GetProperty("price").GetInt64();
            if(shop.Price(kind,item)!=price || kind<=GearPartKind.Engine && shop.Price(kind,item)-shop.TradeIn(kind)!=price-test.GetProperty("trade_in").GetInt64())throw new Exception("Gear price or trade-in differs from the original row presenter: "+test.GetRawText());
            cases++;assertions++;
        }
        if(allocated!=0)throw new Exception("Gear recalculation allocated "+allocated+" runtime bytes.");
        Console.WriteLine($"XENO_GEAR_EQUIPMENT_SOURCE_PASS cases={cases} assertions={assertions} runtime_bytes={allocated} canonical_active_inactive=1 save_roundtrip=1");
    }
}
