// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal sealed class ReadinessInput
{
    public bool Filled { get; set; } = true;
    public bool Mounted { get; set; }
    public int Agility { get; set; }
    public int GearAgility { get; set; }
    public int ActionModifier { get; set; }
    public int Readiness { get; set; }
    public int ReadinessSaved { get; set; }
    public int ReadinessReady { get; set; }
    public int ReadinessHalf { get; set; }
    public int StopTicks { get; set; }
    public int Status34 { get; set; }
    public int Status7c { get; set; }
    public int Status80 { get; set; }
    public int Status84 { get; set; }
    public int Status86 { get; set; }
}

internal sealed class TimingInput
{
    public bool TimeEnabled { get; set; }
    public long TimeRequest { get; set; }
    public long TimeCompleted { get; set; }
    public long SelectRequest { get; set; }
    public long SelectCompleted { get; set; }
    public long InitializeRequest { get; set; }
    public long InitializeCompleted { get; set; }
    public int TurnCursor { get; set; }
    public int ForcedActor { get; set; }
    public int ReloadSlot { get; set; } = -1;
    public int[] TurnOrder { get; set; } = new int[11];
}

internal static class ReadinessContracts
{
    public static void Run(string file)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(file)); int cases = 0, assertions = 0;
        var options = new JsonSerializerOptions { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var executor = new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules());
        Span<int> active = stackalloc int[3];
        foreach (var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            var source = test.GetProperty("world"); var initial = source.GetProperty("battle").Deserialize<TimingInput>(options)!;
            var world = new XenoWorld { RandomSeed = source.TryGetProperty("random_seed", out var seed) ? seed.GetUInt32() : 0 };
            var battle = world.BeginBattle(); var inputs = new ReadinessInput?[11];
            int activeCount = 0;
            foreach (var entry in source.GetProperty("battle_slots").EnumerateObject())
            {
                int slot = int.Parse(entry.Name); if (slot >= 11) continue;
                var input = entry.Value.Deserialize<ReadinessInput>(options)!; inputs[slot] = input;
                var actor = new CharacterState(slot) { Mounted = input.Mounted, Agility = input.Agility, StopTicks = input.StopTicks, Status34 = input.Status34, Status7c = input.Status7c, Status80 = input.Status80, Status84 = input.Status84, Status86 = input.Status86 };
                actor.Gear.Agility = input.GearAgility;
                if (input.Filled)
                {
                    if (slot < 3) { world.Roster.AddInactive(actor); active[activeCount++] = slot; }
                    else battle[slot].SetEnemy(actor);
                }
                var participant = battle[slot];
                // The fixtures' action modifier is byte 27h of record 0 (800d2caa = 0) of the slot's banks.
                if (slot < 3) battle.RecordDelays[slot * BattleState.FootRecords] = battle.RecordDelays[3 * BattleState.FootRecords + slot * BattleState.GearRecords] = (short)input.ActionModifier;
                participant.Readiness = input.Readiness; participant.ReadinessSaved = input.ReadinessSaved;
                participant.ReadinessReady = input.ReadinessReady; participant.ReadinessHalf = input.ReadinessHalf;
            }
            world.Roster.SetActive(active[..activeCount]);foreach(var fielded in world.Roster.Active)fielded.Available=true;
            foreach (int id in active[..activeCount]) battle[id].BindParty(id);
            var timing = battle.Timing; timing.Enabled = initial.TimeEnabled; timing.Requested = initial.TimeRequest; timing.Completed = initial.TimeCompleted;
            timing.SelectRequested = initial.SelectRequest; timing.SelectCompleted = initial.SelectCompleted;
            timing.InitializeRequested = initial.InitializeRequest; timing.InitializeCompleted = initial.InitializeCompleted;
            timing.Cursor = initial.TurnCursor; initial.TurnOrder.CopyTo(timing.Order, 0); timing.ForcedActor = initial.ForcedActor;
            string kind = test.GetProperty("catalog_id").GetString()!;
            var operation = kind switch { "readiness" => CombatOperation.TickReadiness, "reload" => CombatOperation.ReloadReadiness, "initialize" => CombatOperation.InitializeReadiness, "selection" => CombatOperation.SelectReady, _ => throw new Exception("Unknown timing fixture.") };
            var command = new CombatCommand(operation, Target: initial.ReloadSlot >= 0 ? battle[initial.ReloadSlot] : null);
            var result = executor.ExecuteImmediate(world, command); if (!result.Succeeded) throw new Exception(result.Error);
            foreach (var expected in test.GetProperty("expected").EnumerateArray())
            {
                var path = expected.GetProperty("path"); string section = path[0].GetString()!; long actual;
                if (section == "random_seed") actual = world.RandomSeed;
                else if (section == "battle") actual = path[1].GetString() switch {
                    "time_completed" => timing.Completed, "select_completed" => timing.SelectCompleted,
                    "initialize_completed" => timing.InitializeCompleted, "turn_cursor" => timing.Cursor,
                    "turn_order" => timing.Order[int.Parse(path[2].GetString()!)], "active_slot" => timing.ActiveSlot, "forced_actor" => timing.ForcedActor,
                    "reload_slot" => timing.ReloadTarget?.Slot ?? -1, "reload_value" => timing.ReloadValue,
                    "reload_completed_slot" => timing.ReloadCompletedSlot,
                    _ => throw new Exception("Unknown timing assertion.") };
                else
                {
                    int slot = int.Parse(path[1].GetString()!); var participant = battle[slot];
                    actual = path[2].GetString() switch {
                        "readiness" => participant.Readiness, "readiness_saved" => participant.ReadinessSaved,
                        "readiness_ready" => participant.ReadinessReady, "readiness_half" => participant.ReadinessHalf,
                        "status7c" => participant.Filled ? participant.Character.Status7c : inputs[slot]?.Status7c ?? 0,
                        "stop_ticks" => participant.Filled ? participant.Character.StopTicks : inputs[slot]?.StopTicks ?? 0,
                        _ => throw new Exception("Unknown participant timing assertion.") };
                }
                long value = expected.GetProperty("value").GetInt64();
                if (actual != value) throw new Exception($"{test.GetProperty("name").GetString()} {path}: expected {value}, actual {actual}.");
                assertions++;
            }
            cases++;
        }
        Console.WriteLine($"XENO_TYPED_READINESS_PASS cases={cases} assertions={assertions}");
    }
}
