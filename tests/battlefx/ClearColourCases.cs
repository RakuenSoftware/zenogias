// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Battle;

namespace Xeno.Tests.BattleFx;

/// <summary>`clearcases`: the draw environments' clear colour through the arena tint and subs 12 / 14, as retail writes it:
/// f9 3a's new tint task saves the live colours (800a5eb4, the clear colours at 800a63a4..800a6430), every apply tints that
/// saved copy (800a6b78 copies 800c3ac4 to 800c3ac8, 800a6f08..800a6f2c tint the two clear colours from it), sub 12 writes
/// black (800b4a1c) and sub 14 the colour sub 12 saved (800b4a8c), and the tint's end writes the saved copy back (800a6f98
/// -> 800a64e4). A sub 12 during the tint is overwritten by the next apply with the tint of the arena's own colour, and at
/// the tint's end the arena's own colour returns although sub 12 is still in force.</summary>
internal static class ClearColourCases
{
    public static int Run()
    {
        var vm = new BattleEffectVm(new ShatterCases.Host(new()));
        int failed = 0, checks = 0;
        void Run(params byte[] code) { var t = new BattleEffectTask { Name = "clear", Code = code, Cursor = 0 }; vm.Execute(t); }
        void Check(bool ok, string what) { checks++; if (!ok) { failed++; Console.WriteLine($"FAIL {what}: clear {Describe(vm.Clear)}"); } }
        // f9 3a: record at +8 from the operands: offsets 0, 0, 0 (b0..b2), ticks 2 (b3), mode 1 (b4), goal 10h (b5).
        Run(0xf9, 0x3a, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 1, 0x10);
        var tint = vm.ArenaTint;
        Check(tint != null && tint.SavedClear == BattleClearColour.Arena, "f9 3a saves the arena's own colour");
        vm.Frame();
        Check(vm.Clear.Source == BattleClearColour.Arena && vm.Clear.Tint.A == 1, "the first apply tints the saved arena colour");
        Run(0xc3, 0x12);
        Check(vm.Clear == BattleClearColour.Black && vm.ArenaHidden, "sub 12 writes black");
        var savedBy12 = vm.SavedClear;
        Check(savedBy12.Source == BattleClearColour.Arena, "sub 12 saves the tinted colour");
        vm.Frame();
        Check(vm.Clear.Source == BattleClearColour.Arena, "the next apply tints the copy the tint saved, not the black sub 12 wrote");
        for (int n = 0; n < 200 && vm.ArenaTint != null; n++) vm.Frame();
        // The level reaches the goal 10h and stays; a goal of 0 ends the task.
        Check(vm.ArenaTint != null, "a tint with goal 10h stays");
        Run(0xf9, 0x3a, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 1, 0);
        Check(vm.ArenaTint?.SavedClear == BattleClearColour.Arena, "a second f9 3a keeps the task and its saved copy");
        for (int n = 0; n < 200 && vm.ArenaTint != null; n++) vm.Frame();
        Check(vm.ArenaTint == null && vm.Clear == BattleClearColour.Arena, "the tint's end writes the saved arena colour back while sub 12 is in force");
        Run(0xc3, 0x14);
        Check(vm.Clear == savedBy12 && !vm.ArenaHidden, "sub 14 writes back the colour sub 12 saved");
        Console.WriteLine($"BATTLEFX_CLEAR checks={checks} failed={failed}");
        return failed == 0 ? 0 : 1;
    }

    private static string Describe(BattleClearColour c) => c.Source is { } s ? $"tint(mode {c.Tint.A} kept {c.Tint.B}) of {Describe(s)}" : c.IsArena ? "arena" : $"({c.Red},{c.Green},{c.Blue})";
}
