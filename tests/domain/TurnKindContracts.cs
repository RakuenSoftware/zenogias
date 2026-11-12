using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>
/// The battle's turn kinds against retail (cases from tests/battlevm/retail_turn_kind_cases.py):
/// <list type="bullet">
/// <item>dispatch: <see cref="XenogearsCombatRules.TurnKindOf"/> equals the branch the turn routine took (80072028..800720f8
/// for a party slot, 80071d8c..80071e0c for an enemy), and the battle count moves only for a played party turn, as the turn
/// loop's Active stage counts it;</item>
/// <item>automatic: the rules' <see cref="CombatOperation.ChooseAutomaticCommand"/> (and <see cref="CombatOperation.PayAutomaticEther"/>
/// for an Ether) over the same entities, rows, abilities, costs and seed give retail's command, strength / Ether, target,
/// current target, +2ea, closed phase, defending bit, EP, statuses, 800d2caa / 800d2caf, seed and the call that plays it
/// (80087af0 with strength + 1, 8008add0, or none for the guard); a loop retail never leaves and the unmodelled Gear call
/// are refused with their addresses;</item>
/// <item>turn-end results: <see cref="XenogearsCombatRules.TurnEndResults"/> equals 8009ada0's amounts and return.</item>
/// </list>
/// Argument: --turn-kind-cases=FILE.
/// </summary>
internal static class TurnKindContracts
{
    public static void Run(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(file)); var root = document.RootElement;
        var executor = new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules());
        int dispatches = 0, skipped = 0, automaticTurns = 0;
        foreach (var item in root.GetProperty("dispatch").EnumerateArray())
        {
            int slot = item.GetProperty("slot").GetInt32(), before = item.GetProperty("before").GetInt32();
            var world = NewWorld(); var battle = world.BeginBattle(); world.BattleCounter = before;
            if (slot >= 3) battle[slot].SetEnemy(new CharacterState(slot));
            var actor = battle[slot]; actor.Character.Status7c = item.GetProperty("status7c").GetInt32(); actor.Character.Status80 = item.GetProperty("status80").GetInt32();
            var kind = XenogearsCombatRules.TurnKindOf(actor);
            string expected = item.GetProperty("kind").GetString()!;
            if (kind.ToString().ToLowerInvariant() != expected) throw new Exception($"Dispatch case {dispatches}: slot {slot} 7c {actor.Character.Status7c:x4} 80 {actor.Character.Status80:x4} -> {kind}, retail {expected}.");
            battle.Controls.CommandCounts = item.GetProperty("flag").GetInt32() != 0;
            if (slot < 3 && kind != TurnKind.Skipped) XenogearsCombatRules.CommandPhaseReturned(world, battle);
            if (world.BattleCounter != item.GetProperty("after").GetInt32()) throw new Exception($"Dispatch case {dispatches}: count {world.BattleCounter:x}, retail {item.GetProperty("after").GetInt32():x}.");
            if (kind == TurnKind.Skipped) skipped++; else if (kind == TurnKind.Automatic) automaticTurns++;
            world.EndBattle(); dispatches++;
        }
        int automatic = 0, guards = 0, attacks = 0, ethers = 0, poorEthers = 0, hangs = 0, gears = 0;
        foreach (var item in root.GetProperty("automatic").EnumerateArray())
        {
            int index = automatic++; int actorSlot = item.GetProperty("actor").GetInt32();
            var world = NewWorld(); world.RandomSeed = item.GetProperty("seed").GetUInt32();
            var abilities = item.GetProperty("abilities");
            for (int character = 0; character < 11; character++) world.Roster.Get(character).Abilities1 = abilities[character].GetInt32();
            var battle = world.BeginBattle();
            foreach (var cell in item.GetProperty("slots").EnumerateArray())
            {
                int slot = cell.GetProperty("slot").GetInt32(); if (cell.GetProperty("filled").GetInt32() == 0) continue;
                if (slot >= 3) battle[slot].SetEnemy(new CharacterState(slot));
                var participant = battle[slot]; var record = participant.Character;
                participant.SetBody(cell.GetProperty("mounted").GetInt32() != 0); participant.Row = cell.GetProperty("row").GetInt32(); participant.HiddenState = (byte)cell.GetProperty("hidden").GetInt32();
                record.Status7c = cell.GetProperty("status7c").GetInt32(); record.Gear.Status7c = cell.GetProperty("gear7c").GetInt32(); record.Gear.Status82 = cell.GetProperty("gear82").GetInt32();
                record.EntityFlags = cell.GetProperty("flags").GetInt32(); record.CommandsEnabled = cell.GetProperty("commands").GetInt32();
                record.CommandLoadout = cell.GetProperty("loadout").GetInt32(); record.Ep = cell.GetProperty("ep").GetInt32();
            }
            var routes = item.GetProperty("routes");
            for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) battle.AccessibleRows[a, b] = routes[a][b].GetInt32() == 0;
            battle.SelectedTarget = item.GetProperty("target").GetInt32(); battle.GearTurnLevel = item.GetProperty("level").GetInt32();
            battle.LastAttack = battle.LastAttack with { Record = (byte)item.GetProperty("last_record").GetInt32() }; battle.ConditionMessage = item.GetProperty("message").GetInt32();
            battle.Cycle.Slot = actorSlot; battle.Cycle.Requested = 1; battle.Cycle.Kind = TurnKind.Automatic; battle.Phase = BattlePhase.Player; battle.Cycle.Stage = TurnStage.Active;
            var actor = battle[actorSlot]; actor.GearCommandHalfword = item.GetProperty("halfword").GetInt32();
            var chosen = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.ChooseAutomaticCommand, actor));
            int retailKind = item.GetProperty("kind").GetInt32();
            if (!item.GetProperty("finished").GetBoolean())
            {
                if (chosen.Succeeded || !chosen.Error!.StartsWith("80080d78", StringComparison.Ordinal)) throw new Exception($"Automatic case {index}: retail never leaves the target loop; the port gave {(chosen.Succeeded ? "a target" : chosen.Error)}.");
                hangs++; world.EndBattle(); continue;
            }
            if (!chosen.Succeeded) throw new Exception($"Automatic case {index}: {chosen.Error}");
            var choice = battle.Controls.Automatic;
            if (choice.Kind != retailKind || choice.Ability != item.GetProperty("ability").GetInt32())
                throw new Exception($"Automatic case {index}: command {choice.Kind} / {choice.Ability}, retail {retailKind} / {item.GetProperty("ability").GetInt32()}.");
            if (choice.Kind == 2)
            {
                int cost = item.GetProperty("costs")[choice.Ability].GetInt32();
                var paid = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.PayAutomaticEther, actor, Power: cost)); if (!paid.Succeeded) throw new Exception(paid.Error);
            }
            var after = item.GetProperty("after"); var calls = item.GetProperty("calls"); var entity = actor.Character;
            string expectedCall = calls.GetArrayLength() == 0 ? "none" : calls[0].GetProperty("name").GetString()!;
            string call = choice.Guarded ? "none" : choice.Kind == 1 ? "attack" : choice.Kind == 2 ? "ether" : "gear";
            void Same(string name, long port, long retail) { if (port != retail) throw new Exception($"Automatic case {index} (command {choice.Kind}, actor {actorSlot}): {name} {port:x}, retail {retail:x}."); }
            if (call != expectedCall) throw new Exception($"Automatic case {index}: the port plays {call}, retail {expectedCall}.");
            if (call == "attack") Same("80087af0 input", choice.Ability + 1, calls[0].GetProperty("a1").GetInt32());
            if (call == "ether") Same("+2e6", choice.Ability, after.GetProperty("ether").GetInt32());
            Same("800c3e2c", battle.SelectedTarget & 0xff, after.GetProperty("target").GetInt32());
            Same("+3c", actor.CurrentTarget & 0xff, after.GetProperty("current").GetInt32());
            Same("+2ea", battle.Controls.CommandCounts ? 1 : 0, after.GetProperty("counts").GetInt32());
            // The Gear call closes the phase once its drawing has returned (800810ac; the encounter's FinishBoarding).
            Same("+2de", choice.Guarded || choice.Kind == 4 ? 1 : 0, after.GetProperty("closed").GetInt32());
            if (choice.Kind != 4) Same("phase closed", battle.Cycle.Completed == battle.Cycle.Requested ? 1 : 0, after.GetProperty("closed").GetInt32());
            Same("+15a", entity.EntityFlags, after.GetProperty("flags").GetInt32());
            Same("+50", entity.Ep, after.GetProperty("ep").GetInt32());
            Same("+7c", entity.Status7c, after.GetProperty("status7c").GetInt32());
            Same("+120", entity.Gear.Status7c, after.GetProperty("gear7c").GetInt32());
            Same("800d2caa", battle.LastAttack.Record, after.GetProperty("last_record").GetInt32());
            Same("800d2caf", battle.ConditionMessage, after.GetProperty("message").GetInt32());
            Same("seed", world.RandomSeed, after.GetProperty("seed").GetUInt32());
            if (choice.Guarded) { guards++; if (choice.Kind == 2) poorEthers++; } else if (choice.Kind == 1) attacks++; else if (choice.Kind == 4) gears++; else ethers++;
            world.EndBattle();
        }
        int results = 0, amounts = 0;
        foreach (var item in root.GetProperty("results").EnumerateArray())
        {
            var record = new CharacterState(0) { Status7c = item.GetProperty("status7c").GetInt32(), Status80 = item.GetProperty("status80").GetInt32(), MaxHp = item.GetProperty("max_hp").GetInt32(), MaxEp = item.GetProperty("max_ep").GetInt32() };
            record.Gear.Status7c = item.GetProperty("gear7c").GetInt32(); record.Gear.Status80 = item.GetProperty("gear80").GetInt32(); record.Gear.MaxFuel = item.GetProperty("max_fuel").GetInt32();
            bool any = XenogearsCombatRules.TurnEndResults(record, out int hp, out int ep, out int fuel);
            if ((any ? 1 : 0) != item.GetProperty("returned").GetInt32() || hp != item.GetProperty("hp").GetInt32() || ep != item.GetProperty("ep").GetInt32() || fuel != item.GetProperty("fuel").GetInt32())
                throw new Exception($"Turn-end case {results}: {any} {hp} {ep} {fuel}, retail {item.GetProperty("returned")} {item.GetProperty("hp")} {item.GetProperty("ep")} {item.GetProperty("fuel")}.");
            if (hp != 0 || ep != 0) amounts++;
            results++;
        }
        int boardings = 0, chuchu = 0, bart = 0, fieldBytes = 0;
        if (root.TryGetProperty("boarding", out var boardingCases)) foreach (var item in boardingCases.EnumerateArray())
        {
            // 800826cc(slot) without its drawing: PrepareBoarding (80088490, 8009aefc), Boarded (+15a, 800883ac, mounted bytes)
            // and the field mount bytes (80082788..80082808).
            int index = boardings++, slot = item.GetProperty("slot").GetInt32(); var ids = item.GetProperty("ids");
            var world = NewWorld(); world.Roster.SetActive(new[] { ids[0].GetInt32(), ids[1].GetInt32(), ids[2].GetInt32() });
            foreach (var member in world.Roster.Active) { member.Available = true; member.Mounted = false; member.Gear.Id = 0; }
            var battle = world.BeginBattle(); var party = item.GetProperty("party");
            for (int s = 0; s < 3; s++) { var p = battle[s]; p.SetBody(false); p.Row = party[s].GetProperty("row").GetInt32(); p.Member = party[s].GetProperty("member").GetInt32(); p.Character.Mounted = item.GetProperty("field")[s].GetInt32() != 0; }
            var counts = item.GetProperty("counts"); var masks = item.GetProperty("masks");
            for (int n = 0; n < 32; n++) battle.Formations[n] = new() { Count = counts[n].GetInt32(), MemberMask = masks[n].GetInt32() };
            var spots = item.GetProperty("gear_spots");
            for (int n = 0; n < 8; n++) battle.GearPositions[n, 0] = new(spots[n][0].GetInt32() / 64f, 0, spots[n][1].GetInt32() / 64f);
            var enemies = item.GetProperty("enemies");
            for (int n = 0; n < 8; n++) { battle[3 + n].SetEnemy(new CharacterState(3 + n)); battle[3 + n].Character.Status80 = enemies[n].GetInt32(); }
            var pilot = item.GetProperty("pilot"); var actor = battle[slot]; var entity = actor.Character;
            entity.Status7c = pilot.GetProperty("status7c").GetInt32(); entity.Status80 = pilot.GetProperty("status80").GetInt32(); entity.Status84 = pilot.GetProperty("status84").GetInt32();
            entity.Status88 = pilot.GetProperty("status88").GetInt32(); entity.Status8c = pilot.GetProperty("status8c").GetInt32(); entity.EntityFlags = pilot.GetProperty("flags").GetInt32();
            entity.CommandLoadout = pilot.GetProperty("loadout").GetInt32(); entity.Hp = pilot.GetProperty("hp").GetInt32(); entity.MaxHp = pilot.GetProperty("max_hp").GetInt32();
            entity.Gear.Hp = pilot.GetProperty("gear_hp").GetInt64(); entity.Gear.MaxHp = pilot.GetProperty("gear_max_hp").GetInt64();
            battle.LastAttack = battle.LastAttack with { Record = (byte)item.GetProperty("last_record").GetInt32() };
            var prepared = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.PrepareBoarding, actor)); if (!prepared.Succeeded) throw new Exception($"Boarding case {index}: {prepared.Error}");
            battle.Boarded(slot); BattleEncounter.MountInField(world, entity);
            var after = item.GetProperty("after");
            void Same(string name, long port, long retail) { if (port != retail) throw new Exception($"Boarding case {index} (slot {slot}, loadout {entity.CommandLoadout}): {name} {port:x}, retail {retail:x}."); }
            Same("800c3eb4", actor.Row, after.GetProperty("row").GetInt32()); Same("800c3eb5", actor.Member, after.GetProperty("member").GetInt32());
            Same("800c3ebe", (long)Math.Round(actor.Home.X * 64), after.GetProperty("home")[0].GetInt32()); Same("800c3ec0", (long)Math.Round(actor.Home.Z * 64), after.GetProperty("home")[1].GetInt32());
            Same("800c3eb8", actor.Mounted ? 1 : 0, after.GetProperty("mounted").GetInt32()); Same("800d32a1", actor.Mounted ? 2 : 0, after.GetProperty("body").GetInt32());
            for (int n = 0; n < 32; n++) { Same($"800d301c row {n}", battle.Formations[n].Count, after.GetProperty("counts")[n].GetInt32()); Same($"800d301d row {n}", battle.Formations[n].MemberMask, after.GetProperty("masks")[n].GetInt32()); }
            Same("+7c", entity.Status7c, after.GetProperty("status7c").GetInt32()); Same("+80", entity.Status80, after.GetProperty("status80").GetInt32());
            Same("+84", entity.Status84, after.GetProperty("status84").GetInt32()); Same("+88", entity.Status88, after.GetProperty("status88").GetInt32());
            Same("+8c", entity.Status8c, after.GetProperty("status8c").GetInt32()); Same("+15a", entity.EntityFlags, after.GetProperty("flags").GetInt32());
            Same("+104", entity.Gear.Hp, after.GetProperty("gear_hp").GetInt64()); Same("+108", entity.Gear.MaxHp, after.GetProperty("gear_max_hp").GetInt64());
            for (int n = 0; n < 8; n++) Same($"slot {3 + n} +80", battle[3 + n].Character.Status80, after.GetProperty("enemies")[n].GetInt32());
            Same("800d2caa", battle.LastAttack.Record, after.GetProperty("last_record").GetInt32());
            for (int s = 0; s < 3; s++) Same($"8006f8e5 + {s}", world.PartyRecord(s)!.Mounted ? 1 : 0, after.GetProperty("field")[s].GetInt32());
            if (entity.CommandLoadout == 7) chuchu++; if (entity.CommandLoadout == 3) bart++; if (item.GetProperty("field")[slot].GetInt32() == 0) fieldBytes++;
            world.EndBattle();
        }
        int followUps = 0, followTurns = 0, immediate = 0;
        if (root.TryGetProperty("followups", out var followCases)) foreach (var item in followCases.EnumerateArray())
        {
            int index = followUps++;
            // Context type 5 (80078d48): the plan's FollowUp action carries the row's word +6 (AppendAction), which the
            // played plan stores in 800d39e0 (CalculatePlan).
            {
                var world = NewWorld(); var battle = world.BeginBattle(); var context = item.GetProperty("context5");
                var begun = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.BeginDecision)); if (!begun.Succeeded) throw new Exception(begun.Error);
                int word = context.GetProperty("word").GetInt32(); battle.Decisions.Contexts[0, 0] = 5; battle.Decisions.Contexts[0, 6] = (byte)word; battle.Decisions.Contexts[0, 7] = (byte)(word >> 8);
                var appended = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.AppendAction, Cursor: 0, ActionKind: BattleActionKind.FollowUp)); if (!appended.Succeeded) throw new Exception(appended.Error);
                if ((battle.Decisions.Plan[0].TargetMask & 0xffff) != context.GetProperty("after").GetInt32()) throw new Exception($"Follow-up case {index}: type 5 carries {battle.Decisions.Plan[0].TargetMask:x}, retail 800d39e0 = {context.GetProperty("after").GetInt32():x}.");
                world.EndBattle();
            }
            // The turn routine's entry: +2d3 = 0 leaves, else +2d3 - 1 is the actor.
            var entry = item.GetProperty("entry"); int start = entry.GetProperty("start").GetInt32();
            if (entry.GetProperty("left").GetBoolean() != (start == 0) || !entry.GetProperty("left").GetBoolean() && entry.GetProperty("actor").GetInt32() != start - 1) throw new Exception($"Follow-up case {index}: 80071b94 entry from +2d3 {start} differs.");
            // The pass 80072324.
            {
                var world = NewWorld(); var battle = world.BeginBattle(); var entities = item.GetProperty("entities");
                for (int slot = 3; slot < BattleState.SlotCount; slot++) battle[slot].SetEnemy(new CharacterState(slot));
                for (int slot = 0; slot < BattleState.SlotCount; slot++)
                {
                    var cells = entities[slot]; var c = battle[slot].Character; c.Hp = cells.GetProperty("hp").GetInt32(); c.MaxHp = cells.GetProperty("max_hp").GetInt32();
                    c.Status7c = cells.GetProperty("s7c").GetInt32(); c.Status80 = cells.GetProperty("s80").GetInt32(); c.Status84 = cells.GetProperty("s84").GetInt32(); c.Status88 = cells.GetProperty("s88").GetInt32(); c.Status8c = cells.GetProperty("s8c").GetInt32();
                }
                int mask = item.GetProperty("mask").GetInt32(), actor = item.GetProperty("actor").GetInt32(); var calls = item.GetProperty("calls");
                battle.Decisions.FollowUpMask = mask; battle.Cycle.Slot = actor; battle.Cycle.Stage = TurnStage.FollowUp; battle.Cycle.FollowUpNext = 3;
                int expected = 0; for (int slot = 3; slot < 11; slot++) if ((mask >> slot & 1) != 0) expected++;
                if (calls.GetArrayLength() != expected) throw new Exception($"Follow-up case {index}: retail ran the turn routine {calls.GetArrayLength()} times for mask {mask:x}.");
                void Revived(JsonElement call, string when)
                {
                    var revived = call.GetProperty("revived");
                    for (int slot = 0; slot < BattleState.SlotCount; slot++)
                    {
                        var c = battle[slot].Character; var r = revived[slot];
                        if (c.Hp != r.GetProperty("hp").GetInt32() || c.Status7c != r.GetProperty("s7c").GetInt32() || c.Status80 != r.GetProperty("s80").GetInt32() || c.Status84 != r.GetProperty("s84").GetInt32() || c.Status88 != r.GetProperty("s88").GetInt32() || c.Status8c != r.GetProperty("s8c").GetInt32())
                            throw new Exception($"Follow-up case {index} {when}: slot {slot} after 80085ac4 differs (hp {c.Hp}, +7c {c.Status7c:x}, +80 {c.Status80:x}).");
                    }
                    var row = call.GetProperty("row0"); int[] preset = [4, 0, 0, 0, 0x17, 0, 0, 0];
                    for (int column = 0; column < 8; column++) if (row[column].GetInt32() != preset[column] || call.GetProperty("a0").GetInt32() != 1) throw new Exception($"Follow-up case {index}: the preset row or 80071b94's a0 differs.");
                }
                if (actor == 0)
                {
                    var advanced = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.AdvanceTurn)); if (!advanced.Succeeded) throw new Exception(advanced.Error);
                    if (battle.Cycle.Stage != TurnStage.Check || battle.Cycle.Slot != 0) throw new Exception($"Follow-up case {index}: with +2d3 = 0 a turn started.");
                    if (expected > 0) Revived(calls[expected - 1], "after the pass"); immediate++;
                }
                else for (int call = 0; call < expected; call++)
                {
                    var advanced = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.AdvanceTurn)); if (!advanced.Succeeded) throw new Exception(advanced.Error);
                    if (battle.Cycle.Stage != TurnStage.Status || !battle.Cycle.FollowUp || battle.Cycle.Slot != actor - 1) throw new Exception($"Follow-up case {index}: call {call} started {battle.Cycle.Stage} for slot {battle.Cycle.Slot}, retail's actor {actor - 1}.");
                    Revived(calls[call], $"call {call}");
                    // The recorded routine returned at once (its +2d3 unchanged): the pass goes on.
                    battle.Cycle.Slot = actor; battle.Cycle.Stage = TurnStage.FollowUp; followTurns++;
                }
                world.EndBattle();
            }
        }
        if (dispatches < 100 || skipped == 0 || automaticTurns == 0 || attacks == 0 || ethers == 0 || guards == 0 || poorEthers == 0 || amounts == 0 || gears == 0 || boardings == 0 || chuchu == 0 || bart == 0 || followTurns == 0 || immediate == 0) throw new Exception("Too few turn-kind cases of some kind.");
        Console.WriteLine($"XENO_TURN_KIND_PASS dispatches={dispatches} skipped={skipped} automatic={automaticTurns} automatic_turns={automatic} attacks={attacks} ethers={ethers} gear_calls={gears} guards={guards} (poor_ethers={poorEthers}) endless_loops={hangs} turn_end_results={results} hp_ep={amounts} boardings={boardings} (loadout7={chuchu} loadout3={bart} field_bytes_set={fieldBytes}) follow_up_passes={followUps} follow_up_turns={followTurns} passes_without_turn={immediate}");
    }

    /// <summary>All eleven characters in the roster (8006ecf4's ability records), the first three active.</summary>
    private static XenoWorld NewWorld()
    {
        var world = new XenoWorld();
        for (int character = 0; character < 11; character++) world.Roster.AddInactive(new CharacterState(character));
        world.Roster.SetActive(new[] { 0, 1, 2 }); foreach (var member in world.Roster.Active) member.Available = true;
        return world;
    }
}
