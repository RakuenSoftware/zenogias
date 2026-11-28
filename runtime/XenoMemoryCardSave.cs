// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>The save from the campaign (its record writer lives with the game, not with the codec's battle-test users).</summary>
public static partial class XenoMemoryCard
{
    /// <summary>
    /// File / Save (801cbd90) of <paramref name="world"/> on disc <paramref name="discNumber"/>: 801cba4c writes the enemy-AI
    /// words and the disc into the live record (variable 0xa4 = disc - 1), the record is packed with the menu's party
    /// summary (<paramref name="party"/>, [800625a0]+0x33c+0x30, 0xff empty), the location line of variable 0 (kernel
    /// directory 16 file 11) and the bundle icon (kernel directory 16 file -1, member 0). Returns the card file;
    /// <paramref name="record"/> is the record as packed.
    /// </summary>
    public static byte[] Save(Xeno.Disc.XenoDisc disc, XenoWorld world, ReadOnlySpan<int> party, int slot, int discNumber, out byte[] record)
    {
        world.Variables.Write(DiscWord - XenoSaveRecord.Variables, discNumber - 1);
        record = XenoSaveRecord.Write(world);
        // The running game holds the name slots as bytes (New Game 8001b970 converts the kernel's codes with 80033b34) and
        // 801cba4c converts them back with 80033c20; the port keeps the code form, so a slot is taken through both.
        var system = Xeno.Disc.ResourceContainer.Split(Xeno.Disc.XenoDisc.Unpack(disc.DirectoryFile(1, 5)));
        var codes = new XenoNameCodes(system[27], Xeno.Disc.XenoFont.Load(disc).Lead); var bytes = new byte[XenoNameCodes.SlotBytes];
        for (int nameSlot = 0; nameSlot < Xeno.Disc.XenoNames.Slots; nameSlot++)
        {
            var name = record.AsSpan(nameSlot * XenoNameCodes.SlotBytes, XenoNameCodes.SlotBytes);
            codes.ToBytes(name, bytes); codes.ToCodes(bytes, name);
        }
        PrepareRecord(record, world.EnemySharedWords.AsSpan(0, EnemyWordCount), discNumber);
        var location = Location(disc.DirectoryFile(Xeno.Disc.XenoDisc.KernelDirectory, 11), world.Variables.Read(0, false));
        var icon = Xeno.Disc.XenoDisc.Unpack(Xeno.Disc.ResourceContainer.Split(disc.DirectoryFile(Xeno.Disc.XenoDisc.KernelDirectory, -1))[0]);
        return Pack(record, world.PlayTime, slot, party, location, icon);
    }

}
