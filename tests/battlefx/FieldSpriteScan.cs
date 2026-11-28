// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Tests.BattleFx;

/// <summary>`fieldsprites`: every animation program of every field archive's sprite banks (section 3) on both discs,
/// decoded from each animation header (800245d8) and following jumps, calls and children, as the kernel step 800248d4 runs
/// them outside a battle; per opcode: count, where, and whether the one sprite interpreter has its kernel-step handler.</summary>
internal static class FieldSpriteScan
{
    public static int Run(string[] discs)
    {
        var usage = new SortedDictionary<int, (int Count, SortedSet<string> Where)>(); var stops = new List<string>();
        int banks = 0, headers = 0, instructions = 0;
        for (int number = 1; number <= discs.Length; number++)
        {
            using var disc = XenoDisc.OpenImage(discs[number - 1]);
            int fields = FieldArchive.FieldCount(disc);
            for (int field = 0; field < fields; field++)
            {
                FieldArchive archive;
                try { archive = FieldArchive.Load(disc, field); } catch (Exception) { continue; }
                var section = archive.SpriteBanks; if (section.Length == 0) continue;
                var members = FieldArchive.Members(section);
                for (int member = 0; member < members.Count; member++)
                {
                    SpriteBank bank;
                    try { bank = new SpriteBank(members[member].ToArray()); } catch (Exception error) { stops.Add($"{number}:{field}.{member}: bank: {error.Message}"); continue; }
                    banks++; var seen = new HashSet<int>();
                    for (int animation = 0; animation < bank.AnimationCount; animation++)
                    {
                        headers++;
                        try
                        {
                            foreach (var (at, instruction) in BattleEffectDecoder.Reachable(bank.Data, [bank.AnimationHeader(animation)]))
                            {
                                if (!seen.Add(at)) continue;
                                instructions++; int key = instruction.Opcode < 0x40 ? instruction.Opcode & 0x30 : instruction.Opcode;
                                if (!usage.TryGetValue(key, out var entry)) usage[key] = entry = (0, new SortedSet<string>(StringComparer.Ordinal));
                                entry.Count++; if (entry.Where.Count < 6) entry.Where.Add($"{number}:{field}.{member}.{animation}");
                                usage[key] = entry;
                            }
                        }
                        catch (Exception error) when (error is InvalidDataException or ArgumentException) { stops.Add($"{number}:{field}.{member}.{animation}: {error.Message}"); }
                    }
                }
            }
        }
        int implemented = 0, covered = 0;
        foreach (var (op, (count, where)) in usage)
        {
            bool done = BattleEffectVm.KernelStepImplemented(op);
            if (done) { implemented++; covered += count; }
            Console.WriteLine($"FIELD_SPRITE_OP {op:x2} {(done ? "yes" : "NO ")} {count,6} {string.Join(' ', where)}");
        }
        foreach (string stop in stops.Take(20)) Console.WriteLine($"FIELD_SPRITE_STOP {stop}");
        Console.WriteLine($"FIELD_SPRITES banks={banks} animations={headers} instructions={instructions} opcodes={usage.Count} implemented={implemented} covered_instructions={covered} stops={stops.Count}");
        return implemented == usage.Count ? 0 : 1;
    }
}
