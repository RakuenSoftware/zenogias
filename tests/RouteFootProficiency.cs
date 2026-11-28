// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// Deathblow practice while grinding. Result 801e3a18 learns an on-foot Deathblow only when all seven proficiency counters
/// reach the row's requirement; each counter is the basic attack record (0..6) an accepted input plays
/// (XenogearsCombatRules: actor.Proficiency[record] += learning rate), and the record an input plays depends on the chain
/// the earlier inputs of the turn left (the one basic chain table 800c34b4, next chain = record + 1). A fixed combo only
/// ever plays the same few records, so the counters the next Deathblow needs may never move.
/// The planner learns the chain edges from the inputs the battle accepts (the chain each input leaves, whatever the
/// member) and picks the turn's inputs that put the most practice into the least practised counters, exploring inputs whose
/// result it has not seen yet. An X input that would trigger a learned Deathblow (the pattern table, at least 3 AP left)
/// plays the Deathblow record instead and practises nothing.
/// </summary>
public static class RouteFootProficiency
{
    /// <summary>(chain before, input cost 1..3) -> chain after (record + 1), learned across the run (one table for all).</summary>
    private static readonly Dictionary<(int Chain, int Cost), int> Edges = new();
    public static int Known => Edges.Count;

    public static string Shown(CharacterState member) => string.Join(",", member.Proficiency);

    /// <summary>An accepted basic input: the chain it left (1..7). Deathblow chains (8+row) teach nothing.</summary>
    public static void Learn(int chainBefore, int cost, int chainAfter)
    {
        if (chainBefore is < 0 or > 7 || cost is < 1 or > 3 || chainAfter is < 1 or > 7) return;
        Edges[(chainBefore, cost)] = chainAfter;
    }

    /// <summary>The turn's inputs (costs) for practice; the total never exceeds <paramref name="ap"/>. Returns the length.</summary>
    public static int Plan(int ap, ReadOnlySpan<int> proficiency, FootDeathblowPatterns? patterns, int learned, Span<int> plan)
    {
        Span<int> current = stackalloc int[7], best = stackalloc int[7];
        Span<int> counters = stackalloc int[7];
        for (int i = 0; i < 7; i++) counters[i] = i < proficiency.Length ? proficiency[i] : 0;
        double bestScore = -1; int bestLength = 0, bestSpent = -1;
        Span<byte> codes = stackalloc byte[FootDeathblowPatterns.Width];
        void Search(int depth, int spent, Span<int> current, Span<int> best, Span<int> counters, Span<byte> codes)
        {
            if (depth > 0)
            {
                double score = Score(current[..depth], counters, patterns, learned, ap, codes);
                if (score > bestScore + 1e-9 || Math.Abs(score - bestScore) <= 1e-9 && spent > bestSpent)
                { bestScore = score; bestLength = depth; bestSpent = spent; current[..depth].CopyTo(best); }
            }
            if (depth >= 7) return;
            for (int cost = 1; cost <= 3; cost++)
            {
                if (spent + cost > ap) continue;
                current[depth] = cost; Search(depth + 1, spent + cost, current, best, counters, codes);
            }
        }
        Search(0, 0, current, best, counters, codes);
        best[..bestLength].CopyTo(plan);
        return bestLength;
    }

    /// <summary>Practice value of a sequence: 1/(1+counter) for each input whose record is known (the counter then counts it),
    /// 1 for an input whose result is unseen (and 1/2 for each later one, its chain unknown), 0 for a Deathblow trigger
    /// (and the turn's input ends there: a sequence going on after it scores nothing).</summary>
    private static double Score(ReadOnlySpan<int> inputs, ReadOnlySpan<int> counters, FootDeathblowPatterns? patterns, int learned, int ap, Span<byte> codes)
    {
        Span<int> projected = stackalloc int[7]; counters.CopyTo(projected);
        int chain = 0, left = ap; double score = 0; bool unknown = false;
        for (int k = 0; k < inputs.Length; k++)
        {
            int cost = inputs[k];
            // 80081e14: an X with at least 3 AP left triggers the Deathblow whose pattern equals the inputs before it.
            if (cost == 3 && left >= 3 && patterns != null && k > 0 && patterns.Row(codes[..k], learned) >= 0)
                return k == inputs.Length - 1 ? score : -1;
            codes[k] = FootDeathblowPatterns.InputCode(cost); left -= cost;
            if (unknown) { score += 0.5; continue; }
            if (!Edges.TryGetValue((chain, cost), out int next)) { score += 1; unknown = true; continue; }
            int record = next - 1; score += 1.0 / (1 + projected[record]); projected[record] += 2; chain = next;
        }
        return score;
    }
}
