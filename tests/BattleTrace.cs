// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// A diagnostic battle log shared by the Godot-free simulator (XenoDomainContracts --disc-battle-player --battle-trace) and the
/// route driver (validate_disc_opening --battle-trace), so the two can be diffed line by line: each turn start (slot, every
/// slot's readiness, the campaign generator 8003fa38), each queued program (actor, program), and every change of a filled
/// slot's HP, EP, status words +7c/+80/+84/+86 and readiness-ready byte. It only reads the encounter.
/// </summary>
public sealed class BattleTrace(Action<string> log)
{
    private BattleEncounter? _encounter;
    private long _turn = -1, _queue = -1, _frame;
    private readonly long[] _hp = new long[BattleState.SlotCount], _ep = new long[BattleState.SlotCount];
    private readonly int[] _s7c = new int[BattleState.SlotCount], _s80 = new int[BattleState.SlotCount], _s84 = new int[BattleState.SlotCount], _s86 = new int[BattleState.SlotCount], _ready = new int[BattleState.SlotCount];

    private readonly System.Collections.Generic.SortedDictionary<string, int> _draws = new(StringComparer.Ordinal);
    private int _drawn;
    private long _stepRequested = -1, _stepCompleted = -1;
    /// <summary>Also log every playback receipt (route driver and simulator: --battle-trace-steps).</summary>
    public static bool Steps;

    /// <summary>Counts each draw of the campaign generator by its callers (XenoWorld.RandomDrawn); the counts are printed and
    /// reset at each turn start and queued program, so a stream that diverges shows which routine drew more.</summary>
    public void Drawn()
    {
        _drawn++;
        var frames = new System.Diagnostics.StackTrace(2, false).GetFrames();
        var names = new System.Collections.Generic.List<string>(3);
        foreach (var frame in frames)
        {
            var method = frame.GetMethod(); if (method == null || method.Name is "NextRandom" or "NextSeed" or "Invoke") continue;
            names.Add(method.DeclaringType?.Name + "." + method.Name); if (names.Count == 3) break;
        }
        string key = string.Join("<", names); _draws[key] = (_draws.TryGetValue(key, out int seen) ? seen : 0) + 1;
    }

    private void FlushDraws()
    {
        if (_drawn == 0) return;
        log($"BT f={_frame} draws={_drawn} " + string.Join(" ", System.Linq.Enumerable.Select(_draws, pair => $"{pair.Key}:{pair.Value}")));
        _draws.Clear(); _drawn = 0;
    }

    /// <summary>Called once per drawn battle frame after the frame's work; <paramref name="seed"/> is the campaign generator.</summary>
    public void Observe(BattleEncounter encounter, uint seed)
    {
        var state = encounter.State;
        if (!ReferenceEquals(_encounter, encounter))
        {
            _encounter = encounter; _turn = _queue = -1; _frame = 0;
            for (int slot = 0; slot < BattleState.SlotCount; slot++) { _hp[slot] = long.MinValue; _ready[slot] = -1; }
            log($"BT start seed={seed:x8}");
        }
        _frame++;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            var p = state[slot]; if (!p.Filled) continue;
            var c = p.Character;
            if (_hp[slot] == long.MinValue || p.Hp != _hp[slot] || c.Ep != _ep[slot] || c.Status7c != _s7c[slot] || c.Status80 != _s80[slot] || c.Status84 != _s84[slot] || c.Status86 != _s86[slot])
            {
                log($"BT f={_frame} slot={slot} hp={p.Hp}/{p.MaxHp}{(_hp[slot] != long.MinValue && p.Hp != _hp[slot] ? $" d={p.Hp - _hp[slot]}" : "")} ep={c.Ep} 7c={c.Status7c:x4} 80={c.Status80:x4} 84={c.Status84:x4} 86={c.Status86:x4} timers={string.Join(',', c.StatusTimers)}");
                _hp[slot] = p.Hp; _ep[slot] = c.Ep; _s7c[slot] = c.Status7c; _s80[slot] = c.Status80; _s84[slot] = c.Status84; _s86[slot] = c.Status86;
            }
            if (p.ReadinessReady != _ready[slot]) { if (p.ReadinessReady != 0 && _ready[slot] == 0) log($"BT f={_frame} ready slot={slot}"); _ready[slot] = p.ReadinessReady; }
        }
        var cycle = state.Cycle;
        if (cycle.Requested != _turn && cycle.Slot >= 0)
        {
            FlushDraws();
            _turn = cycle.Requested;
            var line = new StringBuilder($"BT f={_frame} turn={cycle.Requested} slot={cycle.Slot} seed={seed:x8} readiness=");
            for (int slot = 0; slot < BattleState.SlotCount; slot++) if (state[slot].Filled) line.Append($"{slot}:{state[slot].Readiness}{(state[slot].ReadinessReady != 0 ? "r" : "")} ");
            log(line.ToString().TrimEnd());
        }
        var queue = state.Queue;
        // --battle-trace-steps: each playback receipt (sequence step requested / completed) with its frame and the draws
        // made since the last line, to find which step's drawing differs in length or in draws.
        if (Steps && (queue.Playback.Requested != _stepRequested || queue.Playback.Completed != _stepCompleted))
        {
            _stepRequested = queue.Playback.Requested; _stepCompleted = queue.Playback.Completed; FlushDraws();
            log($"BT f={_frame} step={queue.Playback.Index}/{queue.Playback.Count} req={_stepRequested} done={_stepCompleted} kind={(queue.Playback.Count > 0 && queue.Playback.Index < queue.Playback.Count ? queue.Playback.Current.Kind.ToString() : "-")} stage={cycle.Stage} seed={seed:x8}");
        }
        if (queue.Running != _queue && queue.Program != BattleProgram.None)
        {
            _queue = queue.Running; FlushDraws();
            log($"BT f={_frame} action={queue.Running} actor={queue.Actor?.Slot} program={queue.Program} seed={seed:x8}");
        }
    }
}
