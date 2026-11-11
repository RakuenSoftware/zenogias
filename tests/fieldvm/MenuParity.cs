using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xeno.Disc;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// The menu, shop, Gear shop and name-entry tables read from the disc at load time (<see cref="MenuTables"/>) against the
/// old converter's documents (fieldmenus-work/menu_reference.py: main_menu.py, shop_catalog.py, gear_equipment.py,
/// name_entry.py). Every table must be equal value for value.
/// </summary>
internal static class MenuParity
{
    public static int Run(string image, string reference)
    {
        using var disc = XenoDisc.OpenImage(image);
        var tables = new MenuTables(disc);
        var expected = JsonNode.Parse(File.ReadAllText(reference))!;
        // Two-byte glyphs (lead byte fe, then the glyph; 80034ffc): the one text decoder reads them as one wide glyph, the old
        // converter dropped the lead byte and printed the second byte alone (nothing when it is no glyph). Where the decoded
        // text holds a wide glyph, the old converter's reading of it is compared instead; each such string is counted.
        int explained = 0;
        string OldReading(string text)
        {
            var result = new System.Text.StringBuilder();
            for (int i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1)
            {
                int code = char.ConvertToUtf32(text, i);
                if (code < XenoText.WidePlane) { result.Append(char.ConvertFromUtf32(code)); continue; }
                int second = (code - XenoText.WidePlane) & 0xff;
                if (second is >= 16 and < XenoText.WideLead) result.Append(XenoText.Character(second));
            }
            return result.ToString();
        }
        JsonNode? Reading(JsonNode? node)
        {
            if (node is JsonObject o) { foreach (var key in o.Select(p => p.Key).ToArray()) if (o[key] is JsonValue v && v.TryGetValue<string>(out var text)) { string old = OldReading(text); if (old != text) { if (Environment.GetEnvironmentVariable("MENU_PARITY_LIST") == "1") Console.WriteLine($"  wide: {key} {System.Text.Json.JsonSerializer.Serialize(text)} -> {System.Text.Json.JsonSerializer.Serialize(old)}"); o[key] = old; explained++; } } else Reading(o[key]); }
            else if (node is JsonArray a) for (int i = 0; i < a.Count; i++) { if (a[i] is JsonValue v && v.TryGetValue<string>(out var text)) { string old = OldReading(text); if (old != text) { a[i] = old; explained++; } } else Reading(a[i]); }
            return node;
        }
        int checkedTables = 0, differ = 0;
        void Compare(string name, JsonNode? actual, JsonNode? wanted)
        {
            checkedTables++;
            if (JsonNode.DeepEquals(actual, wanted)) return;
            differ++; Console.WriteLine($"MENU_PARITY_DIFF {name}: {FirstDifference(actual, wanted, name)}");
        }
        Compare("main_menu", Reading(JsonNode.Parse(tables.MainMenuNode().ToJsonString())), expected["main_menu"]);
        Compare("gear_equipment", Reading(JsonNode.Parse(tables.GearEquipmentNode().ToJsonString())), expected["gear_equipment"]);
        for (int merchant = 0; merchant < MenuTables.Merchants; merchant++) Compare($"merchant.{merchant}", JsonNode.Parse(tables.MerchantNode(merchant).ToJsonString()), expected["merchants"]![merchant]);
        for (int merchant = 0; merchant < MenuTables.GearMerchants; merchant++) Compare($"gear_merchant.{merchant}", JsonNode.Parse(tables.GearMerchant(merchant).GetRawText()), expected["gear_merchants"]![merchant]);
        var indices = expected["name_entry"]!["Entries"]!.AsArray().Select(e => (int)e!["Index"]!).ToArray();
        Compare("name_entry", JsonNode.Parse(tables.NameEntry(indices).GetRawText()), expected["name_entry"]);
        int items = expected["main_menu"]!["Items"]!.AsArray().Count, stock = expected["merchants"]!.AsArray().Sum(m => m!["stock"]!.AsArray().Count);
        Console.WriteLine($"MENU_PARITY tables={checkedTables} differ={differ} explained={explained} (strings with two-byte glyphs) items={items} merchant_stock={stock} gear_merchants={MenuTables.GearMerchants} name_slots={indices.Length}");
        return differ == 0 ? 0 : 1;
    }

    private static string FirstDifference(JsonNode? actual, JsonNode? wanted, string path)
    {
        if (actual is JsonObject a && wanted is JsonObject w)
        {
            foreach (var key in a.Select(p => p.Key).Union(w.Select(p => p.Key)))
                if (!JsonNode.DeepEquals(a[key], w[key])) return FirstDifference(a[key], w[key], path + "." + key);
        }
        else if (actual is JsonArray x && wanted is JsonArray y)
        {
            if (x.Count != y.Count) return $"{path}: {x.Count} entries, reference {y.Count}";
            for (int i = 0; i < x.Count; i++) if (!JsonNode.DeepEquals(x[i], y[i])) return FirstDifference(x[i], y[i], $"{path}[{i}]");
        }
        return $"{path}: {actual?.ToJsonString() ?? "null"} vs reference {wanted?.ToJsonString() ?? "null"}";
    }
}
