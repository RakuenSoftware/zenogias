// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Xeno.Battle;

namespace Xeno.Tests.BattleVm;

/// <summary>
/// Every battle event program on both discs run through <see cref="BattleEventInterpreter"/> from the disc bytes: the
/// opening call (800712e4) frame by frame until its OP22 ends it, then further calls (the battle loop's requests) with
/// variable 0 = 0xff as battle end leaves it, up to a frame budget. A host that finishes every engine wait after a few
/// frames stands in for the scene. Counts calls that returned, programs that halted, ended, and every stop.
/// </summary>
internal static class EventDryRun
{
    private sealed class Host : IBattleEventHost
    {
        public BattleEventInterpreter? Interpreter;
        public int Calls, Frame;
        private readonly List<(int Due, Action Done)> _pending = new();
        private void Later(Action done) => _pending.Add((Frame + 3, done));
        public void Advance() { Frame++; foreach (var (due, done) in _pending.Where(p => p.Due <= Frame).ToList()) { done(); } _pending.RemoveAll(p => p.Due <= Frame); }
        public bool Dialogue(int actor, int message, int portrait, int flags) { Calls++; return true; }
        public void Fader(int frames, int mode, int red, int green, int blue) => Calls++;
        public void GearAction(int gear, int targetMask, int action) { Calls++; Later(() => Interpreter!.GearActionFinished(gear)); }
        public void GearActionRetire() => Calls++;
        public void GearAnimation(int gear, int targetMask, int animation) => Calls++;
        public void ReturnDestination(int field, int yaw, int entry, int mode) => Calls++;
        public void Movie(int mode, int file, int fade, int frames) => Calls++;
        public void SceneShake(int x, int y, int z, int ticks) => Calls++;
        public void Choreography(int handle, int clip) => Calls++;
        public (int Resource, int Handle) BindChoreography(int participant, int asset) { Calls++; return (asset, participant); }
        public void RemoveChoreography(int handle, int resource) => Calls++;
        public void ResetCamera() => Calls++;
        public void MusicFade(int volume, int ticks) => Calls++;
        public void Sound(bool resident, int sound, int volume, int pan) => Calls++;
        public void SoundVolume(bool resident, int sound, int volume) => Calls++;
        public bool Mount() { Calls++; return true; }
        public void SpriteAnimation(int participant, int animation) => Calls++;
        public void SpriteAnimationRestart(int participant) => Calls++;
        public void SpritePlaybackReset(int participant) => Calls++;
        public void SpriteTravel(int participant, int x, int y, int z, bool turn) { Calls++; Later(() => Interpreter!.SpriteFinished(participant)); }
        public void PrepareScriptedDamage(int target, int damageType) => Calls++;
        public void SpriteAttack(int attacker, int target, int animation) { Calls++; Later(() => Interpreter!.SpriteFinished(attacker)); }
        public void AbilityCast(int caster, int target, int ability) => Calls++;
        public void PartyStatus(bool open) => Calls++;
        public void ClearSpriteHighlights() => Calls++;
        public void Voice(int set, int clip) => Calls++;
        public void BattleRoutine9c0e0() => Calls++;
    }

    public static int Run(string[] images, int budget)
    {
        int programs = 0, openings = 0, closings = 0, halted = 0, ended = 0, engine = 0; long instructions = 0;
        var stops = new SortedDictionary<string, (int Count, string Where)>(StringComparer.Ordinal);
        foreach (var (disc, number, program) in EventScanner.Programs(images))
        {
            programs++;
            var world = new XenoWorld();
            for (int index = 0; index < 3; index++) world.Roster.AddInactive(new CharacterState(index) { Available = true });
            world.Roster.SetActive([0, 1, 2]);
            var battle = world.BeginBattle();
            for (int slot = 3; slot < Xeno.Combat.BattleState.SlotCount; slot++) battle[slot].SetEnemy(new CharacterState(20 + slot));
            var state = new BattleCinematicState(); battle.Script = state;
            var host = new Host();
            var ev = new BattleEventInterpreter(program, state, host, position => position) { Battle = battle };
            host.Interpreter = ev;
            try
            {
                // Opening (800712e4), then the closing run as battle end prepares it (800714e8).
                if (Call(ev, host, budget)) openings++;
                state.Variables[0] = unchecked((short)0xff);
                if (state.Halted) { halted++; state.BeginClosingRun(); }
                if (!state.EndRequested && Call(ev, host, budget)) closings++;
                if (state.EndRequested) ended++;
            }
            catch (Exception error)
            {
                string key = System.Text.RegularExpressions.Regex.Replace(error.Message, @"at 0x[0-9a-f]+|bytes [0-9a-f]+|actor \d+", "#");
                var tally = stops.GetValueOrDefault(key, (0, $"{disc}:{number}"));
                stops[key] = (tally.Item1 + 1, tally.Item2);
            }
            instructions += ev.Executed; engine += host.Calls;
            world.EndBattle();
        }
        foreach (var (key, (count, where)) in stops.OrderByDescending(p => p.Value.Count)) Console.WriteLine($"STOP x{count} (first {where}): {key}");
        Console.WriteLine($"BATTLEVM_EVENT_DRYRUN programs={programs} opening_calls_returned={openings} closing_calls_returned={closings} halted={halted} ended={ended} instructions={instructions} engine_calls={engine} stopped={stops.Values.Sum(v => v.Count)}");
        return stops.Count == 0 ? 0 : 1;
    }

    /// <summary>One call: frames until its OP22 pass (true) or the budget runs out.</summary>
    private static bool Call(BattleEventInterpreter ev, Host host, int budget)
    {
        if (!ev.BeginCall()) return false;
        for (int frame = 0; frame < budget; frame++)
        {
            host.Advance();
            if (!ev.Frame()) return true;
        }
        return false;
    }
}
