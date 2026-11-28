// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// The memory-card save boundary against retail (cases from tests/validate_memory_card_save.py --export-cases: the menu
/// program's 801cbd90 save and 801cb304 load run under unicorn). For every case: the record's names to font codes (80033c20),
/// 801cba4c's writes, then <see cref="XenoMemoryCard.Pack"/> must equal retail's file byte for byte; <see cref="XenoMemoryCard.Unpack"/>
/// must give retail's loaded record on every byte the load copies (names compared to their NUL, Gear records on the bytes
/// the load puts back after its recalculation). Then the typed campaign: <see cref="XenoSaveRecord.Read"/> of the loaded
/// record written back with <see cref="XenoSaveRecord.Write"/> must give the same record outside the Gear table (every typed
/// field round-trips), and a second card file of it must equal the first. Arguments: --card-cases=FILE --disc-image=disc1.bin.
/// </summary>
internal static class MemoryCardContracts
{
    /// <summary>The campaign holds one count per item id (the record never repeats an id in a bank; the random cases do):
    /// the last stack of the id wins, as the loader reads them.</summary>
    private static byte LastCount(byte[] record, int ids, int quantities, int count, byte id)
    {
        byte last = 0; for (int slot = 0; slot < count; slot++) if (record[ids + slot] == id && record[quantities + slot] > 0) last = record[quantities + slot];
        return last;
    }
    private static byte[] Hex(JsonElement value) => Convert.FromHexString(value.GetString()!);
    /// <summary>The pilot words 801e433c rewrites: +4..+7 and +0x1a..+0x1b of 0x16c0 + 0x20 * pilot, for characters 0..10
    /// and for pilot 15 (801e9808 for Gears 17..19).</summary>
    private static bool Ability(int at) => (at >= 0x16c0 && at < 0x16c0 + 11 * 0x20 || at >= 0x18a0 && at < 0x18c0) && ((at - 0x16c0) % 0x20) is 4 or 5 or 6 or 7 or 0x1a or 0x1b;

    public static void Run(string file, string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var system = ResourceContainer.Split(XenoDisc.Unpack(disc.DirectoryFile(1, 5)));
        var codes = new XenoNameCodes(system[27], XenoFont.Load(disc).Lead);
        var locations = disc.DirectoryFile(XenoDisc.KernelDirectory, 11);
        var icon = XenoDisc.Unpack(ResourceContainer.Split(disc.DirectoryFile(XenoDisc.KernelDirectory, -1))[0]);
        var installed = XenoNames.Load(disc);
        using var document = JsonDocument.Parse(File.ReadAllBytes(file));
        var gears = DiscMenuCatalogs.For(disc).GearEquipment;
        int cases = 0, packed = 0, loadedBytes = 0, recalculated = 0, typed = 0, typedBankClamps = 0, gearFields = 0, etherAmps = 0;
        foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            var record = Hex(item.GetProperty("record")); var enemy = Hex(item.GetProperty("enemy_words"));
            var words = Enumerable.Range(0, 16).Select(w => BinaryPrimitives.ReadUInt16LittleEndian(enemy.AsSpan(w * 2))).ToArray();
            for (int slot = 0; slot < XenoNames.Slots; slot++) { var span = record.AsSpan(slot * 20, 20); var code = new byte[20]; codes.ToCodes(span, code); code.CopyTo(span); }
            XenoMemoryCard.PrepareRecord(record, words, item.GetProperty("disc").GetInt32());
            int slotNumber = item.GetProperty("slot").GetInt32(); var party = item.GetProperty("party").EnumerateArray().Select(p => p.GetInt32()).ToArray();
            var location = XenoMemoryCard.Location(locations, BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(XenoSaveRecord.Variables)));
            var card = XenoMemoryCard.Pack(record, item.GetProperty("play_time").GetUInt32(), slotNumber, party, location, icon);
            var retail = Hex(item.GetProperty("card"));
            for (int at = 0; at < card.Length; at++) if (card[at] != retail[at]) throw new Exception($"Card case {cases}: file byte {at:x} is {card[at]:x2}, retail {retail[at]:x2}.");
            packed++;
            if (XenoMemoryCard.FileName(slotNumber) != "bu00:BASLUS-00664" + (char)('0' + slotNumber)) throw new Exception("Card file name.");

            // Load into retail's prefilled record.
            var prefill = Hex(item.GetProperty("prefill")); var loaded = (byte[])prefill.Clone(); var after = Hex(item.GetProperty("record_after"));
            uint time = XenoMemoryCard.Unpack(retail, loaded);
            if (time != item.GetProperty("play_time_after").GetUInt32()) throw new Exception($"Card case {cases}: play time.");
            var bytesForm = (byte[])loaded.Clone();
            for (int slot = 0; slot < XenoNames.Slots; slot++) codes.ToBytes(loaded.AsSpan(slot * 20, 20), bytesForm.AsSpan(slot * 20, 20));
            for (int slot = 0; slot < XenoNames.Slots; slot++)
            {
                int end = Array.IndexOf(after, (byte)0, slot * 20, 20); int length = (end < 0 ? slot * 20 + 20 : end) - slot * 20;
                if (!bytesForm.AsSpan(slot * 20, length + (end < 0 ? 0 : 1)).SequenceEqual(after.AsSpan(slot * 20, length + (end < 0 ? 0 : 1)))) throw new Exception($"Card case {cases}: name slot {slot} loads differently.");
            }
            for (int at = 0x26c; at < XenoMemoryCard.RecordSize; at++)
            {
                bool gearTable = at >= XenoMemoryCard.GearRecords && at < XenoMemoryCard.GearRecords + 20 * 0xa4;
                int gearOffset = gearTable ? (at - XenoMemoryCard.GearRecords) % 0xa4 : -1;
                bool kept = gearOffset is 0x38 or 0x39 or (>= 0x60 and < 0x64) or 0x74 or 0x75 or 0x99;
                // The recalculation also rewrites the pilots' ability words (+4, +6, +0x1a at 0x16c0 + 0x20 * id; pilot 15 of
                // Gears 17..19 at 0x18a0).
                bool ability = Ability(at);
                if (gearTable && !kept || ability) { if (loaded[at] != after[at]) recalculated++; continue; }
                if (loaded[at] != after[at]) throw new Exception($"Card case {cases}: loaded record byte {at:x} is {loaded[at]:x2}, retail {after[at]:x2}.");
                loadedBytes++;
            }

            // The typed campaign over the loaded record: every byte outside the Gear table written back as it was read.
            var world = XenoSaveRecord.Read(loaded, installed);
            var written = XenoSaveRecord.Write(world);
            for (int at = 0; at < XenoMemoryCard.RecordSize; at++)
            {
                if (at >= XenoMemoryCard.GearRecords && at < XenoMemoryCard.GearRecords + 20 * 0xa4) continue;
                byte expected = loaded[at];
                // A bank stack holds 1..99 units (InventoryState); the random cases' larger counts read as 99. A slot
                // with id 255 or no units is empty and keeps its bytes.
                foreach (var (_, ids, quantities, count) in XenoNewGame.InventoryBanks)
                {
                    if (at >= quantities && at < quantities + count) { int slot = at - quantities; bool empty = loaded[ids + slot] is 0 or 255 || loaded[at] == 0; expected = empty ? loaded[at] : Math.Min((byte)99, LastCount(loaded, ids, quantities, count, loaded[ids + slot])); }
                }
                if (written[at] != expected) { typedBankClamps += expected != loaded[at] ? 0 : 0; throw new Exception($"Card case {cases}: the campaign writes record byte {at:x} as {written[at]:x2}, read {loaded[at]:x2}."); }
                if (expected != loaded[at]) typedBankClamps++;
            }
            for (int gear = 0; gear < 20; gear++)
                if (world.GearRecordLoaded(gear))
                    foreach (var (name, offset, encoding) in XenoNewGame.GearFields)
                    {
                        int at = XenoMemoryCard.GearRecords + gear * 0xa4 + offset, size = encoding == 'B' ? 1 : encoding == 'H' ? 2 : 4;
                        if (!written.AsSpan(at, size).SequenceEqual(loaded.AsSpan(at, size))) throw new Exception($"Card case {cases}: Gear {gear} {name} (+{offset:x}) is not written back as read.");
                    }
            // The card load's Gear step (801e4d10: 801e41c0, 801e4258, 801e42ac, 801e433c over the 20 records, then the card's
            // fuel, HP, +0x99, +0x74, +0x75): every typed Gear field and every rewritten pilot word must be retail's.
            var cardWorld = XenoSaveRecord.Read(loaded, installed, gears, prefill);
            var cardWritten = XenoSaveRecord.Write(cardWorld);
            for (int gear = 0; gear < 20; gear++)
                foreach (var (name, offset, encoding) in XenoNewGame.GearFields)
                {
                    int at = XenoMemoryCard.GearRecords + gear * 0xa4 + offset, size = encoding == 'B' ? 1 : encoding == 'H' ? 2 : 4;
                    if (!cardWritten.AsSpan(at, size).SequenceEqual(after.AsSpan(at, size)))
                        throw new Exception($"Card case {cases}: the card load gives Gear {gear} {name} (+{offset:x}) {Convert.ToHexString(cardWritten, at, size)}, retail {Convert.ToHexString(after, at, size)}.");
                    gearFields++;
                }
            for (int at = 0x16c0; at < 0x18c0; at++)
                if (Ability(at) && cardWritten[at] != after[at]) throw new Exception($"Card case {cases}: the card load gives pilot word byte {at:x} as {cardWritten[at]:x2}, retail {after[at]:x2}.");
            for (int gear = 0; gear < 20; gear++) etherAmps += cardWorld.Gears[gear].Attribute54 != 0 ? 1 : 0;
            var again = XenoMemoryCard.Pack(written, time, slotNumber, party, location, icon);
            if (typedBankClamps == 0 && !again.AsSpan(XenoMemoryCard.HeaderSize).SequenceEqual(retail.AsSpan(XenoMemoryCard.HeaderSize)) && !item.GetProperty("kernel_image").GetBoolean())
            {
                int at = 0; while (again[at] == retail[at]) at++;
                throw new Exception($"Card case {cases}: the campaign's second file differs at {at:x}.");
            }
            typed++; cases++;
        }
        if (cases < 20) throw new Exception("Too few card cases.");
        if (etherAmps == 0) throw new Exception("No card case loads a Gear with an Ether amplifier (801e44d8).");
        Console.WriteLine($"XENO_MEMORY_CARD_PASS cases={cases} files_equal={packed} loaded_bytes={loadedBytes} recalculated_by_retail={recalculated} card_load_gear_fields={gearFields} ether_amp_gears={etherAmps} typed_round_trips={typed} bank_counts_read_as_99={typedBankClamps} name=bu00:{XenoMemoryCard.FilePrefix}<slot> size=0x2000 save=801cbd90 load=801cb304(801e4d10)");
    }
}
