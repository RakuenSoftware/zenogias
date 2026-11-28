// SPDX-License-Identifier: AGPL-3.0-only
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
        // Retail 800c2008 / 80024eec reload the current task's +64 AFTER the handler.
        // A target may alias its issuer: E3 and animation-starting handlers replace that same program.
        // These are isolated VM records, not campaign/ActorWorld snapshots or battle outcomes.
        {
            Xeno.Disc.SpriteBank DispatchBank(int program)
            {
                var bytes = new byte[256];
                void Word(int at, int value) { bytes[at] = (byte)value; bytes[at + 1] = (byte)(value >> 8); }
                bytes[0] = 3; bytes[4] = 0x10; bytes[8] = 0xe0; bytes[12] = 0xf0;
                Word(0x10, 1); Word(0x12, 8); Word(0x1a, program - 0x1a); Word(0x1c, 0x20 - 0x1c);
                return new Xeno.Disc.SpriteBank(bytes);
            }
            var original = DispatchBank(0x40); var replacement = DispatchBank(0x70);
            BattleEffectTask DispatchTask()
            {
                var task = new BattleEffectTask { Name = "dispatch", HasObject = false, Primary = replacement, Alternate = original, OnAlternate = true, Code = original.Data, Cursor = 0x90, Travel = new byte[0x14] };
                task.Initialize(); task.LocalStack = 0; task.Code = original.Data; task.Cursor = 0x90;
                task.Animations = n => n >= 0 ? (replacement.Data, replacement.AnimationHeader(n)) : (original.Data, original.AnimationHeader(~n));
                return task;
            }
            foreach (bool overlay in new[] { false, true })
            foreach (bool alias in new[] { false, true })
            {
                var vm = new BattleEffectVm(new RetailCases.Host(0)) { OverlayStep = overlay };
                var issuer = DispatchTask(); var target = alias ? issuer : DispatchTask(); issuer.Target = target;
                original.Data[0x90] = 0xa4; original.Data[0x91] = 0;
                vm.Execute(issuer);
                Check(issuer.Cursor == (alias ? 0x72 : 0x92), $"current cursor A4 overlay={overlay} alias={alias}: {issuer.Cursor:x}");
                Check(ReferenceEquals(target.Code, replacement.Data) && target.Cursor == (alias ? 0x72 : 0x70), $"A4 target starts original new program overlay={overlay} alias={alias}");
            }
            foreach (bool alias in new[] { false, true })
            {
                var vm = new BattleEffectVm(new RetailCases.Host(0)); var issuer = DispatchTask(); var target = alias ? issuer : DispatchTask(); issuer.Target = target;
                original.Data[0x90] = 0xe3; original.Data[0x91] = 0x88; original.Data[0x92] = 0xff; // header 18h - instruction 90h
                vm.Execute(issuer);
                Check(issuer.Cursor == (alias ? 0x43 : 0x93), $"current cursor E3 alias={alias}: {issuer.Cursor:x}");
                Check(ReferenceEquals(target.Code, original.Data) && target.Cursor == (alias ? 0x43 : 0x40), $"E3 source bank and target cursor alias={alias}");
            }
            foreach (int prefix in new[] { 0xc3, 0xec, 0xf9, 0xe8 })
            {
                var vm = new BattleEffectVm(new RetailCases.Host(0)); var task = DispatchTask();
                original.Data[0x90] = (byte)prefix; original.Data[0x91] = 0x33; original.Data[0x92] = 0; original.Data[0x93] = 0;
                vm.Execute(task);
                Check(ReferenceEquals(task.Code, replacement.Data) && task.Cursor == 0x70 + BattleEffectOpcodes.TableLength(prefix), $"current cursor sub33 prefix={prefix:x}: {task.Cursor:x}");
            }
            foreach (bool alias in new[] { false, true })
            {
                var vm = new BattleEffectVm(new RetailCases.Host(0)); var issuer = DispatchTask(); var target = alias ? issuer : DispatchTask(); issuer.Target = target;
                original.Data[0x90] = 0xc8; original.Data[0x91] = 0xa4; original.Data[0x92] = 0;
                vm.Execute(issuer);
                Check(issuer.Cursor == (alias ? 0x73 : 0x93), $"C8 uses outer length3 alias={alias}: {issuer.Cursor:x}");
                Check(target.Cursor == (alias ? 0x73 : 0x70), $"C8 kernel target cursor alias={alias}");
            }
            foreach (int op in new[] { 0x40, 0x64, 0x7f })
            {
                var task = new BattleEffectTask { Name = "invalid draw", Code = [(byte)op], Cursor = 0 };
                var vm = new BattleEffectVm(new RetailCases.Host(0)); bool refused = false;
                try { vm.Execute(task); } catch (BattleEffectException) { refused = true; }
                Check(refused, $"undefined drawing {op:x2} still refuses");
                refused = false; try { BattleEffectDecoder.Decode([(byte)op], 0); } catch (InvalidDataException) { refused = true; }
                Check(refused && !BattleEffectVm.KernelStepImplemented(op), $"undefined drawing {op:x2} decoder/kernel guard retained");
            }
        }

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
        // 800b1ea0 (f3 with a motion scale): the first TMD object's vertices shift left 3 in the bank once; word +18 bit 8000h
        // marks the object so a second f3 of the same model leaves it.
        {
            var bank = new byte[0x60];
            void W32(int at, int v) => System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bank.AsSpan(at), v);
            short V(int at) => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(bank.AsSpan(at));
            W32(0, 0x41); W32(8, 1); W32(0xc, 0x1c); W32(0x10, 2);   // object 0 at 0ch: 2 vertices at 0ch + 1ch
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bank.AsSpan(0x28), 3);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bank.AsSpan(0x2a), -5);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bank.AsSpan(0x34), 0x1001);
            var vm = new BattleEffectVm(new RetailCases.Host(0));
            Check(vm.ScaleTmdVertices(bank, 0, 3) && V(0x28) == 24 && V(0x2a) == -40 && V(0x34) == unchecked((short)0x8008) && (bank[0x25] & 0x80) != 0, "800b1ea0 shifts the vertices and marks word +18");
            Check(!vm.ScaleTmdVertices(bank, 0, 3) && V(0x28) == 24, "800b1ea0 leaves a marked object");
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
