// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>
/// The kernel block's New Game Gear records (state+978h, 0a4h bytes each, 20 Gears): the source of the record bytes no
/// routine ever writes (+0xf second gun, +0x74 power attribute). A <see cref="GearState"/> saved before those bytes were
/// typed reads them from here, so every campaign entry (New Game, disc saves, earlier campaign files) holds them without
/// its caller doing anything. Supplied by whatever reads the kernel block: New Game (XenoNewGame.StateImage), the disc
/// menu tables (MenuTables), every disc battle (BattleEncounterSource.Build) and a Gear catalogue (installed Defaults). Two sources must agree.
/// </summary>
public static class GearKernelRecords
{
    public const int Gears = 20, Records = 0x978, RecordSize = 0xa4;
    private static int[]? _attribute74, _secondGun;
    private static readonly object Lock = new();

    /// <summary>The kernel block image (directory 16 file 1).</summary>
    public static void Register(ReadOnlySpan<byte> kernel)
    {
        if (kernel.Length < Records + Gears * RecordSize) throw new ArgumentException("The kernel block is shorter than its Gear records.");
        int[] attribute74 = new int[Gears], secondGun = new int[Gears];
        for (int id = 0; id < Gears; id++) { attribute74[id] = kernel[Records + id * RecordSize + 0x74]; secondGun[id] = kernel[Records + id * RecordSize + 0xf]; }
        Register(attribute74, secondGun);
    }

    /// <summary>The same bytes as an installed Gear catalogue's Defaults carry them.</summary>
    public static void Register(int[] attribute74, int[] secondGun)
    {
        if (attribute74.Length != Gears || secondGun.Length != Gears) throw new ArgumentException("A kernel Gear source names the wrong number of Gears.");
        lock (Lock)
        {
            if (_attribute74 == null) { _attribute74 = attribute74; _secondGun = secondGun; return; }
            for (int id = 0; id < Gears; id++)
                if (_attribute74[id] != attribute74[id] || _secondGun![id] != secondGun[id])
                    throw new ArgumentException($"Two kernel sources disagree on Gear {id}'s +0xf/+0x74.");
        }
    }

    /// <summary>The kernel's byte for Gear <paramref name="id"/>, or <paramref name="absent"/> while no kernel block has been read
    /// or for a record that is no Gear (id outside 0..19); a rule that needs the byte refuses a negative value.</summary>
    private static int Read(int[]? table, int id, int absent) => table != null && (uint)id < Gears ? table[id] : absent;
    public static int Attribute74(int id, int absent = -1) => Read(_attribute74, id, absent);
    public static int SecondGun(int id, int absent = -1) => Read(_secondGun, id, absent);
}
