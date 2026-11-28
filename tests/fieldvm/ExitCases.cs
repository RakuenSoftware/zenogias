// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// The field main loop's exits (retail_field_exit_cases.py): 'loop' cases run <see cref="FieldControl.MainLoopExit"/> on the
/// words retail's 80078558..800786ec read (reason and 8004f310); 'leave' cases run <see cref="SaveRecordResume.StoreLeaving"/>
/// for 8007954c(2) (+0x2320 / +0x2322) and check that retail goes to game mode 4, the Battling program, which is where
/// the disc path's reason 2 goes (TitleLoop.LeaveForBattling). 8004f30c, the count by which retail's field init knows it
/// resumes, is the kept DiscFieldView on the disc path and is not compared.
/// </summary>
internal static class ExitCases
{
    public static int Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        int match = 0, differ = 0;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            string? difference = Case(item);
            if (difference is null) match++;
            else { differ++; if (differ <= 10) Console.WriteLine($"MISMATCH {item.GetProperty("kind").GetString()}: {difference}"); }
        }
        Console.WriteLine($"retail field exit cases: {match} match, {differ} differ");
        return differ == 0 ? 0 : 1;
    }

    private static string? Case(JsonElement item)
    {
        var after = item.GetProperty("after");
        if (item.GetProperty("kind").GetString() == "gear")
        {
            // 80078810..80078938: the L2 + R2 block (FieldMenus.GearButton) before the menu step.
            var control = new FieldControl { ModuleExit = item.GetProperty("module").GetInt32(), Running = item.GetProperty("running").GetInt32(), Ready = item.GetProperty("ready").GetInt32(), Exit = item.GetProperty("exit").GetInt32() };
            var menus = new FieldMenus { Request = item.GetProperty("request").GetInt32(), Override = item.GetProperty("override").GetInt32(), GearButtonLatched = item.GetProperty("latch").GetInt32() != 0 };
            int bodyByte = 0x5a;   // 80059179, the campaign's XenoWorld.GearBodyByte
            bool toggled = menus.GearButton(ref bodyByte, control, item.GetProperty("busy").GetInt32() != 0, item.GetProperty("held").GetInt32(), item.GetProperty("tick").GetInt32() == 1, item.GetProperty("gear_graphics").GetInt32() != 0,
                item.GetProperty("flags0").GetUInt32(), (int)item.GetProperty("material").GetUInt32());
            if (toggled != after.GetProperty("toggled").GetBoolean()) return $"800ace90 retail {after.GetProperty("toggled").GetBoolean()}, runtime {toggled}";
            if (after.GetProperty("skipped").GetBoolean()) return toggled ? "the gates skip the block in retail" : null;
            if (menus.GearButtonLatched != (after.GetProperty("latch").GetInt64() != 0)) return $"latch retail {after.GetProperty("latch")}, runtime {menus.GearButtonLatched}";
            if (bodyByte != after.GetProperty("variant").GetInt32()) return $"80059179 retail {after.GetProperty("variant")}, runtime {bodyByte}";
            return null;
        }
        var calls = after.GetProperty("calls").EnumerateArray().Select(call => $"{call[0].GetString()}({call[1].GetInt64()})").ToArray();
        if (item.GetProperty("kind").GetString() == "loop")
        {
            var control = new FieldControl
            {
                Ready = item.GetProperty("ready").GetInt32(), BattlingExit = item.GetProperty("battling").GetInt32(), ModuleExit = item.GetProperty("module").GetInt32(),
                BattlingEntries = item.GetProperty("entries").GetInt32(),
            };
            int reason = control.MainLoopExit(item.GetProperty("draw_buffer").GetInt32(), item.GetProperty("busy").GetInt32() != 0);
            if (reason != after.GetProperty("reason").GetInt32()) return $"reason retail {after.GetProperty("reason").GetInt32()}, runtime {reason}";
            if (control.BattlingEntries != after.GetProperty("entries").GetInt32()) return $"8004f310 retail {after.GetProperty("entries").GetInt32()}, runtime {control.BattlingEntries}";
            // 800a3f4c keeps the field exactly when it leaves for the Battling program (the disc path keeps its DiscFieldView).
            if (calls.Any(call => call.StartsWith("keep(", StringComparison.Ordinal)) != (reason == 2)) return $"800a3f4c retail [{string.Join(' ', calls)}] at reason {reason}";
            return null;
        }
        var resume = new SaveRecordResume { Entry = 0x5a5a, Music = 0x5a5a };
        resume.StoreLeaving(item.GetProperty("variable2").GetInt32(), item.GetProperty("music").GetInt32());
        var words = after.GetProperty("resume");
        if (words[0].GetInt32() != resume.Entry || words[1].GetInt32() != resume.Music) return $"+0x2320 / +0x2322 retail {words[0]} {words[1]}, runtime {resume.Entry} {resume.Music}";
        if (!calls.SequenceEqual(["mode(4)"])) return $"8007954c(2) retail calls [{string.Join(' ', calls)}]: the disc path goes to game mode 4 (the Battling program)";
        return null;
    }
}
