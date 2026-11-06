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
    // Immutable native keys avoid allocating a tracked Godot string for each stat access.
    private static readonly Variant Key__2a_ = "*";
    private static readonly Variant Key_1 = "1";
    private static readonly Variant Key_2 = "2";
    private static readonly Variant Key_3 = "3";
    private static readonly Variant Key_4 = "4";
    private static readonly Variant Key_5 = "5";
    private static readonly Variant Key_6 = "6";
    private static readonly Variant Key_7 = "7";
    private static readonly Variant Key_abilities_0 = "abilities_0";
    private static readonly Variant Key_abilities_1 = "abilities_1";
    private static readonly Variant Key_abilities_2 = "abilities_2";
    private static readonly Variant Key_ability = "ability";
    private static readonly Variant Key_accessible = "accessible";
    private static readonly Variant Key_accuracy = "accuracy";
    private static readonly Variant Key_accuracy_mode = "accuracy_mode";
    private static readonly Variant Key_action_modifier = "action_modifier";
    private static readonly Variant Key_action_queue = "action_queue";
    private static readonly Variant Key_actions = "actions";
    private static readonly Variant Key_active_share = "active_share";
    private static readonly Variant Key_active_slot = "active_slot";
    private static readonly Variant Key_actor = "actor";
    private static readonly Variant Key_actors = "actors";
    private static readonly Variant Key_adjusted_exp = "adjusted_exp";
    private static readonly Variant Key_adjustment = "adjustment";
    private static readonly Variant Key_advanced_deathblows = "advanced_deathblows";
    private static readonly Variant Key_allow_protected = "allow_protected";
    private static readonly Variant Key_amount = "amount";
    private static readonly Variant Key_animation = "animation";
    private static readonly Variant Key_ap_levels_applied = "ap_levels_applied";
    private static readonly Variant Key_ap_per_turn = "ap_per_turn";
    private static readonly Variant Key_ap_stock = "ap_stock";
    private static readonly Variant Key_ap_thresholds = "ap_thresholds";
    private static readonly Variant Key_argument = "argument";
    private static readonly Variant Key_armour = "armour";
    private static readonly Variant Key_attack = "attack";
    private static readonly Variant Key_attacker = "attacker";
    private static readonly Variant Key_battle = "battle";
    private static readonly Variant Key_battle_ai = "battle_ai";
    private static readonly Variant Key_battle_formations = "battle_formations";
    private static readonly Variant Key_battle_layout = "battle_layout";
    private static readonly Variant Key_battle_positions = "battle_positions";
    private static readonly Variant Key_bench_share = "bench_share";
    private static readonly Variant Key_byte = "byte";
    private static readonly Variant Key_bytes = "bytes";
    private static readonly Variant Key_cancelled = "cancelled";
    private static readonly Variant Key_categories = "categories";
    private static readonly Variant Key_chain = "chain";
    private static readonly Variant Key_character = "character";
    private static readonly Variant Key_class = "class";
    private static readonly Variant Key_command_loadout = "command_loadout";
    private static readonly Variant Key_commands_default = "commands_default";
    private static readonly Variant Key_commands_enabled = "commands_enabled";
    private static readonly Variant Key_completed = "completed";
    private static readonly Variant Key_conditions = "conditions";
    private static readonly Variant Key_contexts = "contexts";
    private static readonly Variant Key_count = "count";
    private static readonly Variant Key_current = "current";
    private static readonly Variant Key_cursor = "cursor";
    private static readonly Variant Key_cycle = "cycle";
    private static readonly Variant Key_damage = "damage";
    private static readonly Variant Key_damage_record = "damage_record";
    private static readonly Variant Key_damage_result_mask = "damage_result_mask";
    private static readonly Variant Key_default = "default";
    private static readonly Variant Key_defence = "defence";
    private static readonly Variant Key_delay = "delay";
    private static readonly Variant Key_delivered = "delivered";
    private static readonly Variant Key_direction = "direction";
    private static readonly Variant Key_display = "display";
    private static readonly Variant Key_distinct = "distinct";
    private static readonly Variant Key_drop_quotient = "drop_quotient";
    private static readonly Variant Key_drop_roll = "drop_roll";
    private static readonly Variant Key_drops = "drops";
    private static readonly Variant Key_drops_ready = "drops_ready";
    private static readonly Variant Key_duration = "duration";
    private static readonly Variant Key_eligible = "eligible";
    private static readonly Variant Key_end_turn_slot = "end_turn_slot";
    private static readonly Variant Key_end_turn_slots = "end_turn_slots";
    private static readonly Variant Key_enemies = "enemies";
    private static readonly Variant Key_enemy_mask = "enemy_mask";
    private static readonly Variant Key_enemy_slots = "enemy_slots";
    private static readonly Variant Key_entity_flags = "entity_flags";
    private static readonly Variant Key_entries = "entries";
    private static readonly Variant Key_entry_conditions = "entry_conditions";
    private static readonly Variant Key_ep = "ep";
    private static readonly Variant Key_ether = "ether";
    private static readonly Variant Key_ether_exp_weight = "ether_exp_weight";
    private static readonly Variant Key_evade = "evade";
    private static readonly Variant Key_exit_mode = "exit_mode";
    private static readonly Variant Key_exp = "exp";
    private static readonly Variant Key_exp_reward = "exp_reward";
    private static readonly Variant Key_expected_actor = "expected_actor";
    private static readonly Variant Key_expected_program = "expected_program";
    private static readonly Variant Key_expired_mask = "expired_mask";
    private static readonly Variant Key_filled = "filled";
    private static readonly Variant Key_finalized = "finalized";
    private static readonly Variant Key_formation_committed = "formation_committed";
    private static readonly Variant Key_fuel = "fuel";
    private static readonly Variant Key_gains = "gains";
    private static readonly Variant Key_gear_status7c = "gear_status7c";
    private static readonly Variant Key_gold = "gold";
    private static readonly Variant Key_gold_after = "gold_after";
    private static readonly Variant Key_gold_committed = "gold_committed";
    private static readonly Variant Key_gold_reward = "gold_reward";
    private static readonly Variant Key_group = "group";
    private static readonly Variant Key_growth_profiles = "growth_profiles";
    private static readonly Variant Key_heal_base_stats = "heal_base_stats";
    private static readonly Variant Key_hidden = "hidden";
    private static readonly Variant Key_hit = "hit";
    private static readonly Variant Key_hit_modifier = "hit_modifier";
    private static readonly Variant Key_home = "home";
    private static readonly Variant Key_hp = "hp";
    private static readonly Variant Key_hp_changed = "hp_changed";
    private static readonly Variant Key_initialize_completed = "initialize_completed";
    private static readonly Variant Key_initialize_request = "initialize_request";
    private static readonly Variant Key_inventory = "inventory";
    private static readonly Variant Key_inventory_slots = "inventory_slots";
    private static readonly Variant Key_item = "item";
    private static readonly Variant Key_kill_tracker = "kill_tracker";
    private static readonly Variant Key_kind = "kind";
    private static readonly Variant Key_learning_modifier = "learning_modifier";
    private static readonly Variant Key_learning_rate = "learning_rate";
    private static readonly Variant Key_length = "length";
    private static readonly Variant Key_level = "level";
    private static readonly Variant Key_levels = "levels";
    private static readonly Variant Key_levels_applied = "levels_applied";
    private static readonly Variant Key_mask = "mask";
    private static readonly Variant Key_max_ep = "max_ep";
    private static readonly Variant Key_max_fuel = "max_fuel";
    private static readonly Variant Key_max_hp = "max_hp";
    private static readonly Variant Key_member = "member";
    private static readonly Variant Key_member_mask = "member_mask";
    private static readonly Variant Key_modifier_target = "modifier_target";
    private static readonly Variant Key_mounted = "mounted";
    private static readonly Variant Key_name = "name";
    private static readonly Variant Key_name_next = "name_next";
    private static readonly Variant Key_notice_count = "notice_count";
    private static readonly Variant Key_notices = "notices";
    private static readonly Variant Key_notices_ready = "notices_ready";
    private static readonly Variant Key_order = "order";
    private static readonly Variant Key_party = "party";
    private static readonly Variant Key_party_slots = "party_slots";
    private static readonly Variant Key_phase = "phase";
    private static readonly Variant Key_physical = "physical";
    private static readonly Variant Key_physical_exp_weight = "physical_exp_weight";
    private static readonly Variant Key_plan = "plan";
    private static readonly Variant Key_plan_completed = "plan_completed";
    private static readonly Variant Key_plan_length = "plan_length";
    private static readonly Variant Key_plan_requested = "plan_requested";
    private static readonly Variant Key_player_hit_mask = "player_hit_mask";
    private static readonly Variant Key_player_plan = "player_plan";
    private static readonly Variant Key_positions = "positions";
    private static readonly Variant Key_post_index = "post_index";
    private static readonly Variant Key_power = "power";
    private static readonly Variant Key_primary = "primary";
    private static readonly Variant Key_profiles = "profiles";
    private static readonly Variant Key_program = "program";
    private static readonly Variant Key_publish = "publish";
    private static readonly Variant Key_quarter_step = "quarter_step";
    private static readonly Variant Key_random_seed = "random_seed";
    private static readonly Variant Key_readiness = "readiness";
    private static readonly Variant Key_readiness_half = "readiness_half";
    private static readonly Variant Key_readiness_ready = "readiness_ready";
    private static readonly Variant Key_readiness_saved = "readiness_saved";
    private static readonly Variant Key_ready = "ready";
    private static readonly Variant Key_ready_program = "ready_program";
    private static readonly Variant Key_ready_slot = "ready_slot";
    private static readonly Variant Key_reload_completed_slot = "reload_completed_slot";
    private static readonly Variant Key_reload_slot = "reload_slot";
    private static readonly Variant Key_reload_value = "reload_value";
    private static readonly Variant Key_remaining_ap = "remaining_ap";
    private static readonly Variant Key_requested = "requested";
    private static readonly Variant Key_result = "result";
    private static readonly Variant Key_result_code = "result_code";
    private static readonly Variant Key_results = "results";
    private static readonly Variant Key_reward_excluded = "reward_excluded";
    private static readonly Variant Key_reward_order = "reward_order";
    private static readonly Variant Key_reward_rows = "reward_rows";
    private static readonly Variant Key_reward_visual_excluded = "reward_visual_excluded";
    private static readonly Variant Key_route = "route";
    private static readonly Variant Key_routes = "routes";
    private static readonly Variant Key_row = "row";
    private static readonly Variant Key_row_mode = "row_mode";
    private static readonly Variant Key_running = "running";
    private static readonly Variant Key_same_row = "same_row";
    private static readonly Variant Key_secondary = "secondary";
    private static readonly Variant Key_select_completed = "select_completed";
    private static readonly Variant Key_select_request = "select_request";
    private static readonly Variant Key_selected = "selected";
    private static readonly Variant Key_sequence_completed = "sequence_completed";
    private static readonly Variant Key_sequence_requested = "sequence_requested";
    private static readonly Variant Key_silent_result = "silent_result";
    private static readonly Variant Key_slot = "slot";
    private static readonly Variant Key_special_accuracy = "special_accuracy";
    private static readonly Variant Key_stage = "stage";
    private static readonly Variant Key_standard_progression = "standard_progression";
    private static readonly Variant Key_start_home = "start_home";
    private static readonly Variant Key_stat_selector = "stat_selector";
    private static readonly Variant Key_state_path = "state_path";
    private static readonly Variant Key_status32 = "status32";
    private static readonly Variant Key_status34 = "status34";
    private static readonly Variant Key_status36 = "status36";
    private static readonly Variant Key_status38 = "status38";
    private static readonly Variant Key_status7c = "status7c";
    private static readonly Variant Key_status80 = "status80";
    private static readonly Variant Key_status84 = "status84";
    private static readonly Variant Key_status86 = "status86";
    private static readonly Variant Key_status88 = "status88";
    private static readonly Variant Key_status8a = "status8a";
    private static readonly Variant Key_status8c = "status8c";
    private static readonly Variant Key_status8e = "status8e";
    private static readonly Variant Key_status_expiration = "status_expiration";
    private static readonly Variant Key_status_timers = "status_timers";
    private static readonly Variant Key_stop_ticks = "stop_ticks";
    private static readonly Variant Key_survivors = "survivors";
    private static readonly Variant Key_target = "target";
    private static readonly Variant Key_target_mask = "target_mask";
    private static readonly Variant Key_target_navigation = "target_navigation";
    private static readonly Variant Key_target_priority = "target_priority";
    private static readonly Variant Key_targets = "targets";
    private static readonly Variant Key_thresholds = "thresholds";
    private static readonly Variant Key_time_completed = "time_completed";
    private static readonly Variant Key_time_enabled = "time_enabled";
    private static readonly Variant Key_time_request = "time_request";
    private static readonly Variant Key_time_seen = "time_seen";
    private static readonly Variant Key_trader_card = "trader_card";
    private static readonly Variant Key_turn_completed = "turn_completed";
    private static readonly Variant Key_turn_cursor = "turn_cursor";
    private static readonly Variant Key_turn_order = "turn_order";
    private static readonly Variant Key_turn_requested = "turn_requested";
    private static readonly Variant Key_turn_slot = "turn_slot";
    private static readonly Variant Key_type = "type";
    private static readonly Variant Key_unlock_party_slots = "unlock_party_slots";
    private static readonly Variant Key_unlock_profiles = "unlock_profiles";
    private static readonly Variant Key_unlocks = "unlocks";
    private static readonly Variant Key_unlocks_applied = "unlocks_applied";
    private static readonly Variant Key_word = "word";
    private static readonly Variant Key_words = "words";
    private static readonly Variant Key_x = "x";
    private static readonly Variant Key_z = "z";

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
            using var ai = world[Key_battle_ai].AsGodotDictionary();
            foreach (string name in new[] { "scratch", "plan" })
                if (ai.TryGetValue(name, out var value)) { using var owned = value; using var record = value.AsGodotDictionary(); record.Clear(); }
                else ai[name] = new GDictionary();
            if (!ai.ContainsKey(Key_contexts)) ai[Key_contexts] = new GDictionary();
            using var contexts = ai[Key_contexts].AsGodotDictionary();
            for (int cursor = 0; cursor < 32; cursor++)
            {
                string key = cursor.ToString(); if (!contexts.ContainsKey(key)) contexts[key] = new GDictionary();
                using var row = contexts[key].AsGodotDictionary(); for (int column = 0; column < 8; column++) row[column.ToString()] = 0;
            }
            ai[Key_plan_length] = 0; return "";
        }
        if (command == "xenogears.ai.append_action")
        {
            using var ai = world[Key_battle_ai].AsGodotDictionary(); using var contexts = ai[Key_contexts].AsGodotDictionary(); using var plan = ai[Key_plan].AsGodotDictionary();
            int cursor = arguments[Key_cursor].AsInt32(); string key = cursor.ToString(), kind = arguments[Key_kind].AsString(); using var row = contexts[key].AsGodotDictionary();
            plan[key] = new GDictionary { [Key_kind] = kind, [Key_damage_record] = row[Key_1], [Key_animation] = unchecked((sbyte)row[Key_2].AsInt32()), [Key_name] = row[Key_3], [Key_argument] = unchecked((short)(row[Key_4].AsInt32() | row[Key_5].AsInt32() << 8)), [Key_target_mask] = row[Key_6].AsInt32() | row[Key_7].AsInt32() << 8, [Key_delay] = row[Key_4] };
            ai[Key_plan_length] = kind == "end" ? cursor : cursor + 1; return "";
        }
        if (command is "xenogears.ai.choose_target" or "xenogears.ai.count_row")
        {
            using var ai = world[Key_battle_ai].AsGodotDictionary(); using var enemies = ai[Key_enemies].AsGodotDictionary(); using var variables = enemies[arguments[Key_slot].AsInt32().ToString()].AsGodotDictionary(); using var words = variables[Key_words].AsGodotDictionary();
            if (command == "xenogears.ai.choose_target")
            {
                using var actorValue = WorldRules.At(world, _slots[arguments[Key_slot].AsInt32()]); using var actor = actorValue.AsGodotDictionary();
                int row = actor[Key_row].AsInt32(), eligible = 0, tested = 0, selected = 0; string mode = arguments[Key_row_mode].AsString(); bool mounted = arguments[Key_mounted].AsBool(), allowProtected = arguments[Key_allow_protected].AsBool();
                for (int slot = 0; slot < 3; slot++)
                {
                    using var value = WorldRules.At(world, _slots[slot]); using var target = value.AsGodotDictionary();
                    if (!target[Key_filled].AsBool() || target[Key_hidden].AsBool() || (target[Key_status7c].AsInt32() & 0xc002) != 0 || target[Key_mounted].AsBool() != mounted || !allowProtected && (target[Key_status84].AsInt32() & 0x20) != 0) continue;
                    if (mode == "same" && target[Key_row].AsInt32() != row || mode == "other" && target[Key_row].AsInt32() == row) continue;
                    eligible |= 1 << slot;
                }
                uint seed = unchecked((uint)world[Key_random_seed].AsInt64());
                for (int draws = 0; ; draws++)
                {
                    if (draws >= 4096) return "Enemy target selection exceeds its draw bound.";
                    seed = unchecked(seed * 1103515245u + 12345u); world[Key_random_seed] = seed; int bit = 1 << ((int)((seed >> 16) & 255) % 3);
                    if ((eligible & bit) != 0) { selected = bit; break; }
                    tested |= bit; if (tested == 7) break;
                }
                words[arguments[Key_word].AsInt32().ToString()] = selected; return "";
            }
            int mask = words[arguments[Key_word].AsInt32().ToString()].AsInt32(), first = 11, count = 0;
            for (int slot = 0; slot < 11; slot++) if ((mask & (1 << slot)) != 0) { first = slot; break; }
            using var rowValue = WorldRules.At(world, first == 11 ? _sentinelSlotPath : _slots[first]); using var rowActor = rowValue.AsGodotDictionary(); int selectedRow = rowActor[Key_row].AsInt32();
            for (int slot = 3; slot < 11; slot++)
            {
                using var value = WorldRules.At(world, _slots[slot]); using var target = value.AsGodotDictionary();
                if (target[Key_filled].AsBool() && !target[Key_hidden].AsBool() && (target[Key_status7c].AsInt32() & 0xc002) == 0 && (target[Key_status84].AsInt32() & 0x20) == 0 && target[Key_row].AsInt32() == selectedRow) count++;
            }
            using var bytes = variables[Key_bytes].AsGodotDictionary(); bytes[arguments[Key_byte].AsInt32().ToString()] = count; return "";
        }
        if (command == "xenogears.status.duration")
        {
            int group = arguments[Key_group].AsInt32(), mask = arguments[Key_mask].AsInt32();
            int index = (group, mask) switch { (0,0x2000) => 0, (0,0x1000) => 1, (2,0x1000) => 2, (2,0x800) => 3, (5,0x8000) => 4, (5,0x4000) => 5, (7,0x8000) => 9, (7,0x4000) => 10, (7,0x1000) => 11, (9,0x1000 or 0x2000 or 0x4000 or 0x8000) => 12, (9,0x100 or 0x200 or 0x400 or 0x800) => 13, _ => -1 };
            if (index >= 0)
            {
                using var casterValue = WorldRules.At(world, _slots[arguments[Key_attacker].AsInt32()]); using var caster = casterValue.AsGodotDictionary();
                using var recipientValue = WorldRules.At(world, _slots[arguments[Key_target].AsInt32()]); using var recipient = recipientValue.AsGodotDictionary();
                int duration = arguments[Key_duration].AsInt32();
                if ((caster[Key_status8a].AsInt32() & 0x2000) != 0) duration = duration * 2 & 255;
                if (group is 5 or 7 or 9)
                {
                    using var modifierValue = WorldRules.At(world, _slots[arguments[Key_modifier_target].AsInt32()]); using var modifier = modifierValue.AsGodotDictionary();
                    int tiers = modifier[Key_status88].AsInt32() | modifier[Key_status8a].AsInt32();
                    if ((tiers & 5) != 0) duration = duration * 2 & 255;
                    if ((tiers & 10) != 0) duration /= 2;
                    if ((recipient[Key_status32].AsInt32() & 0x40) != 0) duration = duration * 2 & 255;
                }
                if (index == 0) recipient[Key_stop_ticks] = duration;
                else { using var timers = recipient[Key_status_timers].AsGodotDictionary(); timers[(index - 1).ToString()] = duration; }
            }
            if (arguments[Key_publish].AsBool())
            {
                using var statePath = arguments[Key_state_path].AsGodotArray(); using var stateValue = WorldRules.At(world, statePath); using var statusState = stateValue.AsGodotDictionary();
                statusState[Key_completed] = statusState[Key_requested];
            }
            return "";
        }
        if (command == "xenogears.status.expire")
        {
            using var owner = world[Key_battle].AsGodotDictionary(); using var state = owner[Key_status_expiration].AsGodotDictionary();
            using var value = WorldRules.At(world, _slots[arguments[Key_target].AsInt32()]); using var actor = value.AsGodotDictionary(); using var timers = actor[Key_status_timers].AsGodotDictionary();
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
                if (index == 3) actor[Key_commands_enabled] = actor[Key_commands_enabled].AsInt32() & 0xffdf;
            }
            state[Key_expired_mask] = expired; state[Key_completed] = state[Key_requested]; return "";
        }
        if (command == "xenogears.targets.navigate")
        {
            using var targetingOwner = world[Key_battle].AsGodotDictionary(); using var state = targetingOwner[Key_target_navigation].AsGodotDictionary();
            using var positions = world[Key_battle_positions].AsGodotDictionary();
            int current = state[Key_current].AsInt32(), direction = state[Key_direction].AsInt32(), selected = current, best = 0xffffff;
            using var origin = positions[current.ToString()].AsGodotDictionary();
            int ox = unchecked((ushort)(long)Math.Floor(origin[Key_x].AsDouble() * 64)), oz = unchecked((ushort)(long)Math.Floor(origin[Key_z].AsDouble() * 64));
            using var orderValue = state[Key_order]; using var array = orderValue.VariantType == Variant.Type.Array ? orderValue.AsGodotArray() : null;
            using var records = orderValue.VariantType == Variant.Type.Dictionary ? orderValue.AsGodotDictionary() : null;
            for (int index = 0; index < 11; index++)
            {
                int candidate = array != null ? array[index].AsInt32() : records![index.ToString()].AsInt32();
                if (candidate < 0 || candidate == current) continue;
                using var position = positions[candidate.ToString()].AsGodotDictionary();
                int dx = unchecked((ushort)(long)Math.Floor(position[Key_x].AsDouble() * 64)) - ox, dz = unchecked((ushort)(long)Math.Floor(position[Key_z].AsDouble() * 64)) - oz;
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
            state[Key_selected] = selected; state[Key_completed] = state[Key_requested];
            return "";
        }
        if (command == "xenogears.targets.priority")
        {
            using var targetingOwner = world[Key_battle].AsGodotDictionary(); using var state = targetingOwner[Key_target_priority].AsGodotDictionary();
            using var entries = state[Key_entries].AsGodotDictionary(); using var sameRows = state[Key_same_row].AsGodotDictionary();
            using var actorValue = WorldRules.At(world, _slots[arguments[Key_actor].AsInt32()]); using var actor = actorValue.AsGodotDictionary();
            int row = actor[Key_row].AsInt32();
            using var layout = world[Key_battle_layout].AsGodotDictionary(); using var accessible = layout[Key_accessible].AsGodotDictionary();
            using var targets = arguments[Key_targets].AsGodotArray();
            Span<int> order = stackalloc int[12]; Span<int> hp = stackalloc int[12]; Span<bool> same = stackalloc bool[12]; int count = 0;
            order.Fill(-1);
            for (int pass = 0; pass < 2; pass++) foreach (var targetValue in targets)
            {
                int targetSlot = targetValue.AsInt32(); using var value = WorldRules.At(world, _slots[targetSlot]); using var target = value.AsGodotDictionary();
                int targetRow = target[Key_row].AsInt32(); bool matchesRow = targetRow == row;
                if (matchesRow != (pass == 0) || !target[Key_filled].AsBool() || target[Key_hidden].AsBool() || target[Key_hp].AsInt32() <= 0 || (target[Key_status7c].AsInt32() & 0xc001) != 0 || row < 0 || row > 3 || targetRow < 0 || targetRow > 3) continue;
                using var destinations = accessible[row.ToString()].AsGodotDictionary();
                if (!destinations[targetRow.ToString()].AsBool()) continue;
                if (count == order.Length) return "Target priority exceeds the retail slot capacity.";
                order[count] = targetSlot; hp[count] = target[Key_hp].AsInt32(); same[count++] = matchesRow;
            }
            // Retail swaps IDs, while row-priority flags stay in their original
            // positions. Keep that tie/order behavior exactly.
            for (int index = 1; index < count; index++)
                if ((!same[0] || same[index]) && hp[index] < hp[0])
                { (order[0], order[index]) = (order[index], order[0]); (hp[0], hp[index]) = (hp[index], hp[0]); }
            for (int index = 0; index < order.Length; index++) { string key = index.ToString(); entries[key] = order[index]; sameRows[key] = index < count && same[index]; }
            state[Key_count] = count; state[Key_default] = order[0]; state[Key_completed] = state[Key_requested];
            return "";
        }
        if (command is "xenogears.results.awards" or "xenogears.results.notices" or "xenogears.results.drops" or "xenogears.results.delivery" or "xenogears.results.finalize")
        {
            using var resultOwner = world[Key_battle].AsGodotDictionary(); using var results = resultOwner[Key_results].AsGodotDictionary();
            if (command == "xenogears.results.notices")
            {
                using var party = arguments[Key_party_slots].AsGodotArray(); using var display = results[Key_display].AsGodotDictionary(); using var notices = results[Key_notices].AsGodotArray();
                foreach (var entry in party)
                {
                    string slot = entry.AsInt32().ToString(); using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary();
                    if (!actor.GetValueOrDefault(Key_filled, false).AsBool()) continue; using var before = display[slot].AsGodotDictionary();
                    for (int kind = 0; kind < 2; kind++)
                    {
                        string word = "abilities_" + kind; int fresh = actor[word].AsInt32() & ~before[word].AsInt32();
                        for (int bit = 0; bit < 16; bit++) if ((fresh & (0x8000 >> bit)) != 0) notices.Add(new GDictionary { [Key_slot] = entry, [Key_kind] = kind, [Key_ability] = bit, [Key_character] = actor[Key_character] });
                    }
                }
                results[Key_notice_count] = notices.Count; results[Key_notices_ready] = true; return "";
            }
            if (command == "xenogears.results.finalize")
            {
                using var party = arguments[Key_party_slots].AsGodotArray(); using var conditions = arguments[Key_conditions].AsGodotArray();
                foreach (var entry in party)
                {
                    using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if (!actor.GetValueOrDefault(Key_filled, false).AsBool()) continue;
                    actor[Key_hp] = Math.Min(actor[Key_hp].AsInt64(), actor[Key_max_hp].AsInt64()); actor[Key_ep] = Math.Min(actor[Key_ep].AsInt64(), actor[Key_max_ep].AsInt64());
                    if ((actor[Key_status7c].AsInt32() & 0xc000) != 0) actor[Key_hp] = 1;
                    if (conditions.Count == 0) continue;
                    using var entryConditions = resultOwner[Key_entry_conditions].AsGodotDictionary(); using var original = entryConditions[entry.AsInt32().ToString()].AsGodotDictionary();
                    foreach (var field in conditions) actor[field] = original[field];
                }
                results[Key_finalized] = true; return "";
            }
            if (command == "xenogears.results.drops")
            {
                using var party = arguments[Key_party_slots].AsGodotArray(); using var enemies = arguments[Key_enemy_slots].AsGodotArray(); using var drops = results[Key_drops].AsGodotDictionary();
                bool trader = results[Key_trader_card].AsBool();
                foreach (var entry in party) { using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if ((actor[Key_status32].AsInt32() & 0x800) != 0) trader = true; }
                results[Key_trader_card] = trader; uint seed = unchecked((uint)world[Key_random_seed].AsInt64());
                foreach (var entry in enemies)
                {
                    int slot = entry.AsInt32(); if ((results[Key_enemy_mask].AsInt32() & (1 << (slot-3))) == 0) continue;
                    using var actorValue = WorldRules.At(world, _slots[slot]); using var actor = actorValue.AsGodotDictionary(); using var drop = drops[(slot-3).ToString()].AsGodotDictionary();
                    for (int priority = 0; priority < 2; priority++)
                    {
                        seed = unchecked(seed * 1103515245u + 12345u); int fullRoll = (int)((seed >> 16) & 32767), roll = fullRoll % 100;
                        world[Key_random_seed] = seed; results[Key_drop_roll] = roll; results[Key_drop_quotient] = fullRoll - roll;
                        string prefix = priority == 0 ? "primary_drop_" : "secondary_drop_";
                        if (roll >= actor[prefix+"chance"].AsInt32() && !(priority == 0 && trader)) continue;
                        drop[Key_class] = actor[prefix+"class"]; drop[Key_item] = actor[prefix+"item"]; break;
                    }
                }
                results[Key_drops_ready] = true; return "";
            }
            int code = results[Key_result_code].AsInt32(); bool eligible = (code & 0xc0) == 0 && code != 0x21 && !results[Key_cancelled].AsBool() && results[Key_exit_mode].AsInt32() != 3;
            if (command == "xenogears.results.delivery")
            {
                if (eligible)
                {
                    if (!results[Key_gold_committed].AsBool()) { world[Key_gold] = results[Key_gold_after]; results[Key_gold_committed] = true; }
                    if (!results[Key_silent_result].AsBool())
                    {
                        using var categories = arguments[Key_categories].AsGodotArray(); using var drops = results[Key_drops].AsGodotDictionary(); using var rows = results[Key_reward_rows].AsGodotDictionary(); using var order = results[Key_reward_order].AsGodotArray();
                        using var inventory = world[Key_inventory].AsGodotDictionary(); using var banks = world[Key_inventory_slots].AsGodotDictionary();
                        for (int lane = 0; lane < 8; lane++)
                        {
                            using var drop = drops[lane.ToString()].AsGodotDictionary(); int item = drop[Key_item].AsInt32(), categoryIndex = drop[Key_class].AsInt32();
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
                results[Key_delivered] = true; return "";
            }
            if (eligible)
            {
                using var party = arguments[Key_party_slots].AsGodotArray(); using var enemies = arguments[Key_enemy_slots].AsGodotArray(); using var gains = results[Key_gains].AsGodotDictionary();
                uint exp = unchecked((uint)results[Key_exp].AsInt64()), gold = unchecked((uint)results[Key_gold].AsInt64()); int mask = results[Key_enemy_mask].AsInt32();
                foreach (var entry in enemies)
                {
                    int slot = entry.AsInt32(); using var actorValue = WorldRules.At(world, _slots[slot]); using var actor = actorValue.AsGodotDictionary();
                    if (!actor.GetValueOrDefault(Key_filled, false).AsBool() || actor[Key_reward_excluded].AsBool() || actor[Key_reward_visual_excluded].AsBool() || (actor[Key_status7c].AsInt32() & 0x8000) == 0) continue;
                    exp = unchecked(exp + (uint)actor[Key_exp_reward].AsInt64()); gold = unchecked(gold + (uint)actor[Key_gold_reward].AsInt64()); mask |= 1 << (slot-3);
                }
                results[Key_exp] = exp; results[Key_gold] = gold; results[Key_enemy_mask] = mask; results[Key_gold_after] = Math.Min(9999999u, unchecked((uint)world[Key_gold].AsInt64() + gold));
                int adjustment = unchecked((int)(exp / 4) * results[Key_quarter_step].AsInt32()); uint adjusted = unchecked(exp - (uint)adjustment); int survivors = results[Key_survivors].AsInt32();
                foreach (var entry in party) { using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if (actor.GetValueOrDefault(Key_filled, false).AsBool() && (actor[Key_status7c].AsInt32() & 0xc000) == 0) survivors++; }
                results[Key_adjustment] = adjustment; results[Key_adjusted_exp] = adjusted; results[Key_survivors] = survivors;
                if (survivors > 0)
                {
                    uint share = adjusted / (uint)survivors, bench = adjusted / 3 * 3 / 4; results[Key_active_share] = share; results[Key_bench_share] = bench;
                    for (int character = 0; character < 11; character++)
                    {
                        int active = -1; foreach (var entry in party) { using var actorValue = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if (actor.GetValueOrDefault(Key_filled, false).AsBool() && actor[Key_character].AsInt32() == character) { active = entry.AsInt32(); break; } }
                        using var gain = gains[character.ToString()].AsGodotDictionary();
                        if (active < 0) { gain[Key_eligible] = true; gain[Key_physical] = bench; gain[Key_ether] = bench; continue; }
                        using var value = WorldRules.At(world, _slots[active]); using var member = value.AsGodotDictionary(); if ((member[Key_status7c].AsInt32() & 0xc000) != 0) continue;
                        gain[Key_eligible] = true; uint physicalWeight = Math.Max(1u, unchecked((uint)member[Key_physical_exp_weight].AsInt64())), etherWeight = Math.Max(1u, unchecked((uint)member[Key_ether_exp_weight].AsInt64()));
                        uint physical = unchecked(share * physicalWeight) / (physicalWeight + etherWeight), ether = unchecked(share * etherWeight) / (physicalWeight + etherWeight);
                        if (results[Key_standard_progression].AsBool()) physical = ether = share;
                        physical = Math.Max(1u, physical); ether = Math.Max(1u, ether);
                        int status = member[Key_status32].AsInt32(); if ((status & 0x2000) != 0) { physical = unchecked(physical + physical / 2); ether = unchecked(ether + ether / 2); }
                        if ((status & 0x1000) != 0) ether = unchecked(ether + ether / 2);
                        gain[Key_physical] = physical; gain[Key_ether] = ether;
                    }
                }
            }
            results[Key_ready] = true; return "";
        }
        if (command is "xenogears.sequence.begin" or "xenogears.sequence.next" or "xenogears.sequence.finish")
        {
            using var sequenceBattle = world[Key_battle].AsGodotDictionary(); using var queue = sequenceBattle[Key_action_queue].AsGodotDictionary();
            if (command == "xenogears.sequence.finish") { queue[Key_sequence_completed] = queue[Key_running]; queue[Key_name_next] = 1; return ""; }
            if (command == "xenogears.sequence.begin")
            {
                int actor = arguments[Key_actor].AsInt32();
                using var producer = actor < 3 ? sequenceBattle[Key_player_plan].AsGodotDictionary() : world[Key_battle_ai].AsGodotDictionary();
                string error = executor.BeginSequence(world, _queuePath, producer, actor < 3 ? "actions" : "plan", producer[actor < 3 ? "length" : "plan_length"].AsInt32());
                if (error != "") return error;
                queue[Key_running] = queue[Key_sequence_requested]; queue[Key_actor] = actor.ToString(); queue[Key_program] = queue[Key_expected_program];
                queue[Key_plan_requested] = queue[Key_plan_requested].AsInt64() + 1; return "";
            }
            string advance = executor.AdvanceSequence(world, _queuePath); if (advance != "") return advance;
            return "";
        }
        if (command == "xenogears.plan.calculate")
        {
            using var planBattle = world[Key_battle].AsGodotDictionary(); using var queue = planBattle[Key_action_queue].AsGodotDictionary();
            using var actions = queue[Key_actions].AsGodotDictionary(); using var targets = arguments[Key_targets].AsGodotArray();
            using var profiles = arguments[Key_profiles].AsGodotDictionary(); int actorSlot = arguments[Key_actor].AsInt32(), length = queue[Key_length].AsInt32();
            if ((uint)actorSlot >= 11 || length < 0 || length > 32) return "Invalid combat action plan.";
            using var actorValue = WorldRules.At(world, _slots[actorSlot]); using var actor = actorValue.AsGodotDictionary();
            string profileKey = profiles.ContainsKey(Key__2a_) ? "*" : actor[Key_character].AsInt32().ToString();
            if (!profiles.ContainsKey(profileKey)) return "Missing combatant command profile.";
            using var records = profiles[profileKey].AsGodotDictionary();
            int supportedMask = 0; foreach (var target in targets) supportedMask |= 1 << target.AsInt32();
            for (int index = 0; index < length; index++)
            {
                using var action = actions[index.ToString()].AsGodotDictionary(); string kind = action[Key_kind].AsString();
                if (kind is "approach" or "relocate")
                {
                    int mask = action[Key_target_mask].AsInt32(), targetSlot = -1;
                    foreach (var entry in targets) if (mask == 0 || (mask & (1 << entry.AsInt32())) != 0) { targetSlot = entry.AsInt32(); break; }
                    if (targetSlot < 0) return "Unsupported combat approach target.";
                    using var targetValue = WorldRules.At(world, _slots[targetSlot]); using var target = targetValue.AsGodotDictionary();
                    int row = actor[Key_row].AsInt32(), targetRow = target[Key_row].AsInt32();
                    using var layout = world[Key_battle_layout].AsGodotDictionary(); using var routes = layout[Key_routes].AsGodotDictionary(); using var from = routes[row.ToString()].AsGodotDictionary();
                    action[Key_target] = targetSlot; action[Key_start_home] = actor[Key_home]; action[Key_route] = from[targetRow.ToString()];
                    if (row != targetRow && action[Key_delay].AsInt32() != 1 && !(actorSlot < 3 && kind == "approach"))
                    {
                        int offset = actorSlot >= 3 ? 8 : 0; using var planFormations = world[Key_battle_formations].AsGodotDictionary();
                        using var oldRow = planFormations[(row+offset).ToString()].AsGodotDictionary(); using var newRow = planFormations[(targetRow+offset).ToString()].AsGodotDictionary();
                        if (newRow[Key_count].AsInt32() < 4)
                        {
                            int bits = newRow[Key_member_mask].AsInt32(), member = 0; while (member < 4 && (bits & (1 << member)) != 0) member++;
                            if (member == 4) return "Invalid combat formation capacity.";
                            oldRow[Key_member_mask] = oldRow[Key_member_mask].AsInt32() & ~(1 << (actor[Key_member].AsInt32() & 31)) & 255;
                            oldRow[Key_count] = (oldRow[Key_count].AsInt32() - 1) & 255;
                            newRow[Key_member_mask] = bits | (1 << member); newRow[Key_count] = (newRow[Key_count].AsInt32() + 1) & 255;
                            actor[Key_row] = targetRow; actor[Key_member] = member;
                            using var positions = layout[Key_positions].AsGodotDictionary(); using var positionsInRow = positions[targetRow.ToString()].AsGodotArray();
                            actor[Key_home] = positionsInRow[member + (actorSlot >= 3 ? 3 : 0)];
                        }
                    }
                    action[Key_home] = actor[Key_home]; continue;
                }
                if (kind != "attack") continue;
                int targetMask = action[Key_target_mask].AsInt32(); if ((targetMask & (65535 ^ supportedMask)) != 0) return "Unsupported combat packet target.";
                string record = action[Key_damage_record].AsInt32().ToString(); if (!records.ContainsKey(record)) return "Unsupported combat packet record.";
                using var recipients = records[record].AsGodotDictionary(); using var aggregate = new GDictionary();
                using var working = new GDictionary();
                for (int slot = 0; slot < 11; slot++) working[slot.ToString()] = new GDictionary { [Key_type] = -1, [Key_amount] = 0 };
                planBattle[Key_damage] = working;
                for (int slot = 0; slot < 11; slot++) aggregate[slot.ToString()] = new GDictionary { [Key_type] = -1, [Key_amount] = 0 };
                foreach (var entry in targets)
                {
                    int target = entry.AsInt32(); if ((targetMask & (1 << target)) == 0) continue;
                    if (!recipients.ContainsKey(target.ToString())) return "Missing combat target command profile.";
                    using var steps = recipients[target.ToString()].AsGodotArray(); string error = executor.ExecuteSteps(world, steps); if (error != "") return error;
                    using var result = planBattle[Key_damage].AsGodotDictionary();
                    for (int slot = 0; slot < 11; slot++)
                    {
                        string key = slot.ToString(); using var packet = result[key].AsGodotDictionary(); if (packet[Key_type].AsInt32() != -1) aggregate[key] = new GDictionary { [Key_type] = packet[Key_type], [Key_amount] = packet[Key_amount] };
                    }
                }
                // A compact packet receipt drives impact presentation. It
                // contains amounts/types, never a copy of actor/world state.
                planBattle[Key_damage] = aggregate;
                string applyError = Execute("xenogears.damage.apply", world, arguments, executor); if (applyError != "") return applyError;
                action[Key_damage] = aggregate;
                if (actorSlot < 3)
                {
                    int recordIndex = action[Key_damage_record].AsInt32(); string proficiency = "proficiency_" + recordIndex;
                    if (recordIndex < 7 && actor[proficiency].AsInt32() < 65000) actor[proficiency] = (actor[proficiency].AsInt32() + actor[Key_learning_rate].AsInt32() + actor[Key_learning_modifier].AsInt32()) & 0xffff;
                }
            }
            queue[Key_plan_completed] = queue[Key_plan_requested]; return "";
        }
        if (command == "xenogears.turn.advance")
        {
            using var turnBattle = world[Key_battle].AsGodotDictionary(); using var cycle = turnBattle[Key_cycle].AsGodotDictionary();
            using var party = cycle[Key_party_slots].AsGodotArray(); using var enemies = cycle[Key_enemy_slots].AsGodotArray(); using var reactions = cycle[Key_end_turn_slots].AsGodotArray();
            for (int transitions = 0; transitions < 128; transitions++)
            {
                string stage = cycle[Key_stage].AsString(); int slot = cycle[Key_turn_slot].AsInt32();
                if (stage == "start")
                {
                    turnBattle[Key_phase] = "initializing"; turnBattle[Key_time_enabled] = false;
                    turnBattle[Key_initialize_request] = turnBattle[Key_initialize_request].AsInt64() + 1; cycle[Key_stage] = "initialized"; return "";
                }
                if (stage == "initialized")
                {
                    if (turnBattle[Key_initialize_completed].AsInt64() != turnBattle[Key_initialize_request].AsInt64()) return "";
                    cycle[Key_stage] = "check"; continue;
                }
                if (stage == "check")
                {
                    for (int side = 0; side < 2; side++)
                    {
                        bool alive = false;
                        foreach (var entry in side == 0 ? party : enemies)
                        {
                            using var value = WorldRules.At(world, _slots[entry.AsInt32()]); using var actor = value.AsGodotDictionary();
                            if (actor[Key_filled].AsBool() && actor[Key_hp].AsInt32() > 0) { alive = true; break; }
                        }
                        if (alive) continue;
                        string outcome = side == 0 ? "defeat" : "victory"; turnBattle[Key_phase] = outcome; turnBattle[Key_time_enabled] = false;
                        cycle[Key_result] = outcome; cycle[Key_stage] = "finished"; return "";
                    }
                    turnBattle[Key_phase] = "waiting"; turnBattle[Key_time_enabled] = true;
                    cycle[Key_time_seen] = turnBattle[Key_time_completed]; cycle[Key_stage] = "time"; return "";
                }
                if (stage == "time")
                {
                    if (turnBattle[Key_time_completed].AsInt64() <= cycle[Key_time_seen].AsInt64()) return "";
                    turnBattle[Key_time_enabled] = false; turnBattle[Key_select_request] = turnBattle[Key_select_request].AsInt64() + 1;
                    cycle[Key_stage] = "selected"; return "";
                }
                if (stage == "selected")
                {
                    if (turnBattle[Key_select_completed].AsInt64() != turnBattle[Key_select_request].AsInt64()) return "";
                    slot = turnBattle[Key_active_slot].AsInt32();
                    if (slot < 0) { cycle[Key_stage] = "check"; continue; }
                    using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                    if (!actor[Key_filled].AsBool() || actor[Key_hp].AsInt32() <= 0) { actor[Key_readiness_ready] = -1; cycle[Key_stage] = "check"; continue; }
                    using var expiration = turnBattle[Key_status_expiration].AsGodotDictionary(); expiration[Key_target] = slot;
                    expiration[Key_requested] = expiration[Key_requested].AsInt64() + 1; cycle[Key_turn_slot] = slot; cycle[Key_stage] = "status"; return "";
                }
                if ((uint)slot >= 11) return "Invalid active combat participant.";
                using var actorValue = WorldRules.At(world, _slots[slot]); using var current = actorValue.AsGodotDictionary();
                if (stage == "status")
                {
                    using var expiration = turnBattle[Key_status_expiration].AsGodotDictionary(); if (expiration[Key_completed].AsInt64() != expiration[Key_requested].AsInt64()) return "";
                    turnBattle[Key_phase] = slot < 3 ? "player" : "enemy"; cycle[Key_turn_requested] = cycle[Key_turn_requested].AsInt64() + 1;
                    current[Key_entity_flags] = current[Key_entity_flags].AsInt32() & 254;
                    if (slot < 3)
                    {
                        turnBattle[Key_remaining_ap] = current[Key_ap_per_turn]; turnBattle[Key_chain] = 0; turnBattle[Key_player_hit_mask] = 0; turnBattle[Key_formation_committed] = false;
                    }
                    else
                    {
                        using var ai = world[Key_battle_ai].AsGodotDictionary(); using var queue = turnBattle[Key_action_queue].AsGodotDictionary();
                        ai[Key_ready_slot] = -1; ai[Key_turn_slot] = slot; queue[Key_expected_actor] = slot.ToString(); queue[Key_expected_program] = "turn";
                        queue[Key_sequence_requested] = queue[Key_sequence_requested].AsInt64() + 1;
                    }
                    cycle[Key_stage] = "active"; return "";
                }
                if (stage == "active")
                {
                    if (slot >= 3)
                    {
                        using var queue = turnBattle[Key_action_queue].AsGodotDictionary();
                        if (queue[Key_sequence_completed].AsInt64() != queue[Key_sequence_requested].AsInt64()) return "";
                        cycle[Key_turn_completed] = cycle[Key_turn_requested]; cycle[Key_stage] = "finish"; continue;
                    }
                    if (cycle[Key_turn_completed].AsInt64() != cycle[Key_turn_requested].AsInt64()) return "";
                    if (turnBattle[Key_formation_committed].AsBool()) current[Key_ap_stock] = Math.Min(28, (current[Key_ap_stock].AsInt32() + turnBattle[Key_remaining_ap].AsInt32()) & 255);
                    cycle[Key_post_index] = 0; cycle[Key_stage] = "post"; continue;
                }
                if (stage == "post_wait")
                {
                    using var queue = turnBattle[Key_action_queue].AsGodotDictionary();
                    if (queue[Key_sequence_completed].AsInt64() != queue[Key_sequence_requested].AsInt64()) return "";
                    cycle[Key_stage] = "post"; continue;
                }
                if (stage == "post")
                {
                    int index = cycle[Key_post_index].AsInt32();
                    if (index >= reactions.Count) { cycle[Key_stage] = "finish"; continue; }
                    int enemy = reactions[index].AsInt32(); cycle[Key_post_index] = index + 1;
                    using var value = WorldRules.At(world, _slots[enemy]); using var target = value.AsGodotDictionary();
                    if ((turnBattle[Key_player_hit_mask].AsInt32() & (1 << enemy)) == 0 || !target[Key_filled].AsBool() || target[Key_hp].AsInt32() <= 0 && (target[Key_status34].AsInt32() & 0x800) == 0) continue;
                    using var ai = world[Key_battle_ai].AsGodotDictionary(); using var queue = turnBattle[Key_action_queue].AsGodotDictionary();
                    turnBattle[Key_phase] = "player_end"; ai[Key_ready_slot] = -1; ai[Key_ready_program] = ""; ai[Key_end_turn_slot] = enemy;
                    queue[Key_expected_actor] = enemy.ToString(); queue[Key_expected_program] = "end_turn"; queue[Key_sequence_requested] = queue[Key_sequence_requested].AsInt64() + 1;
                    cycle[Key_stage] = "post_wait"; return "";
                }
                if (stage == "finish")
                {
                    if (!current[Key_filled].AsBool() || current[Key_hp].AsInt32() <= 0) { current[Key_readiness_ready] = -1; cycle[Key_stage] = "check"; continue; }
                    turnBattle[Key_reload_completed_slot] = -1; turnBattle[Key_reload_slot] = slot; cycle[Key_stage] = "reloaded"; return "";
                }
                if (stage == "reloaded")
                {
                    if (turnBattle[Key_reload_completed_slot].AsInt32() != slot) return "";
                    current[Key_readiness] = turnBattle[Key_reload_value]; current[Key_readiness_saved] = turnBattle[Key_reload_value]; current[Key_readiness_ready] = 0;
                    cycle[Key_stage] = "check"; continue;
                }
                if (stage == "finished") return "";
                return "Unknown combat turn phase: " + stage;
            }
            return "Combat turn progression exceeds its execution bound.";
        }
        if (command == "xenogears.readiness.tick")
        {
            using var timingBattle = world[Key_battle].AsGodotDictionary();
            if (timingBattle[Key_time_enabled].AsBool())
                for (int slot = 0; slot < 11; slot++)
                {
                    using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                    if (!actor[Key_filled].AsBool() || actor[Key_readiness_ready].AsInt32() != 0) continue;
                    int step = ((actor[Key_status84].AsInt32() | actor[Key_status86].AsInt32()) & 0x8000) != 0 ? 2 : 1;
                    int status = actor[Key_status7c].AsInt32();
                    if ((status & 0x1000) != 0)
                    {
                        int half = actor[Key_readiness_half].AsInt32() ^ 1; actor[Key_readiness_half] = half & 0xffff;
                        if (half != 0) continue;
                    }
                    if ((status & 0x2000) != 0)
                    {
                        int stop = (actor[Key_stop_ticks].AsInt32() - step) & 255; actor[Key_stop_ticks] = stop;
                        if (stop == 0) actor[Key_status7c] = status & 0xdfff;
                        continue;
                    }
                    if ((status & 0x80) != 0 || (actor[Key_status80].AsInt32() & 0x1000) != 0) continue;
                    int remaining = unchecked((short)(actor[Key_readiness].AsInt32() - step));
                    actor[Key_readiness] = Math.Max(0, remaining);
                    if (remaining <= 0) actor[Key_readiness_ready] = 1;
                }
            timingBattle[Key_time_completed] = timingBattle[Key_time_request]; return "";
        }
        if (command == "xenogears.readiness.select")
        {
            using var timingBattle = world[Key_battle].AsGodotDictionary(); using var order = timingBattle[Key_turn_order].AsGodotArray();
            int cursor = timingBattle[Key_turn_cursor].AsInt32(); timingBattle[Key_active_slot] = -1;
            if (order.Count != 11 || (uint)cursor >= 11) return "Invalid timingBattle turn order.";
            for (int offset = 0; offset < 11; offset++)
            {
                int index = (cursor + offset) % 11, slot = order[index].AsInt32();
                if ((uint)slot >= 11) return "Invalid timingBattle turn participant.";
                using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                if (actor[Key_readiness_ready].AsInt32() != 1) continue;
                timingBattle[Key_active_slot] = slot; timingBattle[Key_turn_cursor] = (index + 1) % 11; break;
            }
            timingBattle[Key_select_completed] = timingBattle[Key_select_request]; return "";
        }
        if (command == "xenogears.readiness.reload")
        {
            using var timingBattle = world[Key_battle].AsGodotDictionary(); int slot = timingBattle[Key_reload_slot].AsInt32();
            if ((uint)slot >= 11) return "Invalid timingBattle turn participant.";
            using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
            int score = actor[slot < 3 && actor[Key_mounted].AsBool() ? "gear_agility" : "agility"].AsInt32();
            if (slot < 3) score = unchecked(score - actor[Key_action_modifier].AsInt32());
            score = slot < 3 && score <= 0 ? 9 : unchecked(score * 9);
            if (score > 165) score = 160;
            uint seed = unchecked((uint)world[Key_random_seed].AsInt64() * 1103515245u + 12345u); world[Key_random_seed] = seed;
            timingBattle[Key_reload_value] = (165 - score - ((int)((seed >> 16) & 7) - 4)) & 255;
            timingBattle[Key_reload_completed_slot] = slot; timingBattle[Key_reload_slot] = -1; return "";
        }
        if (command == "xenogears.readiness.initialize")
        {
            using var timingBattle = world[Key_battle].AsGodotDictionary(); timingBattle[Key_time_enabled] = false; timingBattle[Key_turn_cursor] = 0;
            using var order = new GArray(); timingBattle[Key_turn_order] = order;
            for (int slot = 0; slot < 11; slot++)
            {
                using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                actor[Key_readiness_ready] = 0; actor[Key_readiness_half] = 0; int delay = 255;
                if (actor[Key_filled].AsBool())
                {
                    timingBattle[Key_reload_slot] = slot;
                    string error = Execute("xenogears.readiness.reload", world, arguments, executor); if (error != "") return error;
                    delay = timingBattle[Key_reload_value].AsInt32();
                }
                actor[Key_readiness] = delay; actor[Key_readiness_saved] = delay;
            }
            uint seed = unchecked((uint)world[Key_random_seed].AsInt64()); int used = 0, draws = 0;
            while (order.Count < 11)
            {
                if (++draws > 32768) return "Battle turn permutation exceeds its execution bound.";
                seed = unchecked(seed * 1103515245u + 12345u); int slot = (int)((seed >> 16) & 255) % 11;
                if ((used & (1 << slot)) != 0) continue;
                used |= 1 << slot; order.Add(slot);
            }
            world[Key_random_seed] = seed; int minimum = 65535;
            for (int slot = 0; slot < 11; slot++)
            {
                using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                if (!actor[Key_filled].AsBool()) continue;
                if (slot >= 3 && (actor[Key_status34].AsInt32() & 0x200) != 0) { actor[Key_readiness] = 1; actor[Key_readiness_saved] = 1; }
                minimum = Math.Min(minimum, actor[Key_readiness].AsInt32());
            }
            for (int slot = 0; slot < 11; slot++)
            {
                using var value = WorldRules.At(world, _slots[slot]); using var actor = value.AsGodotDictionary();
                if (actor[Key_filled].AsBool()) actor[Key_readiness] = (actor[Key_readiness].AsInt32() - minimum + 1) & 0xffff;
            }
            timingBattle[Key_initialize_completed] = timingBattle[Key_initialize_request]; return "";
        }
        if (command == "xenogears.results.levels")
        {
            using var resultBattle = world[Key_battle].AsGodotDictionary(); using var results = resultBattle[Key_results].AsGodotDictionary();
            using var actors = world[Key_actors].AsGodotDictionary(); using var gains = results[Key_gains].AsGodotDictionary();
            using var profiles = results[Key_growth_profiles].AsGodotDictionary(); using var thresholds = results[Key_thresholds].AsGodotDictionary();
            uint seed = unchecked((uint)world[Key_random_seed].AsInt64()); int advances = 0;
            for (int character = 0; character < 11; character++)
            {
                string key = character.ToString(); using var gain = gains[key].AsGodotDictionary(); if (!gain[Key_eligible].AsBool()) continue;
                using var actorValue = WorldRules.At(world, new GArray { "actors", key }); using var actor = actorValue.AsGodotDictionary(); using var profile = profiles[actor[Key_command_loadout].AsInt32().ToString()].AsGodotDictionary();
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
                        level = (level + 1) & 255; if (level >= 100 && results[Key_standard_progression].AsBool()) level = (level - 1) & 255;
                        actor[levelKey] = level;
                        remaining = unchecked(remaining + thresholds[level.ToString()].AsInt32()); actor[remainingKey] = remaining;
                        foreach (string stat in GrowthStats[track])
                        {
                            bool below = level < 100; int current = actor[stat].AsInt32();
                            int target = profile[stat + (below ? "_below" : "_above")].AsInt32();
                            int denominator = (below ? stat == "max_ep" ? 99 : 100 : stat == "max_hp" ? 201 : 200) - level;
                            seed = unchecked(seed * 1103515245u + 12345u); world[Key_random_seed] = seed;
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
            results[Key_levels_applied] = true; return "";
        }
        if (command == "xenogears.results.ap_levels")
        {
            using var resultBattle = world[Key_battle].AsGodotDictionary(); using var results = resultBattle[Key_results].AsGodotDictionary();
            using var actors = world[Key_actors].AsGodotDictionary(); using var thresholds = results[Key_ap_thresholds].AsGodotDictionary();
            for (int character = 0; character < 11; character++)
            {
                string key = character.ToString(); using var actorValue = WorldRules.At(world, new GArray { "actors", key }); using var actor = actorValue.AsGodotDictionary(); int current = actor[Key_ap_per_turn].AsInt32();
                if (current < 3 || current > 6 || current == 6 && !results[Key_advanced_deathblows].AsBool()) continue;
                using var required = thresholds[key].AsGodotArray(); if (actor[Key_level].AsInt32() >= required[current-3].AsInt32()) actor[Key_ap_per_turn] = current + 1;
            }
            results[Key_ap_levels_applied] = true; return "";
        }
        if (command == "xenogears.results.unlocks")
        {
            using var resultBattle = world[Key_battle].AsGodotDictionary(); using var results = resultBattle[Key_results].AsGodotDictionary();
            using var profiles = results[Key_unlock_profiles].AsGodotDictionary(); using var slots = results[Key_unlock_party_slots].AsGodotArray(); using var notices = results[Key_unlocks].AsGodotDictionary();
            foreach (var slotValue in slots)
            {
                int slot = slotValue.AsInt32(); using var actorValue = WorldRules.At(world, _slots[slot]); using var actor = actorValue.AsGodotDictionary();
                if (!actor[Key_filled].AsBool() || (actor[Key_status7c].AsInt32() & 0x8000) != 0) continue;
                string character = actor[Key_character].AsInt32().ToString(); if (!profiles.ContainsKey(character)) continue;
                using var profile = profiles[character].AsGodotDictionary(); using var primary = profile[Key_primary].AsGodotArray(); using var secondary = profile[Key_secondary].AsGodotArray();
                using var physicalLevels = profile[Key_levels].AsGodotArray(); using var notice = notices[slot.ToString()].AsGodotDictionary();
                int level = actor[Key_level].AsInt32(), physical = actor[Key_abilities_0].AsInt32(), ether = actor[Key_abilities_1].AsInt32();
                for (int candidate = 0; candidate < 13; candidate++)
                {
                    if (candidate == 7 && !results[Key_advanced_deathblows].AsBool()) break;
                    int mask = 0x8000 >> candidate; if ((physical & mask) != 0) continue;
                    if (level < physicalLevels[candidate].AsInt32()) break;
                    using var required = primary[candidate].AsGodotArray(); bool learned = true;
                    for (int practice = 0; practice < 7; practice++) if (actor["proficiency_" + practice].AsInt32() < required[practice].AsInt32()) { learned = false; break; }
                    if (learned) { physical |= mask; actor[Key_abilities_0] = physical; notice[Key_physical] = candidate; break; }
                }
                for (int candidate = 0; candidate < 12; candidate++)
                {
                    int required = secondary[candidate].AsInt32(); if (required == 255) break;
                    int mask = 0x8000 >> candidate;
                    if (level >= required && (ether & mask) == 0) { ether |= mask; actor[Key_abilities_1] = ether; notice[Key_ether] = candidate+1; break; }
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
                using var actorValue = WorldRules.At(world, _slots[slotValue.AsInt32()]); using var actor = actorValue.AsGodotDictionary(); if (!actor[Key_filled].AsBool()) continue;
                int level = actor[Key_level].AsInt32(), flags = actor[Key_abilities_2].AsInt32();
                if (level >= 50) flags |= 8; if (level >= 60) flags |= 4; if (level >= 70) flags |= 2; actor[Key_abilities_2] = flags & 0xffff;
            }
            results[Key_unlocks_applied] = true; return "";
        }
        if (command == "xenogears.physical")
        {
            int actorSlot = arguments[Key_actor].AsInt32(), targetSlot = arguments[Key_target].AsInt32();
            if ((uint)actorSlot >= 11 || (uint)targetSlot >= 11) return "Invalid combat participant.";
            using var aValue = WorldRules.At(world, _slots[actorSlot]); using var a = aValue.AsGodotDictionary();
            using var tValue = WorldRules.At(world, _slots[targetSlot]); using var t = tValue.AsGodotDictionary();
            using var boundBattle = world[Key_battle].AsGodotDictionary(); using var boundDamage = boundBattle[Key_damage].AsGodotDictionary();
            using var packet = boundDamage[targetSlot.ToString()].AsGodotDictionary();
            using var physicalBattle = world[Key_battle].AsGodotDictionary(); using var packets = physicalBattle[Key_damage].AsGodotDictionary();
            foreach (var entry in packets.Values) { using var result = entry.AsGodotDictionary(); result[Key_type] = -1; result[Key_amount] = 0; }
            if ((t[Key_status34].AsInt32() & 0x8000) != 0) { packet[Key_type] = 0; return ""; }
            int aAccuracy = a[Key_status84].AsInt32() | a[Key_status86].AsInt32(), tAccuracy = t[Key_status84].AsInt32() | t[Key_status86].AsInt32();
            int aPower = a[Key_status88].AsInt32() | a[Key_status8a].AsInt32(), tPower = t[Key_status88].AsInt32() | t[Key_status8a].AsInt32();
            int aElement = a[Key_status8c].AsInt32() | a[Key_status8e].AsInt32(), tElement = t[Key_status8c].AsInt32() | t[Key_status8e].AsInt32();
            int aStatus = a[Key_status7c].AsInt32(), tStatus = t[Key_status7c].AsInt32();
            uint seed = unchecked((uint)world[Key_random_seed].AsInt64()); int hit;
            if ((tAccuracy & 0x100) != 0) hit = 3;
            else if ((tStatus & 0x2000) != 0 || (t[Key_status80].AsInt32() & 0x1000) != 0) hit = 1;
            else
            {
                int difference = a[Key_hit].AsInt32() + arguments[Key_hit_modifier].AsInt32() - t[Key_evade].AsInt32();
                int modifier = ((aStatus & 0x400) != 0 ? -50 : 0) + ((aAccuracy & 0x1000) != 0 ? 30 : 0);
                int avoid = (tAccuracy & 0x800) != 0 ? 50 : 0;
                seed = unchecked(seed * 1103515245u + 12345u); world[Key_random_seed] = seed;
                int roll = (int)((seed >> 16) & 32767) % 100, delta = unchecked((short)(roll - difference));
                if ((t[Key_entity_flags].AsInt32() & 1) != 0) hit = roll > 94 ? 1 : 2;
                else if ((tAccuracy & 0x20) != 0) hit = delta < 50 ? 1 : 3;
                else if ((tAccuracy & 0x40) != 0) hit = delta < 50 ? 1 : 2;
                else
                {
                    int threshold = unchecked((short)(modifier - avoid + 90));
                    if (delta >= threshold) hit = 3;
                    else
                    {
                        seed = unchecked(seed * 1103515245u + 12345u); world[Key_random_seed] = seed;
                        roll = (int)((seed >> 16) & 32767) % 100; delta = unchecked((short)(roll - difference));
                        threshold = unchecked((short)(threshold - 5)); hit = delta >= threshold ? 2 : 1;
                    }
                }
            }
            int factor = 4 + ((aAccuracy & 0x2000) != 0 ? 1 : 0) - ((aStatus & 0x200) != 0 ? 1 : 0);
            if ((aAccuracy & 0x400) != 0)
            {
                int divisor = a[Key_max_hp].AsInt32() / 10;
                if (divisor == 0) return "Integer division by zero.";
                factor += 10 - a[Key_hp].AsInt32() / divisor;
            }
            int offence = unchecked((ushort)(a[Key_attack].AsInt32() * (factor & 255) / 4));
            if (arguments[Key_party].AsBool() && a[Key_command_loadout].AsInt32() == 10) offence = unchecked((ushort)(offence + offence / 5));
            int defence = t[Key_defence].AsInt32(); if ((tAccuracy & 0x100) != 0) defence = defence * 3 / 2;
            defence = unchecked((ushort)(defence + t[Key_armour].AsInt32()));
            int dead = 0;
            for (int slot = 0; slot < 3; slot++) { using var memberValue = WorldRules.At(world, _slots[slot]); using var member = memberValue.AsGodotDictionary(); if ((member[Key_status7c].AsInt32() & 0x8000) != 0) dead++; }
            int traits = t[Key_status32].AsInt32();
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
            int tStatus80 = t[Key_status80].AsInt32(), aStatus80 = a[Key_status80].AsInt32();
            if ((tStatus80 & 0x40) != 0) { defence = unchecked((ushort)(defence - defence / 4)); t[Key_status80] = tStatus80 & 0xffbf; }
            if ((aStatus80 & 0x80) != 0) { offence = unchecked((ushort)(offence - offence / 4)); a[Key_status80] = aStatus80 & 0xff7f; }
            int element = aElement >> 12, resistance = (tElement >> 8) & 15;
            int weak = t[Key_status38].AsInt32() & element & 63; int elementFactor = weak != 0 ? ((t[Key_status38].AsInt32() & 0x40) != 0 ? 20 : 17) : 10;
            if ((resistance & element) != 0 && (tElement & 2) != 0)
            {
                elementFactor -= 3; if ((tElement & 4) != 0) elementFactor -= 3; if ((tElement & 8) != 0) hit = 4;
            }
            if (element == 2 && (resistance & 1) != 0 || element == 1 && (resistance & 2) != 0 || element == 4 && (resistance & 8) != 0 || element == 8 && (resistance & 4) != 0) elementFactor += 3;
            offence = unchecked((ushort)(offence * Math.Max(1, elementFactor) / 10));
            if ((a[Key_status32].AsInt32() & 16) != 0) offence = unchecked((ushort)(offence + offence / 5));
            if ((traits & 16) != 0) defence = unchecked((ushort)(defence + defence / 5));
            int amount = unchecked((offence * 4 - defence * 3) * arguments[Key_power].AsInt32()) / 20;
            if (amount < 1) amount = 0;
            else
            {
                int spread = amount < 10 ? 2 : amount / 10 + 2;
                seed = unchecked(seed * 1103515245u + 12345u); world[Key_random_seed] = seed;
                amount = unchecked(amount + (int)((seed >> 16) & 32767) % spread);
            }
            if (hit == 1) { amount = Math.Max(1, amount); packet[Key_type] = 0; }
            else if (hit == 2) { amount /= 2; packet[Key_type] = 5; }
            else if (hit == 3) { amount = 0; packet[Key_type] = 4; }
            else packet[Key_type] = 2;
            packet[Key_amount] = Math.Min(9999, amount);
            return "";
        }
        if (command is "xenogears.drain" or "xenogears.post_attack")
        {
            int actorSlot = arguments[Key_actor].AsInt32(), targetSlot = arguments[Key_target].AsInt32();
            if ((uint)actorSlot >= 11 || (uint)targetSlot >= 11) return "Invalid combat participant.";
            using var aValue = WorldRules.At(world, _slots[actorSlot]); using var a = aValue.AsGodotDictionary();
            using var tValue = WorldRules.At(world, _slots[targetSlot]); using var t = tValue.AsGodotDictionary();
            using var boundBattle = world[Key_battle].AsGodotDictionary(); using var boundDamage = boundBattle[Key_damage].AsGodotDictionary();
            using var packet = boundDamage[targetSlot.ToString()].AsGodotDictionary();
            using var self = boundDamage[actorSlot.ToString()].AsGodotDictionary();
            uint seed = unchecked((uint)world[Key_random_seed].AsInt64());
            if (command == "xenogears.drain")
            {
                using var drainBattle = world[Key_battle].AsGodotDictionary(); using var packets = drainBattle[Key_damage].AsGodotDictionary();
                foreach (var entry in packets.Values) { using var result = entry.AsGodotDictionary(); result[Key_type] = -1; result[Key_amount] = 0; }
                seed = unchecked(seed * 1103515245u + 12345u); world[Key_random_seed] = seed;
                int roll = (int)((seed >> 16) & 32767) % 100, mode = arguments[Key_stat_selector].AsInt32();
                int accuracy = arguments[Key_accuracy_mode].AsInt32() == 0 ? a[Key_special_accuracy].AsInt32() : arguments[Key_accuracy].AsInt32();
                if (roll > accuracy || mode is 2 or 3 && ((t[Key_status88].AsInt32() | t[Key_status8a].AsInt32()) & 0x200) != 0) { packet[Key_type] = 6; return ""; }
                uint amount;
                if (mode == 5) amount = unchecked((uint)(t[Key_hp].AsInt64() - 1));
                else
                {
                    var owner = mode is 0 or 2 ? a : t;
                    amount = unchecked((uint)(owner[mode is 2 or 3 ? "max_ep" : "max_hp"].AsInt64() * arguments[Key_power].AsInt64())) / 20;
                }
                amount &= 0xffff;
                self[Key_type] = mode is 2 or 3 ? 3 : 2; self[Key_amount] = amount;
                packet[Key_type] = mode is 2 or 3 ? 1 : 0; packet[Key_amount] = amount;
                return "";
            }
            if (packet[Key_type].AsInt32() == 0)
            {
                uint amount = unchecked((uint)packet[Key_amount].AsInt64());
                if (arguments[Key_party].AsBool() && amount == t[Key_hp].AsInt64())
                {
                    int tracker = (a[Key_kill_tracker].AsInt32() + 1) & 0xffff;
                    if (tracker <= 65000) a[Key_kill_tracker] = tracker;
                }
                int status80 = t[Key_status80].AsInt32() & 0xefff;
                if ((status80 & 0x2000) != 0)
                {
                    seed = unchecked(seed * 1103515245u + 12345u); world[Key_random_seed] = seed;
                    if (((seed >> 16) & 32767) % 100 < 70) status80 &= 0xdfff;
                }
                t[Key_status80] = status80;
                if ((t[Key_status32].AsInt32() & 0x80) != 0)
                {
                    seed = unchecked(seed * 1103515245u + 12345u); world[Key_random_seed] = seed;
                    int threshold = t[Key_command_loadout].AsInt32() == 0 ? 80 : 60;
                    amount = ((seed >> 16) & 32767) % 100 < threshold ? amount / 2 : unchecked(amount + amount / 2);
                    packet[Key_amount] = amount;
                }
                if ((t[Key_status32].AsInt32() & 0x20) != 0) { self[Key_type] = 0; self[Key_amount] = amount; }
                if (arguments[Key_party].AsBool() && arguments[Key_distinct].AsBool() && (t[Key_status7c].AsInt32() & 2) != 0)
                {
                    t[Key_status7c] = t[Key_status7c].AsInt32() & 0xfffd; t[Key_commands_enabled] = t[Key_commands_default];
                }
                if (t[Key_command_loadout].AsInt32() == 3 && t[Key_hp].AsInt64() <= amount)
                    for (int slot = 3; slot < 11; slot++) { using var enemyValue = WorldRules.At(world, _slots[slot]); using var enemy = enemyValue.AsGodotDictionary(); enemy[Key_status80] = enemy[Key_status80].AsInt32() & 0xffdf; }
            }
            int kind = packet[Key_type].AsInt32();
            if ((t[Key_status36].AsInt32() & 0x8000) != 0)
            {
                if (kind == 2) packet[Key_type] = 0;
                else if (kind is 0 or 5) packet[Key_type] = 2;
            }
            kind = packet[Key_type].AsInt32();
            if ((t[Key_status86].AsInt32() & 0x80) != 0 && kind == 2) packet[Key_amount] = unchecked((uint)(packet[Key_amount].AsInt64() * 2));
            if ((t[Key_status8a].AsInt32() & 0x200) != 0 && kind == 1) packet[Key_amount] = 0;
            return "";
        }
        if (command != "xenogears.damage.apply") return "Unknown Xenogears combat command: " + command;
        using var battle = world[Key_battle].AsGodotDictionary();
        using var damage = battle[Key_damage].AsGodotDictionary();
        using var changed = battle[Key_hp_changed].AsGodotDictionary();
        using var formations = world[Key_battle_formations].AsGodotDictionary();
        int resultMask = 0;
        bool healBase = battle[Key_heal_base_stats].AsBool();
        for (int slot = 0; slot < _slots.Length; slot++)
        {
            using var actorValue = WorldRules.At(world, _slots[slot]); using var actor = actorValue.AsGodotDictionary();
            if (!actor[Key_filled].AsBool()) continue;
            if ((actor[Key_status7c].AsInt32() & 0x8000) != 0) { resultMask |= 1 << slot; continue; }
            string key = slot.ToString(); using var packet = damage[key].AsGodotDictionary();
            int kind = packet[Key_type].AsInt32(); long amount = packet[Key_amount].AsInt64();
            bool mounted = actor[Key_mounted].AsBool(), hpChanged = false;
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
                    actor[Key_status7c] = (actor[Key_status7c].AsInt32() | 0x8000) & 0xffff;
                    if (mounted) actor[Key_gear_status7c] = (actor[Key_gear_status7c].AsInt32() | 0x8000) & 0xffff;
                    if (slot > 2)
                    {
                        string row = (actor[Key_row].AsInt32() + 8 + (mounted ? 16 : 0)).ToString();
                        using var formation = formations[row].AsGodotDictionary();
                        formation[Key_count] = (formation[Key_count].AsInt32() - 1) & 0xff;
                        formation[Key_member_mask] = formation[Key_member_mask].AsInt32() & ~(1 << (actor[Key_member].AsInt32() & 31)) & 0xff;
                    }
                }
                hpChanged = true;
            }
            else if (kind is 1 or 9)
                actor[Key_ep] = unchecked((ushort)Math.Max(0, unchecked((short)actor[Key_ep].AsInt64()) - unchecked((short)amount)));
            else if (kind == 2)
            {
                string field = !mounted || healBase ? "hp" : "gear_hp", maximum = field == "hp" ? "max_hp" : "gear_max_hp";
                long total = field == "hp" ? unchecked((ushort)(actor[field].AsInt64() + amount)) : unchecked((uint)(actor[field].AsInt64() + amount));
                actor[field] = Math.Min(total, actor[maximum].AsInt64()); hpChanged = true;
            }
            else if (kind == 3 && (!mounted || healBase))
                actor[Key_ep] = Math.Min(unchecked((ushort)(actor[Key_ep].AsInt64() + amount)), actor[Key_max_ep].AsInt64());
            else if (kind == 10) { actor[Key_fuel] = unchecked((ushort)Math.Max(0, actor[Key_fuel].AsInt64() - amount)); hpChanged = true; }
            else if (kind == 11) { actor[Key_fuel] = Math.Min(unchecked((ushort)(actor[Key_fuel].AsInt64() + amount)), actor[Key_max_fuel].AsInt64()); hpChanged = true; }
            if (hpChanged) changed[key] = 1;
        }
        battle[Key_damage_result_mask] = resultMask;
        return "";
    }
}
