// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>New Game's campaign read from the disc (XenoNewGame): writes the decoded fields for
/// tests/compare_new_game.py and checks the campaign the loader builds from them. Arguments: --newgame-out=&lt;json&gt; with
/// --discs=&lt;installed root&gt; (disc 1) or --worldmap-image=&lt;disc1.bin&gt;.</summary>
internal static class NewGameContracts
{
    private static long Number(System.Text.Json.Nodes.JsonNode? node) => long.Parse(node!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    public static void Run(string output, string? discs, string? image)
    {
        XenoDiscSet? set = null; XenoDisc? opened = null;
        try
        {
            if (discs != null) set = XenoDiscSet.Open(discs); else opened = XenoDisc.OpenImage(image ?? throw new ArgumentException("--newgame-out needs --discs or --worldmap-image."));
            var disc = set?.Disc(1) ?? opened!;
            var fields = XenoNewGame.World(XenoNewGame.StateImage(disc));
            File.WriteAllText(output, fields.ToJsonString());
            var world = XenoNewGame.Create(disc);
            var party = Enumerable.Range(0, world.PartyCount).Select(world.PartyIdentity).ToArray();
            var expected = fields["party"]!.AsArray().Select(node => (int)Number(node)).ToArray();
            if (!party.SequenceEqual(expected)) throw new Exception($"The campaign party {string.Join(',', party)} differs from the image {string.Join(',', expected)}.");
            if (world.Gold != Number(fields["gold"])) throw new Exception("The campaign gold differs from the image.");
            var leader = world.Roster.Get(party[0]);
            if (leader.Hp != Number(fields["character_stats"]![party[0].ToString()]!["hp"])) throw new Exception("The leader's HP differs from the image.");
            int items = world.Inventory.Categories.Sum(bank => bank.Count(stack => stack.Quantity > 0));
            Console.WriteLine($"XENO_NEW_GAME_PASS party={string.Join(',', party)} available={fields["available_party"]!.AsArray().Count} gold={world.Gold} leader_hp={leader.Hp}/{leader.MaxHp} items={items} gears={string.Join(',', Enumerable.Range(0, 11).Select(id => world.Roster.Get(id).Gear.Id))}");
        }
        finally { set?.Dispose(); opened?.Dispose(); }
    }
}
