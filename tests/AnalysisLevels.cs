// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests;

/// <summary>
/// ANALYSIS ONLY (rehearsals and planning tables, never a route result): raises characters to a level through the
/// original Result stages instead of writing stats. One encounter of <paramref name="field"/>.<paramref name="formation"/>
/// is opened on the campaign, each listed character is given the experience the threshold table asks for (Result
/// 801e308c; physical and Ether tracks the same amount, as standard progression shares it), and
/// <see cref="CombatOperation.ApplyLevels"/> grows the stats with the retail rolls; ApplyUnlocks / ApplyApLevels then run
/// on fresh encounters until nothing more is learned (one notice per pass, as each battle's result allows). The
/// encounter is closed again (<see cref="XenoWorld.EndBattle"/>); nothing else of the campaign is changed.
/// </summary>
public static class AnalysisLevels
{
    public static void Train(XenoWorld world, XenoDisc disc, IReadOnlyDictionary<int, int> levels, int field, int formation)
    {
        var fight = BattleEncounter.FromDisc(world, disc, field, formation); var results = fight.State.Rewards;
        foreach (var (id, target) in levels)
        {
            if (!world.Roster.TryGet(id, out var member) || member.Level >= target) continue;
            long need = member.PhysicalExpRemaining; for (int level = member.Level + 1; level < target; level++) need += results.Thresholds[level];
            results.Gains[id] = new ExperienceAward { Physical = (uint)Math.Max(1, need), Ether = (uint)Math.Max(1, need), Eligible = true };
        }
        var applied = fight.Commands.ExecuteImmediate(world, new CombatCommand(CombatOperation.ApplyLevels));
        world.EndBattle();
        if (!applied.Succeeded) throw new InvalidOperationException("Analysis levels: " + applied.Error);
        for (int pass = 0; pass < 12; pass++)
        {
            var next = BattleEncounter.FromDisc(world, disc, field, formation);
            var unlocked = next.Commands.ExecuteImmediate(world, new CombatCommand(CombatOperation.ApplyUnlocks));
            var ap = unlocked.Succeeded ? next.Commands.ExecuteImmediate(world, new CombatCommand(CombatOperation.ApplyApLevels)) : unlocked;
            bool learned = next.State.Rewards.Notices.Count > 0; world.EndBattle();
            if (!ap.Succeeded) throw new InvalidOperationException("Analysis unlocks: " + ap.Error);
            if (!learned) break;
        }
    }
}
