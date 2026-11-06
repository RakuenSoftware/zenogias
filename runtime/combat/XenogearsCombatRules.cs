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
    // Native commands declare their mutation boundaries once. The shared
    // event owner can leave unrelated presentation programs asleep; arithmetic
    // still resolves synchronously and no before/after world is manufactured.
    public IReadOnlyDictionary<string, string[][]> WritePaths { get; } = new Dictionary<string, string[][]>
    {
        ["xenogears.ai.begin"] = new[] { new[] { "battle_ai" } },
        ["xenogears.ai.append_action"] = new[] { new[] { "battle_ai", "plan" }, new[] { "battle_ai", "plan_length" } },
        ["xenogears.ai.choose_target"] = new[] { new[] { "battle_ai", "enemies" }, new[] { "random_seed" } },
        ["xenogears.ai.count_row"] = new[] { new[] { "battle_ai", "enemies" } },
        ["xenogears.status.duration"] = new[] { new[] { "battle" }, new[] { "battle_slots" } },
        ["xenogears.status.expire"] = new[] { new[] { "battle", "status_expiration" }, new[] { "battle_slots" } },
        ["xenogears.targets.navigate"] = new[] { new[] { "battle", "target_navigation" } },
        ["xenogears.targets.priority"] = new[] { new[] { "battle", "target_priority" } },
        ["xenogears.sequence.begin"] = new[] { new[] { "battle", "action_queue" }, new[] { "battle", "player_plan" }, new[] { "battle_ai", "plan" } },
        ["xenogears.sequence.next"] = new[] { new[] { "battle", "action_queue" } },
        ["xenogears.sequence.finish"] = new[] { new[] { "battle", "action_queue" } },
        ["xenogears.plan.calculate"] = new[] { new[] { "battle" }, new[] { "battle_slots" }, new[] { "battle_formations" }, new[] { "random_seed" } },
        ["xenogears.turn.advance"] = new[] { new[] { "battle" }, new[] { "battle_slots" }, new[] { "battle_ai" } },
        ["xenogears.readiness.tick"] = new[] { new[] { "battle" }, new[] { "battle_slots" } },
        ["xenogears.readiness.select"] = new[] { new[] { "battle" } },
        ["xenogears.readiness.reload"] = new[] { new[] { "battle" }, new[] { "random_seed" } },
        ["xenogears.readiness.initialize"] = new[] { new[] { "battle" }, new[] { "battle_slots" }, new[] { "random_seed" } },
        ["xenogears.physical"] = new[] { new[] { "battle" }, new[] { "battle_slots" }, new[] { "random_seed" } },
        ["xenogears.drain"] = new[] { new[] { "battle" }, new[] { "battle_slots" }, new[] { "random_seed" } },
        ["xenogears.post_attack"] = new[] { new[] { "battle" }, new[] { "battle_slots" }, new[] { "battle_formations" }, new[] { "random_seed" } },
        ["xenogears.damage.apply"] = new[] { new[] { "battle" }, new[] { "battle_slots" }, new[] { "battle_formations" } },
        ["xenogears.results.awards"] = new[] { new[] { "battle", "results" } },
        ["xenogears.results.notices"] = new[] { new[] { "battle", "results" } },
        ["xenogears.results.drops"] = new[] { new[] { "battle", "results" }, new[] { "random_seed" } },
        ["xenogears.results.delivery"] = new[] { new[] { "battle", "results" }, new[] { "gold" }, new[] { "inventory" }, new[] { "inventory_slots" } },
        ["xenogears.results.finalize"] = new[] { new[] { "battle", "results" }, new[] { "battle_slots" } },
        ["xenogears.results.levels"] = new[] { new[] { "battle", "results" }, new[] { "actors" }, new[] { "random_seed" } },
        ["xenogears.results.ap_levels"] = new[] { new[] { "battle", "results" }, new[] { "actors" } },
        ["xenogears.results.unlocks"] = new[] { new[] { "battle", "results" }, new[] { "battle_slots" } },
    };
    private readonly GArray[] _slots = new GArray[11];
    private readonly GArray _queuePath = new() { "battle", "action_queue" };
    private readonly GArray _sentinelSlotPath = new() { "battle_slots", "11" };
    private static readonly string[][] GrowthStats = { new[] { "max_hp", "attack", "defence", "hit", "evade" }, new[] { "max_ep", "ether", "ether_defence" } };
    private static readonly string[] GrowthTracks = { "physical", "ether" }, GrowthLevels = { "level", "ether_level" };


    public XenogearsCombatRules()
    {
        _sentinelSlotPath.MakeReadOnly();
        for (int slot = 0; slot < _slots.Length; slot++) { _slots[slot] = new() { "battle_slots", slot.ToString() }; _slots[slot].MakeReadOnly(); }
    }

    public string Execute(string command, GDictionary world, GDictionary arguments, CommandExecutor executor)
    {
        if (command == "xenogears.ai.begin")
        {
            using var ai = world["battle_ai"].AsGodotDictionary();
            foreach (string name in new[] { "scratch", "plan" })
                if (ai.TryGetValue(name, out var value)) { using var owned = value; using var record = value.AsGodotDictionary(); record.Clear(); }
                else ai[name] = new GDictionary();
            if (!ai.ContainsKey("contexts")) ai["contexts"] = new GDictionary();
            using var contexts = ai["contexts"].AsGodotDictionary();
            for (int cursor = 0; cursor < 32; cursor++)
            {
                string key = cursor.ToString(); if (!contexts.ContainsKey(key)) contexts[key] = new GDictionary();
                using var row = contexts[key].AsGodotDictionary(); for (int column = 0; column < 8; column++) row[column.ToString()] = 0;
            }
            ai["plan_length"] = 0; return "";
        }
        if (command == "xenogears.ai.append_action")
        {
            using var ai = world["battle_ai"].AsGodotDictionary(); using var contexts = ai["contexts"].AsGodotDictionary(); using var plan = ai["plan"].AsGodotDictionary();
            int cursor = arguments["cursor"].AsInt32(); string key = cursor.ToString(), kind = arguments["kind"].AsString(); using var row = contexts[key].AsGodotDictionary();
            plan[key] = new GDictionary { ["kind"] = kind, ["damage_record"] = row["1"], ["animation"] = unchecked((sbyte)row["2"].AsInt32()), ["name"] = row["3"], ["argument"] = unchecked((short)(row["4"].AsInt32() | row["5"].AsInt32() << 8)), ["target_mask"] = row["6"].AsInt32() | row["7"].AsInt32() << 8, ["delay"] = row["4"] };
            ai["plan_length"] = kind == "end" ? cursor : cursor + 1; return "";
        }
        if (command is "xenogears.ai.choose_target" or "xenogears.ai.count_row")
        {
            using var ai = world["battle_ai"].AsGodotDictionary(); using var enemies = ai["enemies"].AsGodotDictionary(); using var variables = enemies[arguments["slot"].AsInt32().ToString()].AsGodotDictionary(); using var words = variables["words"].AsGodotDictionary();
            if (command == "xenogears.ai.choose_target")
            {
                using var actorValue = WorldRules.At(world, _slots[arguments["slot"].AsInt32()]); using var actor = actorValue.AsGodotDictionary();
                int row = actor["row"].AsInt32(), eligible = 0, tested = 0, selected = 0; string mode = arguments["row_mode"].AsString(); bool mounted = arguments["mounted"].AsBool(), allowProtected = arguments["allow_protected"].AsBool();
                for (int slot = 0; slot < 3; slot++)
                {
                    using var value = WorldRules.At(world, _slots[slot]); using var target = value.AsGodotDictionary();
                    if (!target["filled"].AsBool() || target["hidden"].AsBool() || (target["status7c"].AsInt32() & 0xc002) != 0 || target["mounted"].AsBool() != mounted || !allowProtected && (target["status84"].AsInt32() & 0x20) != 0) continue;
                    if (mode == "same" && target["row"].AsInt32() != row || mode == "other" && target["row"].AsInt32() == row) continue;
                    eligible |= 1 << slot;
                }
                uint seed = unchecked((uint)world["random_seed"].AsInt64());
                for (int draws = 0; ; draws++)
                {
                    if (draws >= 4096) return "Enemy target selection exceeds its draw bound.";
                    seed = unchecked(seed * 1103515245u + 12345u); world["random_seed"] = seed; int bit = 1 << ((int)((seed >> 16) & 255) % 3);
                    if ((eligible & bit) != 0) { selected = bit; break; }
                    tested |= bit; if (tested == 7) break;
                }
                words[arguments["word"].AsInt32().ToString()] = selected; return "";
            }
            int mask = words[arguments["word"].AsInt32().ToString()].AsInt32(), first = 11, count = 0;
            for (int slot = 0; slot < 11; slot++) if ((mask & (1 << slot)) != 0) { first = slot; break; }
            using var rowValue = WorldRules.At(world, first == 11 ? _sentinelSlotPath : _slots[first]); using var rowActor = rowValue.AsGodotDictionary(); int selectedRow = rowActor["row"].AsInt32();
            for (int slot = 3; slot < 11; slot++)
            {
                using var value = WorldRules.At(world, _slots[slot]); using var target = value.AsGodotDictionary();
                if (target["filled"].AsBool() && !target["hidden"].AsBool() && (target["status7c"].AsInt32() & 0xc002) == 0 && (target["status84"].AsInt32() & 0x20) == 0 && target["row"].AsInt32() == selectedRow) count++;
            }
            using var bytes = variables["bytes"].AsGodotDictionary(); bytes[arguments["byte"].AsInt32().ToString()] = count; return "";
        }
        if (command == "xenogears.status.duration")
        {
            int group = arguments["group"].AsInt32(), mask = arguments["mask"].AsInt32();
            int index = (group, mask) switch { (0,0x2000) => 0, (0,0x1000) => 1, (2,0x1000) => 2, (2,0x800) => 3, (5,0x8000) => 4, (5,0x4000) => 5, (7,0x8000) => 9, (7,0x4000) => 10, (7,0x1000) => 11, (9,0x1000 or 0x2000 or 0x4000 or 0x8000) => 12, (9,0x100 or 0x200 or 0x400 or 0x800) => 13, _ => -1 };
            if (index >= 0)
            {
                using var casterValue = WorldRules.At(world, _slots[arguments["attacker"].AsInt32()]); using var caster = casterValue.AsGodotDictionary();
                using var recipientValue = WorldRules.At(world, _slots[arguments["target"].AsInt32()]); using var recipient = recipientValue.AsGodotDictionary();
                int duration = arguments["duration"].AsInt32();
                if ((caster["status8a"].AsInt32() & 0x2000) != 0) duration = duration * 2 & 255;
                if (group is 5 or 7 or 9)
                {
                    using var modifierValue = WorldRules.At(world, _slots[arguments["modifier_target"].AsInt32()]); using var modifier = modifierValue.AsGodotDictionary();
                    int tiers = modifier["status88"].AsInt32() | modifier["status8a"].AsInt32();
                    if ((tiers & 5) != 0) duration = duration * 2 & 255;
                    if ((tiers & 10) != 0) duration /= 2;
                    if ((recipient["status32"].AsInt32() & 0x40) != 0) duration = duration * 2 & 255;
                }
                if (index == 0) recipient["stop_ticks"] = duration;
                else { using var timers = recipient["status_timers"].AsGodotDictionary(); timers[(index - 1).ToString()] = duration; }
            }
            if (arguments["publish"].AsBool())
            {
                using var statePath = arguments["state_path"].AsGodotArray(); using var stateValue = WorldRules.At(world, statePath); using var statusState = stateValue.AsGodotDictionary();
                statusState["completed"] = statusState["requested"];
            }
            return "";
        }
        if (command == "xenogears.status.expire")
        {
            using var owner = world["battle"].AsGodotDictionary(); using var state = owner["status_expiration"].AsGodotDictionary();
            using var value = WorldRules.At(world, _slots[arguments["target"].AsInt32()]); using var actor = value.AsGodotDictionary(); using var timers = actor["status_timers"].AsGodotDictionary();
            int expired = 0;
            for (int index = 1; index <= 13; index++)
            {
                string status = index == 1 ? "status7c" : index <= 3 ? "status80" : index <= 8 ? "status84" : index <= 11 ? "status88" : "status8c";
                int mask = index switch { 1 or 2 or 7 or 11 => 0x1000, 3 or 8 => 0x800, 4 or 9 => 0x8000, 5 or 10 => 0x4000, 6 => 0x2000, 12 => 0xf000, _ => 0xf00 };
                string passive = index <= 3 ? "" : index <= 8 ? "status86" : index <= 11 ? "status8a" : "status8e";
                int active = actor[status].AsInt32(); if ((active & mask) == 0 || passive != "" && (actor[passive].AsInt32() & mask) != 0) continue;
                string key = (index - 1).ToString(); int remaining = (timers[key].AsInt32() - 1) & 255; timers[key] = remaining;
                if (remaining != 0) continue;
                actor[status] = active & (65535 ^ mask); expired |= 1 << (15 - index);
                if (index == 3) actor["commands_enabled"] = actor["commands_enabled"].AsInt32() & 0xffdf;
            }
            state["expired_mask"] = expired; state["completed"] = state["requested"]; return "";
        }
        if (command == "xenogears.targets.navigate")
        {
            using var targetingOwner = world["battle"].AsGodotDictionary(); using var state = targetingOwner["target_navigation"].AsGodotDictionary();
            using var positions = world["battle_positions"].AsGodotDictionary();
            int current = state["current"].AsInt32(), direction = state["direction"].AsInt32(), selected = current, best = 0xffffff;
            using var origin = positions[current.ToString()].AsGodotDictionary();
            int ox = unchecked((ushort)(long)Math.Floor(origin["x"].AsDouble() * 64)), oz = unchecked((ushort)(long)Math.Floor(origin["z"].AsDouble() * 64));
            using var orderValue = state["order"]; using var array = orderValue.VariantType == Variant.Type.Array ? orderValue.AsGodotArray() : null;
            using var records = orderValue.VariantType == Variant.Type.Dictionary ? orderValue.AsGodotDictionary() : null;
            for (int index = 0; index < 11; index++)
            {
                int candidate = array != null ? array[index].AsInt32() : records![index.ToString()].AsInt32();
                if (candidate < 0 || candidate == current) continue;
                using var position = positions[candidate.ToString()].AsGodotDictionary();
                int dx = unchecked((ushort)(long)Math.Floor(position["x"].AsDouble() * 64)) - ox, dz = unchecked((ushort)(long)Math.Floor(position["z"].AsDouble() * 64)) - oz;
                int ax = Math.Abs(dx), az = Math.Abs(dz); bool below = az * 1024 < ax * 1023, above = ax * 1024 < az * 1023, zero = dx == 0 && dz == 0;
                bool sector = direction switch
                {
                    0 => zero || dx >= 0 && dz >= 0 && below || dx >= 0 && dz < 0 && !above,
                    1 => dx >= 0 && dz < 0 && above || dx < 0 && dz < 0 && !below,
                    2 => dx < 0 && dz >= 0 && !above || dx < 0 && dz < 0 && below,
                    3 => dx >= 0 && dz >= 0 && !below && !zero || dx < 0 && dz >= 0 && above,
                    _ => false
                };
                if (!sector) continue;
                int distance = unchecked(dx * dx + dz * dz);
                if (distance < best) { best = distance; selected = candidate; }
            }
            state["selected"] = selected; state["completed"] = state["requested"];
            return "";
        }
        if (command == "xenogears.targets.priority")
        {
            using var targetingOwner = world["battle"].AsGodotDictionary(); using var state = targetingOwner["target_priority"].AsGodotDictionary();
            using var entries = state["entries"].AsGodotDictionary(); using var sameRows = state["same_row"].AsGodotDictionary();
            using var actorValue = WorldRules.At(world, _slots[arguments["actor"].AsInt32()]); using var actor = actorValue.AsGodotDictionary();
            int row = actor["row"].AsInt32();
            using var layout = world["battle_layout"].AsGodotDictionary(); using var accessible = layout["accessible"].AsGodotDictionary();
            using var targets = arguments["targets"].AsGodotArray();
            Span<int> order = stackalloc int[12]; Span<int> hp = stackalloc int[12]; Span<bool> same = stackalloc bool[12]; int count = 0;
            order.Fill(-1);
            for (int pass = 0; pass < 2; pass++) foreach (var targetValue in targets)
            {
                int targetSlot = targetValue.AsInt32(); using var value = WorldRules.At(world, _slots[targetSlot]); using var target = value.AsGodotDictionary();
                int targetRow = target["row"].AsInt32(); bool matchesRow = targetRow == row;
                if (matchesRow != (pass == 0) || !target["filled"].AsBool() || target["hidden"].AsBool() || target["hp"].AsInt32() <= 0 || (target["status7c"].AsInt32() & 0xc001) != 0 || row < 0 || row > 3 || targetRow < 0 || targetRow > 3) continue;
                using var destinations = accessible[row.ToString()].AsGodotDictionary();
                if (!destinations[targetRow.ToString()].AsBool()) continue;
                if (count == order.Length) return "Target priority exceeds the retail slot capacity.";
                order[count] = targetSlot; hp[count] = target["hp"].AsInt32(); same[count++] = matchesRow;
            }
            // Retail swaps IDs, while row-priority flags stay in their original
            // positions. Keep that tie/order behavior exactly.
            for (int index = 1; index < count; index++)
                if ((!same[0] || same[index]) && hp[index] < hp[0])
                { (order[0], order[index]) = (order[index], order[0]); (hp[0], hp[index]) = (hp[index], hp[0]); }
            for (int index = 0; index < order.Length; index++) { string key = index.ToString(); entries[key] = order[index]; sameRows[key] = index < count && same[index]; }
            state["count"] = count; state["default"] = order[0]; state["completed"] = state["requested"];
            return "";
        }
        if (command is "xenogears.results.awards" or "xenogears.results.notices" or "xenogears.results.drops" or "xenogears.results.delivery" or "xenogears.results.finalize")
        {
            using var resultOwner = world["battle"].AsGodotDictionary(); using var results = resultOwner["results"].AsGodotDictionary();
            if (command == "xenogears.results.notices")
            {
                using var party = arguments["party_slots"].AsGodotArray(); using var display = results["display"].AsGodotDictionary(); using var notices = results["notices"].AsGodotArray();
                foreach (var entry in party)
                {
                    string slot = entry.AsInt32().ToString(); using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary();
                    if (!actor.GetValueOrDefault("filled", false).AsBool()) continue; using var before = display[slot].AsGodotDictionary();
                    for (int kind = 0; kind < 2; kind++)
                    {
                        string word = "abilities_" + kind; int fresh = actor[word].AsInt32() & ~before[word].AsInt32();
                        for (int bit = 0; bit < 16; bit++) if ((fresh & (0x8000 >> bit)) != 0) notices.Add(new GDictionary { ["slot"] = entry, ["kind"] = kind, ["ability"] = bit, ["character"] = actor["character"] });
                    }
                }
                results["notice_count"] = notices.Count; results["notices_ready"] = true; return "";
            }
            if (command == "xenogears.results.finalize")
            {
                using var party = arguments["party_slots"].AsGodotArray(); using var conditions = arguments["conditions"].AsGodotArray();
                foreach (var entry in party)
                {
                    using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if (!actor.GetValueOrDefault("filled", false).AsBool()) continue;
                    actor["hp"] = Math.Min(actor["hp"].AsInt64(), actor["max_hp"].AsInt64()); actor["ep"] = Math.Min(actor["ep"].AsInt64(), actor["max_ep"].AsInt64());
                    if ((actor["status7c"].AsInt32() & 0xc000) != 0) actor["hp"] = 1;
                    if (conditions.Count == 0) continue;
                    using var entryConditions = resultOwner["entry_conditions"].AsGodotDictionary(); using var original = entryConditions[entry.AsInt32().ToString()].AsGodotDictionary();
                    foreach (var field in conditions) actor[field] = original[field];
                }
                results["finalized"] = true; return "";
            }
            if (command == "xenogears.results.drops")
            {
                using var party = arguments["party_slots"].AsGodotArray(); using var enemies = arguments["enemy_slots"].AsGodotArray(); using var drops = results["drops"].AsGodotDictionary();
                bool trader = results["trader_card"].AsBool();
                foreach (var entry in party) { using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if ((actor["status32"].AsInt32() & 0x800) != 0) trader = true; }
                results["trader_card"] = trader; uint seed = unchecked((uint)world["random_seed"].AsInt64());
                foreach (var entry in enemies)
                {
                    int slot = entry.AsInt32(); if ((results["enemy_mask"].AsInt32() & (1 << (slot-3))) == 0) continue;
                    using var actorValue = WorldRules.At(world, _slots[slot]); using var actor = actorValue.AsGodotDictionary(); using var drop = drops[(slot-3).ToString()].AsGodotDictionary();
                    for (int priority = 0; priority < 2; priority++)
                    {
                        seed = unchecked(seed * 1103515245u + 12345u); int fullRoll = (int)((seed >> 16) & 32767), roll = fullRoll % 100;
                        world["random_seed"] = seed; results["drop_roll"] = roll; results["drop_quotient"] = fullRoll - roll;
                        string prefix = priority == 0 ? "primary_drop_" : "secondary_drop_";
                        if (roll >= actor[prefix+"chance"].AsInt32() && !(priority == 0 && trader)) continue;
                        drop["class"] = actor[prefix+"class"]; drop["item"] = actor[prefix+"item"]; break;
                    }
                }
                results["drops_ready"] = true; return "";
            }
            int code = results["result_code"].AsInt32(); bool eligible = (code & 0xc0) == 0 && code != 0x21 && !results["cancelled"].AsBool() && results["exit_mode"].AsInt32() != 3;
            if (command == "xenogears.results.delivery")
            {
                if (eligible)
                {
                    if (!results["gold_committed"].AsBool()) { world["gold"] = results["gold_after"]; results["gold_committed"] = true; }
                    if (!results["silent_result"].AsBool())
                    {
                        using var categories = arguments["categories"].AsGodotArray(); using var drops = results["drops"].AsGodotDictionary(); using var rows = results["reward_rows"].AsGodotDictionary(); using var order = results["reward_order"].AsGodotArray();
                        using var inventory = world["inventory"].AsGodotDictionary(); using var banks = world["inventory_slots"].AsGodotDictionary();
                        for (int lane = 0; lane < 8; lane++)
                        {
                            using var drop = drops[lane.ToString()].AsGodotDictionary(); int item = drop["item"].AsInt32(), categoryIndex = drop["class"].AsInt32();
                            if (item <= 0 || (uint)categoryIndex >= categories.Count) continue;
                            int category = categories[categoryIndex].AsInt32(), encoded = category * 256 + item; string key = encoded.ToString();
                            if (!order.Contains(encoded)) order.Add(encoded); rows[key] = rows.GetValueOrDefault(key, 0).AsInt32() + 1;
                            int quantity = inventory.GetValueOrDefault(key, 0).AsInt32(); if (quantity >= 99) continue;
                            using var bank = banks[category.ToString()].AsGodotArray(); int free = -1, found = -1;
                            for (int index = 0; index < bank.Count; index++) { int identity = bank[index].AsInt32(); if (identity == encoded && found < 0) found = index; if (identity == -1 && free < 0) free = index; }
                            if (found < 0) { if (free < 0) continue; bank[free] = encoded; }
                            inventory[key] = quantity + 1;
                        }
                    }
                }
                results["delivered"] = true; return "";
            }
            if (eligible)
            {
                using var party = arguments["party_slots"].AsGodotArray(); using var enemies = arguments["enemy_slots"].AsGodotArray(); using var gains = results["gains"].AsGodotDictionary();
                uint exp = unchecked((uint)results["exp"].AsInt64()), gold = unchecked((uint)results["gold"].AsInt64()); int mask = results["enemy_mask"].AsInt32();
                foreach (var entry in enemies)
                {
                    int slot = entry.AsInt32(); using var actorValue = WorldRules.At(world, _slots[slot]); using var actor = actorValue.AsGodotDictionary();
                    if (!actor.GetValueOrDefault("filled", false).AsBool() || actor["reward_excluded"].AsBool() || actor["reward_visual_excluded"].AsBool() || (actor["status7c"].AsInt32() & 0x8000) == 0) continue;
                    exp = unchecked(exp + (uint)actor["exp_reward"].AsInt64()); gold = unchecked(gold + (uint)actor["gold_reward"].AsInt64()); mask |= 1 << (slot-3);
                }
                results["exp"] = exp; results["gold"] = gold; results["enemy_mask"] = mask; results["gold_after"] = Math.Min(9999999u, unchecked((uint)world["gold"].AsInt64() + gold));
                int adjustment = unchecked((int)(exp / 4) * results["quarter_step"].AsInt32()); uint adjusted = unchecked(exp - (uint)adjustment); int survivors = results["survivors"].AsInt32();
                foreach (var entry in party) { using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if (actor.GetValueOrDefault("filled", false).AsBool() && (actor["status7c"].AsInt32() & 0xc000) == 0) survivors++; }
                results["adjustment"] = adjustment; results["adjusted_exp"] = adjusted; results["survivors"] = survivors;
                if (survivors > 0)
                {
                    uint share = adjusted / (uint)survivors, bench = adjusted / 3 * 3 / 4; results["active_share"] = share; results["bench_share"] = bench;
                    for (int character = 0; character < 11; character++)
                    {
                        int active = -1; foreach (var entry in party) { using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if (actor.GetValueOrDefault("filled", false).AsBool() && actor["character"].AsInt32() == character) { active = entry.AsInt32(); break; } }
                        using var gain = gains[character.ToString()].AsGodotDictionary();
                        if (active < 0) { gain["eligible"] = true; gain["physical"] = bench; gain["ether"] = bench; continue; }
                        using var value = WorldRules.At(world, _slots[active]); using var member = value.AsGodotDictionary(); if ((member["status7c"].AsInt32() & 0xc000) != 0) continue;
                        gain["eligible"] = true; uint physicalWeight = Math.Max(1u, unchecked((uint)member["physical_exp_weight"].AsInt64())), etherWeight = Math.Max(1u, unchecked((uint)member["ether_exp_weight"].AsInt64()));
                        uint physical = unchecked(share * physicalWeight) / (physicalWeight + etherWeight), ether = unchecked(share * etherWeight) / (physicalWeight + etherWeight);
                        if (results["standard_progression"].AsBool()) physical = ether = share;
                        physical = Math.Max(1u, physical); ether = Math.Max(1u, ether);
                        int status = member["status32"].AsInt32(); if ((status & 0x2000) != 0) { physical = unchecked(physical + physical / 2); ether = unchecked(ether + ether / 2); }
                        if ((status & 0x1000) != 0) ether = unchecked(ether + ether / 2);
                        gain["physical"] = physical; gain["ether"] = ether;
                    }
                }
            }
            results["ready"] = true; return "";
        }
        if (command is "xenogears.sequence.begin" or "xenogears.sequence.next" or "xenogears.sequence.finish")
        {
            using var sequenceBattle = world["battle"].AsGodotDictionary(); using var queue = sequenceBattle["action_queue"].AsGodotDictionary();
            if (command == "xenogears.sequence.finish") { queue["sequence_completed"] = queue["running"]; queue["name_next"] = 1; return ""; }
            if (command == "xenogears.sequence.begin")
            {
                int actor = arguments["actor"].AsInt32();
                using var producer = actor < 3 ? sequenceBattle["player_plan"].AsGodotDictionary() : world["battle_ai"].AsGodotDictionary();
                string error = executor.BeginSequence(world, _queuePath, producer, actor < 3 ? "actions" : "plan", producer[actor < 3 ? "length" : "plan_length"].AsInt32());
                if (error != "") return error;
                queue["running"] = queue["sequence_requested"]; queue["actor"] = actor.ToString(); queue["program"] = queue["expected_program"];
                queue["plan_requested"] = queue["plan_requested"].AsInt64() + 1; return "";
            }
            string advance = executor.AdvanceSequence(world, _queuePath); if (advance != "") return advance;
            return "";
        }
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
                        using var ai = world["battle_ai"].AsGodotDictionary(); using var queue = turnBattle["action_queue"].AsGodotDictionary();
                        ai["ready_slot"] = -1; ai["turn_slot"] = slot; queue["expected_actor"] = slot.ToString(); queue["expected_program"] = "turn";
                        queue["sequence_requested"] = queue["sequence_requested"].AsInt64() + 1;
                    }
                    cycle["stage"] = "active"; return "";
                }
                if (stage == "active")
                {
                    if (slot >= 3)
                    {
                        using var queue = turnBattle["action_queue"].AsGodotDictionary();
                        if (queue["sequence_completed"].AsInt64() != queue["sequence_requested"].AsInt64()) return "";
                        cycle["turn_completed"] = cycle["turn_requested"]; cycle["stage"] = "finish"; continue;
                    }
                    if (cycle["turn_completed"].AsInt64() != cycle["turn_requested"].AsInt64()) return "";
                    if (turnBattle["formation_committed"].AsBool()) current["ap_stock"] = Math.Min(28, (current["ap_stock"].AsInt32() + turnBattle["remaining_ap"].AsInt32()) & 255);
                    cycle["post_index"] = 0; cycle["stage"] = "post"; continue;
                }
                if (stage == "post_wait")
                {
                    using var queue = turnBattle["action_queue"].AsGodotDictionary();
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
                    using var ai = world["battle_ai"].AsGodotDictionary(); using var queue = turnBattle["action_queue"].AsGodotDictionary();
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
