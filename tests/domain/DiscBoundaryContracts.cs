// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.Domain;

/// <summary>Original 801cba4c cards and 801c8694 drive-check records, exported by validate_disc_boundary.py.</summary>
internal static class DiscBoundaryContracts
{
    public static void Run(string path, string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var system = ResourceContainer.Split(XenoDisc.Unpack(disc.DirectoryFile(1, 5)));
        var codes = new XenoNameCodes(system[27], XenoFont.Load(disc).Lead);
        var catalogs = DiscMenuCatalogs.For(disc);
        var names = XenoNames.Load(disc);
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        int cards = 0;
        foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            var record = Convert.FromHexString(item.GetProperty("record").GetString()!);
            for (int slot = 0; slot < XenoNames.Slots; slot++)
            {
                var encoded = new byte[XenoNameCodes.SlotBytes];
                codes.ToCodes(record.AsSpan(slot * XenoNameCodes.SlotBytes, XenoNameCodes.SlotBytes), encoded);
                encoded.CopyTo(record, slot * XenoNameCodes.SlotBytes);
            }
            var world = XenoSaveRecord.Read(record, names, catalogs.GearEquipment, record);
            world.PlayTime = item.GetProperty("play_time").GetUInt32();
            var menus = new FieldMenus { Request = item.GetProperty("forced").GetBoolean() ? FieldMenus.SavePrompt : FieldMenus.MainMenu, Parameter = 1 };
            int savedDisc = menus.SaveDisc(item.GetProperty("current").GetInt32());
            if (savedDisc != item.GetProperty("saved_disc").GetInt32()) throw new Exception("The menu request chose a different saved disc than 801cbd38.");
            var party = item.GetProperty("party").EnumerateArray().Select(value => value.GetInt32()).ToArray();
            XenoMemoryCard.PrepareRecord(record, world.EnemySharedWords.AsSpan(0, XenoMemoryCard.EnemyWordCount), savedDisc);
            var location = XenoMemoryCard.Location(disc.DirectoryFile(XenoDisc.KernelDirectory, 11), world.Variables.Read(0, false));
            var icon = XenoDisc.Unpack(ResourceContainer.Split(disc.DirectoryFile(XenoDisc.KernelDirectory, -1))[0]);
            var actual = XenoMemoryCard.Pack(record, world.PlayTime, 0, party, location, icon);
            var typed = XenoMemoryCard.Save(disc, world, party, 0, savedDisc, out _);
            if (System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(typed.AsSpan(0x100 + 0xe4c + 0x19d4 - 0x1648)) != savedDisc - 1)
                throw new Exception("The campaign save wrote the wrong disc word.");
            var expected = Convert.FromHexString(item.GetProperty("card").GetString()!);
            if (!actual.AsSpan().SequenceEqual(expected))
            {
                int at = Enumerable.Range(0, actual.Length).First(index => actual[index] != expected[index]);
                throw new Exception($"Disc-boundary card {cards}: byte {at:x} is {actual[at]:x2}, retail {expected[at]:x2}.");
            }
            cards++;
        }
        int checks = 0;
        foreach (var check in document.RootElement.GetProperty("checks").EnumerateArray())
        {
            int word = check.GetProperty("parameter").GetInt32();
            if (check.GetProperty("selected").GetInt32() != word + 1) throw new Exception("Original drive check record.");
            if (catalogs.InsertDisc[word] != $"INSERT DISC {word + 1}") throw new Exception("The required-disc message is not the original menu text.");
            checks++;
        }
        Console.WriteLine($"XENO_DISC_BOUNDARY_CONTRACTS_PASS cards={cards} drive_checks={checks} original_card_bytes=1 ordinary_disc_preserved=1 prompt_disc2=1");
    }
}
