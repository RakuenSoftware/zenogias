// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Install;
using Xeno.Disc;

namespace Xeno.Tests;

/// <summary>
/// A text pack against the player's discs: every <c>text/field.dD.NNNN</c> document of the pack ZIP is applied to that
/// field's dialogue block read from disc D (<see cref="XenoText.Replace"/>), and every entry must land: its source
/// digest is the disc message's own bytes, the message then reads from the appended bytes, and it decodes.
/// Arguments: --text-pack=ZIP --disc-image=disc1.bin [--disc2-image=disc2.bin].
/// </summary>
public static class TextPackContracts
{
    public static void Run(string pack, string? disc1, string? disc2)
    {
        if (disc1 == null) throw new ArgumentException("--text-pack needs --disc-image=disc1.bin.");
        using var archive = ZipFile.OpenRead(pack);
        using var manifest = JsonDocument.Parse(new StreamReader((archive.GetEntry("pack.json") ?? throw new InvalidDataException("The pack has no pack.json.")).Open()).ReadToEnd());
        var discs = new Dictionary<int, XenoDisc> { [1] = XenoDisc.OpenImage(disc1) };
        if (disc2 != null) discs[2] = XenoDisc.OpenImage(disc2);
        try
        {
            var fonts = discs.ToDictionary(static pair => pair.Key, static pair => XenoFont.Load(pair.Value));
            int documents = 0, entries = 0, landed = 0, skippedDisc = 0, largest = 0, tables = 0; var missed = new List<string>();
            foreach (var asset in manifest.RootElement.GetProperty("assets").EnumerateObject())
            {
                string key = asset.Name;
                if (key.StartsWith("text/table.", StringComparison.Ordinal)) { tables++; continue; }
                if (!key.StartsWith("text/field.d", StringComparison.Ordinal)) continue;
                int number = key[12] - '0', field = int.Parse(key[14..], System.Globalization.CultureInfo.InvariantCulture);
                byte[] json;
                using (var stream = (archive.GetEntry(asset.Value.GetProperty("file").GetString()!) ?? throw new InvalidDataException("The pack lacks " + key)).Open()) using (var buffer = new MemoryStream()) { stream.CopyTo(buffer); json = buffer.ToArray(); }
                var document = new ContentReplacements(json);
                if (!discs.TryGetValue(number, out var disc)) { skippedDisc += document.Count; continue; }
                documents++; entries += document.Count;
                byte[] block = FieldArchive.Load(disc, field).Dialogue, replaced = XenoText.Replace(block, document, fonts[number]);
                largest = Math.Max(largest, replaced.Length);
                int count = XenoText.Count(block);
                foreach (int index in document.Indices)
                {
                    bool moved = index < count && BinaryPrimitives.ReadUInt16LittleEndian(replaced.AsSpan(4 + index * 2)) >= block.Length;
                    if (!moved) { missed.Add($"d{number}/f{field:0000}/{index:000}"); continue; }
                    _ = XenoText.Message(replaced, index); landed++;
                }
            }
            Console.WriteLine($"TEXT_PACK documents={documents} entries={entries} landed={landed} missed={missed.Count} other_disc_entries={skippedDisc} table_documents={tables} largest_block={largest}");
            if (missed.Count > 0) throw new InvalidOperationException("Entries that did not land on their disc message: " + string.Join(" ", missed.Take(40)));
            Console.WriteLine("TEXT_PACK_CONTRACTS_OK");
        }
        finally { foreach (var disc in discs.Values) disc.Dispose(); }
    }
}
