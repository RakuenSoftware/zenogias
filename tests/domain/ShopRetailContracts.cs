// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Flow;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// The merchant against the retail program (tests/validate_shop_retail.py runs program 16/7 under unicorn): the disc
/// catalogues (<see cref="DiscMenuCatalogs"/>) must list each merchant's stock rows and prices as retail's stock list
/// (801c6a6c), and the same pad codes pressed on <see cref="ShopState"/> over the same campaign must reach retail's gold,
/// inventory banks and equipped accessories. Arguments: --shop-retail-cases=FILE --disc-image=&lt;disc1.bin&gt;.
/// </summary>
internal static class ShopRetailContracts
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
            var catalog = catalogs.Merchants.Single(m => m.Merchant == id);
            var expected = merchant.GetProperty("stock").EnumerateArray().Select(row => (row.GetProperty("item").GetInt32(), row.GetProperty("price").GetUInt32())).ToArray();
            var actual = catalog.Stock.ToArray().Select(row => (row.Item, row.Price)).ToArray();
            if (!expected.SequenceEqual(actual)) throw new Exception($"Merchant {id}: retail stock [{string.Join(",", expected)}] but the disc catalogue lists [{string.Join(",", actual)}].");
            rows += actual.Length;
        }
        int sessions = 0, presses = 0;
        foreach (var session in cases.RootElement.GetProperty("sessions").EnumerateArray())
        {
            var before = session.GetProperty("before");
            var world = new XenoWorld { Gold = before.GetProperty("gold").GetUInt32(), PartyFrameMask = session.GetProperty("frame_mask").GetUInt32() };
            world.Inventory.Categories = BankSizes.Select(size => new ItemStack[size]).ToArray();
            Load(world, before.GetProperty("banks"));
            int recruited = session.GetProperty("recruited").GetInt32(); var accessories = before.GetProperty("accessories");
            for (int character = 0; character < 11; character++)
            {
                var member = new CharacterState(character) { Available = (recruited & 1 << character) != 0 };
                int slot = 0; foreach (var item in accessories[character].EnumerateArray()) member.Accessories[slot++] = item.GetInt32();
                world.Roster.AddInactive(member);
            }
            var shop = new ShopState(catalogs.Merchants); var receipt = new PresentationReceipt(-1, 0, sessions + 1);
            int merchant = session.GetProperty("merchant").GetInt32();
            if (!shop.Request(world, receipt, merchant)) throw new Exception($"Merchant {merchant} did not open.");
            int pressed = 0;
            foreach (var input in session.GetProperty("inputs").EnumerateArray())
            {
                if (!shop.IsOpen || shop.Page == ShopPage.Closed) break;
                shop.Press(input.GetInt32(), world.PartyFrameMask); pressed++;
            }
            if (shop.Page != ShopPage.Closed) throw new Exception($"Session {sessions} (merchant {merchant}): retail left the shop after its inputs; the typed owner stays on {shop.Page}.");
            if (pressed != session.GetProperty("inputs").GetArrayLength()) throw new Exception($"Session {sessions} (merchant {merchant}): the typed owner closed after {pressed} of retail's {session.GetProperty("inputs").GetArrayLength()} inputs.");
            var after = session.GetProperty("after");
            string Describe(string what, object retail, object typed) => $"Session {sessions} (merchant {merchant}, inputs {string.Join(",", session.GetProperty("inputs").EnumerateArray().Select(i => i.GetInt32()))}): {what} retail {retail}, typed {typed}.";
            if (world.Gold != after.GetProperty("gold").GetUInt32()) throw new Exception(Describe("gold", after.GetProperty("gold").GetUInt32(), world.Gold));
            int category = 0;
            foreach (var bank in after.GetProperty("banks").EnumerateArray())
            {
                int slot = 0;
                foreach (var pair in bank.EnumerateArray())
                {
                    int item = pair[0].GetInt32(), quantity = pair[1].GetInt32(); var typed = world.Inventory.Categories[category][slot];
                    bool retailEmpty = item == 0 || quantity == 0, typedEmpty = typed.Item == 0 || typed.Quantity == 0;
                    if (retailEmpty != typedEmpty || !retailEmpty && (item != typed.Item || quantity != typed.Quantity)) throw new Exception(Describe($"bank {category} slot {slot}", $"{item}x{quantity}", $"{typed.Item}x{typed.Quantity}"));
                    slot++;
                }
                category++;
            }
            for (int character = 0; character < 11; character++)
            {
                var retail = after.GetProperty("accessories")[character].EnumerateArray().Select(i => i.GetInt32()).ToArray(); var typed = world.Roster.Get(character).Accessories;
                if (!retail.SequenceEqual(typed)) throw new Exception(Describe($"character {character} accessories", string.Join(",", retail), string.Join(",", typed)));
            }
            sessions++; presses += pressed;
        }
        Console.WriteLine($"XENO_NATIVE_SHOP_RETAIL_PASS merchants={cases.RootElement.GetProperty("merchants").GetArrayLength()} stock_rows={rows} sessions={sessions} presses={presses}");
    }

    private static void Load(XenoWorld world, JsonElement banks)
    {
        int category = 0;
        foreach (var bank in banks.EnumerateArray())
        {
            int slot = 0;
            foreach (var pair in bank.EnumerateArray()) { int item = pair[0].GetInt32(), quantity = pair[1].GetInt32(); world.Inventory.Categories[category][slot++] = item != 0 && quantity != 0 ? new() { Item = item, Quantity = quantity } : default; }
            category++;
        }
    }
}
