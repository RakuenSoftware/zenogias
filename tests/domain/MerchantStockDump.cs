// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;

namespace Xeno.Tests;

/// <summary>--merchant-stock=MERCHANT[+MERCHANT..] with --disc-image=&lt;disc1.bin&gt; (analysis): each merchant's stock rows as
/// the shop lists them (item code, category, name, price) and the consumables' menu records (factor, flags, availability).</summary>
internal static class MerchantStockDump
{
    public static void Run(string image, string merchants)
    {
        using var disc = XenoDisc.OpenImage(image);
        var catalogs = DiscMenuCatalogs.For(disc); var items = catalogs.MainMenu.Items; var equipment = catalogs.MainMenu.Equipment;
        foreach (string text in merchants.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var shop = catalogs.Merchants[int.Parse(text)];
            foreach (var row in shop.Stock)
            {
                int category = row.Item >> 8, id = row.Item & 0xff;
                string name = category == 0 && id < items.Length ? $"{items[id].Name} factor={items[id].Factor} flags=0x{items[id].Flags:x} avail=0x{items[id].Availability:x} party={items[id].Party} \"{items[id].Description}\""
                    : category == 1 ? $"{equipment.Weapons[id].Name} mask=0x{equipment.Weapons[id].Mask:x} power={equipment.Weapons[id].Power} class={equipment.Weapons[id].Class} traits={equipment.Weapons[id].Trait0}/{equipment.Weapons[id].Trait2}/{equipment.Weapons[id].Trait3} \"{equipment.Weapons[id].Description}\""
                    : category == 2 ? $"{equipment.Accessories[id].Name} mask=0x{equipment.Accessories[id].Mask:x} armour={equipment.Accessories[id].Armour} effect={equipment.Accessories[id].Effect} value={equipment.Accessories[id].Value} amount={equipment.Accessories[id].Amount} select={equipment.Accessories[id].Select} group={equipment.Accessories[id].Group} \"{equipment.Accessories[id].Description}\"" : "?";
                Console.WriteLine($"MERCHANT {shop.Merchant} item=0x{row.Item:x3} cat={category} id={id} price={row.Price} {name}");
            }
        }
        for (int id = 0; id < 48 && id < items.Length; id++)
            Console.WriteLine($"ITEM {id} {items[id].Name} factor={items[id].Factor} flags=0x{items[id].Flags:x} avail=0x{items[id].Availability:x} party={items[id].Party} \"{items[id].Description}\"");
    }
}
