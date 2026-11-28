// SPDX-License-Identifier: AGPL-3.0-only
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
/// the pad codes retail consumed in each session, played through the one state's list or sale (<see cref="GearShopState.ListPress"/>,
/// <see cref="GearShopState.SalePress"/>, their questions, 801d44fc / 801d1f20), must reach retail's gold, Gear part ids and banks 3 / 4.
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
        int sessions = 0, bought = 0, sold = 0, unlisted = 0;
        foreach (var session in cases.RootElement.GetProperty("sessions").EnumerateArray())
        {
            var before = session.GetProperty("before"); int merchant = session.GetProperty("merchant").GetInt32();
            var world = new XenoWorld { Gold = before.GetProperty("gold").GetUInt32(), PartyFrameMask = 0xffff };
            world.Inventory.Categories = BankSizes.Select(size => new ItemStack[size]).ToArray();
            Load(world, before.GetProperty("banks"));
            int character = session.GetProperty("character").GetInt32();
            var pilot = new CharacterState(character) { Available = true };
            world.Roster.AddInactive(pilot); world.AssignGear(pilot, session.GetProperty("gear").GetInt32());
            pilot.Gear.FrameId = before.GetProperty("frame").GetInt32(); pilot.Gear.EngineId = before.GetProperty("engine").GetInt32(); pilot.Gear.ArmourId = before.GetProperty("armour").GetInt32();
            // 801c5b64 lists only the characters of mask 77fh: the oracle called the list routines directly for character 7,
            // whom no retail Gear merchant lists.
            if ((0x77f & 1 << character) == 0) { unlisted++; continue; }
            var shop = new GearShopState(catalogs.GearEquipment, catalogs.GearMerchants);
            if (!shop.Request(world, new PresentationReceipt(-1, 0, sessions + 1), merchant) || shop.Pilot != pilot) throw new Exception($"Session {sessions}: Gear merchant {merchant} did not open on the pilot.");
            string plan = session.GetProperty("plan").GetString()!; int select = session.GetProperty("select").GetInt32();
            string Where() => $"Session {sessions} (merchant {merchant}, Gear {session.GetProperty("gear").GetInt32()}, {plan} {select}, inputs {string.Join(",", session.GetProperty("inputs").EnumerateArray().Select(i => i.GetInt32()))})";
            // The entry (Sell 1, Buy 2, Tune-up 3) and its option work+338h, then the list or the sale the oracle called.
            int entry = plan switch { "sell" => 1, "goods" => 2, _ => 3 };
            while (shop.Selection != entry) shop.Move(entry < shop.Selection ? 1 : 3);
            shop.OpenOptions(entry == 3 ? 4 : 2); while (shop.Option != select) shop.Move(3);
            if (!(entry == 1 ? shop.OpenSale() : shop.OpenList())) throw new Exception($"{Where()}: the list did not open.");
            foreach (var input in session.GetProperty("inputs").EnumerateArray())
            {
                int code = input.GetInt32(); if (code == 8) continue;
                if (shop.Sale != null) shop.SalePress(code); else if (shop.List != null) shop.ListPress(code);
            }
            foreach (var commit in session.GetProperty("commits").EnumerateArray()) foreach (var row in commit.GetProperty("rows").EnumerateArray()) bought += row[2].GetInt32();
            var after = session.GetProperty("after");
            if (plan == "sell") sold++;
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
        Console.WriteLine($"XENO_NATIVE_GEAR_SHOP_RETAIL_PASS merchants={cases.RootElement.GetProperty("merchants").GetArrayLength()} stock_rows={rows} sessions={sessions} units_bought={bought} sale_sessions={sold} unlisted_character7={unlisted} played_with_the_pad=1");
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
