// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>A rig's animation programs (part n+1 of its animation resource's second-to-last part = animation n).</summary>
public sealed record GearProgramSet(string Name, byte[][] Programs);

/// <summary>
/// Where Gear action/animation programs live (the loaders <see cref="GearRigSource"/> follows): field rigs (directory 4
/// file 0x6ba+2r), party Gears' battle banks (battle overlay table 800c3508, directory 41) and enemy-set Gears
/// (directory 13 file 2s+1, the roster entry's control offset; 801e6314's sharing rule).
/// </summary>
public static class GearPrograms
{
    public static IEnumerable<GearProgramSet> All(XenoDisc disc, Action<string, string>? refused = null)
    {
        var sets = new List<GearProgramSet>();
        void Try(string name, Func<byte[]> animation)
        {
            try
            {
                var parts = GearRigSource.AnimationParts(animation());
                sets.Add(new(name, parts.Length > 1 ? parts[1..] : []));
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or IndexOutOfRangeException) { refused?.Invoke(name, error.Message); }
        }
        for (int rig = 0; rig < GearRigSource.Count; rig++) { int r = rig; Try($"field.{r}", () => disc.DirectoryFile(XenoDisc.FileTableDirectory, GearRigSource.AnimationFile + r * 2)); }
        var overlay = XenoDisc.Unpack(disc.DirectoryFile(GearRigSource.BattleOverlayDirectory, GearRigSource.BattleOverlayFile));
        int table = checked((int)(GearRigSource.PartyGearTable - GearRigSource.BattleOverlayBase));
        for (int gear = 0; table + gear * 2 < overlay.Length && gear < 32; gear++)
        {
            int start = overlay[table + gear * 2]; if (start == 0) continue;
            int file = start; Try($"party.{gear}", () => disc.DirectoryFile(GearRigSource.PartyGearDirectory, file));
        }
        int enemySets = BattleEffectBanks.DirectorySize(disc, GearRigSource.EnemyDirectory) / 2;
        for (int set = 0; set < enemySets; set++)
        {
            byte[] roster; Dictionary<int, int> models;
            try { roster = disc.DirectoryFile(GearRigSource.EnemyDirectory, set * 2 + 1); models = GearRigSource.EnemyGearModels(roster); }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or IndexOutOfRangeException) { refused?.Invoke($"enemy.{set}", error.Message); continue; }
            foreach (var (entry, owner) in models)
            {
                if (entry != owner) continue;
                int control = BinaryPrimitives.ReadInt32LittleEndian(roster.AsSpan(8 + entry * 12));
                Try($"enemy.{set}.{entry}", () => roster[control..]);
            }
        }
        return sets;
    }
}
