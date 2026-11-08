using System;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno.Tests.Domain;

internal static class ShopSourceContracts
{
    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));var catalog=new ShopCatalog(fixture.RootElement.GetProperty("catalog"));
        var pageProperty=typeof(ShopState).GetProperty(nameof(ShopState.Page))!;
        var countProperty=typeof(ShopState).GetProperty(nameof(ShopState.SaleCount))!;
        int cases=0,assertions=0;long bytes=0;
        foreach(var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name=test.GetProperty("name").GetString()!;var input=test.GetProperty("world");var authored=input.GetProperty("shop");
            var world=new XenoWorld {Gold=input.TryGetProperty("gold",out var gold)?gold.GetUInt32():0};
            world.Inventory.Categories=[new ItemStack[150],new ItemStack[100],new ItemStack[200],new ItemStack[100],new ItemStack[150]];
            bool inventoryRejected=false;
            if(input.TryGetProperty("inventory_slots",out var inventorySlots))foreach(var category in inventorySlots.EnumerateObject())
            {
                int bank=int.Parse(category.Name);world.Inventory.Categories[bank]=new ItemStack[category.Value.GetArrayLength()];int row=0;
                foreach(var value in category.Value.EnumerateArray())
                {
                    int item=value.GetInt32();
                    if(item!=-1)try {world.Inventory.SetSlot(bank,row,item);world.Inventory.SetQuantity(item,input.GetProperty("inventory").TryGetProperty(item.ToString(),out var quantity)?quantity.GetInt32():0);}catch(ArgumentException) {inventoryRejected=true;}
                    row++;
                }
            }
            if(inventoryRejected)
            {
                bool unavailable=false;foreach(var expectation in test.GetProperty("expected").EnumerateArray())if(expectation.GetProperty("path").GetArrayLength()==2 && expectation.GetProperty("path")[0].GetString()=="shop" && expectation.GetProperty("path")[1].GetString()=="result" && (expectation.GetProperty("value").GetString() is "unavailable" or "unsellable"))unavailable=true;
                if(!unavailable)throw new Exception("Unexpected invalid original inventory declaration: "+name);cases++;continue;
            }
            uint mask=input.TryGetProperty("party_frame_mask",out var frameMask)?frameMask.GetUInt32():0x7ff;
            for(int id=0;id<11;id++)
            {
                var actor=new CharacterState(id) {Available=true};
                if(input.TryGetProperty("available_party",out var available)) {actor.Available=false;foreach(var member in available.EnumerateArray())if(member.GetInt32()==id)actor.Available=true;}
                if(input.TryGetProperty("actors",out var actors) && actors.TryGetProperty(id.ToString(),out var record))foreach(var stat in record.EnumerateObject())
                {
                    if(stat.Name=="hp")actor.Hp=stat.Value.GetInt64();else if(stat.Name=="weapon_id")actor.WeaponId=stat.Value.GetInt32();
                    else if(stat.Name.StartsWith("accessory_",StringComparison.Ordinal))actor.Accessories[int.Parse(stat.Name[10..])]=stat.Value.GetInt32();
                    else throw new Exception("Unknown source merchant character input: "+stat.Name);
                }
                world.Roster.AddInactive(actor);
            }
            world.Roster.SetActive(new[]{0});var shop=new ShopState(catalog);var receipt=new PresentationReceipt(7200,cases,1);
            bool rejected=test.TryGetProperty("rejected",out var rejection) && rejection.GetBoolean();ShopResult? inputFailure=null;
            if(authored.GetProperty("merchant").GetInt32()!=1)
            {
                using var invalid=JsonDocument.Parse("""{"schema":1,"merchant":2,"stock":[],"sales":[]}""");bool invalidRejected=false;
                try {_=new ShopCatalog(invalid.RootElement);}catch(ArgumentException) {invalidRejected=true;}
                if(!rejected || !invalidRejected)throw new Exception("Unverified merchant admission differs: "+name);cases++;continue;
            }
            bool open=authored.GetProperty("open").GetBoolean();if(open && !shop.Request(world,receipt))throw new Exception("Cannot enter native merchant fixture.");
            string sourcePage=authored.GetProperty("page").GetString()!;ShopPage page=sourcePage switch {"main"=>ShopPage.Main,"buy"=>ShopPage.Buy,"sell"=>ShopPage.Categories,"sell_items"=>ShopPage.Sell,"sell_equipped"=>ShopPage.Equipped,"buy_confirm"=>ShopPage.BuyConfirm,"buy_cancel"=>ShopPage.BuyCancel,"sell_confirm"=>ShopPage.SellConfirm,"sell_cancel"=>ShopPage.SellCancel,_=>throw new Exception("Unknown merchant source page.")};
            if(open)
            {
                if(page==ShopPage.Sell || page is ShopPage.SellConfirm or ShopPage.SellCancel)shop.SelectSaleCategory(authored.GetProperty("active_sale_bank").GetInt32());
                if(page==ShopPage.Equipped)shop.SelectEquipment(mask);
                pageProperty.SetValue(shop,page);
            }
            shop.Selection=authored.GetProperty("selection").GetInt32();shop.Category=authored.GetProperty("sell_category").GetInt32();shop.Cursor=authored.GetProperty("cursor").GetInt32();shop.Scroll=authored.GetProperty("scroll").GetInt32();shop.Confirmation=authored.GetProperty("confirmation").GetBoolean();
            int basketRow=0;foreach(var quantity in authored.GetProperty("basket").EnumerateArray())shop.Basket[basketRow++]=quantity.GetInt32();
            for(int row=0;row<shop.SaleCount;row++)shop.SaleQuantities[row]=authored.GetProperty("sell_basket")[shop.SaleSlots[row]].GetInt32();
            bool invalidInput=false;
            if(authored.GetProperty("busy").GetBoolean() || authored.GetProperty("close_requested").GetBoolean())
            {
                // The synchronous owner replaces the old mutable busy/closing flags.
                // An outstanding invocation must reject another request without state copies.
                if(!rejected || shop.Request(world,receipt with {Sequence=2}))throw new Exception("A second merchant invocation stole its owner.");invalidInput=true;
            }
            int steps=1+(test.TryGetProperty("dispatches",out var dispatches)?dispatches.GetArrayLength():0);
            for(int step=0;step<steps && !invalidInput;step++)
            {
                var action=step==0?test:dispatches[step-1];string kind=action.GetProperty("action").GetString()!;action.TryGetProperty("facts",out var facts);
                try
                {
                    if(kind=="field.test") { }
                    else if(kind is "shop.purchase" or "shop.sale" or "shop.sale_weapons" or "shop.sale_accessories" or "shop.sale_equipped")
                    {
                        if(!shop.IsOpen)throw new InvalidOperationException("The merchant has no invocation.");
                        var quantities=facts.GetProperty("quantities");
                        if(kind=="shop.purchase")
                        {
                            if(quantities.GetArrayLength()!=shop.Basket.Length)throw new ArgumentException("Wrong basket size.");
                            for(int row=0;row<shop.Basket.Length;row++) {if(!quantities[row].TryGetInt32(out int quantity))throw new ArgumentException("Invalid quantity.");shop.Basket[row]=quantity;}
                            long before=GC.GetAllocatedBytesForCurrentThread();shop.Purchase();bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                        }
                        else if(kind=="shop.sale_equipped")
                        {
                            int id=facts.GetProperty("owner").GetInt32();shop.SelectEquipment(mask);int choice=-1;for(int row=0;row<shop.EquippedCount;row++)if(shop.EquippedChoices[row]!.Id==id)choice=row;
                            if(choice<0) {inputFailure=ShopResult.Unavailable;break;}shop.SelectEquipmentOwner(choice);
                            if(quantities.GetArrayLength()!=8)throw new ArgumentException("Wrong compact accessory basket size.");
                            for(int row=0;row<8;row++) {if(!quantities[row].TryGetInt32(out int quantity))throw new ArgumentException("Invalid accessory quantity.");shop.SaleQuantities[row]=quantity;}
                            long before=GC.GetAllocatedBytesForCurrentThread();shop.Sell();bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                        }
                        else
                        {
                            int category=kind=="shop.sale_weapons"?1:kind=="shop.sale_accessories"?2:0;shop.SelectSaleCategory(category);
                            var bank=world.Inventory.Categories[category];if(quantities.GetArrayLength()!=bank.Length)throw new ArgumentException("Wrong sale basket size.");
                            // Transaction probes include intentionally invalid selected rows. They
                            // exercise Sell's validation on actual slot references, without a draft.
                            countProperty.SetValue(shop,bank.Length);
                            for(int row=0;row<bank.Length;row++) {if(!quantities[row].TryGetInt32(out int quantity))throw new ArgumentException("Invalid sale quantity.");shop.SaleSlots[row]=row;shop.SaleItems[row]=bank[row].Item==0?-1:(category*256+bank[row].Item);shop.SaleQuantities[row]=quantity;}
                            long before=GC.GetAllocatedBytesForCurrentThread();shop.Sell();bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                        }
                    }
                    else if(kind is "shop.sell_items" or "shop.sell_weapons" or "shop.sell_accessories")
                    {
                        int category=kind=="shop.sell_items"?0:kind=="shop.sell_weapons"?1:2;
                        if(!shop.IsOpen)throw new InvalidOperationException("No merchant invocation.");long before=GC.GetAllocatedBytesForCurrentThread();shop.SelectSaleCategory(category);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                    }
                    else if(kind is "shop.buy_decide" or "shop.sell_decide")
                    {
                        var confirm=facts.GetProperty("confirm");if(confirm.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new ArgumentException("Invalid confirmation.");
                        shop.Confirmation=confirm.GetBoolean();long before=GC.GetAllocatedBytesForCurrentThread();shop.Press(4,mask);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                    }
                    else
                    {
                        var button=facts.GetProperty("button");if(button.ValueKind!=JsonValueKind.Number || !button.TryGetInt32(out int selected))throw new ArgumentException("Invalid original button.");
                        long before=GC.GetAllocatedBytesForCurrentThread();shop.Press(selected,mask);bytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                    }
                }
                catch(Exception error)when(error is ArgumentException or InvalidOperationException or KeyNotFoundException)
                {
                    if(!rejected)throw new Exception("Native merchant input failed: "+name,error);invalidInput=true;
                }
            }
            if(rejected)
            {
                if(world.Gold!=(input.TryGetProperty("gold",out var originalGold)?originalGold.GetUInt32():0))throw new Exception("Rejected merchant input changed gold: "+name);
                if(input.TryGetProperty("inventory",out var originalInventory))foreach(var item in originalInventory.EnumerateObject())if(world.Inventory.Quantity(int.Parse(item.Name))!=item.Value.GetInt32())throw new Exception("Rejected merchant input changed stock: "+name);
                cases++;continue;
            }
            foreach(var expectation in test.GetProperty("expected").EnumerateArray())
            {
                var path=expectation.GetProperty("path");var expected=expectation.GetProperty("value");string root=path[0].GetString()!;long actual;
                if(root=="inventory")
                {
                    if(path.GetArrayLength()>1) {if(world.Inventory.Quantity(int.Parse(path[1].GetString()!))!=expected.GetInt32())throw new Exception("Source inventory quantity differs: "+name);}
                    else
                    {
                        foreach(var item in expected.EnumerateObject())if(world.Inventory.Quantity(int.Parse(item.Name))!=item.Value.GetInt32())throw new Exception("Source inventory bank differs: "+name);
                        for(int category=0;category<world.Inventory.Categories.Length;category++)foreach(var item in world.Inventory.Categories[category])if(item.Quantity>0 && (!expected.TryGetProperty((category*256+item.Item).ToString(),out var quantity) || quantity.GetInt32()!=item.Quantity))throw new Exception("Native merchant created an unexpected item: "+name);
                    }
                    assertions++;continue;
                }
                if(root=="inventory_slots")
                {
                    if(path.GetArrayLength()==1)foreach(var bank in expected.EnumerateObject()) {int row=0;foreach(var item in bank.Value.EnumerateArray())if(world.Inventory.Slot(int.Parse(bank.Name),row++)!=item.GetInt32())throw new Exception("Source ordered inventory differs: "+name);}
                    else {int row=0;foreach(var item in expected.EnumerateArray())if(world.Inventory.Slot(int.Parse(path[1].GetString()!),row++)!=item.GetInt32())throw new Exception("Source ordered inventory differs: "+name);}
                    assertions++;continue;
                }
                if(root=="actors")
                {
                    foreach(var entry in expected.EnumerateObject())
                    {
                        JsonElement record=path.GetArrayLength()==1?entry.Value:expected;int id=int.Parse(path.GetArrayLength()==1?entry.Name:path[1].GetString()!);var actor=world.Roster.Get(id);
                        foreach(var stat in record.EnumerateObject()) {long value=stat.Name=="hp"?actor.Hp:stat.Name=="weapon_id"?actor.WeaponId:actor.Accessories[int.Parse(stat.Name[10..])];if(value!=stat.Value.GetInt64())throw new Exception("Source canonical equipment differs: "+name);}
                        if(path.GetArrayLength()>1)break;
                    }
                    assertions++;continue;
                }
                if(root=="gold")actual=world.Gold;
                else if(root=="shop")
                {
                    string field=path[1].GetString()!;
                    if(field=="page")
                    {
                        string value=shop.Page switch {ShopPage.Main=>"main",ShopPage.Buy=>"buy",ShopPage.Categories=>"sell",ShopPage.Sell=>"sell_items",ShopPage.Equipped=>"sell_equipped",ShopPage.BuyConfirm=>"buy_confirm",ShopPage.BuyCancel=>"buy_cancel",ShopPage.SellConfirm=>"sell_confirm",ShopPage.SellCancel=>"sell_cancel",ShopPage.Closed=>"main",_=>throw new Exception("Unknown native merchant page.")};
                        if(value!=expected.GetString())throw new Exception($"{name}: expected page {expected}, actual {value}.");assertions++;continue;
                    }
                    if(field=="result")
                    {
                        string value=(inputFailure??shop.Result) switch {ShopResult.None=>"",ShopResult.Ok=>"ok",ShopResult.NoSelection=>"no_selection",ShopResult.Unavailable=>"unavailable",ShopResult.InsufficientGold=>"insufficient_gold",ShopResult.StackFull=>"stack_full",ShopResult.InventoryFull=>"inventory_full",ShopResult.Unsellable=>"unsellable",_=>throw new Exception("Unknown native merchant result.")};
                        if(value!=expected.GetString())throw new Exception($"{name}: expected result {expected}, actual {value}.");assertions++;continue;
                    }
                    if(field=="basket") {int row=0;foreach(var quantity in expected.EnumerateArray())if(shop.Basket[row++]!=quantity.GetInt32())throw new Exception("Source purchase basket differs: "+name);assertions++;continue;}
                    if(field=="buy_available") {int row=0;foreach(var flag in expected.EnumerateArray())if((shop.CanBuy(row++)?128:0)!=flag.GetInt32())throw new Exception("Source purchase availability differs: "+name);assertions++;continue;}
                    if(field=="equipped_members") {int row=0;foreach(var member in expected.EnumerateArray())if(shop.EquippedChoices[row++]?.Id!=member.GetInt32())throw new Exception("Source available equipment owners differ: "+name);if(row!=shop.EquippedCount)throw new Exception("Unexpected equipment owner.");assertions++;continue;}
                    if(field=="sell_basket") {int index=0;foreach(var quantity in expected.EnumerateArray()) {int value=0;for(int row=0;row<shop.SaleCount;row++)if(shop.SaleSlots[row]==index)value=shop.SaleQuantities[row];if(value!=quantity.GetInt32())throw new Exception("Source sale quantities differ: "+name);index++;}assertions++;continue;}
                    if(field is "sell_entries" or "sell_view")
                    {
                        int visibleCount=field=="sell_view"?Math.Min(8,Math.Max(0,shop.SaleCount-shop.Scroll)):shop.SaleCount;
                        if(expected.GetArrayLength()!=visibleCount)throw new Exception($"{name}: expected {expected.GetArrayLength()} sale rows, actual {visibleCount}.");int row=field=="sell_view"?shop.Scroll:0;
                        foreach(var entry in expected.EnumerateArray())
                        {
                            foreach(var property in entry.EnumerateObject())
                            {
                                long value=property.Name switch {"slot"=>shop.SellingEquipped?row:shop.SaleSlots[row],"item"=>shop.SaleItems[row],"count"=>shop.SellingEquipped?1:world.Inventory.Quantity(shop.SaleItems[row]),"price"=>catalog.Sale(shop.SaleItems[row]).Price,"pending"=>shop.SaleQuantities[row],"remaining"=>shop.SaleRemaining(row),_=>throw new Exception("Unknown source sale row member.")};
                                if(value!=property.Value.GetInt64())throw new Exception($"{name}: sale row {row} {property.Name} expected {property.Value}, actual {value}.");
                            }
                            row++;
                        }
                        assertions++;continue;
                    }
                    actual=field switch
                    {
                        "open"=>shop.IsOpen?1:0,"close_requested"=>shop.Page==ShopPage.Closed?1:0,"selection"=>shop.Selection,"sell_category"=>shop.Category,"cursor"=>shop.Cursor,"scroll"=>shop.Scroll,"confirmation"=>shop.Confirmation?1:0,
                        "basket_cost" or "availability_cost"=>shop.PurchaseTotal,"sell_cost"=>shop.SaleTotal,"remaining_gold"=>unchecked(world.Gold-shop.PurchaseTotal),"availability_gold" or "money_owned"=>world.Gold,
                        "money_transaction"=>shop.Page is ShopPage.Buy or ShopPage.BuyConfirm or ShopPage.BuyCancel?shop.PurchaseTotal:shop.SaleTotal,"money_result"=>shop.MoneyResult,
                        "sell_count"=>shop.SaleCount,"active_sale_bank"=>shop.SaleCategory,"equipped_mode"=>shop.SellingEquipped?1:0,"equipped_owner"=>shop.EquipmentOwner?.Id??-1,
                        "details_cursor"=>shop.Cursor,"detail_item"=>(uint)shop.Cursor<catalog.Stock.Length?catalog.Stock[shop.Cursor].Item:0,"stored_count"=>shop.Owned(shop.Cursor),
                        _=>throw new Exception("Unknown native merchant assertion: "+field)
                    };
                }
                else throw new Exception("Unbound native merchant assertion: "+path);
                long required=expected.ValueKind==JsonValueKind.True?1:expected.ValueKind==JsonValueKind.False?0:expected.GetInt64();
                if(actual!=required)throw new Exception($"{name} {path}: expected {expected}, actual {actual}.");assertions++;
            }
            cases++;
        }
        if(bytes!=0)throw new Exception("Native source merchant operations allocated "+bytes+" bytes.");
        Console.WriteLine($"XENO_NATIVE_SHOP_SOURCE_PASS cases={cases} assertions={assertions} canonical_inventory=1 canonical_equipment=1 runtime_bytes={bytes}");
    }
}
