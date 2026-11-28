// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Tests.GearVm;

/// <summary>`setupheap ORACLE.json FIELD FORMATION`: each Gear set-up (800a8bf0) of a retail battle start
/// (retail/retail_battle_heap.py) against <see cref="GearSetupHeap"/>: from the heap retail had when the set-up began (its
/// block list), every allocation's address, size and mode, then the whole block list afterwards. The rig of each set-up
/// is the party Gear or the battle's enemy Gear whose skeleton and model sizes it allocated.</summary>
internal static class SetupHeapCases
{
    private static readonly HashSet<string> Sites = ["800a8c8c", "800a8e50", "8009ebe0", "8009ecfc", "8002cb84", "8002c92c", "800aa708", "800a915c", "800a91f8", "800a94b8"];

    public static int Run(string path, int field, int formation, string image = "/home/virant/dev/wol/xeno/disc1.bin")
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var events = document.RootElement.GetProperty("events").EnumerateArray().ToList();
        using var disc = XenoDisc.OpenImage(image);
        var overlay = XenoDisc.Unpack(disc.DirectoryFile(GearRigSource.BattleOverlayDirectory, GearRigSource.BattleOverlayFile));
        var rigs = new List<(string Name, GearRigData Rig)>();
        for (int gear = 0; gear < 16; gear++) { try { rigs.Add(($"party Gear {gear}", GearRigSource.PartyGear(disc, overlay, gear))); } catch (Exception) { } }
        int set = new BattleFormation(BattleArenaSource.Formation(FieldArchive.Load(disc, field).Encounters, formation)).EnemySet;
        foreach (var (type, owner) in GearRigSource.EnemyGearModels(disc.DirectoryFile(GearRigSource.EnemyDirectory, set * 2 + 1)))
            rigs.Add(($"enemy set {set} type {type}", GearRigSource.EnemyGear(disc, set, owner)));
        int setups = 0, matched = 0, failed = 0, allocations = 0;
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e.GetProperty("op").GetString() != "heap" || !e.TryGetProperty("at", out var at) || at.GetString() != "setup") continue;
            setups++;
            // The set-up's allocations: from its controller to the object table taken again (after 8009f81c's free).
            var retail = new List<(string Site, uint Address, uint Size, int Mode)>(); bool freedTable = false; int end = i + 1;
            for (; end < events.Count; end++)
            {
                var x = events[end]; string op = x.GetProperty("op").GetString()!;
                if (op == "heap" && x.TryGetProperty("at", out var a2) && a2.GetString() == "setup") break;
                if (op == "free" && x.GetProperty("ra").GetString() == "8009f81c") freedTable = true;
                if (op != "alloc" || !Sites.Contains(x.GetProperty("ra").GetString()!)) continue;
                retail.Add((x.GetProperty("ra").GetString()!, Convert.ToUInt32(x.GetProperty("at").GetString(), 16), x.GetProperty("size").GetUInt32(), x.GetProperty("mode").GetInt32()));
                if (freedTable && x.GetProperty("ra").GetString() == "8009ebe0") { end++; break; }
            }
            uint skeletonSize = retail.FirstOrDefault(r => r.Site == "8009ecfc").Size, copySize = retail.FirstOrDefault(r => r.Site == "800a8e50").Size;
            var candidates = rigs.Where(r => (r.Rig.Bones.Length + 1) * GearSkeleton.RecordSize == skeletonSize && r.Rig.ModelParts.Length > 1 && r.Rig.ModelParts[1].Length == copySize).ToList();
            if (candidates.Count == 0) { Console.WriteLine($"SETUP {setups}: skeleton {skeletonSize:x} model {copySize:x}: no party or battle enemy rig matches (not compared)"); continue; }
            matched++;
            var (name, rig) = candidates[0];
            var blocks = e.GetProperty("blocks").EnumerateArray().Select(b => (Convert.ToUInt32(b[0].GetString(), 16), Convert.ToUInt32(b[1].GetString(), 16), Convert.ToUInt32(b[2].GetString(), 16)));
            var heap = KernelHeap.FromBlocks(blocks, e.GetProperty("tag").GetInt32(), e.GetProperty("dirty").GetUInt32() != 0);
            string? failure = null;
            GearSetupHeap? mine = null;
            // 800a8bf0's flags (a1, recorded at its entry): 2 keeps the model where it is, 40h draws without the packet mode.
            int flags = 0;
            for (int back = i - 1; back >= 0; back--) if (events[back].GetProperty("op").GetString() == "setupcall") { flags = events[back].GetProperty("flags").GetInt32(); break; }
            try { mine = GearSetupHeap.SetUp(heap, rig, GearSkeleton.FromRig(rig), name, (flags & 0x40) != 0 ? 0 : 2, (flags & 2) == 0); }
            catch (Exception error) { failure = error.Message; }
            if (mine != null)
            {
                var model = mine.Blocks.Select(b => (b.Address, b.Size, b.Mode)).ToList();
                var expected = retail.Select(r => (r.Address, r.Size, r.Mode)).ToList();
                allocations += expected.Count;
                int k = 0; while (k < Math.Min(model.Count, expected.Count) && model[k] == expected[k]) k++;
                if (k < model.Count || k < expected.Count)
                    failure = $"allocation {k}: mine {(k < model.Count ? $"{model[k].Address:x8} {model[k].Size:x} m{model[k].Mode} {mine.Blocks[k].Role}" : "none")} retail {(k < expected.Count ? $"{expected[k].Address:x8} {expected[k].Size:x} m{expected[k].Mode} {retail[k].Site}" : "none")} ({model.Count} / {expected.Count})";
            }
            if (mine != null && rig.Bones.Length + 1 < 66)
            {
                // 245.12's read: skeleton record 66's +2c (800ae42c), past this skeleton.
                uint read = mine.Skeleton + 66 * GearSkeleton.RecordSize + 0x2c;
                var block = mine.Blocks.Where(b => b.Address <= read).OrderBy(b => b.Address).LastOrDefault();
                heap.ByteAt(read, out string writer);
                Console.WriteLine($"SETUP {setups} {name}: record 66 +2c at {read:x8}: {writer} +{read - block.Address:x}");
            }
            if (mine != null && mine.Blocks.FindIndex(b => b.Role == "emitters") is int emitters and >= 0)
            {
                // 800ae824 -> 800a3484 with an emitter index at or past +10c: the -1 store lands past the emitter block.
                var (_, start, size, _, _) = mine.Blocks[emitters];
                for (uint index = size / 0x70; index < size / 0x70 + 2; index++)
                {
                    uint store = start + 0x70 * index;
                    var block = mine.Blocks.Where(b => b.Address <= store).OrderBy(b => b.Address).Last();
                    heap.ByteAt(store, out string writer);
                    Console.WriteLine($"SETUP {setups} {name}: emitter {index} store (800a3484) at {store:x8}: {writer} (+{store - block.Address:x} from {block.Role})");
                }
            }
            Console.WriteLine($"SETUP {setups} {name} flags {flags:x}: {retail.Count} allocations, skeleton at {retail.FirstOrDefault(r => r.Site == "8009ecfc").Address:x8}: {failure ?? "match"}");
            if (failure != null) failed++;
        }
        Console.WriteLine($"GEARVM_SETUP_HEAP setups={setups} compared={matched} failed={failed} allocations={allocations}");
        return failed == 0 && matched > 0 ? 0 : 1;
    }
}
