// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace Xeno.Battle;

/// <summary>Sub-opcode handlers (800b3f04, table 80070850) of the ability effect banks: velocity words, drawing bits, object
/// angles, the combatant freeze, the arena backdrop, the fader hold, line drawings and the orbit tick.</summary>
public sealed partial class BattleEffectVm
{
    /// <summary>800c3664: the combatant sprite ticks (800bac50, 800bab0c) do nothing while it is set (subs 11 / 13).</summary>
    public bool CombatantsFrozen;
    /// <summary>800c372c: the camera's frame (800bba50) leaves the arena out while it is set (subs 12 / 14).</summary>
    public bool ArenaHidden;
    /// <summary>The draw environments' clear colour (r, g, b: 800c4a39.. and 800c8aa9.., <see cref="BattleClearColour"/>) as
    /// retail last wrote it: the arena's own as loaded (800b81a0); sub 12 (800b4a1c) saves the first to 800c3cac / 800c3cb0..
    /// and writes black to both, sub 14 (800b4a8c) writes the saved one back; the arena tint (<see cref="BattleArenaTint"/>)
    /// writes its tint of the colour it saved at its creation, and that saved colour when it ends.</summary>
    public BattleClearColour Clear = BattleClearColour.Arena, SavedClear = BattleClearColour.Arena;
    /// <summary>800d3638: the battle fader 800b39c0 ignores requests while it is set (subs 5a / 59).</summary>
    public bool FaderHeld;
    /// <summary>800c3621 (sub 37): at the action's end (800bf9ec, called from 800b8d04) the resident pictures are restored
    /// (directory 0x2c file 1 through 8002dde4's LoadImage list) and the flag clears.</summary>
    public bool ResidentPicturesDue;

    /// <summary>800b5cc0, the tick sub 20 gives a task (kernel +08): the program's countdown (80023210), then its place is the
    /// destination (+a0..+a4) plus RotMatrix(0, +10 &gt;&gt; 13, +14 &gt;&gt; 13) applied to (80022cac(+0c &gt;&gt; 13), 0, 0); at the program's
    /// end the end callback runs.</summary>
    private IEnumerable<bool> Orbit(BattleEffectTask task)
    {
        foreach (bool held in Countdowns(task, 1)) yield return held;
        var matrix = new Xeno.Battling.BattlingMatrix();
        Xeno.Battling.BattlingMath.RotMatrix(0, (short)(task.S32(0x10) >> 13), (short)(task.S32(0x14) >> 13), ref matrix);
        int radius = (short)MotionScale(task, task.S32(0xc) >> 13);
        int x = (int)(((long)matrix.M00 * radius) >> 12) + task.S16(0xa0), y = (int)(((long)matrix.M10 * radius) >> 12) + task.S16(0xa2), z = (int)(((long)matrix.M20 * radius) >> 12) + task.S16(0xa4);
        task.Set32(0, x << 16); task.Set32(4, y << 16); task.Set32(8, z << 16);
    }

    /// <summary>(s8 operand &lt;&lt; 4) * speed scale +82 &gt;&gt; 12, toward zero (800b46c0..800b47ec).</summary>
    private static int ScaledStep(BattleEffectTask task, int operand)
    {
        int product = (sbyte)operand << 4; product *= task.S16(0x82);
        return (product < 0 ? product + 0xfff : product) >> 12;
    }

    /// <summary>800c3560: the arena tint task, or null.</summary>
    public BattleArenaTint? ArenaTint;
    /// <summary>The tint ended (800b3c2c -> 800a6f98: the arena lighting returns to the arena's own).</summary>
    public int ArenaTintsEnded;

    /// <summary>The arena tint's tick (800b3b94) and draw (800b3c74), once per battle frame.</summary>
    private void TickArenaTint()
    {
        if (ArenaTint is not { } tint) return;
        if (!tint.Tick()) { EndArenaTint(tint); return; }
        // 800b3c74 hands a changed level to slot 0 (800a6444 marks 800d3611); the arena's draw then applies the slots
        // (800a4710 -> 800a6ae8: the saved copy 800c3ac4 copied to 800c3ac8 and tinted into the live colours, the clear
        // colours among them, 800a6f08..800a6f2c).
        if (tint.Draw()) Clear = new BattleClearColour(0, 0, 0, Source: tint.SavedClear, Tint: tint.Slot);
    }

    /// <summary>800b3c2c: 800c3560 = 0 and 800a6f98 tears the arena lighting down; 800a64e4 writes the saved copy (800c3ac4)
    /// back to the live colours, so the clear colour is again the one the tint saved.</summary>
    private void EndArenaTint(BattleArenaTint tint)
    {
        ArenaTint = null; ArenaTintsEnded++; Clear = tint.SavedClear;
    }

    /// <summary>800d36bc: signals a Gear program raised (800bf998, from the Gear interpreter at 800ade50) that sub 50
    /// consumes; sub 46 clears it.</summary>
    public int GearSignals;
    /// <summary>800c3b74 (subs 57 / 58 through 800aa788; read by the Gear draw at 800a9e5c): 1 from the battle's start
    /// (800a8b0c at 800a8b58).</summary>
    public bool Flag800c3b74 = true;

    /// <summary>800c35d4: set by a cast (the music faded to 60h), cleared by sub 6a.</summary>
    public bool MusicDucked;
    /// <summary>800c492a: set by sub 6a (read by the battle loop at 8007641c).</summary>
    public bool Flag800c492a;
    /// <summary>800c3568: the task subs 44 / 45 name (set / cleared; [80010000] is the executable's first code word, never -1).</summary>
    public BattleEffectTask? Task800c3568;
    /// <summary>8003a89c(800c3e54, volume, ticks): the battle music fade.</summary>
    public Action<int, int>? MusicFade;

    private static void RegisterAbilitySubs()
    {
        // Sub 6a (800b3f58): 800c492a = 1, 800c35d4 = 0 and the battle music fades to 0 over 78h ticks (8003a89c).
        RegisterSub(static (vm, task, at, o) => { vm.Flag800c492a = true; vm.MusicDucked = false; vm.MusicFade?.Invoke(0, 0x78); }, 0x6a);
        // Subs 44 / 45 (800b44b8 / 800b44d4): 800c3568 = the task / 0.
        RegisterSub(static (vm, task, at, o) => vm.Task800c3568 = task, 0x44);
        RegisterSub(static (vm, task, at, o) => vm.Task800c3568 = null, 0x45);
        // Subs 46h / 47h / 51h (800b4478 -> 800b61f8, 800b44a4 -> 800b62c8, 800b4490 -> 800b626c): the ability Gear in the
        // Gear interpreter's slot 0bh; 47h names the actor (800c3e1c's slot bits) and the target mask 800d3634.
        RegisterSub(static (vm, task, at, o) => vm.Host.AbilityGear(0x46, o[0], -1, 0), 0x46);
        RegisterSub(static (vm, task, at, o) => vm.Host.AbilityGear(0x47, o[0], (vm.Actor ?? throw new BattleEffectException($"Battle effect sub 47 at 0x{at:x} (task {task.Name}): no actor (800c3e1c).")).Slot, vm.TargetMask), 0x47);
        RegisterSub(static (vm, task, at, o) => vm.Host.AbilityGear(0x51, 0, -1, 0), 0x51);
        // d0 (default handler -> kernel 80020d68): local a += local b (8001fba4 for each selector), bytes.
        Register(static (vm, task, at, o) =>
        {
            var a = Local(task, o[0]); var b = Local(task, o[1]);
            WriteLocal(task, a, ReadLocal(task, a) + ReadLocal(task, b)); return Exit.Advance;
        }, 0xd0, 0xd3, 0xdd, 0xde);   // d3 / dd / de: the same kernel entry 80020d68
        // Local arithmetic (kernel 80020bb0..80020d64; a local is a byte named by a selector through 8001fba4): d1 a *= b,
        // d2 / d5 a /= b (divu; MIPS leaves lo all ones for a zero divisor), d7 a *= s8 n, d8 a /= s8 n (div), d9 a &lt;&lt;= n,
        // da (s8) a &gt;&gt;= n, dc the u16 at a (two bytes) &gt;&gt;= n (db is its pair, above); shift counts use their low five bits.
        static int Divide(int a, int b, bool signed) => b == 0 ? (signed && a < 0 ? 1 : -1) : a / b;
        static Exit Pair(BattleEffectTask task, Operands o, Func<int, int, int> op)
        {
            var a = Local(task, o[0]); var b = Local(task, o[1]);
            WriteLocal(task, a, op(ReadLocal(task, a), ReadLocal(task, b))); return Exit.Advance;
        }
        static Exit Immediate(BattleEffectTask task, Operands o, Func<int, int, int> op)
        {
            var a = Local(task, o[0]); WriteLocal(task, a, op(ReadLocal(task, a), (sbyte)o[1])); return Exit.Advance;
        }
        static Exit Word(BattleEffectTask task, Operands o, Func<int, int, int> op)
        {
            var a = Local(task, o[0]); var high = (a.Local, a.Address + 1);
            int value = op(ReadLocal(task, a) | ReadLocal(task, high) << 8, (sbyte)o[1] & 31);
            WriteLocal(task, a, value); WriteLocal(task, high, value >> 8); return Exit.Advance;
        }
        Register(static (vm, task, at, o) => Pair(task, o, static (a, b) => a * b), 0xd1);
        Register(static (vm, task, at, o) => Pair(task, o, static (a, b) => Divide(a, b, false)), 0xd2, 0xd5);
        Register(static (vm, task, at, o) => Immediate(task, o, static (a, n) => a * n), 0xd7);
        Register(static (vm, task, at, o) => Immediate(task, o, static (a, n) => Divide(a, n, true)), 0xd8);
        Register(static (vm, task, at, o) => Immediate(task, o, static (a, n) => a << (n & 31)), 0xd9);
        Register(static (vm, task, at, o) => { var a = Local(task, o[0]); WriteLocal(task, a, (sbyte)ReadLocal(task, a) >> ((sbyte)o[1] & 31)); return Exit.Advance; }, 0xda);
        Register(static (vm, task, at, o) => Word(task, o, static (a, n) => a >> n), 0xdc);
        // 95 (800c18c0): a tick's wait (+9e = 1), then on unless a file read is still running (800286cc); the battle's
        // files are read whole before they are used, so none is.
        Register(static (vm, task, at, o) => { task.Wait = 1; return Exit.Advance; }, 0x95);
        // Sub 50 (800b443c): a tick's wait (+9e + 1); with a signal pending (800d36bc) one is taken and the program goes
        // on, otherwise the instruction runs again (cursor - 2).
        RegisterSub(static (vm, task, at, o) =>
        {
            task.Wait = task.Wait + 1;
            if ((short)vm.GearSignals != 0) vm.GearSignals = (short)(vm.GearSignals - 1); else vm._repeat = true;
        }, 0x50);
        // Subs 57 / 58 (800b4198 / 800b41a8): 800aa788(1 / 0) stores the bit at 800c3b74.
        RegisterSub(static (vm, task, at, o) => vm.Flag800c3b74 = true, 0x57);
        RegisterSub(static (vm, task, at, o) => vm.Flag800c3b74 = false, 0x58);
        // Sub 3e (800b44fc -> 800bf8cc): the task's target (+74) becomes the one after it in the target list 800d363c
        // (after the last, or when it is not in the list, the first).
        RegisterSub(static (vm, task, at, o) =>
        {
            var targets = vm.Targets; if (targets.Count == 0) return;
            int index = targets.IndexOf(task.Target!);
            task.Target = index >= 0 && index + 1 < targets.Count ? targets[index + 1] : targets[0];
        }, 0x3e);
        // Sub 26 (800b46ac -> 800b64d4): the drawing record of slot b1 (sprite table 800ccb3c) starts animation b0 (800245d8).
        RegisterSub(static (vm, task, at, o) =>
        {
            var sprite = vm.Host.SlotSprite(o[1]) ?? throw new BattleEffectException($"Battle effect sub 26 on {task.Name}: slot {o[1]} has no drawing record (800ccb3c).");
            vm.StartAnimation(sprite, o[0]);
        }, 0x26);
        // Sub 1e (800b4d7c -> 800b61b0): frame counter +34 = 1, the drawing routine becomes 800b6004 (a flat line, code 40h at
        // +2b, from the task to its parent +70).
        RegisterSub(static (vm, task, at, o) => { task.Set16(0x34, 1); task.DrawRoutine = 0x800b6004; task.Set8(0x2b, 0x40); vm.Host.Drew(task); }, 0x1e);
        // Sub 0d (800b4b9c -> 800b6e84): the velocity +0c..+14 turns about z by s8 &lt;&lt; 4: RotMatrix((0, 0, a)) (80021b04,
        // 8003f738) applied by ApplyMatrixLV (8004947c).
        RegisterSub(static (vm, task, at, o) =>
        {
            var matrix = new Xeno.Battling.BattlingMatrix(); Xeno.Battling.BattlingMath.RotMatrix(0, 0, (sbyte)o[0] << 4, ref matrix);
            var velocity = new Xeno.Battling.BattlingVector { X = task.S32(0xc), Y = task.S32(0x10), Z = task.S32(0x14) };
            Xeno.Battling.BattlingMath.Apply(matrix, velocity, out var turned);
            task.Set32(0xc, turned.X); task.Set32(0x10, turned.Y); task.Set32(0x14, turned.Z);
        }, 0x0d);
        // f9 3a (800b451c -> 800b639c): the six bytes at operand + s16 -> 800b3cd4(goal u8 b5, ticks u8 b3, b4, s8 b0, s8 b1,
        // s8 b2): the arena tint task (created once, its lighting slots cleared, 800a5eb4) moves its level from the current
        // one to the goal over 2 * ticks steps, and steps at once (800b3b94).
        RegisterSub(static (vm, task, at, o) =>
        {
            int record = o.At + o.S16(0); var d = o.Data;
            var tint = vm.ArenaTint;
            // 800b3d74 -> 800a5eb4..800a6430: the new task saves the live colours, the two clear colours last (800c3ac4).
            if (tint == null) { vm.ArenaTint = tint = new BattleArenaTint { SavedClear = vm.Clear }; }
            else tint.Start = tint.Level;
            tint.Goal = d[record + 5]; tint.Total = tint.Remaining = d[record + 3] << 1;
            tint.Word4e = (sbyte)d[record + 2]; tint.Word48 = d[record + 4]; tint.Word4a = (sbyte)d[record]; tint.Word4c = (sbyte)d[record + 1];
            if (!tint.Tick()) vm.EndArenaTint(tint);
        }, 0x3a);
        // Velocity words from s8 * speed scale: sub 28 (800b46c0) x = v << 8, 29 x += v << 8; 2a y = v << 12, 2b y += v << 8;
        // 21 z = v << 12, 22 z += v << 8.
        RegisterSub(static (vm, task, at, o) => task.Set32(0xc, ScaledStep(task, o[0]) << 8), 0x28);
        RegisterSub(static (vm, task, at, o) => task.Set32(0xc, task.S32(0xc) + (ScaledStep(task, o[0]) << 8)), 0x29);
        RegisterSub(static (vm, task, at, o) => task.Set32(0x10, ScaledStep(task, o[0]) << 12), 0x2a);
        RegisterSub(static (vm, task, at, o) => task.Set32(0x10, task.S32(0x10) + (ScaledStep(task, o[0]) << 8)), 0x2b);
        RegisterSub(static (vm, task, at, o) => task.Set32(0x14, ScaledStep(task, o[0]) << 12), 0x21);
        RegisterSub(static (vm, task, at, o) => task.Set32(0x14, task.S32(0x14) + (ScaledStep(task, o[0]) << 8)), 0x22);
        // Subs 49 / 4a / 4b (800b4bd8 / 4c04 / 4c30): with a drawing object (+20), its x / y / z angle += s8; +3c bit 28.
        for (int axis = 0; axis < 3; axis++)
        {
            int at2 = axis * 2;
            RegisterSub((vm, task, at, o) => { task.SetObject16(at2, task.ObjectS16(at2) + (sbyte)o[0]); task.Set32(0x3c, task.U32(0x3c) | 0x10000000u); vm.Host.Drew(task); }, 0x49 + axis);
        }
        // Drawing bits of +3c: 16 (800b49f4) sets bit 25, 35 (800b483c) bit 27, 36 clears it, 3b (800b4828) sets bit 29,
        // 3c clears it, 3f (800b481c) sets bit 26, 43 (800b44f0) sets bit 31; 4c (800b4328): +40 bit 1.
        static void Bits(int sub, uint set, uint clear) => RegisterSub((vm, task, at, o) => { task.Set32(0x3c, (task.U32(0x3c) | set) & ~clear); vm.Host.Drew(task); }, sub);
        Bits(0x16, 0x02000000u, 0); Bits(0x35, 0x08000000u, 0); Bits(0x36, 0, 0x08000000u); Bits(0x3b, 0x20000000u, 0); Bits(0x3c, 0, 0x20000000u);
        Bits(0x3f, 0x04000000u, 0); Bits(0x43, 0x80000000u, 0);
        RegisterSub(static (vm, task, at, o) => task.Set32(0x40, task.U32(0x40) | 2u), 0x4c);
        // Sub 10 (800b4adc): the place = the drawn target 800d335c (whole units).
        RegisterSub(static (vm, task, at, o) =>
        {
            var camera = vm.Camera ?? throw new BattleEffectException($"Battle effect sub 10 on {task.Name} reads the drawn camera target, and the interpreter has no camera.");
            task.Set32(0, camera.Target.X << 16); task.Set32(4, camera.Target.Y << 16); task.Set32(8, camera.Target.Z << 16);
        }, 0x10);
        // Subs 11 / 13 (800b4a0c / 800b4a80): 800c3664 = 1 / 0 (the combatants' sprite ticks stop / run).
        RegisterSub(static (vm, task, at, o) => vm.CombatantsFrozen = true, 0x11);
        RegisterSub(static (vm, task, at, o) => vm.CombatantsFrozen = false, 0x13);
        // Sub 12 (800b4a1c): the backdrop is saved and becomes black (isbg 1, colour 0) and 800c372c = 1 (no arena);
        // sub 14 (800b4a8c): 800c372c = 0 and the saved backdrop returns.
        RegisterSub(static (vm, task, at, o) => { vm.SavedClear = vm.Clear; vm.Clear = BattleClearColour.Black; vm.ArenaHidden = true; }, 0x12);
        RegisterSub(static (vm, task, at, o) => { vm.ArenaHidden = false; vm.Clear = vm.SavedClear; }, 0x14);
        // Subs 59 / 5a (800b417c / 800b4188): 800d3638 = 0 / 1.
        RegisterSub(static (vm, task, at, o) => vm.FaderHeld = false, 0x59);
        RegisterSub(static (vm, task, at, o) => vm.FaderHeld = true, 0x5a);
        // Sub 37 (800b4558): 800c3621 = 1.
        RegisterSub(static (vm, task, at, o) => vm.ResidentPicturesDue = true, 0x37);
        // Sub 33 (800b45b8): with a primary set (+48), 800245d8 starts animation u8.
        RegisterSub(static (vm, task, at, o) => { if (task.Primary != null) vm.StartAnimation(task, o[0]); }, 0x33);
        // Sub 4d (800b42dc): the task's sound set (+50) stops its sound u8 (8003a14c).
        RegisterSub(static (vm, task, at, o) => { if (task.SoundSet != null) vm.Host.StopSound(task, task.SoundSet, o[0]); }, 0x4d);
        // Sub 05 (800b5fbc): frame counter +34 = 1, the drawing routine (kernel +1c +08) becomes 800b5df4 (a flat line,
        // LINE_F2 code 40h at +2b, from the place to the place minus the velocity &gt;&gt; (+36 + 8), colour +28..+2a, with
        // the semi-transparency of +3c bits 5..7).
        RegisterSub(static (vm, task, at, o) => { task.Set16(0x34, 1); task.DrawRoutine = 0x800b5df4; task.Set8(0x2b, 0x40); vm.Host.Drew(task); }, 0x05);
        // Sub 20 (800b5dc4): frame counter +34 = 1 and the task's tick (kernel +08) becomes the orbit 800b5cc0.
        RegisterSub(static (vm, task, at, o) => { task.Set16(0x34, 1); task.Ticker = BattleEffectTicker.Orbit; vm.Host.Drew(task); }, 0x20);
        // Sub 61 (800b4070): y = (ground +84 - 1) &lt;&lt; 16; the destination is the target's (+74) x moved by s8 * scale +2c &gt;&gt; 12
        // (toward zero) away from its home side (at its home x: toward the far side unless the task is mirrored, +ac bit 2),
        // y 0, the target's z; then the velocity follows the heading (800ba768).
        RegisterSub(static (vm, task, at, o) =>
        {
            task.Set32(4, (task.S16(0x84) - 1) << 16);
            int product = (sbyte)o[0] * task.S16(0x2c); int step = (product < 0 ? product + 0xfff : product) >> 12;
            var target = task.Target ?? throw new BattleEffectException($"Battle effect sub 61 on {task.Name} has no target (+74).");
            int home = vm.Host.Home(target.Slot).X, x = target.S16(2);
            if (x == home) { if ((task.SpeedWord & 4) == 0) step = -step; }
            else if (x < home) step = -step;
            task.Set16(0xa0, x + step); task.Set16(0xa2, 0); task.Set16(0xa4, target.S16(0xa));
            vm.Velocity(task);
        }, 0x61);
    }
}
