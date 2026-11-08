using System;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno.Tests.Domain;

internal static class InventoryContracts
{
    public static void Run(JsonElement importedProgram)
    {
        var bindings = new XenoFieldBindings<int>(importedProgram);
        var world = new XenoWorld(); var bank = new ItemStack[2]; bank[0] = new() { Item = 17, Quantity = 0 };
        world.Inventory.Categories = [bank, [], [], [], []]; bindings.Field.Entities[29].ItemQuery = 17;
        Action<XenoWorld>[] operations;
        using (var source = JsonDocument.Parse("""
            [{"op":"array_find","path":["entities","29","inventory_slot"],"value_path":["inventory_slots","0"],"needle_path":["entities","29","item_query"]},
             {"op":"array_find","path":["entities","29","inventory_free"],"value_path":["inventory_slots","0"],"value":-1},
             {"op":"copy","path":["entities","29","item_count"],"value_path":["inventory"],"index_path":["entities","29","item_query"],"default":0},
             {"op":"math","path":["entities","29","item_count"],"operator":"add","value":1,"bits":8,"signed":false},
             {"op":"copy","path":["inventory"],"target_index_path":["entities","29","item_query"],"value_path":["entities","29","item_count"]},
             {"op":"add","path":["inventory","17"],"value":1},
             {"op":"set","path":["inventory","17"],"value":0},
             {"op":"array_set","path":["inventory_slots","0"],"index_path":["entities","29","inventory_slot"],"value":-1},
             {"op":"array_set","path":["inventory_slots","0"],"index_path":["entities","29","inventory_slot"],"value_path":["entities","29","item_query"]}]
            """))
        {
            operations = new Action<XenoWorld>[source.RootElement.GetArrayLength()]; int index = 0;
            foreach (var operation in source.RootElement.EnumerateArray()) operations[index++] = bindings.BindEffect(operation);
        }
        bindings.Seal(); operations[0](world); operations[1](world);
        if (bindings.Field.Entities[29].InventorySlot != 0 || bindings.Field.Entities[29].InventoryFree != 1) throw new Exception("A zero-quantity original item no longer occupies its ordered slot.");
        operations[2](world); operations[3](world); operations[4](world); operations[5](world);
        if (bank[0].Quantity != 2 || world.Inventory.Quantity(17) != 2 || !ReferenceEquals(bank, world.Inventory.Categories[0])) throw new Exception("Dynamic and literal quantity addresses did not use the same actual inventory slot.");
        operations[6](world); operations[7](world);
        if (bank[0].Item != 0 || world.Inventory.Slot(0, 0) != -1 || world.Inventory.Quantity(17) != 0) throw new Exception("Original removal did not clear the actual exhausted item stack.");
        using (var currency = JsonDocument.Parse("""[{"op":"math","path":["gold"],"operator":"add","value":5,"maximum":9999999,"bits":32,"signed":true},{"op":"math","path":["gold"],"operator":"sub","value":5,"minimum":0,"bits":32,"signed":true}]"""))
        {
            world.Gold = 9999998; bindings.BindEffect(currency.RootElement[0])(world); if (world.Gold != 9999999) throw new Exception("The original currency cap was not committed directly.");
            world.Gold = 3; bindings.BindEffect(currency.RootElement[1])(world); if (world.Gold != 0) throw new Exception("An original currency deduction exposed a negative canonical balance.");
        }
        long bytes = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 10000; iteration++)
            {
                operations[8](world); operations[2](world); operations[3](world); operations[4](world); operations[6](world); operations[7](world);
            }
            bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        }
        if (bytes != 0 || !ReferenceEquals(bank, world.Inventory.Categories[0])) throw new Exception("Inventory bindings allocate or replace the canonical bank.");
        Console.WriteLine($"XENO_TYPED_INVENTORY_PASS runtime_bytes={bytes} one_quantity_owner=1 literal_and_indexed=1 original_slots=1 exhausted_removal=1 zero_quantity_occupied=1 atomic_currency_bounds=1 released_json=1");
    }
}
