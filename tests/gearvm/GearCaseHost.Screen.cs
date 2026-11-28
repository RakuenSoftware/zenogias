// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;

namespace Xeno.Tests.GearVm;

/// <summary>1a 1b 1c and 25 against retail (retail_setups_screen.py): the stubbed routines' arguments (case key "calls")
/// against the host calls and screen slots of the C# handler; the attached Gear (OTHER) as retail recorded it.</summary>
internal sealed partial class GearCaseHost
{
    private const uint Slots = 0x80187000;
    private readonly List<int[]> _moves = new();
    private bool[]? _activeBefore;

    public bool HasScreenSlots => true;
    public void MoveImage(int x, int y, int width, int height, int toX, int toY) => _moves.Add([x, y, width, height, toX, toY]);

    partial void PrepareScreen(GearController controller, Xeno.Battle.GearVm vm)
    {
        if (Block("memory", Slots, 0x30, out _) == null) return;
        int count = controller.U8(0x10e);
        controller.ScreenSlots = new GearScreenSlot[count];
        _activeBefore = new bool[count];
        for (int i = 0; i < count; i++) { _activeBefore[i] = Read((uint)(Slots + i * 0x30 + 0x1a), 2) != 0; controller.ScreenSlots[i] = new GearScreenSlot { Active = _activeBefore[i] }; }
    }

    partial void CompareScreen(GearController controller, Xeno.Battle.GearVm vm, List<string> differences)
    {
        if (Item.TryGetProperty("recorded", out var recorded) && _other != null && recorded.TryGetProperty($"{Other:x8}", out var otherAfter))
        {
            var expected = Convert.FromHexString(otherAfter.GetString()!);
            int[] pointers = [0x4, 0x8, 0xc, 0x10, 0x18, 0x4c, 0x50, 0x54, 0xa0, 0xb4];
            for (int i = 0; i < GearController.RecordSize; i++)
                if (!pointers.Any(p => i >= p && i < p + 4) && expected[i] != _other.Record[i]) differences.Add($"other +{i:x2} {_other.Record[i]:x2}!={expected[i]:x2}");
        }
        if (!Item.TryGetProperty("calls", out var calls) || _activeBefore == null) return;
        var log = calls.EnumerateArray().Select(c => c.EnumerateArray().ToArray()).ToList();
        uint U(JsonElement e) => e.GetUInt32();
        var retailMoves = log.Where(c => c[0].GetString() == "move").Select(c => new[] { (int)(short)c[5].GetInt32(), (int)(short)c[6].GetInt32(), (int)(short)c[7].GetInt32(), (int)(short)c[8].GetInt32(), (int)(short)U(c[2]), (int)(short)U(c[3]) }).ToList();
        if (retailMoves.Count != _moves.Count || retailMoves.Zip(_moves).Any(p => !p.First.SequenceEqual(p.Second)))
            differences.Add($"moves [{string.Join(";", _moves.Select(m => string.Join(",", m)))}] != retail [{string.Join(";", retailMoves.Select(m => string.Join(",", m)))}]");
        var slots = controller.ScreenSlots;
        var started = new HashSet<int>(); var released = new HashSet<int>();
        foreach (var c in log)
        {
            string name = c[0].GetString()!;
            if (name == "release") { released.Add((int)((U(c[1]) - Slots) / 0x30)); continue; }
            if (name != "start") continue;
            int index = (int)((U(c[1]) - Slots) / 0x30); started.Add(index);
            if (index >= slots.Length) { differences.Add($"retail starts slot {index} past {slots.Length}"); continue; }
            var slot = slots[index];
            if (_activeBefore[index]) { differences.Add($"slot {index} was active (800a3640 leaves it)"); continue; }
            int source = U(c[2]) == 0 ? -1 : (int)((U(c[2]) - Slots) / 0x30);
            int curve = U(c[19]) switch { 0x800a3514u => 1, 0x800a3578u => 2, 0x800a35c8u => 3, _ => 0 };
            int mine = slot.Curve is 1 or 2 or 3 ? slot.Curve : 0;
            var arguments = Enumerable.Range(6, 13).Select(k => (int)U(c[k])).ToArray();
            if (!slot.Active || slot.Source != source || slot.Mode != (int)U(c[3]) || slot.Flags != (int)U(c[4]) || slot.Coloured != (U(c[5]) != 0) || mine != curve || !slot.Arguments.SequenceEqual(arguments))
                differences.Add($"slot {index}: active {slot.Active} source {slot.Source}/{source} mode {slot.Mode:x}/{U(c[3]):x} flags {slot.Flags:x}/{U(c[4]):x} coloured {slot.Coloured}/{U(c[5]):x} curve {mine}/{curve} args [{string.Join(",", slot.Arguments)}] != [{string.Join(",", arguments)}]");
        }
        for (int i = 0; i < slots.Length; i++)
        {
            bool expected = released.Contains(i) ? false : started.Contains(i) || _activeBefore[i];
            if (slots[i].Active != expected) differences.Add($"slot {i} active {slots[i].Active} != {expected}");
        }
    }
}
