// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Decoders.Tests;

public static partial class Program
{
    static IEnumerable<(string Name, Func<byte[]> Block)> MessageBlocks(XenoDisc disc)
    {
        int fields = FieldCount(disc);
        for (int field = 0; field < fields; field++) { int f = field; if (!HasArchive(disc.Field(f))) continue; yield return ($"field-{f}", () => new FieldArchive(disc.Field(f)).Dialogue); }
        // System text bundle (directory 1 file 5, packed): names of deathblows 0..10, accessories 17, ethers 20, items 22, weapons 23, ...
        var system = ResourceContainer.Split(XenoDisc.Unpack(disc.DirectoryFile(1, 5)));
        for (int member = 0; member < system.Length; member++) { int m = member; if (system[m].Length >= 4) yield return ($"system-{m}", () => system[m]); }
        // Menu tables (directory 16 file 0): item descriptions 14, ether descriptions 15, equipment descriptions 52/53.
        var tables = ResourceContainer.Split(disc.DirectoryFile(16, 0));
        foreach (int member in new[] { 14, 15, 52, 53 }) { int m = member; yield return ($"menu-{m}", () => XenoDisc.Unpack(tables[m])); }
    }

    static int ScanText(XenoDisc disc)
    {
        var names = XenoNames.Load(disc);
        Console.WriteLine($"TEXT name slots: {string.Join(", ", names.Take(11))} | Gears: {string.Join(", ", names.Skip(11).Where(name => name.Length > 0))}");
        var font = XenoFont.Load(disc);
        Console.WriteLine($"  font: codes {font.Base}..{font.Highest}, narrow {font.Narrow}, lead {font.Lead}, atlas {font.Atlas().Width}x{font.Atlas().Height}");
        int blocks = 0, empty = 0, messages = 0, failed = 0; var kinds = new SortedDictionary<string, int>(); var failures = new Dictionary<string, int>();
        foreach (var (name, block) in MessageBlocks(disc))
        {
            blocks++;
            try
            {
                var data = block();
                if (XenoText.IsEmptyBlock(data)) { empty++; continue; }
                foreach (var message in XenoText.Messages(data))
                {
                    messages++;
                    foreach (var token in message.Tokens)
                    {
                        string key = token.Kind switch { TextTokenKind.Control => $"Control 0f {token.Sub:x2}", TextTokenKind.UnknownCharacter => $"UnknownCharacter {token.Value:x2}", _ => token.Kind.ToString() };
                        kinds[key] = kinds.GetValueOrDefault(key) + 1;
                    }
                }
            }
            catch (Exception error) { failed++; Add(failures, Feature(error), name); }
        }
        Console.WriteLine($"  message blocks {blocks} ({empty} empty, {failed} failed), messages {messages}");
        Console.WriteLine("  tokens: " + string.Join(", ", kinds.Select(item => $"{item.Key} {item.Value}")));
        Report("text failures", failures);
        return failed;
    }

    static void DumpText(XenoDisc disc, int field, string output)
    {
        var font = XenoFont.Load(disc);
        WriteImage(Path.Combine(Path.GetDirectoryName(output)!, "dialogue-font.rgba"), font.Atlas());
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(output)!, "dialogue-font.json"), font.DefinitionJson());
        var names = XenoNames.Load(disc);
        var messages = XenoText.Messages(new FieldArchive(disc.Field(field)).Dialogue, slot => slot < names.Length ? names[slot] : null);
        File.WriteAllText(output + ".installed.json", XenoTextJson.Serialize(messages));
        File.WriteAllText(output, JsonSerializer.Serialize(messages.Select(message => new
        {
            text = message.Text, auto_close_ticks = message.AutoCloseTicks, width = message.Width, height = message.Height,
            tokens = message.Tokens.Select(token => new { kind = token.Kind.ToString(), offset = token.Offset, ticks = token.Ticks, value = token.Value, sub = token.Sub, confirmed = token.ConfirmedTicks }).ToArray(),
        })));
    }
}
