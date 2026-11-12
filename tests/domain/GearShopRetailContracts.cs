using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Flow;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// The Gear merchant against the retail program (tests/validate_gear_shop_retail.py runs program 16/8 under unicorn): every
/// Gear merchant's stock per kind (801c6e74) must be the disc catalogue's (<see cref="DiscMenuCatalogs.GearMerchants"/>), and
/// <see cref="GearShopState.Buy"/> / <see cref="GearShopState.Sell"/> applied to the rows and counts retail committed
/// (801d44fc) or sold (801d1f20) must reach retail's gold, Gear part ids and banks 3 / 4.
/// Arguments: --gear-shop-retail-cases=FILE --disc-image=&lt;disc1.bin&gt;.
/// </summary>
internal static class GearShopRetailContracts
{
    private static readonly int[] BankSizes = [150, 100, 200, 100, 150];

    public static void Run(string file, string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var catalogs = DiscMenuCatalogs.For(disc);
        using var cases = JsonDocument.Parse(File.ReadAllBytes(file));
        int rows = 0;
        foreach (var merchant in cases.RootElement.GetProperty("merchants").EnumerateArray())
        {
            int id = merchant.GetProperty("merchant").GetInt32();
            var catalog = catalogs.GearMerchants.ToArray().FirstOrDefault(m => m.Merchant == id);
            if (catalog == null)
            {
                if (catalogs.GearMerchantErrors[id] == null) throw new Exception($"Gear merchant {id} has neither a catalogue nor a refusal.");
                continue;
            }
            int kind = 0;
            foreach (var list in merchant.GetProperty("lists").EnumerateArray())
            {
                var retail = list.EnumerateArray().Select(i => i.GetInt32()).ToArray();
                var typed = catalog.Stock.ToArray().Where(s => (int)s.Kind == kind).Select(s => s.Item).ToArray();
                if (!retail.SequenceEqual(typed)) throw new Exception($"Gear merchant {id} kind {kind}: retail [{string.Join(",", retail)}], disc catalogue [{string.Join(",", typed)}].");
                rows += retail.Length; kind++;
            }
        }
        int sessions = 0, bought = 0, sold = 0;
        foreach (var session in cases.RootElement.GetProperty("sessions").EnumerateArray())
        {
            var before = session.GetProperty("before"); int merchant = session.GetProperty("merchant").GetInt32();
            var world = new XenoWorld { Gold = before.GetProperty("gold").GetUInt32() };
            world.Inventory.Categories = BankSizes.Select(size => new ItemStack[size]).ToArray();
            Load(world, before.GetProperty("banks"));
            var pilot = new CharacterState(session.GetProperty("character").GetInt32()) { Available = true };
            world.Roster.AddInactive(pilot); world.AssignGear(pilot, session.GetProperty("gear").GetInt32());
            pilot.Gear.FrameId = before.GetProperty("frame").GetInt32(); pilot.Gear.EngineId = before.GetProperty("engine").GetInt32(); pilot.Gear.ArmourId = before.GetProperty("armour").GetInt32();
            var shop = new GearShopState(catalogs.GearEquipment, catalogs.GearMerchants);
            if (!shop.Request(world, new PresentationReceipt(-1, 0, sessions + 1), merchant) || shop.Pilot != pilot) throw new Exception($"Session {sessions}: Gear merchant {merchant} did not open on the pilot.");
            string Where() => $"Session {sessions} (merchant {merchant}, Gear {session.GetProperty("gear").GetInt32()}, {session.GetProperty("plan").GetString()}, inputs {string.Join(",", session.GetProperty("inputs").EnumerateArray().Select(i => i.GetInt32()))})";
            foreach (var commit in session.GetProperty("commits").EnumerateArray())
                foreach (var row in commit.GetProperty("rows").EnumerateArray())
                {
                    var kind = (GearPartKind)row[0].GetInt32(); int item = row[1].GetInt32(), count = row[2].GetInt32();
                    int index = Array.FindIndex(shop.Merchant.Stock.ToArray(), s => s.Kind == kind && s.Item == item);
                    if (index < 0) throw new Exception($"{Where()}: retail bought {kind} {item}, which the catalogue does not stock.");
                    for (int unit = 0; unit < count; unit++)
                    {
                        var result = shop.Buy(index);
                        if (result != GearShopResult.Ok) throw new Exception($"{Where()}: retail bought {kind} {item} x{count} (gold left {commit.GetProperty("gold").GetUInt32()}); the typed owner refused unit {unit}: {result}.");
                        bought++;
                    }
                }
            var after = session.GetProperty("after");
            if (session.GetProperty("plan").GetString() == "sell")
            {
                int bank = 0;
                foreach (var (afterBank, beforeBank) in after.GetProperty("banks").EnumerateArray().Zip(before.GetProperty("banks").EnumerateArray()))
                {
                    var kind = bank == 0 ? GearPartKind.Weapon : GearPartKind.Accessory; int slot = 0;
                    foreach (var (a, b) in afterBank.EnumerateArray().Zip(beforeBank.EnumerateArray()))
                    {
                        int units = b[1].GetInt32() - (a[0].GetInt32() == 0 ? 0 : a[1].GetInt32());
                        for (int unit = 0; unit < units; unit++)
                        {
                            var result = shop.Sell(kind, slot);
                            if (result != GearShopResult.Ok) throw new Exception($"{Where()}: retail sold {units} of {kind} slot {slot}; the typed owner refused: {result}.");
                            sold++;
                        }
                        slot++;
                    }
                    bank++;
                }
            }
            if (world.Gold != after.GetProperty("gold").GetUInt32()) throw new Exception($"{Where()}: gold retail {after.GetProperty("gold").GetUInt32()}, typed {world.Gold}.");
            var gear = pilot.Gear;
            if (gear.FrameId != after.GetProperty("frame").GetInt32() || gear.EngineId != after.GetProperty("engine").GetInt32() || gear.ArmourId != after.GetProperty("armour").GetInt32())
                throw new Exception($"{Where()}: parts retail frame {after.GetProperty("frame")} engine {after.GetProperty("engine")} armour {after.GetProperty("armour")}, typed {gear.FrameId} {gear.EngineId} {gear.ArmourId}.");
            int category = 3;
            foreach (var bank in after.GetProperty("banks").EnumerateArray())
            {
                int slot = 0;
                foreach (var pair in bank.EnumerateArray())
                {
                    int item = pair[0].GetInt32(), quantity = pair[1].GetInt32(); var typed = world.Inventory.Categories[category][slot];
                    bool retailEmpty = item == 0 || quantity == 0, typedEmpty = typed.Item == 0 || typed.Quantity == 0;
                    if (retailEmpty != typedEmpty || !retailEmpty && (item != typed.Item || quantity != typed.Quantity)) throw new Exception($"{Where()}: bank {category} slot {slot} retail {item}x{quantity}, typed {typed.Item}x{typed.Quantity}.");
                    slot++;
                }
                category++;
            }
            sessions++;
        }
        Console.WriteLine($"XENO_NATIVE_GEAR_SHOP_RETAIL_PASS merchants={cases.RootElement.GetProperty("merchants").GetArrayLength()} stock_rows={rows} sessions={sessions} units_bought={bought} units_sold={sold}");
    }

    private static void Load(XenoWorld world, JsonElement banks)
    {
        int category = 3;
        foreach (var bank in banks.EnumerateArray())
        {
            int slot = 0;
            foreach (var pair in bank.EnumerateArray()) { int item = pair[0].GetInt32(), quantity = pair[1].GetInt32(); world.Inventory.Categories[category][slot++] = item != 0 && quantity != 0 ? new() { Item = item, Quantity = quantity } : default; }
            category++;
        }
    }
}
