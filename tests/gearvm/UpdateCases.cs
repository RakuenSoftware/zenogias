// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.GearVm;

/// <summary>`updates FILE`: each retail case of the track engine (retail/retail_update_cases.py: one 800a0838 update in the
/// MIPS sandbox) run through <see cref="Xeno.Battle.GearVm.UpdateTracks"/> on the same skeleton, pool and stream data; the
/// returned flags, the skeleton records (pointers as track indices), the pool records (stream pointers as offsets) and the
/// pool hint must match.</summary>
internal static class UpdateCases
{
    private const uint Pool = 0x801a8000, Skeleton = 0x80181000, Data = 0x801c0000;

    private sealed class Host : IGearHost
    {
        public (int Triangle, int Height) Ground(int x, int y, int z, int hint) => throw new InvalidOperationException("no ground in an update case");
        public int Random() => throw new InvalidOperationException("no random in an update case");
        public int FollowGround(GearController controller, int x, int y, int z) => throw new InvalidOperationException("no ground in an update case");
        public int LandingGround(GearController controller, int x, int z) => throw new InvalidOperationException("no landing in an update case");
    }

    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0; var kinds = new SortedDictionary<string, int>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            total++;
            int count = item.GetProperty("count").GetInt32(), size = item.GetProperty("poolsize").GetInt32();
            var raw = Convert.FromHexString(item.GetProperty("skel").GetString()!);
            var skeleton = new GearSkeleton(count); raw.CopyTo(skeleton.Records, 0);
            var data = Convert.FromHexString(item.GetProperty("data").GetString()!);
            var poolBytes = Convert.FromHexString(item.GetProperty("pool").GetString()!);
            var pool = new GearTrackPool(size) { Hint = item.GetProperty("hint").GetInt32() };
            foreach (var t in pool.Tracks) Array.Copy(poolBytes, t.Index * GearTrack.RecordSize, t.Record, 0, GearTrack.RecordSize);
            for (int r = 0; r < count; r++)
                for (int channel = 0; channel < 3; channel++)
                {
                    uint pointer = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(r * GearSkeleton.RecordSize + 0x70 + channel * 4));
                    if (pointer == 0) continue;
                    var t = pool.Tracks[(pointer - Pool) / GearTrack.RecordSize]; skeleton.Tracks[r, channel] = t;
                    kinds[$"{channel}.{t.Kind}"] = kinds.GetValueOrDefault($"{channel}.{t.Kind}") + 1;
                    if (channel < 2 && t.Kind < 3)
                    {
                        t.Data = data; t.DataStart = (int)(t.S32(4) - Data); t.DataCursor = (int)(t.S32(8) - Data);
                    }
                }
            var vm = new Xeno.Battle.GearVm(new Host()) { TrackPool = pool, Arctangent = GearCases.Arctangent.Value };
            var differences = new List<string>(); int flags = 0;
            try { flags = vm.UpdateTracks(skeleton, item.GetProperty("group").GetInt32(), item.GetProperty("scale").GetInt32()); }
            catch (GearProgramException error) { differences.Add("refused: " + error.Message); }
            if (differences.Count == 0)
            {
                if ((uint)flags != item.GetProperty("flags").GetUInt32()) differences.Add($"flags {flags:x}!={item.GetProperty("flags").GetUInt32():x}");
                var expected = Convert.FromHexString(item.GetProperty("skel_after").GetString()!);
                for (int r = 0; r < count; r++)
                {
                    for (int channel = 0; channel < 3; channel++)
                    {
                        uint have = skeleton.Tracks[r, channel] is { } t ? Pool + (uint)(t.Index * GearTrack.RecordSize) : 0;
                        BinaryPrimitives.WriteUInt32LittleEndian(skeleton.Records.AsSpan(r * GearSkeleton.RecordSize + 0x70 + channel * 4), have);
                    }
                }
                differences.AddRange(Enumerable.Range(0, expected.Length).Where(i => expected[i] != skeleton.Records[i]).Select(i => $"r{i / GearSkeleton.RecordSize}+{i % GearSkeleton.RecordSize:x2} {skeleton.Records[i]:x2}!={expected[i]:x2}"));
                var poolAfter = Convert.FromHexString(item.GetProperty("pool_after").GetString()!);
                foreach (var t in pool.Tracks)
                {
                    var mine = (byte[])t.Record.Clone();
                    if (t.Data.Length > 0) { BinaryPrimitives.WriteUInt32LittleEndian(mine.AsSpan(4), Data + (uint)t.DataStart); BinaryPrimitives.WriteUInt32LittleEndian(mine.AsSpan(8), Data + (uint)t.DataCursor); }
                    for (int b = 0; b < GearTrack.RecordSize; b++)
                        if (mine[b] != poolAfter[t.Index * GearTrack.RecordSize + b]) { differences.Add($"track {t.Index} kind {t.Kind}+{b:x2} {mine[b]:x2}!={poolAfter[t.Index * GearTrack.RecordSize + b]:x2}"); break; }
                }
                var header = Convert.FromHexString(item.GetProperty("header_after").GetString()!);
                if (BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4)) != pool.Hint) differences.Add($"hint {pool.Hint}");
            }
            if (differences.Count > 0) { failed++; if (failed <= 20) Console.WriteLine($"FAIL case {total - 1}: {string.Join(", ", differences.Take(8))}"); }
        }
        Console.WriteLine($"GEARVM_UPDATES cases={total} failed={failed} channel.kind=" + string.Join(' ', kinds.Select(k => $"{k.Key}:{k.Value}")));
        return failed == 0 ? 0 : 1;
    }
}
