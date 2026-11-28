// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>
/// The drawings of an enemy set (directory 13 file 2s+1, the roster the battle loader walks at 801e6314): u8 entry count,
/// u8 first texture column, then twelve-byte entries from +8 (u32 control offset, u32 atlas word, u8 Gear byte, ...,
/// u8 default animation at +11). An on-foot entry's control offset starts its sprite bank; an atlas word of 8 or more
/// is a strip table (u32 count, u32 offsets, each strip u16 width/height then 16-bit words) loaded at the next free
/// 64-pixel columns from (320 + first column * 64, 256), wrapping after x 704; a smaller atlas word reuses the pictures
/// of that earlier entry. A Gear entry takes the next column for its model (801e644c) and has no sprite bank here.
/// </summary>
public sealed class EnemySpriteRoster
{
    public sealed record Entry(int Index, bool Gear, int Control, (int X, int Y) Origin, int DefaultAnimation);
    public required byte[] Data { get; init; }
    public required PsxVram Vram { get; init; }
    public required IReadOnlyList<Entry> Entries { get; init; }

    /// <summary>The set's roster; its atlas strips are written into <paramref name="vram"/> (the battle's one VRAM) or, without
    /// one, into a VRAM of its own.</summary>
    public static EnemySpriteRoster Load(XenoDisc disc, int enemySet, PsxVram? vram = null) => Read(disc.DirectoryFile(BattleSource.EnemyDirectory, enemySet * 2 + 1), vram);

    public static EnemySpriteRoster Read(byte[] data, PsxVram? vram = null)
    {
        if (data.Length < 8) throw new InvalidDataException("Truncated battle sprite roster.");
        int count = data[0], column = data[1];
        if (count is < 1 or > 8 || 8 + count * 12 > data.Length) throw new InvalidDataException($"Invalid battle sprite roster count {count}.");
        vram ??= new PsxVram(); var origins = new List<(int, int)>(); var entries = new List<Entry>(); int x = column * 64 + 320;
        for (int index = 0; index < count; index++)
        {
            int at = 8 + index * 12, control = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at)), atlas = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 4));
            bool gear = data[at + 8] != 0; int animation = data[at + 11];
            if (gear) { if (atlas > 7) x += 64; entries.Add(new(index, true, control, default, animation)); continue; }
            if (control < 8 + count * 12 || control >= data.Length) throw new InvalidDataException($"Enemy sprite entry {index} control offset {control:#x} is outside the roster.");
            (int, int) origin;
            if (atlas > 7)
            {
                if (atlas < 8 + count * 12 || atlas > data.Length - 4) throw new InvalidDataException($"Enemy sprite entry {index} atlas offset {atlas:#x} is outside the roster.");
                int strips = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(atlas));
                if (strips is < 1 or > 16 || atlas + 4 + strips * 4 > data.Length) throw new InvalidDataException($"Enemy sprite entry {index} has {strips} atlas strips.");
                origin = (x, 256);
                for (int strip = 0; strip < strips; strip++)
                {
                    int offset = atlas + BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(atlas + 4 + strip * 4));
                    if (offset < atlas + 4 + strips * 4 || offset > data.Length - 4) throw new InvalidDataException($"Enemy atlas strip {strip} offset is outside the roster.");
                    int width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset)), height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 2)), left = x + strip * 64;
                    if (width == 0 || height == 0 || left + width > PsxVram.Width || height > 256 || offset + 4 + width * height * 2 > data.Length) throw new InvalidDataException($"Enemy atlas strip {strip} exceeds its texture page.");
                    vram.Write(left, 256, width, height, data.AsSpan(offset + 4, width * height * 2));
                }
                origins.Add(origin); x += strips * 64; if (x > 704) x = 0;
            }
            else
            {
                if (atlas >= origins.Count) throw new InvalidDataException($"Enemy sprite entry {index} reuses atlas {atlas}, which is not loaded.");
                origin = origins[atlas];
            }
            entries.Add(new(index, false, control, origin, animation));
        }
        return new() { Data = data, Vram = vram, Entries = entries };
    }

    /// <summary>The sprite bank and picture sheet of an on-foot enemy type.</summary>
    public (SpriteBank Bank, SpriteSheet Sheet) Drawing(int type)
    {
        if ((uint)type >= Entries.Count) throw new InvalidDataException($"Enemy type {type} exceeds the set's {Entries.Count} drawings.");
        var entry = Entries[type]; if (entry.Gear) throw new InvalidDataException($"Enemy type {type} is a Gear; its body is a rig.");
        return (new SpriteBank(Data[entry.Control..]), new SpriteSheet(Vram, entry.Origin));
    }
}

/// <summary>The party's battle drawings: directory 45, one file per character in the order 1, 2, 4, 3, 5..11 (the
/// battle sprite loader's table; character 0 is file 1), numbered from the directory's file 2.</summary>
public static class BattleSprites
{
    public const int Directory = 45;
    private static readonly int[] PartyFiles = [1, 2, 4, 3, 5, 6, 7, 8, 9, 10, 11];
    public static int PartyFile(int character) => (uint)character < PartyFiles.Length ? PartyFiles[character] - 2 : throw new ArgumentOutOfRangeException(nameof(character));
    public static SpriteBank Party(XenoDisc disc, int character) => new(disc.DirectoryFile(Directory, PartyFile(character)));
}
