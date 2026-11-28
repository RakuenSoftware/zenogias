// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Tests.BattleFx;

/// <summary>`animstart --cases=FILE`: 800245d8 cases (retail/retail_animation_start_cases.py) on BattleEffectVm.StartAnimation:
/// the record (pointer fields excluded), the set attached (+44), the cursor (+64) and header (+58) in that set.</summary>
internal static class AnimationStartCases
{
    private static readonly int[] Pointers = [0x20, 0x24, 0x44, 0x48, 0x4c, 0x50, 0x54, 0x58, 0x60, 0x64, 0x68, 0x6c, 0x70, 0x74, 0x7c, 0x88];

    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        var primary = new SpriteBank(Convert.FromHexString(document.RootElement.GetProperty("primary").GetString()!));
        var alternateBank = new SpriteBank(Convert.FromHexString(document.RootElement.GetProperty("alternate").GetString()!));
        // Native lookup is not count-bounded, but the decoder must never read outside its owned blob.
        void Reject(Action action)
        {
            try { action(); }
            catch (ArgumentOutOfRangeException) { return; }
            catch (System.IO.InvalidDataException) { return; }
            throw new Exception("Animation lookup accepted an out-of-bank read.");
        }
        Reject(() => primary.AnimationHeader(-1));
        Reject(() => primary.AnimationHeader(int.MaxValue));
        Reject(() => primary.AnimationHeader((primary.Data.Length - primary.AnimationTable - 2) / 2 + 1));
        var invalidHeaderData = (byte[])primary.Data.Clone();
        invalidHeaderData[primary.AnimationTable + 2] = 0xff;
        invalidHeaderData[primary.AnimationTable + 3] = 0xff;
        Reject(() => new SpriteBank(invalidHeaderData).AnimationHeader(0));
        int cases = 0, failed = 0, negative = 0;
        foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases++;
            bool hasAlternate = item.GetProperty("alternate").GetBoolean(); int animation = item.GetProperty("animation").GetInt32();
            if (animation < 0) negative++;
            var task = new BattleEffectTask { Name = "case", Primary = primary, Alternate = hasAlternate ? alternateBank : null };
            Convert.FromHexString(item.GetProperty("record").GetString()!).CopyTo(task.Record, 0);
            task.Attached = item.GetProperty("attached").GetString() == "alternate" ? alternateBank : primary;
            if (item.TryGetProperty("aliases", out var aliases)) task.AliasTable = aliases.GetInt32();
            task.Animations = n => n >= 0 ? (primary.Data, primary.AnimationHeader(n)) : (alternateBank.Data, alternateBank.AnimationHeader(~n));
            var vm = new BattleEffectVm(new RetailCases.Host(0)) { OverlayStep = false, FrameSkip = 1 };
            string problem = "";
            try { vm.StartAnimation(task, animation); }
            catch (BattleEffectException error) { problem = error.Message; }
            if (problem == "" && item.TryGetProperty("replacement", out var replacement) && replacement.ValueKind == JsonValueKind.Number)
                vm.StartAnimation(task, replacement.GetInt32());
            if (problem == "" && item.TryGetProperty("ticks", out var ticks))
            {
                foreach (var tick in ticks.EnumerateArray())
                {
                    if (tick.GetProperty("error").ValueKind == JsonValueKind.String) throw new Exception("Native animation tick failed: " + tick.GetProperty("error"));
                    vm.Tick(task);
                    var record = (byte[])task.Record.Clone();
                    foreach (int pointer in Pointers) Array.Clear(record, pointer, 4);
                    if (!record.SequenceEqual(Convert.FromHexString(tick.GetProperty("after").GetString()!)) || task.Cursor != tick.GetProperty("cursor").GetInt32())
                    { problem = "native first-eight sprite ticks differ"; break; }
                }
            }
            if (problem == "")
            {
                foreach (int pointer in Pointers) for (int b = 0; b < 4; b++) task.Record[pointer + b] = 0;
                var expected = Convert.FromHexString(item.GetProperty("after").GetString()!);
                var differences = Enumerable.Range(0, BattleEffectTask.RecordSize).Where(i => expected[i] != task.Record[i]).Select(i => $"+{i:x2} {task.Record[i]:x2}!={expected[i]:x2}").ToList();
                string now = ReferenceEquals(task.Attached ?? primary, alternateBank) ? "alternate" : "primary";
                if (now != item.GetProperty("now").GetString()) differences.Add($"+44 {now}");
                if (task.Cursor != item.GetProperty("cursor").GetInt32()) differences.Add($"cursor {task.Cursor:x}!={item.GetProperty("cursor").GetInt32():x}");
                if (task.Header != item.GetProperty("header").GetInt32()) differences.Add($"header {task.Header:x}!={item.GetProperty("header").GetInt32():x}");
                problem = string.Join(' ', differences.Take(8));
            }
            if (problem != "" && failed++ < 5) Console.WriteLine($"ANIMSTART animation {animation} attached {item.GetProperty("attached")} alternate {hasAlternate}: {problem}");
        }
        Console.WriteLine($"BATTLEFX_ANIMSTART cases={cases} negative={negative} failed={failed}");
        return failed == 0 ? 0 : 1;
    }
}
