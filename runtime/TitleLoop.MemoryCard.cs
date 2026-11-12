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
        var disc = DiscFieldView.Discs(DiscRoot).Disc(1); const int discNumber = 1;
        world.Variables.Write(XenoMemoryCard.DiscWord - XenoSaveRecord.Variables, discNumber - 1);
        var record = XenoSaveRecord.Write(world);
        XenoMemoryCard.PrepareRecord(record, world.EnemySharedWords.AsSpan(0, XenoMemoryCard.EnemyWordCount), discNumber);
        // [800625a0]+0x33c+0x30: the menu's three party slots (0xff empty).
        Span<int> party = [0xff, 0xff, 0xff];
        if (MainMenu.IsOpen) for (int index = 0; index < 3; index++) party[index] = MainMenu.State.Party[index] < 0 ? 0xff : MainMenu.State.Party[index];
        else for (int index = 0; index < Math.Min(3, world.Roster.Active.Count); index++) party[index] = world.Roster.Active[index].Id;
        var location = XenoMemoryCard.Location(disc.DirectoryFile(XenoDisc.KernelDirectory, 11), world.Variables.Read(0, false));
        var icon = XenoDisc.Unpack(ResourceContainer.Split(disc.DirectoryFile(XenoDisc.KernelDirectory, -1))[0]);
        var file = XenoMemoryCard.Pack(record, world.PlayTime, slot, party, location, icon);
        string path = SlotPath(slot), folder = Path.GetDirectoryName(path)!; Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, "__tmp_file");
        File.WriteAllBytes(temporary, file); File.Move(temporary, path, true);
        world.RecordCarried = record;
        GD.Print($"DISC_MENUS saved slot={slot + 1} file={XenoMemoryCard.FileName(slot)} bytes={file.Length} field={world.Resume.Field} entry={world.Resume.Entry} play_time={world.PlayTime}");
    }

    /// <summary>801cb304: the slot's file, its sum checked (801cb71c), restored over New Game's record (801e4d10) with every
    /// held Gear recalculated from its parts; play time from data word 0.</summary>
    private XenoWorld ReadCardFile(int slot)
    {
        var path = SlotPath(slot);
        if (!File.Exists(path)) throw new IOException("This save slot is empty.");
        var file = File.ReadAllBytes(path);
        if (file.Length != XenoMemoryCard.FileSize) throw new InvalidDataException("A Xenogears save is one 0x2000-byte card block.");
        var disc = DiscFieldView.Discs(DiscRoot).Disc(1);
        var record = XenoNewGame.StateImage(disc).AsSpan(0, XenoMemoryCard.RecordSize).ToArray();
        uint time = XenoMemoryCard.Unpack(file, record);
        var world = XenoSaveRecord.Read(record, XenoNames.Load(disc), DiscMenuCatalogs.For(disc).GearEquipment);
        world.PlayTime = time;
        return world;
    }
}
