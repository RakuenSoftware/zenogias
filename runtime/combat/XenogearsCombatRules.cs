using Godot;
using System;
using Wol.Engine.Combat;
using Wol.Engine.Events;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Combat;

/// <summary>Retail Xenogears integer rules; command lifecycle belongs to WoL.</summary>
public sealed class XenogearsCombatRules : ICombatRules
{
    private readonly GArray[] _slots = new GArray[11];
    private static readonly string[][] GrowthStats = { new[] { "max_hp", "attack", "defence", "hit", "evade" }, new[] { "max_ep", "ether", "ether_defence" } };
    private static readonly string[] GrowthTracks = { "physical", "ether" }, GrowthLevels = { "level", "ether_level" };


    public XenogearsCombatRules()
    {
        for (int slot = 0; slot < _slots.Length; slot++) { _slots[slot] = new() { "battle_slots", slot.ToString() }; _slots[slot].MakeReadOnly(); }
    }

    public string Execute(string command, GDictionary world, GDictionary arguments, CommandExecutor executor)
    {
        if (command == "xenogears.plan.calculate")
        {
            using var planBattle = world["battle"].AsGodotDictionary(); using var queue = planBattle["action_queue"].AsGodotDictionary();
            using var actions = queue["actions"].AsGodotDictionary(); using var targets = arguments["targets"].AsGodotArray();
            using var profiles = arguments["profiles"].AsGodotDictionary(); int actorSlot = arguments["actor"].AsInt32(), length = queue["length"].AsInt32();
            if ((uint)actorSlot >= 11 || length < 0 || length > 32) return "Invalid combat action plan.";
            using var actorValue = WorldRules.At(world, _slots[actorSlot]); using var actor = actorValue.AsGodotDictionary();
            string profileKey = profiles.ContainsKey("*") ? "*" : actor["character"].AsInt32().ToString();
            if (!profiles.ContainsKey(profileKey)) return "Missing combatant command profile.";
            using var records = profiles[profileKey].AsGodotDictionary();
            int supportedMask = 0; foreach (var target in targets) supportedMask |= 1 << target.AsInt32();
            for (int index = 0; index < length; index++)
            {
                using var action = actions[index.ToString()].AsGodotDictionary(); string kind = action["kind"].AsString();
                if (kind is "approach" or "relocate")
                {
                    int mask = action["target_mask"].AsInt32(), targetSlot = -1;
                    foreach (var entry in targets) if (mask == 0 || (mask & (1 << entry.AsInt32())) != 0) { targetSlot = entry.AsInt32(); break; }
                    if (targetSlot < 0) return "Unsupported combat approach target.";
                    using var targetValue = WorldRules.At(world, _slots[targetSlot]); using var target = targetValue.AsGodotDictionary();
                    int row = actor["row"].AsInt32(), targetRow = target["row"].AsInt32();
                    using var layout = world["battle_layout"].AsGodotDictionary(); using var routes = layout["routes"].AsGodotDictionary(); using var from = routes[row.ToString()].AsGodotDictionary();
                    action["target"] = targetSlot; action["start_home"] = actor["home"]; action["route"] = from[targetRow.ToString()];
                    if (row != targetRow && action["delay"].AsInt32() != 1 && !(actorSlot < 3 && kind == "approach"))
                    {
                        int offset = actorSlot >= 3 ? 8 : 0; using var planFormations = world["battle_formations"].AsGodotDictionary();
                        using var oldRow = planFormations[(row+offset).ToString()].AsGodotDictionary(); using var newRow = planFormations[(targetRow+offset).ToString()].AsGodotDictionary();
                        if (newRow["count"].AsInt32() < 4)
                        {
                            int bits = newRow["member_mask"].AsInt32(), member = 0; while (member < 4 && (bits & (1 << member)) != 0) member++;
                            if (member == 4) return "Invalid combat formation capacity.";
                            oldRow["member_mask"] = oldRow["member_mask"].AsInt32() & ~(1 << (actor["member"].AsInt32() & 31)) & 255;
                            oldRow["count"] = (oldRow["count"].AsInt32() - 1) & 255;
                            newRow["member_mask"] = bits | (1 << member); newRow["count"] = (newRow["count"].AsInt32() + 1) & 255;
                            actor["row"] = targetRow; actor["member"] = member;
                            using var positions = layout["positions"].AsGodotDictionary(); using var positionsInRow = positions[targetRow.ToString()].AsGodotArray();
                            actor["home"] = positionsInRow[member + (actorSlot >= 3 ? 3 : 0)];
                        }
                    }
                    action["home"] = actor["home"]; continue;
                }
                if (kind != "attack") continue;
                int targetMask = action["target_mask"].AsInt32(); if ((targetMask & (65535 ^ supportedMask)) != 0) return "Unsupported combat packet target.";
                string record = action["damage_record"].AsInt32().ToString(); if (!records.ContainsKey(record)) return "Unsupported combat packet record.";
                using var recipients = records[record].AsGodotDictionary(); using var aggregate = new GDictionary();
                using var working = new GDictionary();
                for (int slot = 0; slot < 11; slot++) working[slot.ToString()] = new GDictionary { ["type"] = -1, ["amount"] = 0 };
                planBattle["damage"] = working;
                for (int slot = 0; slot < 11; slot++) aggregate[slot.ToString()] = new GDictionary { ["type"] = -1, ["amount"] = 0 };
                foreach (var entry in targets)
                {
                    int target = entry.AsInt32(); if ((targetMask & (1 << target)) == 0) continue;
                    if (!recipients.ContainsKey(target.ToString())) return "Missing combat target command profile.";
                    using var steps = recipients[target.ToString()].AsGodotArray(); string error = executor.ExecuteSteps(world, steps); if (error != "") return error;
                    using var result = planBattle["damage"].AsGodotDictionary();
                    for (int slot = 0; slot < 11; slot++)
                    {
                        string key = slot.ToString(); using var packet = result[key].AsGodotDictionary(); if (packet["type"].AsInt32() != -1) aggregate[key] = new GDictionary { ["type"] = packet["type"], ["amount"] = packet["amount"] };
                    }
                }
                // A compact packet receipt drives impact presentation. It
                // contains amounts/types, never a copy of actor/world state.
                planBattle["damage"] = aggregate;
                string applyError = Execute("xenogears.damage.apply", world, arguments, executor); if (applyError != "") return applyError;
                action["damage"] = aggregate;
                if (actorSlot < 3)
                {
                    int recordIndex = action["damage_record"].AsInt32(); string proficiency = "proficiency_" + recordIndex;
                    if (recordIndex < 7 && actor[proficiency].AsInt32() < 65000) actor[proficiency] = (actor[proficiency].AsInt32() + actor["learning_rate"].AsInt32() + actor["learning_modifier"].AsInt32()) & 0xffff;
                }
            }
            queue["plan_completed"] = queue["plan_requested"]; return "";
        }
        if (command == "xenogears.turn.advance")
        {
            using var turnBattle = world["battle"].AsGodotDictionary(); using var cycle = turnBattle["cycle"].AsGodotDictionary();
            using var party = cycle["party_slots"].AsGodotArray(); using var enemies = cycle["enemy_slots"].AsGodotArray(); using var reactions = cycle["end_turn_slots"].AsGodotArray();
            using var queue = turnBattle["action_queue"].AsGodotDictionary(); using var ai = world["battle_ai"].AsGodotDictionary();
            for (int transitions = 0; transitions < 128; transitions++)
            {
                string stage = cycle["stage"].AsString(); int slot = cycle["turn_slot"].AsInt32();
                if (stage == "start")
                {
                    turnBattle["phase"] = "initializing"; turnBattle["time_enabled"] = false;
                    turnBattle["initialize_request"] = turnBattle["initialize_request"].AsInt64() + 1; cycle["stage"] = "initialized"; return "";
                }
                if (stage == "initialized")
                {
                    if (turnBattle["initialize_completed"].AsInt64() != turnBattle["initialize_request"].AsInt64()) return "";
                    cycle["stage"] = "check"; continue;
                }
                if (stage == "check")
                {
                    for (int side = 0; side < 2; side++)
                    {
                        bool alive = false;
                        foreach (var entry in side == 0 ? party : enemies)
                        {
                            using var value = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = value.AsGodotDictionary();
                            if (actor["filled"].AsBool() && actor["hp"].AsInt32() > 0) { alive = true; break; }
                        }
                        if (alive) continue;
                        string outcome = side == 0 ? "defeat" : "victory"; turnBattle["phase"] = outcome; turnBattle["time_enabled"] = false;
                        cycle["result"] = outcome; cycle["stage"] = "finished"; return "";
                    }
                    turnBattle["phase"] = "waiting"; turnBattle["time_enabled"] = true;
                    cycle["time_seen"] = turnBattle["time_completed"]; cycle["stage"] = "time"; return "";
                }
                if (stage == "time")
                {
                    if (turnBattle["time_completed"].AsInt64() <= cycle["time_seen"].AsInt64()) return "";
                    turnBattle["time_enabled"] = false; turnBattle["select_request"] = turnBattle["select_request"].AsInt64() + 1;
                    cycle["stage"] = "selected"; return "";
                }
                if (stage == "selected")
                {
                    if (turnBattle["select_completed"].AsInt64() != turnBattle["select_request"].AsInt64()) return "";
                    slot = turnBattle["active_slot"].AsInt32();
                    if (slot < 0) { cycle["stage"] = "check"; continue; }
                    using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                    if (!actor["filled"].AsBool() || actor["hp"].AsInt32() <= 0) { actor["readiness_ready"] = -1; cycle["stage"] = "check"; continue; }
                    using var expiration = turnBattle["status_expiration"].AsGodotDictionary(); expiration["target"] = slot;
                    expiration["requested"] = expiration["requested"].AsInt64() + 1; cycle["turn_slot"] = slot; cycle["stage"] = "status"; return "";
                }
                if ((uint)slot >= 11) return "Invalid active combat participant.";
                using var actorValue = WorldRules.At(world, _slots[slot]); using var current = actorValue.AsGodotDictionary();
                if (stage == "status")
                {
                    using var expiration = turnBattle["status_expiration"].AsGodotDictionary(); if (expiration["completed"].AsInt64() != expiration["requested"].AsInt64()) return "";
                    turnBattle["phase"] = slot < 3 ? "player" : "enemy"; cycle["turn_requested"] = cycle["turn_requested"].AsInt64() + 1;
                    current["entity_flags"] = current["entity_flags"].AsInt32() & 254;
                    if (slot < 3)
                    {
                        turnBattle["remaining_ap"] = current["ap_per_turn"]; turnBattle["chain"] = 0; turnBattle["player_hit_mask"] = 0; turnBattle["formation_committed"] = false;
                    }
                    else
                    {
                        ai["ready_slot"] = -1; ai["turn_slot"] = slot; queue["expected_actor"] = slot.ToString(); queue["expected_program"] = "turn";
                        queue["sequence_requested"] = queue["sequence_requested"].AsInt64() + 1;
                    }
                    cycle["stage"] = "active"; return "";
                }
                if (stage == "active")
                {
                    if (slot >= 3)
                    {
                        if (queue["sequence_completed"].AsInt64() != queue["sequence_requested"].AsInt64()) return "";
                        cycle["turn_completed"] = cycle["turn_requested"]; cycle["stage"] = "finish"; continue;
                    }
                    if (cycle["turn_completed"].AsInt64() != cycle["turn_requested"].AsInt64()) return "";
                    if (turnBattle["formation_committed"].AsBool()) current["ap_stock"] = Math.Min(28, (current["ap_stock"].AsInt32() + turnBattle["remaining_ap"].AsInt32()) & 255);
                    cycle["post_index"] = 0; cycle["stage"] = "post"; continue;
                }
                if (stage == "post_wait")
                {
                    if (queue["sequence_completed"].AsInt64() != queue["sequence_requested"].AsInt64()) return "";
                    cycle["stage"] = "post"; continue;
                }
                if (stage == "post")
                {
                    int index = cycle["post_index"].AsInt32();
                    if (index >= reactions.Count) { cycle["stage"] = "finish"; continue; }
                    int enemy = reactions[index].AsInt32(); cycle["post_index"] = index + 1;
                    using var value = WorldRules.At(world, _slots[enemy]); using var target = value.AsGodotDictionary();
                    if ((turnBattle["player_hit_mask"].AsInt32() & (1 << enemy)) == 0 || !target["filled"].AsBool() || target["hp"].AsInt32() <= 0 && (target["status34"].AsInt32() & 0x800) == 0) continue;
                    turnBattle["phase"] = "player_end"; ai["ready_slot"] = -1; ai["ready_program"] = ""; ai["end_turn_slot"] = enemy;
                    queue["expected_actor"] = enemy.ToString(); queue["expected_program"] = "end_turn"; queue["sequence_requested"] = queue["sequence_requested"].AsInt64() + 1;
                    cycle["stage"] = "post_wait"; return "";
                }
                if (stage == "finish")
                {
                    if (!current["filled"].AsBool() || current["hp"].AsInt32() <= 0) { current["readiness_ready"] = -1; cycle["stage"] = "check"; continue; }
                    turnBattle["reload_completed_slot"] = -1; turnBattle["reload_slot"] = slot; cycle["stage"] = "reloaded"; return "";
                }
                if (stage == "reloaded")
                {
                    if (turnBattle["reload_completed_slot"].AsInt32() != slot) return "";
                    current["readiness"] = turnBattle["reload_value"]; current["readiness_saved"] = turnBattle["reload_value"]; current["readiness_ready"] = 0;
                    cycle["stage"] = "check"; continue;
                }
                if (stage == "finished") return "";
                return "Unknown combat turn phase: " + stage;
            }
            return "Combat turn progression exceeds its execution bound.";
        }
        if (command == "xenogears.readiness.tick")
        {
            using var timingBattle = world["battle"].AsGodotDictionary();
            if (timingBattle["time_enabled"].AsBool())
                for (int slot = 0; slot < 11; slot++)
                {
                    using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                    if (!actor["filled"].AsBool() || actor["readiness_ready"].AsInt32() != 0) continue;
                    int step = ((actor["status84"].AsInt32() | actor["status86"].AsInt32()) & 0x8000) != 0 ? 2 : 1;
                    int status = actor["status7c"].AsInt32();
                    if ((status & 0x1000) != 0)
                    {
                        int half = actor["readiness_half"].AsInt32() ^ 1; actor["readiness_half"] = half & 0xffff;
                        if (half != 0) continue;
                    }
                    if ((status & 0x2000) != 0)
                    {
                        int stop = (actor["stop_ticks"].AsInt32() - step) & 255; actor["stop_ticks"] = stop;
                        if (stop == 0) actor["status7c"] = status & 0xdfff;
                        continue;
                    }
                    if ((status & 0x80) != 0 || (actor["status80"].AsInt32() & 0x1000) != 0) continue;
                    int remaining = unchecked((short)(actor["readiness"].AsInt32() - step));
                    actor["readiness"] = Math.Max(0, remaining);
                    if (remaining <= 0) actor["readiness_ready"] = 1;
                }
            timingBattle["time_completed"] = timingBattle["time_request"]; return "";
        }
        if (command == "xenogears.readiness.select")
        {
            using var timingBattle = world["battle"].AsGodotDictionary(); using var order = timingBattle["turn_order"].AsGodotArray();
            int cursor = timingBattle["turn_cursor"].AsInt32(); timingBattle["active_slot"] = -1;
            if (order.Count != 11 || (uint)cursor >= 11) return "Invalid timingBattle turn order.";
            for (int offset = 0; offset < 11; offset++)
            {
                int index = (cursor + offset) % 11, slot = order[index].AsInt32();
                if ((uint)slot >= 11) return "Invalid timingBattle turn participant.";
                using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                if (actor["readiness_ready"].AsInt32() != 1) continue;
                timingBattle["active_slot"] = slot; timingBattle["turn_cursor"] = (index + 1) % 11; break;
            }
            timingBattle["select_completed"] = timingBattle["select_request"]; return "";
        }
        if (command == "xenogears.readiness.reload")
        {
            using var timingBattle = world["battle"].AsGodotDictionary(); int slot = timingBattle["reload_slot"].AsInt32();
            if ((uint)slot >= 11) return "Invalid timingBattle turn participant.";
            using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
            int score = actor[slot < 3 && actor["mounted"].AsBool() ? "gear_agility" : "agility"].AsInt32();
            if (slot < 3) score = unchecked(score - actor["action_modifier"].AsInt32());
            score = slot < 3 && score <= 0 ? 9 : unchecked(score * 9);
            if (score > 165) score = 160;
            uint seed = unchecked((uint)world["random_seed"].AsInt64() * 1103515245u + 12345u); world["random_seed"] = seed;
            timingBattle["reload_value"] = (165 - score - ((int)((seed >> 16) & 7) - 4)) & 255;
            timingBattle["reload_completed_slot"] = slot; timingBattle["reload_slot"] = -1; return "";
        }
        if (command == "xenogears.readiness.initialize")
        {
            using var timingBattle = world["battle"].AsGodotDictionary(); timingBattle["time_enabled"] = false; timingBattle["turn_cursor"] = 0;
            using var order = new GArray(); timingBattle["turn_order"] = order;
            for (int slot = 0; slot < 11; slot++)
            {
                using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                actor["readiness_ready"] = 0; actor["readiness_half"] = 0; int delay = 255;
                if (actor["filled"].AsBool())
                {
                    timingBattle["reload_slot"] = slot;
                    string error = Execute("xenogears.readiness.reload", world, arguments, executor); if (error != "") return error;
                    delay = timingBattle["reload_value"].AsInt32();
                }
                actor["readiness"] = delay; actor["readiness_saved"] = delay;
            }
            uint seed = unchecked((uint)world["random_seed"].AsInt64()); int used = 0, draws = 0;
            while (order.Count < 11)
            {
                if (++draws > 32768) return "Battle turn permutation exceeds its execution bound.";
                seed = unchecked(seed * 1103515245u + 12345u); int slot = (int)((seed >> 16) & 255) % 11;
                if ((used & (1 << slot)) != 0) continue;
                used |= 1 << slot; order.Add(slot);
            }
            world["random_seed"] = seed; int minimum = 65535;
            for (int slot = 0; slot < 11; slot++)
            {
                using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                if (!actor["filled"].AsBool()) continue;
                if (slot >= 3 && (actor["status34"].AsInt32() & 0x200) != 0) { actor["readiness"] = 1; actor["readiness_saved"] = 1; }
                minimum = Math.Min(minimum, actor["readiness"].AsInt32());
            }
            for (int slot = 0; slot < 11; slot++)
            {
                using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                if (actor["filled"].AsBool()) actor["readiness"] = (actor["readiness"].AsInt32() - minimum + 1) & 0xffff;
            }
            timingBattle["initialize_completed"] = timingBattle["initialize_request"]; return "";
        }
        if (command == "xenogears.results.levels")
        {
            using var resultBattle = world["battle"].AsGodotDictionary(); using var results = resultBattle["results"].AsGodotDictionary();
            using var actors = world["actors"].AsGodotDictionary(); using var gains = results["gains"].AsGodotDictionary();
            using var profiles = results["growth_profiles"].AsGodotDictionary(); using var thresholds = results["thresholds"].AsGodotDictionary();
            uint seed = unchecked((uint)world["random_seed"].AsInt64()); int advances = 0;
            for (int character = 0; character < 11; character++)
            {
                string key = character.ToString(); using var gain = gains[key].AsGodotDictionary(); if (!gain["eligible"].AsBool()) continue;
                using var actorValue = WorldRules.At(world, new GArray { "actors", key }); using var actor = actorValue.AsGodotDictionary(); using var profile = profiles[actor["command_loadout"].AsInt32().ToString()].AsGodotDictionary();
                for (int track = 0; track < 2; track++)
                {
                    string name = GrowthTracks[track], levelKey = GrowthLevels[track], remainingKey = name + "_exp_remaining";
                    uint award = unchecked((uint)gain[name].AsInt64()); int level = actor[levelKey].AsInt32();
                    actor[name + "_exp"] = unchecked((uint)(actor[name + "_exp"].AsInt64() + award));
                    int remaining = unchecked((int)(actor[remainingKey].AsInt64() - (level == 99 ? 0 : award)));
                    actor[remainingKey] = remaining;
                    while (remaining <= 0)
                    {
                        if (++advances > 32768) return "Result level progression exceeds its execution bound.";
                        level = (level + 1) & 255; if (level >= 100 && results["standard_progression"].AsBool()) level = (level - 1) & 255;
                        actor[levelKey] = level;
                        remaining = unchecked(remaining + thresholds[level.ToString()].AsInt32()); actor[remainingKey] = remaining;
                        foreach (string stat in GrowthStats[track])
                        {
                            bool below = level < 100; int current = actor[stat].AsInt32();
                            int target = profile[stat + (below ? "_below" : "_above")].AsInt32();
                            int denominator = (below ? stat == "max_ep" ? 99 : 100 : stat == "max_hp" ? 201 : 200) - level;
                            seed = unchecked(seed * 1103515245u + 12345u); world["random_seed"] = seed;
                            int roll = (int)((seed >> 16) & 32767) % 100;
                            int score = unchecked(target - current + (stat == "max_hp" && below ? 99 - level : 0));
                            if (stat == "max_hp")
                            {
                                denominator = unchecked(denominator * 100); if (denominator == 0) return "Integer division by zero.";
                                score = below ? unchecked(score * roll) / denominator : unchecked(score / denominator * roll * 2);
                                score = unchecked((short)(score + 2)); if (score >= 0) current = unchecked((ushort)(current + score));
                            }
                            else
                            {
                                score = unchecked(score * 100);
                                score = denominator == 0 ? score < 0 ? 1 : -1 : score / denominator;
                                score = unchecked((short)(score - 50 + roll)); if (score >= 50) current = (current + 1) & 255;
                            }
                            actor[stat] = Math.Min(current, stat == "max_hp" ? 999 : stat == "max_ep" ? 99 : 200);
                        }
                    }
                }
            }
            results["levels_applied"] = true; return "";
        }
        if (command == "xenogears.results.ap_levels")
        {
            using var resultBattle = world["battle"].AsGodotDictionary(); using var results = resultBattle["results"].AsGodotDictionary();
            using var actors = world["actors"].AsGodotDictionary(); using var thresholds = results["ap_thresholds"].AsGodotDictionary();
            for (int character = 0; character < 11; character++)
            {
                string key = character.ToString(); using var actorValue = WorldRules.At(world, new GArray { "actors", key }); using var actor = actorValue.AsGodotDictionary(); int current = actor["ap_per_turn"].AsInt32();
                if (current < 3 || current > 6 || current == 6 && !results["advanced_deathblows"].AsBool()) continue;
                using var required = thresholds[key].AsGodotArray(); if (actor["level"].AsInt32() >= required[current-3].AsInt32()) actor["ap_per_turn"] = current + 1;
            }
            results["ap_levels_applied"] = true; return "";
        }
        if (command == "xenogears.results.unlocks")
        {
            using var resultBattle = world["battle"].AsGodotDictionary(); using var results = resultBattle["results"].AsGodotDictionary();
            using var profiles = results["unlock_profiles"].AsGodotDictionary(); using var slots = results["unlock_party_slots"].AsGodotArray(); using var notices = results["unlocks"].AsGodotDictionary();
            foreach (var slotValue in slots)
            {
                int slot = slotValue.AsInt32(); using var actorValue = WorldRules.At(world, _slots[slot]); using var actor = actorValue.AsGodotDictionary();
                if (!actor["filled"].AsBool() || (actor["status7c"].AsInt32() & 0x8000) != 0) continue;
                string character = actor["character"].AsInt32().ToString(); if (!profiles.ContainsKey(character)) continue;
                using var profile = profiles[character].AsGodotDictionary(); using var primary = profile["primary"].AsGodotArray(); using var secondary = profile["secondary"].AsGodotArray();
                using var physicalLevels = profile["levels"].AsGodotArray(); using var notice = notices[slot.ToString()].AsGodotDictionary();
                int level = actor["level"].AsInt32(), physical = actor["abilities_0"].AsInt32(), ether = actor["abilities_1"].AsInt32();
                for (int candidate = 0; candidate < 13; candidate++)
                {
                    if (candidate == 7 && !results["advanced_deathblows"].AsBool()) break;
                    int mask = 0x8000 >> candidate; if ((physical & mask) != 0) continue;
                    if (level < physicalLevels[candidate].AsInt32()) break;
                    using var required = primary[candidate].AsGodotArray(); bool learned = true;
                    for (int practice = 0; practice < 7; practice++) if (actor["proficiency_" + practice].AsInt32() < required[practice].AsInt32()) { learned = false; break; }
                    if (learned) { physical |= mask; actor["abilities_0"] = physical; notice["physical"] = candidate; break; }
                }
                for (int candidate = 0; candidate < 12; candidate++)
                {
                    int required = secondary[candidate].AsInt32(); if (required == 255) break;
                    int mask = 0x8000 >> candidate;
                    if (level >= required && (ether & mask) == 0) { ether |= mask; actor["abilities_1"] = ether; notice["ether"] = candidate+1; break; }
                }
                for (int category = 0; category < 2; category++)
                {
                    using var mappings = profile[category == 0 ? "derived_physical" : "derived_ether"].AsGodotArray();
                    string output = category == 0 ? "abilities_2" : "abilities_3"; int flags = actor[output].AsInt32();
                    for (int index = 0; index < mappings.Count; index++)
                    {
                        int mapping = mappings[index].AsInt32(); if (mapping == (category == 0 ? 255 : 0)) break;
                        if (((category == 0 ? physical : ether) & (0x8000 >> ((mapping-1)&31))) != 0) flags |= 0x8000 >> (index + (category == 0 ? 3 : 0));
                    }
                    actor[output] = flags & 0xffff;
                }
            }
            foreach (var slotValue in slots)
            {
                using var actorValue = WorldRules.At(world, _slots[slotValue.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if (!actor["filled"].AsBool()) continue;
                int level = actor["level"].AsInt32(), flags = actor["abilities_2"].AsInt32();
                if (level >= 50) flags |= 8; if (level >= 60) flags |= 4; if (level >= 70) flags |= 2; actor["abilities_2"] = flags & 0xffff;
            }
            results["unlocks_applied"] = true; return "";
        }
        if (command == "xenogears.physical")
        {
            int actorSlot = arguments["actor"].AsInt32(), targetSlot = arguments["target"].AsInt32();
            if ((uint)actorSlot >= 11 || (uint)targetSlot >= 11) return "Invalid combat participant.";
            using var aValue = WorldRules.At(world, _slots[actorSlot]); using var a = aValue.AsGodotDictionary();
            using var tValue = WorldRules.At(world, _slots[targetSlot]); using var t = tValue.AsGodotDictionary();
            using var boundBattle = world["battle"].AsGodotDictionary(); using var boundDamage = boundBattle["damage"].AsGodotDictionary();
            using var packet = boundDamage[targetSlot.ToString()].AsGodotDictionary();
            using var physicalBattle = world["battle"].AsGodotDictionary(); using var packets = physicalBattle["damage"].AsGodotDictionary();
            foreach (var entry in packets.Values) { using var result = entry.AsGodotDictionary(); result["type"] = -1; result["amount"] = 0; }
            if ((t["status34"].AsInt32() & 0x8000) != 0) { packet["type"] = 0; return ""; }
            int aAccuracy = a["status84"].AsInt32() | a["status86"].AsInt32(), tAccuracy = t["status84"].AsInt32() | t["status86"].AsInt32();
            int aPower = a["status88"].AsInt32() | a["status8a"].AsInt32(), tPower = t["status88"].AsInt32() | t["status8a"].AsInt32();
            int aElement = a["status8c"].AsInt32() | a["status8e"].AsInt32(), tElement = t["status8c"].AsInt32() | t["status8e"].AsInt32();
            int aStatus = a["status7c"].AsInt32(), tStatus = t["status7c"].AsInt32();
            uint seed = unchecked((uint)world["random_seed"].AsInt64()); int hit;
            if ((tAccuracy & 0x100) != 0) hit = 3;
            else if ((tStatus & 0x2000) != 0 || (t["status80"].AsInt32() & 0x1000) != 0) hit = 1;
            else
            {
                int difference = a["hit"].AsInt32() + arguments["hit_modifier"].AsInt32() - t["evade"].AsInt32();
                int modifier = ((aStatus & 0x400) != 0 ? -50 : 0) + ((aAccuracy & 0x1000) != 0 ? 30 : 0);
                int avoid = (tAccuracy & 0x800) != 0 ? 50 : 0;
                seed = unchecked(seed * 1103515245u + 12345u); world["random_seed"] = seed;
                int roll = (int)((seed >> 16) & 32767) % 100, delta = unchecked((short)(roll - difference));
                if ((t["entity_flags"].AsInt32() & 1) != 0) hit = roll > 94 ? 1 : 2;
                else if ((tAccuracy & 0x20) != 0) hit = delta < 50 ? 1 : 3;
                else if ((tAccuracy & 0x40) != 0) hit = delta < 50 ? 1 : 2;
                else
                {
                    int threshold = unchecked((short)(modifier - avoid + 90));
                    if (delta >= threshold) hit = 3;
                    else
                    {
                        seed = unchecked(seed * 1103515245u + 12345u); world["random_seed"] = seed;
                        roll = (int)((seed >> 16) & 32767) % 100; delta = unchecked((short)(roll - difference));
                        threshold = unchecked((short)(threshold - 5)); hit = delta >= threshold ? 2 : 1;
                    }
                }
            }
            int factor = 4 + ((aAccuracy & 0x2000) != 0 ? 1 : 0) - ((aStatus & 0x200) != 0 ? 1 : 0);
            if ((aAccuracy & 0x400) != 0)
            {
                int divisor = a["max_hp"].AsInt32() / 10;
                if (divisor == 0) return "Integer division by zero.";
                factor += 10 - a["hp"].AsInt32() / divisor;
            }
            int offence = unchecked((ushort)(a["attack"].AsInt32() * (factor & 255) / 4));
            if (arguments["party"].AsBool() && a["command_loadout"].AsInt32() == 10) offence = unchecked((ushort)(offence + offence / 5));
            int defence = t["defence"].AsInt32(); if ((tAccuracy & 0x100) != 0) defence = defence * 3 / 2;
            defence = unchecked((ushort)(defence + t["armour"].AsInt32()));
            int dead = 0;
            for (int slot = 0; slot < 3; slot++) { using var memberValue = WorldRules.At(world, _slots[slot]); using var member = memberValue.AsGodotDictionary(); if ((member["status7c"].AsInt32() & 0x8000) != 0) dead++; }
            int traits = t["status32"].AsInt32();
            if (dead > 0)
            {
                if ((traits & 4) != 0) defence = unchecked((ushort)(defence * (4 - dead) / 4));
                if ((traits & 2) != 0) defence = unchecked((ushort)(defence * (dead + 2) / 2));
                if ((traits & 1) != 0) defence = unchecked((ushort)(defence * (dead + 2) / 2));
            }
            if ((aPower & 8) != 0) offence = unchecked((ushort)(offence + offence / 5));
            if ((aPower & 2) != 0) offence = unchecked((ushort)(offence + offence / 10));
            if ((aPower & 4) != 0) offence = unchecked((ushort)(offence - offence / 5));
            if ((aPower & 1) != 0) offence = unchecked((ushort)(offence - offence / 10));
            if ((tPower & 4) != 0) defence = unchecked((ushort)(defence + defence / 5));
            if ((tPower & 1) != 0) defence = unchecked((ushort)(defence + defence / 10));
            if ((tPower & 8) != 0) defence = unchecked((ushort)(defence - defence / 5));
            if ((tPower & 2) != 0) defence = unchecked((ushort)(defence - defence / 10));
            int tStatus80 = t["status80"].AsInt32(), aStatus80 = a["status80"].AsInt32();
            if ((tStatus80 & 0x40) != 0) { defence = unchecked((ushort)(defence - defence / 4)); t["status80"] = tStatus80 & 0xffbf; }
            if ((aStatus80 & 0x80) != 0) { offence = unchecked((ushort)(offence - offence / 4)); a["status80"] = aStatus80 & 0xff7f; }
            int element = aElement >> 12, resistance = (tElement >> 8) & 15;
            int weak = t["status38"].AsInt32() & element & 63; int elementFactor = weak != 0 ? ((t["status38"].AsInt32() & 0x40) != 0 ? 20 : 17) : 10;
            if ((resistance & element) != 0 && (tElement & 2) != 0)
            {
                elementFactor -= 3; if ((tElement & 4) != 0) elementFactor -= 3; if ((tElement & 8) != 0) hit = 4;
            }
            if (element == 2 && (resistance & 1) != 0 || element == 1 && (resistance & 2) != 0 || element == 4 && (resistance & 8) != 0 || element == 8 && (resistance & 4) != 0) elementFactor += 3;
            offence = unchecked((ushort)(offence * Math.Max(1, elementFactor) / 10));
            if ((a["status32"].AsInt32() & 16) != 0) offence = unchecked((ushort)(offence + offence / 5));
            if ((traits & 16) != 0) defence = unchecked((ushort)(defence + defence / 5));
            int amount = unchecked((offence * 4 - defence * 3) * arguments["power"].AsInt32()) / 20;
            if (amount < 1) amount = 0;
            else
            {
                int spread = amount < 10 ? 2 : amount / 10 + 2;
                seed = unchecked(seed * 1103515245u + 12345u); world["random_seed"] = seed;
                amount = unchecked(amount + (int)((seed >> 16) & 32767) % spread);
            }
            if (hit == 1) { amount = Math.Max(1, amount); packet["type"] = 0; }
            else if (hit == 2) { amount /= 2; packet["type"] = 5; }
            else if (hit == 3) { amount = 0; packet["type"] = 4; }
            else packet["type"] = 2;
            packet["amount"] = Math.Min(9999, amount);
            return "";
        }
        if (command is "xenogears.drain" or "xenogears.post_attack")
        {
            int actorSlot = arguments["actor"].AsInt32(), targetSlot = arguments["target"].AsInt32();
            if ((uint)actorSlot >= 11 || (uint)targetSlot >= 11) return "Invalid combat participant.";
            using var aValue = WorldRules.At(world, _slots[actorSlot]); using var a = aValue.AsGodotDictionary();
            using var tValue = WorldRules.At(world, _slots[targetSlot]); using var t = tValue.AsGodotDictionary();
            using var boundBattle = world["battle"].AsGodotDictionary(); using var boundDamage = boundBattle["damage"].AsGodotDictionary();
            using var packet = boundDamage[targetSlot.ToString()].AsGodotDictionary();
            using var self = boundDamage[actorSlot.ToString()].AsGodotDictionary();
            uint seed = unchecked((uint)world["random_seed"].AsInt64());
            if (command == "xenogears.drain")
            {
                using var drainBattle = world["battle"].AsGodotDictionary(); using var packets = drainBattle["damage"].AsGodotDictionary();
                foreach (var entry in packets.Values) { using var result = entry.AsGodotDictionary(); result["type"] = -1; result["amount"] = 0; }
                seed = unchecked(seed * 1103515245u + 12345u); world["random_seed"] = seed;
                int roll = (int)((seed >> 16) & 32767) % 100, mode = arguments["stat_selector"].AsInt32();
                int accuracy = arguments["accuracy_mode"].AsInt32() == 0 ? a["special_accuracy"].AsInt32() : arguments["accuracy"].AsInt32();
                if (roll > accuracy || mode is 2 or 3 && ((t["status88"].AsInt32() | t["status8a"].AsInt32()) & 0x200) != 0) { packet["type"] = 6; return ""; }
                uint amount;
                if (mode == 5) amount = unchecked((uint)(t["hp"].AsInt64() - 1));
                else
                {
                    var owner = mode is 0 or 2 ? a : t;
                    amount = unchecked((uint)(owner[mode is 2 or 3 ? "max_ep" : "max_hp"].AsInt64() * arguments["power"].AsInt64())) / 20;
                }
                amount &= 0xffff;
                self["type"] = mode is 2 or 3 ? 3 : 2; self["amount"] = amount;
                packet["type"] = mode is 2 or 3 ? 1 : 0; packet["amount"] = amount;
                return "";
            }
            if (packet["type"].AsInt32() == 0)
            {
                uint amount = unchecked((uint)packet["amount"].AsInt64());
                if (arguments["party"].AsBool() && amount == t["hp"].AsInt64())
                {
                    int tracker = (a["kill_tracker"].AsInt32() + 1) & 0xffff;
                    if (tracker <= 65000) a["kill_tracker"] = tracker;
                }
                int status80 = t["status80"].AsInt32() & 0xefff;
                if ((status80 & 0x2000) != 0)
                {
                    seed = unchecked(seed * 1103515245u + 12345u); world["random_seed"] = seed;
                    if (((seed >> 16) & 32767) % 100 < 70) status80 &= 0xdfff;
                }
                t["status80"] = status80;
                if ((t["status32"].AsInt32() & 0x80) != 0)
                {
                    seed = unchecked(seed * 1103515245u + 12345u); world["random_seed"] = seed;
                    int threshold = t["command_loadout"].AsInt32() == 0 ? 80 : 60;
                    amount = ((seed >> 16) & 32767) % 100 < threshold ? amount / 2 : unchecked(amount + amount / 2);
                    packet["amount"] = amount;
                }
                if ((t["status32"].AsInt32() & 0x20) != 0) { self["type"] = 0; self["amount"] = amount; }
                if (arguments["party"].AsBool() && arguments["distinct"].AsBool() && (t["status7c"].AsInt32() & 2) != 0)
                {
                    t["status7c"] = t["status7c"].AsInt32() & 0xfffd; t["commands_enabled"] = t["commands_default"];
                }
                if (t["command_loadout"].AsInt32() == 3 && t["hp"].AsInt64() <= amount)
                    for (int slot = 3; slot < 11; slot++) { using var enemyValue = WorldRules.At(world, _slots[slot]); using var enemy = enemyValue.AsGodotDictionary(); enemy["status80"] = enemy["status80"].AsInt32() & 0xffdf; }
            }
            int kind = packet["type"].AsInt32();
            if ((t["status36"].AsInt32() & 0x8000) != 0)
            {
                if (kind == 2) packet["type"] = 0;
                else if (kind is 0 or 5) packet["type"] = 2;
            }
            kind = packet["type"].AsInt32();
            if ((t["status86"].AsInt32() & 0x80) != 0 && kind == 2) packet["amount"] = unchecked((uint)(packet["amount"].AsInt64() * 2));
            if ((t["status8a"].AsInt32() & 0x200) != 0 && kind == 1) packet["amount"] = 0;
            return "";
        }
        if (command != "xenogears.damage.apply") return "Unknown Xenogears combat command: " + command;
        using var battle = world["battle"].AsGodotDictionary();
        using var damage = battle["damage"].AsGodotDictionary();
        using var changed = battle["hp_changed"].AsGodotDictionary();
        using var formations = world["battle_formations"].AsGodotDictionary();
        int resultMask = 0;
        bool healBase = battle["heal_base_stats"].AsBool();
        for (int slot = 0; slot < _slots.Length; slot++)
        {
            using var actorValue = WorldRules.At(world, _slots[slot]); using var actor = actorValue.AsGodotDictionary();
            if (!actor["filled"].AsBool()) continue;
            if ((actor["status7c"].AsInt32() & 0x8000) != 0) { resultMask |= 1 << slot; continue; }
            string key = slot.ToString(); using var packet = damage[key].AsGodotDictionary();
            int kind = packet["type"].AsInt32(); long amount = packet["amount"].AsInt64();
            bool mounted = actor["mounted"].AsBool(), hpChanged = false;
            if (kind is 0 or 5 or 7 or 8)
            {
                string field = mounted ? "gear_hp" : "hp";
                long current = mounted ? unchecked((int)actor[field].AsInt64()) : unchecked((short)actor[field].AsInt64());
                long incoming = mounted ? unchecked((ushort)amount) : unchecked((short)amount);
                long remaining = Math.Max(0, unchecked((int)(current - incoming)));
                actor[field] = mounted ? unchecked((uint)remaining) : unchecked((ushort)remaining);
                if (remaining == 0)
                {
                    resultMask |= 1 << slot;
                    actor["status7c"] = (actor["status7c"].AsInt32() | 0x8000) & 0xffff;
                    if (mounted) actor["gear_status7c"] = (actor["gear_status7c"].AsInt32() | 0x8000) & 0xffff;
                    if (slot > 2)
                    {
                        string row = (actor["row"].AsInt32() + 8 + (mounted ? 16 : 0)).ToString();
                        using var formation = formations[row].AsGodotDictionary();
                        formation["count"] = (formation["count"].AsInt32() - 1) & 0xff;
                        formation["member_mask"] = formation["member_mask"].AsInt32() & ~(1 << (actor["member"].AsInt32() & 31)) & 0xff;
                    }
                }
                hpChanged = true;
            }
            else if (kind is 1 or 9)
                actor["ep"] = unchecked((ushort)Math.Max(0, unchecked((short)actor["ep"].AsInt64()) - unchecked((short)amount)));
            else if (kind == 2)
            {
                string field = !mounted || healBase ? "hp" : "gear_hp", maximum = field == "hp" ? "max_hp" : "gear_max_hp";
                long total = field == "hp" ? unchecked((ushort)(actor[field].AsInt64() + amount)) : unchecked((uint)(actor[field].AsInt64() + amount));
                actor[field] = Math.Min(total, actor[maximum].AsInt64()); hpChanged = true;
            }
            else if (kind == 3 && (!mounted || healBase))
                actor["ep"] = Math.Min(unchecked((ushort)(actor["ep"].AsInt64() + amount)), actor["max_ep"].AsInt64());
            else if (kind == 10) { actor["fuel"] = unchecked((ushort)Math.Max(0, actor["fuel"].AsInt64() - amount)); hpChanged = true; }
            else if (kind == 11) { actor["fuel"] = Math.Min(unchecked((ushort)(actor["fuel"].AsInt64() + amount)), actor["max_fuel"].AsInt64()); hpChanged = true; }
            if (hpChanged) changed[key] = 1;
        }
        battle["damage_result_mask"] = resultMask;
        return "";
    }
}
