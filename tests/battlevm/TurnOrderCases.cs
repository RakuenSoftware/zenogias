// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.BattleVm;

/// <summary>
/// Replays tests/battlevm/retail_turn_order_cases.py (the readiness step 8007171c, the actor choice 800723e0 and the turn
/// end's reload 800718bc / 80098af8 / 80094d24 under unicorn) on the typed rules: per round TickReadiness once per HUD tick
/// (the round's blanks), SelectReady, and for an actor the turn's record and statuses then ReloadReadiness, as the turn
/// cycle stores it (TurnStage.Reloaded). Every modelled cell is compared after every round, so one divergence in the step,
/// the choice or the reload shows as a different actor sequence.
/// </summary>
internal static class TurnOrderCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        int states = 0, rounds = 0, turns = 0, failed = 0, refused = 0;
        var executor = new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules());
        foreach (var c in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            states++;
            string? mismatch = Replay(executor, c, ref rounds, ref turns, ref refused);
            if (mismatch != null) { failed++; if (failed <= 10) Console.WriteLine($"TURN_ORDER_MISMATCH state {c.GetProperty("index").GetInt32()}: {mismatch}"); }
        }
        Console.WriteLine($"BATTLEVM_TURN_ORDER states={states} rounds={rounds} turns={turns} refused_outside_banks={refused} differ={failed}");
        return failed == 0 && states > 0 ? 0 : 1;
    }

    private static string? Replay(CommandExecutor<XenoWorld, CombatCommand> executor, JsonElement c, ref int rounds, ref int turns, ref int refused)
    {
        var world = new XenoWorld { RandomSeed = c.GetProperty("seed").GetUInt32() };
        var battle = world.BeginBattle(); Span<int> active = stackalloc int[3]; int count = 0;
        var slots = c.GetProperty("slots");
        foreach (var s in slots.EnumerateArray())
        {
            int slot = s.GetProperty("slot").GetInt32(); if (!s.GetProperty("filled").GetBoolean()) { battle[slot].ReadinessReady = -1; continue; }
            bool mounted = s.GetProperty("mounted").GetBoolean();
            var actor = new CharacterState(slot)
            {
                Mounted = mounted, Agility = s.GetProperty("agility").GetInt32(), StopTicks = s.GetProperty("stop").GetInt32(),
                Status7c = s.GetProperty("status7c").GetInt32(), Status80 = s.GetProperty("status80").GetInt32(),
                Status84 = s.GetProperty("status84").GetInt32(), Status86 = s.GetProperty("status86").GetInt32(),
                CommandsEnabled = s.GetProperty("commands").GetInt32(), CommandsDefault = s.GetProperty("commands_default").GetInt32(),
                EntityFlags = mounted ? 0x80 : 0,
            };
            actor.Gear.Agility = s.GetProperty("gear_agility").GetInt32();
            if (slot < 3) { world.Roster.AddInactive(actor); active[count++] = slot; }
            else battle[slot].SetEnemy(actor);
            var p = battle[slot];
            p.Readiness = s.GetProperty("readiness").GetInt32(); p.ReadinessSaved = s.GetProperty("saved").GetInt32();
            p.ReadinessReady = s.GetProperty("ready").GetInt32(); p.ReadinessHalf = s.GetProperty("half").GetInt32();
        }
        world.Roster.SetActive(active[..count]); foreach (var fielded in world.Roster.Active) fielded.Available = true;
        foreach (int id in active[..count]) battle[id].BindParty(id);
        // The entity's agility byte +5ah as generated (the loader's cap at 16 applies to the initial fold only; native
        // entity writes reach any value).
        foreach (var s in slots.EnumerateArray()) { int slot = s.GetProperty("slot").GetInt32(); if (slot < 3 && s.GetProperty("filled").GetBoolean()) battle[slot].Character.CombatAgility = s.GetProperty("agility").GetInt32(); }
        // The fixture's party slots are their character ids, so the bound records are the generated ones.
        var delays = c.GetProperty("delays"); for (int index = 0; index < BattleState.PartyRecordDelays; index++) battle.RecordDelays[index] = (short)delays[index].GetInt32();
        // The loader skips an empty party slot (801e54e8): its banks keep the battle BSS's zero.
        for (int slot = 0; slot < 3; slot++)
            if (!battle[slot].Filled)
            {
                for (int record = 0; record < BattleState.FootRecords; record++) battle.RecordDelays[slot * BattleState.FootRecords + record] = 0;
                for (int record = 0; record < BattleState.GearRecords; record++) battle.RecordDelays[3 * BattleState.FootRecords + slot * BattleState.GearRecords + record] = 0;
            }
        var timing = battle.Timing; timing.Cursor = c.GetProperty("cursor").GetInt32();
        int order = 0; foreach (var slot in c.GetProperty("order").EnumerateArray()) timing.Order[order++] = slot.GetInt32();
        battle.LastAttack = battle.LastAttack with { Record = (byte)c.GetProperty("record").GetInt32() };
        CommandResult Run(CombatCommand command) => executor.ExecuteImmediate(world, command);
        int round = 0;
        foreach (var r in c.GetProperty("rounds").EnumerateArray())
        {
            rounds++; round++;
            timing.Enabled = r.GetProperty("enabled").GetInt32() != 0;
            for (int blank = 0; blank < r.GetProperty("blanks").GetInt32(); blank++)
            {
                timing.Requested++; var ticked = Run(new CombatCommand(CombatOperation.TickReadiness)); if (!ticked.Succeeded) return $"round {round}: {ticked.Error}";
            }
            timing.ForcedActor = r.GetProperty("forced").GetInt32();
            timing.SelectRequested++; var selected = Run(new CombatCommand(CombatOperation.SelectReady)); if (!selected.Succeeded) return $"round {round}: {selected.Error}";
            int expected = r.GetProperty("actor").GetInt32();
            if (timing.ActiveSlot != expected) return $"round {round}: actor {timing.ActiveSlot} != retail {expected}";
            if (expected >= 0)
            {
                turns++;
                battle.LastAttack = battle.LastAttack with { Record = (byte)r.GetProperty("record").GetInt32() };
                foreach (var change in r.GetProperty("statuses").EnumerateArray()) battle[change.GetProperty("slot").GetInt32()].Character.Status7c = change.GetProperty("status7c").GetInt32();
                var reloaded = Run(new CombatCommand(CombatOperation.ReloadReadiness, Target: battle[expected]));
                if (r.TryGetProperty("reload", out _))
                {
                    if (reloaded.Succeeded) return $"round {round}: the reload read past the banks without refusing";
                    refused++; return null;
                }
                if (!reloaded.Succeeded) return $"round {round}: {reloaded.Error}";
                var participant = battle[expected];
                participant.Readiness = participant.ReadinessSaved = timing.ReloadValue; participant.ReadinessReady = 0;
            }
            var after = r.GetProperty("after"); var problems = new List<string>();
            if (world.RandomSeed != after.GetProperty("seed").GetUInt32()) problems.Add($"seed {world.RandomSeed:x8} != {after.GetProperty("seed").GetUInt32():x8}");
            if (timing.Cursor != after.GetProperty("cursor").GetInt32()) problems.Add($"cursor {timing.Cursor} != {after.GetProperty("cursor").GetInt32()}");
            if (timing.ForcedActor != after.GetProperty("forced").GetInt32()) problems.Add($"forced {timing.ForcedActor} != {after.GetProperty("forced").GetInt32()}");
            foreach (var cell in after.GetProperty("slots").EnumerateArray())
            {
                var p = battle[cell.GetProperty("slot").GetInt32()]; var e = p.Character;
                void Check(string name, int actual) { int want = cell.GetProperty(name).GetInt32(); if (actual != want) problems.Add($"slot {p.Slot} {name} {actual} != {want}"); }
                Check("readiness", p.Readiness & 0xffff); Check("saved", p.ReadinessSaved & 0xffff); Check("ready", p.ReadinessReady & 0xff);
                Check("half", p.ReadinessHalf & 0xffff); Check("status7c", e.Status7c & 0xffff); Check("stop", e.StopTicks & 0xff); Check("commands", e.CommandsEnabled & 0xffff);
            }
            if (problems.Count > 0) return $"round {round} (actor {expected}): {string.Join("; ", problems.Take(6))}";
        }
        world.EndBattle();
        return null;
    }
}
