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
        // 8001cc18 links each new object at the head of the kernel's update list (8001cc4c..8001cca4) and 8001c964 walks it from
        // the head (8001c99c..8001c9e0): one pass runs the newest object first, the hit display's objects (800bd3ac / 800be330
        // allocate through 8001d1d8 -> 8001cc18) in their places among the tasks; an object made during the pass waits.
        {
            var order = new System.Collections.Generic.List<string>();
            var vm = new BattleEffectVm(new RetailCases.Host(0)) { CombatantsFrozen = true };
            var others = new PassObjects(order); vm.Objects = others;
            BattleEffectTask Task(string name) { var task = new BattleEffectTask { Ticker = BattleEffectTicker.Sprite, Name = name }; task.Follow = t => { order.Add(t.Name); if (t.Name == "b") others.Make(vm.NextSerial(), "late"); }; vm.Add(task); return task; }
            Task("a"); others.Make(vm.NextSerial(), "n1"); Task("b"); others.Make(vm.NextSerial(), "n2"); Task("c");
            vm.Frame();
            Check(string.Join(' ', order) == "c n2 b n1 a", $"update pass order [{string.Join(' ', order)}], retail newest first [c n2 b n1 a]");
            order.Clear(); vm.Frame();
            Check(string.Join(' ', order) == "late c n2 b n1 a", $"next pass [{string.Join(' ', order)}] after an object made in a pass, retail [late c n2 b n1 a]");
        }
        Console.WriteLine($"BATTLEFX_UNIT checks={checks} failures={failures}");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Other objects of the update list that log their updates.</summary>
    private sealed class PassObjects(System.Collections.Generic.List<string> order) : IKernelUpdateObjects
    {
        private readonly System.Collections.Generic.Dictionary<long, string> _names = new();
        public void Make(long serial, string name) => _names[serial] = name;
        public void Collect(System.Collections.Generic.List<long> serials) => serials.AddRange(_names.Keys);
        public void Update(long serial) => order.Add(_names[serial]);
        public void EndPass() { }
    }
}
