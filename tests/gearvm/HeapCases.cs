// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using Xeno.Battle;

namespace Xeno.Tests.GearVm;

/// <summary>`heap FILE`: the kernel heap (KernelHeap) against retail operation lists run on the executable's heap code
/// (retail/retail_heap_cases.py): each operation's result and the whole block list (data address, next, flags) after it.</summary>
internal static class HeapCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int total = 0, failed = 0, steps = 0; var kinds = new SortedDictionary<string, int>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            total++;
            var heap = new KernelHeap(item.GetProperty("start").GetUInt32(), item.GetProperty("end").GetUInt32(), static _ => 0) { OutOfMemoryAnswersZero = true };
            string? failure = null; int index = 0;
            foreach (var step in item.GetProperty("steps").EnumerateArray())
            {
                string kind = step.GetProperty("kind").GetString()!; uint ra = step.GetProperty("ra").GetUInt32(); steps++;
                kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
                uint expected = step.GetProperty("result").GetUInt32(); uint? mine = null;
                try
                {
                    switch (kind)
                    {
                        case "tag": heap.Tag = step.GetProperty("value").GetInt32(); break;
                        case "kind": heap.Kind = step.GetProperty("value").GetInt32(); break;
                        case "alloc": mine = heap.Allocate(step.GetProperty("size").GetUInt32(), step.GetProperty("mode").GetInt32(), ra, null); break;
                        case "free": mine = unchecked((uint)heap.Free(step.GetProperty("block").GetUInt32())); break;
                        case "lock": heap.Lock(step.GetProperty("block").GetUInt32()); mine = heap.FlagsOf(step.GetProperty("block").GetUInt32() - 8); break;
                        case "unlock": heap.Unlock(step.GetProperty("block").GetUInt32()); mine = heap.FlagsOf(step.GetProperty("block").GetUInt32() - 8); break;
                        case "shrink": mine = heap.Shrink(step.GetProperty("block").GetUInt32(), step.GetProperty("size").GetUInt32()); break;
                        case "restart": heap.Restart(step.GetProperty("start").GetUInt32()); break;
                        case "freetag": heap.FreeTag(step.GetProperty("value").GetInt32()); break;
                        default: throw new InvalidDataException($"Unknown heap step {kind}.");
                    }
                }
                catch (Exception error) { failure = $"step {index} {kind}: {error.Message}"; break; }
                if (mine is uint m && m != expected) { failure = $"step {index} {kind}: result {m:x8} != {expected:x8}"; break; }
                var blocks = step.GetProperty("blocks").EnumerateArray().Select(b => (b[0].GetUInt32(), b[1].GetUInt32(), b[2].GetUInt32())).ToList();
                var model = heap.Blocks().ToList();
                if (model.Any(b => b.Known != 0xffffffff)) { failure = $"step {index} {kind}: flags not all known"; break; }
                var mineBlocks = model.Select(b => (b.Header + 8, b.Next, b.Flags)).ToList();
                if (!blocks.SequenceEqual(mineBlocks))
                {
                    int at = 0; while (at < Math.Min(blocks.Count, mineBlocks.Count) && blocks[at] == mineBlocks[at]) at++;
                    string Show(List<(uint, uint, uint)> list) => at < list.Count ? $"{list[at].Item1:x8} {list[at].Item2:x8} {list[at].Item3:x8}" : "end";
                    failure = $"step {index} {kind}: block {at}: mine {Show(mineBlocks)} retail {Show(blocks)} ({mineBlocks.Count} / {blocks.Count} blocks)"; break;
                }
                if (heap.Dirty != (step.GetProperty("dirty").GetUInt32() != 0)) { failure = $"step {index} {kind}: dirty {heap.Dirty}"; break; }
                index++;
            }
            if (failure == null) continue;
            failed++; if (failed <= 20) Console.WriteLine($"FAIL case {total - 1}: {failure}");
        }
        Console.WriteLine($"GEARVM_HEAP cases={total} failed={failed} steps={steps} " + string.Join(' ', kinds.Select(k => $"{k.Key}:{k.Value}")));
        return failed == 0 ? 0 : 1;
    }
}
