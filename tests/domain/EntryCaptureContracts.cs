// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using System.Text.Json;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// --entry-capture-case=PROBE.json (with --battle-image=disc1.bin): a retail sandbox run of the battle start up to the
/// loader's bank copies (hitcue388-work/sbx/probe_loader_banks.py over tests/gearvm/retail/retail_battle_heap.py) against
/// <see cref="BattleEntryCapture"/>. The sandbox records the rand seed at 800b7424's entry, the piece buffer as the loader
/// finds it and every bank copy (801e55c4, 801e55f0, 801e563c). Every byte the model decides must equal the sandbox's, and
/// every byte 27h of a record the copy reads past its unpacked bank must be decided and equal (the reload 80098af8's read).
/// </summary>
public static class EntryCaptureContracts
{
    public static void Run(string path, string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        using var document = JsonDocument.Parse(System.IO.File.ReadAllText(path));
        var root = document.RootElement; var entry = root.GetProperty("entry");
        var world = new XenoWorld { RandomSeed = entry.GetProperty("seed").GetUInt32() };
        var capture = BattleEntryCapture.Initialize(disc, world.NextRandom);
        byte[] buffer = Convert.FromHexString(entry.GetProperty("buffer").GetString()!);
        if (buffer.Length != BattleEntryCapture.BufferSize) throw new Exception("The sandbox piece buffer has another size.");
        int decided = 0, open = 0;
        for (int offset = 0; offset < buffer.Length; offset++)
        {
            if (capture.Byte(offset) is not { } value) { open++; continue; }
            if (value != buffer[offset])
                throw new Exception($"Entry piece buffer +{offset:x} is {value:x2}, retail {buffer[offset]:x2} (piece {(offset - BattleEntryCapture.FirstPiece) / BattleEntryCapture.PieceSize}, +{(offset - BattleEntryCapture.FirstPiece) % BattleEntryCapture.PieceSize:x}).");
            decided++;
        }
        int reads = 0;
        foreach (var copy in root.GetProperty("copies").EnumerateArray())
        {
            string at = copy.GetProperty("ra").GetString()!;
            if (at is not ("801e55c4" or "801e55f0" or "801e563c")) continue;
            int length = copy.GetProperty("length").GetInt32(); byte[] copied = Convert.FromHexString(copy.GetProperty("bytes").GetString()!);
            for (int record = 0; record * 0x28 + 0x28 <= copied.Length; record++)
            {
                int offset = record * 0x28 + 0x27;
                if (offset < length) continue;
                int past = offset - ((length + 3) & ~3) - 8;
                var value = past >= 0 ? capture.Byte(past) : null;
                if (value != copied[offset]) throw new Exception($"Copy {at} (length {length:x}) record {record} byte 27h: model {(value is { } v ? v.ToString("x2") : "none")}, retail {copied[offset]:x2}.");
                reads++;
            }
        }
        Console.WriteLine($"XENO_ENTRY_CAPTURE_PASS case={System.IO.Path.GetFileName(path)} decided={decided} open={open} past_bank_reads={reads}");
    }
}
