using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// --disc-battle-inputs=F.B[:JOIN] --converted-inputs=PATH: the fighters a disc battle seats (campaign as in
/// <see cref="DiscBattleContracts"/>, encounter from <see cref="BattleEncounter.FromDisc"/>) compared field by field with
/// the battle slots the converted path fed the same rules (gearrules-work/converted_inputs.py: the old converter's
/// battle_state, with the snake-name to CharacterState member map of CharacterState.Disc.cs). Every converted value of a
/// filled slot is read from the live participant (its character record, or the participant itself for the
/// participant-level fields) before the first turn. Fields neither side models are listed, never skipped silently.
/// </summary>
internal static class DiscBattleInputContracts
{
    public static void Run(string spec, string convertedPath, string image)
    {
        var parts = spec.Split(':'); int field = int.Parse(parts[0].Split('.')[0], CultureInfo.InvariantCulture), formation = int.Parse(parts[0].Split('.')[1], CultureInfo.InvariantCulture);
        using var document = JsonDocument.Parse(File.ReadAllText(convertedPath)); var root = document.RootElement;
        using var disc = XenoDisc.OpenImage(image);
        var world = DiscBattleContracts.Campaign(disc, parts, out _);
        var encounter = BattleEncounter.FromDisc(world, disc, field, formation); var state = encounter.State;
        var members = root.GetProperty("members").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        int compared = 0, slots = 0; var mismatches = new List<string>(); var unmodelled = new SortedSet<string>(StringComparer.Ordinal); var equivalent = new List<string>();
        foreach (var slotEntry in root.GetProperty("slots").EnumerateObject())
        {
            int slot = int.Parse(slotEntry.Name, CultureInfo.InvariantCulture); var converted = slotEntry.Value;
            bool filled = converted.GetProperty("filled").GetBoolean();
            if (slot >= BattleState.SlotCount) { if (filled) mismatches.Add($"slot{slot} is filled on the converted path; the disc battle has {BattleState.SlotCount} slots"); continue; }
            if (filled != state[slot].Filled) { mismatches.Add($"slot{slot}.filled converted={filled} disc={state[slot].Filled}"); continue; }
            if (!filled) continue;
            slots++; var actor = state[slot];
            foreach (var property in converted.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    // status_timers {index: value} -> Character.StatusTimers[index]; home {x, y, z} -> participant Home (layout units).
                    foreach (var element in property.Value.EnumerateObject())
                    {
                        long? value = property.Name == "status_timers" ? Member(actor.Character, $"StatusTimers[{element.Name}]") : property.Name == "home" ? Member(actor, "Home." + element.Name.ToUpperInvariant(), scale: 1024) : null;
                        long want = property.Name == "home" ? (long)Math.Round(element.Value.GetDouble() * 1024) : element.Value.GetInt64();
                        if (value == null) { unmodelled.Add(property.Name + "." + element.Name); continue; }
                        compared++; if (value != want) mismatches.Add($"slot{slot}.{property.Name}.{element.Name} converted={want} disc={value}");
                    }
                    continue;
                }
                if (property.Value.ValueKind is not (JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)) { unmodelled.Add(property.Name + "(" + property.Value.ValueKind + ")"); continue; }
                long expected = property.Value.ValueKind == JsonValueKind.Number ? property.Value.GetInt64() : property.Value.GetBoolean() ? 1 : 0;
                string? participantPath = Participant.FirstOrDefault(p => p.Name == property.Name).Path;
                long? actual = members.TryGetValue(property.Name, out var path) ? Member(actor.Character, path)
                    : participantPath != null ? Member(actor, participantPath)
                    : property.Name == "character" ? (slot < 3 ? actor.Character.Id : -1)
                    : Member(actor, Pascal(property.Name)) ?? Member(actor.Character, Pascal(property.Name));
                if (actual == null) { unmodelled.Add(property.Name); continue; }
                compared++;
                if (actual == expected) continue;
                if (Equivalent.FirstOrDefault(e => e.Name == property.Name && e.Same(expected, actual.Value)) is { Name: not null } same) { equivalent.Add($"slot{slot}.{property.Name} converted={expected} disc={actual} ({same.Why})"); continue; }
                mismatches.Add($"slot{slot}.{property.Name} converted={expected} disc={actual}");
            }
        }
        foreach (var line in equivalent) Console.WriteLine("  DISC_BATTLE_INPUT_EQUIVALENT " + line);
        foreach (var line in mismatches) Console.WriteLine("  DISC_BATTLE_INPUT_MISMATCH " + line);
        Console.WriteLine($"DISC_BATTLE_INPUTS battle={field}.{formation} spec={spec} slots={slots} compared={compared} mismatches={mismatches.Count} equivalent={equivalent.Count} unmodelled={unmodelled.Count} ({string.Join(',', unmodelled)})");
        world.EndBattle();
        if (mismatches.Count != 0) throw new Exception($"Disc battle {field}.{formation} feeds the rules {mismatches.Count} inputs the converted path did not.");
    }

    /// <summary>Participant-level converted names and the member that holds them.</summary>
    private static readonly (string Name, string Path)[] Participant =
    [
        ("enemy", "EnemyType"), ("fuel", "Character.Gear.Fuel"), ("max_fuel", "Character.Gear.MaxFuel"),
        ("primary_drop_chance", "PrimaryDrop.Chance"), ("primary_drop_class", "PrimaryDrop.Class"), ("primary_drop_item", "PrimaryDrop.Item"),
        ("secondary_drop_chance", "SecondaryDrop.Chance"), ("secondary_drop_class", "SecondaryDrop.Class"), ("secondary_drop_item", "SecondaryDrop.Item"),
    ];

    /// <summary>Values that differ in representation only, each with the reader that makes them the same input.</summary>
    private static readonly (string Name, Func<long, long, bool> Same, string Why)[] Equivalent =
    [
        ("physical_exp_weight", (a, b) => Math.Max(1, a) == Math.Max(1, b), "Result reads max(1, weight), XenogearsCombatRules.cs"),
        ("ether_exp_weight", (a, b) => Math.Max(1, a) == Math.Max(1, b), "Result reads max(1, weight), XenogearsCombatRules.cs"),
        ("current_target", (a, b) => a == -1, "the encounter's opening cursor (BattleEncounter: State.Priority.Default); the converted slot had none yet"),
    ];

    private static string Pascal(string snake) => string.Concat(snake.Split('_').Select(word => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary>A member path such as Gear.EngineOutput or Gear.Accessories[1], read by reflection; null when absent.</summary>
    private static long? Member(object? value, string path, double scale = 1)
    {
        foreach (var segment in path.Split('.'))
        {
            if (value == null) return null;
            string name = segment; int index = -1;
            if (segment.EndsWith(']')) { int open = segment.IndexOf('['); index = int.Parse(segment[(open + 1)..^1], CultureInfo.InvariantCulture); name = segment[..open]; }
            var type = value.GetType(); const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            if (type.GetProperty(name, flags) is { } property && property.GetIndexParameters().Length == 0) value = property.GetValue(value);
            else if (type.GetField(name, flags) is { } member) value = member.GetValue(value);
            else return null;
            if (index >= 0) value = value is Array array ? array.GetValue(index) : null;
        }
        if (value is float or double) return (long)Math.Round(Convert.ToDouble(value, CultureInfo.InvariantCulture) * scale);
        return value switch { bool b => b ? 1 : 0, byte b => b, sbyte b => b, short b => b, ushort b => b, int b => b, uint b => b, long b => b, ulong b => (long)b, Enum e => Convert.ToInt64(e, CultureInfo.InvariantCulture), _ => null };
    }
}
