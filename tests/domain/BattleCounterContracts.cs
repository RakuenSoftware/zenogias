// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>
/// The battle count 8005941c (<see cref="XenoWorld.BattleCounter"/>) against retail (cases from
/// tests/battlevm/retail_battle_counter_cases.py). Every count step 800720a8..800720dc must equal
/// <see cref="XenogearsCombatRules.CommandPhaseReturned"/> over the same flag ([800c3eac]+2ea,
/// <see cref="BattleControls.CommandCounts"/>) and count, wrap included. The other retail facts the battle models are
/// asserted as retail gives them: the setup 801e4048 clears the count (BattleEncounter's construction), Defend / Charge
/// (80081538 / 80082d84) clear the flag and close the command phase (BattleEncounter.Defend), and the command phase's
/// entry 80080184 sets it (InitializePlayerControls); MixedEncounterContracts plays those through a battle.
/// Argument: --battle-counter-cases=FILE.
/// </summary>
internal static class BattleCounterContracts
{
    public static void Run(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(file)); var root = document.RootElement;
        int counts = 0, counted = 0, wraps = 0;
        foreach (var item in root.GetProperty("counts").EnumerateArray())
        {
            int flag = item.GetProperty("flag").GetInt32(), before = item.GetProperty("before").GetInt32(), retail = item.GetProperty("after").GetInt32();
            var world = new XenoWorld { BattleCounter = before }; var battle = world.BeginBattle(); battle.Controls.CommandCounts = flag != 0;
            XenogearsCombatRules.CommandPhaseReturned(world, battle); world.EndBattle();
            if (world.BattleCounter != retail) throw new Exception($"Battle count case {counts}: flag {flag:x} count {before:x} -> {world.BattleCounter:x}, retail {retail:x}.");
            if (retail != before) counted++;
            if (before == 0xffff && flag != 0) wraps++;
            counts++;
        }
        int setups = 0, guards = 0, entries = 0;
        foreach (var item in root.GetProperty("setups").EnumerateArray()) { if (item.GetProperty("after").GetInt32() != 0) throw new Exception("Retail's setup 801e4048 left 8005941c set."); setups++; }
        foreach (var item in root.GetProperty("guards").EnumerateArray())
        {
            if (item.GetProperty("flag").GetInt32() != 0 || item.GetProperty("closed").GetInt32() != 1 || item.GetProperty("counter").GetInt32() != item.GetProperty("before").GetInt32())
                throw new Exception($"Retail's guard handler {item.GetProperty("handler").GetUInt32():x8} case {item.GetProperty("case").GetInt32()} did not clear +2ea and close the phase.");
            guards++;
        }
        foreach (var item in root.GetProperty("entries").EnumerateArray()) { if (item.GetProperty("after").GetInt32() != 1) throw new Exception("Retail's 80080184 did not set +2ea."); entries++; }
        if (counts < 100 || wraps == 0) throw new Exception($"Too few battle count cases ({counts}, {wraps} wraps).");
        Console.WriteLine($"XENO_BATTLE_COUNTER_PASS counts={counts} counted={counted} wraps={wraps} setups_clear={setups} guards_clear={guards} entries_set={entries} add=800720c8 clear=801e4048 read=800a3100");
    }
}
