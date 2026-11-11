using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;
using Xeno.Tests.Decode3d;

namespace Xeno.Tests.BattleUi;

/// <summary>Writes the battle interface the disc path decodes (<see cref="BattleInterfaceSource"/>) for compare_interface.py:
/// interface.json (glyph quads, menus, descriptors, party window, labels) with textures/ and names/ PNGs.</summary>
internal static class InterfaceDump
{
    public static int Run(XenoDisc disc, string output, int? enemySet, IReadOnlyDictionary<int, int> pilots)
    {
        var started = DateTime.UtcNow; var font = XenoFont.Load(disc);
        var data = enemySet is { } set ? BattleInterfaceSource.Combat(disc, set, pilots, font) : BattleInterfaceSource.Result(disc, font);
        Directory.CreateDirectory(Path.Combine(output, "textures")); Directory.CreateDirectory(Path.Combine(output, "names"));
        foreach (var (key, image) in data.Textures) Png.Write(Path.Combine(output, "textures", key + ".png"), image);
        foreach (var (key, image) in data.Names) Png.Write(Path.Combine(output, "names", key + ".png"), image);
        for (int index = 0; index < data.Portraits.Length; index++) if (data.Portraits[index] is { } portrait) Png.Write(Path.Combine(output, $"portrait-{index}.png"), portrait);
        for (int index = 0; index < data.ProgressBars.Length; index++) Png.Write(Path.Combine(output, $"bar-{index}.png"), data.ProgressBars[index]);
        var document = new Dictionary<string, object?>
        {
            ["glyphs"] = data.Glyphs.Select((g, id) => (g, id)).Where(p => p.g != null).ToDictionary(p => p.id.ToString(), p => p.g!.Select(q => new { texture = q.Texture, offset = new[] { q.X, q.Y }, size = new[] { q.Width, q.Height }, flip_x = q.FlipX, flip_y = q.FlipY }).ToArray()),
            ["menus"] = data.Menus.Select(m => m.Select(r => new[] { r.Glyph, r.X, r.Y, r.Flags }).ToArray()).ToArray(),
            ["descriptors"] = data.Descriptors, ["hp_columns"] = data.PartyColumns, ["offsets"] = data.PartyOffsets,
            ["summary_labels"] = data.SummaryLabels.Select(l => new object[] { l.Glyph, l.X, l.Y }).ToArray(),
            ["progress_labels"] = data.ProgressLabels.Select(l => new object[] { l.Glyph, l.X, l.Y, l.Red, l.Green, l.Blue, l.Alpha }).ToArray(),
            ["names"] = data.Names.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
        };
        File.WriteAllText(Path.Combine(output, "interface.json"), JsonSerializer.Serialize(document));
        Console.WriteLine($"BATTLEUI_INTERFACE kind={(enemySet is { } s2 ? "combat set=" + s2 : "result")} glyphs={data.Glyphs.Count(g => g != null)} textures={data.Textures.Count} names={data.Names.Count} menus={data.Menus.Length} ms={(DateTime.UtcNow - started).TotalMilliseconds:0}");
        return 0;
    }
}
