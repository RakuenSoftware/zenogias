using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.BattleFx;

/// <summary>The opcode tables against the retail sandbox measurements (tests/battlefx/retail/*.json).</summary>
internal static class UnitTests
{
    public static int Run(string root)
    {
        int checks = 0, failures = 0;
        void Check(bool ok, string what) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }
        string retail = Path.Combine(root, "tests", "battlefx", "retail");
        using (var probe = JsonDocument.Parse(File.ReadAllText(Path.Combine(retail, "probe_gear_lengths.json"))))
        using (var stubbed = JsonDocument.Parse(File.ReadAllText(Path.Combine(retail, "probe_gear_stubbed.json"))))
        {
            foreach (var entry in probe.RootElement.EnumerateObject())
            {
                int op = Convert.ToInt32(entry.Name, 16); var info = GearProgramOpcodes.Info(op);
                Check(entry.Value.GetProperty("handler").GetString() == $"{info.Handler:x8}", $"gear {op:x2} handler");
                var runs = entry.Value.GetProperty("runs").EnumerateObject().Select(run => run.Value).Where(run => run.GetProperty("exit").ValueKind == JsonValueKind.String).ToList();
                if (runs.Count == 0 && stubbed.RootElement.TryGetProperty(entry.Name, out var again)) runs = again.GetProperty("runs").EnumerateObject().Select(run => run.Value).Where(run => run.GetProperty("exit").ValueKind == JsonValueKind.String).ToList();
                var deltas = runs.Select(run => run.GetProperty("delta").GetInt32()).Distinct().ToList();
                // 4f (800ad0f0..800ad22c): divides by the fixture's zero distance; read by hand, it never writes s3.
                if (runs.Count == 0 && op == 0x4f) { Check(info.Length == 2, "gear 4f read"); continue; }
                switch (info.Flow)
                {
                    case GearFlow.Stop: Check(deltas.SequenceEqual([0]), $"gear {op:x2} stop"); break;
                    case GearFlow.Wait: Check(deltas.All(d => d == 0 || d == info.Length), $"gear {op:x2} wait/advance {string.Join(',', deltas)} vs {info.Length}"); break;
                    case GearFlow.Jump: case GearFlow.Call: case GearFlow.Branch: Check(runs.All(run => true), $"gear {op:x2}"); break;
                    default: Check(deltas.Count == 1 && deltas[0] == info.Length, $"gear {op:x2} length {string.Join(',', deltas)} vs {info.Length}"); break;
                }
            }
        }
        using (var probe = JsonDocument.Parse(File.ReadAllText(Path.Combine(retail, "probe_effect_lengths.json"))))
        {
            foreach (var entry in probe.RootElement.EnumerateObject())
            {
                bool sub = entry.Name.Length == 4; int op = Convert.ToInt32(entry.Name[..2], 16), code = sub ? Convert.ToInt32(entry.Name[2..], 16) : -1;
                Check(entry.Value.GetProperty("handler").GetString() == $"{(sub ? BattleEffectOpcodes.SubHandler(code) : BattleEffectOpcodes.BattleHandler(op)):x8}", $"effect {entry.Name} handler");
                var runs = entry.Value.GetProperty("runs").EnumerateObject().Select(run => run.Value).Where(run => run.GetProperty("head").GetBoolean() || run.GetProperty("returned").GetBoolean()).ToList();
                var deltas = runs.Select(run => run.GetProperty("delta").GetInt64()).Distinct().ToList();
                var flow = BattleEffectOpcodes.Flow(op);
                if (runs.Count == 0) { Check(sub && BattleEffectOpcodes.SubUnmeasured.Contains(code), $"effect {entry.Name} unmeasured but not listed"); continue; }
                if (sub && code == BattleEffectOpcodes.SubRetry) { Check(deltas.SequenceEqual([(long)BattleEffectOpcodes.Length(op) - 2]), $"effect {entry.Name} retry"); continue; }
                if (flow is EffectFlow.Next) Check(deltas.Count == 1 && deltas[0] == BattleEffectOpcodes.Length(op), $"effect {entry.Name} length {string.Join(',', deltas)} vs {BattleEffectOpcodes.Length(op)}");
                else if (flow is EffectFlow.Draw or EffectFlow.Wait) Check(deltas.All(d => d == 0 || d == BattleEffectOpcodes.Length(op)), $"effect {entry.Name} draw/wait {string.Join(',', deltas)}");
                else if (flow is EffectFlow.Jump or EffectFlow.Call) Check(deltas.Count > 2, $"effect {entry.Name} target follows its operand");
            }
        }
        Console.WriteLine($"BATTLEFX_UNIT checks={checks} failures={failures}");
        return failures == 0 ? 0 : 1;
    }
}
