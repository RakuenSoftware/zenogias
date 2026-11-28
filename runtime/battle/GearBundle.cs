// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>
/// A Gear effect bundle (Gear opcode 04, 800ab1fc): directory 2ah file 800c3530[index] + argument (80028470(28h, 2) selects
/// directory 28h + 2,
/// 800288ec / 800295d8; file numbers counted from 2 as the disc's tables are), a resource container relocated by
/// 8003342c. Part 0 (word +4) is laid out as a rig's animation table: entry 0 the pose container (+18 once prepared: poses 40h..,
/// entry n-40h, 800af518), entries 1.. the programs of animations 50h.. (800aa934: [+0c +4] word n-4eh). Part 1 (word +8, kept at +b4)
/// holds the drawing resources: entry 0 the texture (80022224 at (380h,100h)/(0,1d0h)), entry 1 the sound set (seds,
/// 80038428 unless 8003864c finds it), entry 4 the palette upload (8002dde4).
/// </summary>
public sealed class GearBundle
{
    public const int Directory = 0x2a;
    public const uint IndexTable = 0x800c3530;
    public required int File { get; init; }
    public required byte[][] Parts { get; init; }
    /// <summary>Part 0's entries: 0 the poses, n the program of animation 4fh + n.</summary>
    public required byte[][] Animation { get; init; }
    /// <summary>05 ran (800ab2c4..800ab41c: +b4, +18 set).</summary>
    public bool Prepared;
    /// <summary>+63: the sound set was registered by the prepare.</summary>
    public bool SoundsRegistered;

    /// <summary>Part 1's entries (empty when the bundle has none).</summary>
    public byte[][] Drawing => Parts.Length > 1 && Parts[1].Length >= 4 ? ResourceContainer.Split(Parts[1], 0) : [];

    /// <summary>800ab1fc: the bundle of index <paramref name="index"/> (s16) and argument.</summary>
    public static GearBundle Load(XenoDisc disc, byte[] overlay, int index, int argument)
    {
        int at = checked((int)(IndexTable - GearRigSource.BattleOverlayBase)) + (short)index;
        if (at < 0 || at >= overlay.Length) throw new GearProgramException($"Gear 04: bundle index {index} reads 800c3530+{index} outside the battle overlay.");
        int file = overlay[at] + (argument & 0xff);
        byte[] data;
        try { data = disc.DirectoryFile(Directory, file - 2); }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or IndexOutOfRangeException) { throw new GearProgramException($"Gear 04: bundle file {file} of directory 2ah: {error.Message}"); }
        byte[][] parts;
        try { parts = ResourceContainer.Split(data); }
        catch (InvalidDataException error) { throw new GearProgramException($"Gear 04: bundle file {file} of directory 2ah (index {index}, argument {argument}, {data.Length} bytes, head {Convert.ToHexString(data, 0, Math.Min(16, data.Length))}): {error.Message}"); }
        if (parts.Length < 2 || parts[0].Length < 8) throw new GearProgramException($"Gear 04: bundle file {file} has {parts.Length} parts; part 0 (the animation table) is missing.");
        return new GearBundle { File = file, Parts = parts, Animation = ResourceContainer.Split(parts[0]) };
    }

    /// <summary>Pose n (40h..fdh) from the prepared pose container (+18, entry n-40h).</summary>
    public byte[] Pose(int pose)
    {
        if (!Prepared) throw new GearProgramException($"Gear bundle {File}: pose {pose:x2} before 05 prepared it (+18 is 0).");
        // 800af638: word [+18 + 4 + (pose - 40h)*4], the relocated pointer (slots sharing an offset name the same record).
        int entry = pose - 0x40;
        return (Animation[0].Length >= 4 ? ResourceContainer.At(Animation[0], entry) : null) is { Length: > 0 } record ? record
            : throw new GearProgramException($"Gear bundle {File} has no pose {pose:x2}.");
    }

    /// <summary>Animation n (50h..) of the bundle: part 1 entry n-4fh; null for an empty or missing entry.</summary>
    public byte[]? Program(int animation)
    {
        int entry = animation - 0x4f;
        return (uint)entry < (uint)Animation.Length && entry > 0 && Animation[entry].Length > 0 ? Animation[entry] : null;
    }
}
