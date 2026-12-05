// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>
    /// The save record this campaign came from (0x2358 bytes at 8006d634: New Game's kernel image 16/1, or a loaded card's
    /// record). Only bytes no typed owner holds are taken from it when the campaign is written back
    /// (<see cref="XenoSaveRecord.Write"/>); every typed field is written over it.
    /// </summary>
    public byte[]? RecordCarried;

    /// <summary>Character record +0 in the save record (0xa4 bytes each, eleven of them; the Gear records follow at +0x978).</summary>
    public const int CharacterRecords = 0x26c, CharacterRecordSize = 0xa4;

    /// <summary>The campaign's byte at a save-record offset (the memory image of the same layout, 8006d634 + offset, as the map
    /// program reads it): a roster character's Gear byte (record +0xa0) from its typed owner; a byte of a loaded Gear record
    /// below +0xa0 (its typed fields, <see cref="XenoSaveRecord"/>) is refused here; any other byte comes from the record the
    /// campaign carries, which keeps every byte no typed owner holds. With no carried record it is refused.</summary>
    public byte CampaignByte(int offset)
    {
        if ((uint)offset >= XenoMemoryCard.RecordSize) throw new ArgumentOutOfRangeException(nameof(offset), offset, "The campaign record is 0x2358 bytes.");
        int gears = XenoMemoryCard.GearRecords, size = XenoMemoryCard.GearRecordSize;
        if (offset >= CharacterRecords && offset < gears && (offset - CharacterRecords) % CharacterRecordSize == 0xa0 && Roster.TryGet((offset - CharacterRecords) / CharacterRecordSize, out var member))
            return member.Gear.Id < 0 ? (byte)0xff : (byte)member.Gear.Id;
        if (offset >= gears && offset < gears + Gears.Length * size && GearRecordLoaded((offset - gears) / size) && (offset - gears) % size < 0xa0)
            throw new InvalidOperationException($"Campaign byte {offset:x} lies in the typed fields of Gear record {(offset - gears) / size}.");
        return RecordCarried is { } carried ? carried[offset] : throw new InvalidOperationException($"The campaign holds no byte at record offset {offset:x} (memory {0x8006d634 + offset:x8}): no typed field and no carried record.");
    }
}

