// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Tests.BattleFx;

/// <summary>`uses FIELD.BATTLE CHARACTERS`: the effect opcodes reachable from the banks one battle loads (the party
/// members' battle sprites and attack bundles, the enemy set's on-foot roster entries, the common bank).</summary>
internal static class BattleUses
{
    public static int Run(string image, string battle, string characters)
    {
        using var disc = XenoDisc.OpenImage(image);
        var parts = battle.Split('.'); int field = int.Parse(parts[0], CultureInfo.InvariantCulture), number = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var formation = new BattleFormation(BattleArenaSource.Formation(FieldArchive.Load(disc, field).Encounters, number));
        var banks = new List<EffectBank>();
        foreach (int character in characters.Split(',').Select(text => int.Parse(text, CultureInfo.InvariantCulture)))
        {
            banks.Add(new($"party.{character}", BattleSprites.Party(disc, character)));
            banks.Add(new($"attacks.{character}", BattleEffectBanks.PartyAttacks(disc, character)));
        }
        var roster = EnemySpriteRoster.Load(disc, formation.EnemySet);
        foreach (var entry in roster.Entries) if (!entry.Gear) banks.Add(new($"enemy.{formation.EnemySet}.{entry.Index}", roster.Drawing(entry.Index).Bank));
        banks.Add(new("common", BattleEffectBanks.Common(disc)));
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var bank in banks)
            foreach (var instruction in BattleEffectDecoder.Reachable(bank.Bank.Data, bank.Headers()).Values)
            {
                string key = instruction.Sub >= 0 ? $"{instruction.Opcode:x2} {instruction.Sub:x2}" : instruction.Opcode < 0x40 ? "draw" : $"{instruction.Opcode:x2}";
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        Console.WriteLine($"BATTLEFX_USES battle={battle} enemy_set={formation.EnemySet} banks={banks.Count} opcodes={counts.Count}");
        foreach (var (key, count) in counts.OrderByDescending(item => item.Value)) Console.WriteLine($"{key} {count}");
        return 0;
    }
}
