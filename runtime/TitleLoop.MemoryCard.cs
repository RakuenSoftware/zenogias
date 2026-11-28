// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using Godot;
using Xeno.Disc;

namespace Xeno;

/// <summary>The disc path's save boundary: one memory-card file per slot (<see cref="XenoMemoryCard"/>).</summary>
public partial class TitleLoop
{
    /// <summary>File / Save (801cbd90): 801cba4c writes the enemy-AI words and the disc into the live record (variable 0xa4 =
    /// disc - 1), the record is packed with the menu's party summary, the location line of variable 0 and the bundle icon,
    /// and the block is written as a temporary file, then renamed (801cc4f8).</summary>
    private void WriteCardFile(int slot)
    {
        var world = Campaign ?? throw new InvalidOperationException("There is no campaign to save.");
        var disc = Disc; int discNumber = _discMenuOwner?.State.Menus.SaveDisc(DiscNumber) ?? DiscNumber;
        // [800625a0]+0x33c+0x30: the menu's three party slots (0xff empty).
        Span<int> party = [0xff, 0xff, 0xff];
        if (MainMenu.IsOpen) for (int index = 0; index < 3; index++) party[index] = MainMenu.State.Party[index] < 0 ? 0xff : MainMenu.State.Party[index];
        else for (int index = 0; index < Math.Min(3, world.Roster.Active.Count); index++) party[index] = world.Roster.Active[index].Id;
        var file = XenoMemoryCard.Save(disc, world, party, slot, discNumber, out var record);
        string path = SlotPath(slot), folder = Path.GetDirectoryName(path)!; Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, "__tmp_file");
        File.WriteAllBytes(temporary, file); File.Move(temporary, path, true);
        world.RecordCarried = record;
        GD.Print($"DISC_MENUS saved slot={slot + 1} file={XenoMemoryCard.FileName(slot)} bytes={file.Length} field={world.Resume.Field} entry={world.Resume.Entry} play_time={world.PlayTime}");
    }

    /// <summary>801cb304: the slot's file, its sum checked (801cb71c), restored over New Game's record (801e4d10) with every
    /// Gear record recalculated as the card load does; play time from data word 0.</summary>
    private XenoWorld ReadCardFile(int slot)
    {
        var path = SlotPath(slot);
        if (!File.Exists(path)) throw new IOException("This save slot is empty.");
        return ReadCard(File.ReadAllBytes(path), Disc);
    }

    /// <summary>801cb304's restore of one card block: the sum checked (801cb71c), the record restored over New Game's
    /// (801e4d10) with every Gear record recalculated as the card load does (its routines, not the shop's); play time from
    /// data word 0.</summary>
    public static XenoWorld ReadCard(byte[] file, XenoDisc disc)
    {
        if (file.Length != XenoMemoryCard.FileSize) throw new InvalidDataException("A Xenogears save is one 0x2000-byte card block.");
        var image = XenoNewGame.StateImage(disc).AsSpan(0, XenoMemoryCard.RecordSize).ToArray(); var record = (byte[])image.Clone();
        uint time = XenoMemoryCard.Unpack(file, record);
        var world = XenoSaveRecord.Read(record, XenoNames.Load(disc), DiscMenuCatalogs.For(disc).GearEquipment, image);
        world.PlayTime = time;
        return world;
    }
}
