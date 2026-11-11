using System;
using System.Collections.Generic;

namespace Xeno.Battle;

/// <summary>Sub-opcode handlers (800b3f04 table 80070850) for the action's aim, camera and pins, and handler c2.</summary>
public sealed partial class BattleEffectVm
{
    /// <summary>A pin (800b5c18, tick 800b5b3c): each frame the owner's target (+74) moves so its subgroup
    /// <see cref="TargetGroup"/> lies on the owner's subgroup <see cref="OwnerGroup"/> (x and y); it ends when the owner's
    /// animation (+af) is no longer the one it was pinned in or its program's end state (+a8 bits 28..29) is 0 or 1.</summary>
    private sealed class Pin(BattleEffectTask owner, BattleEffectTask target, int ownerGroup, int targetGroup, int animation)
    {
        public readonly BattleEffectTask Owner = owner, Target = target;
        public readonly int OwnerGroup = ownerGroup, TargetGroup = targetGroup, Animation = animation;
    }
    private readonly List<Pin> _pins = new();

    private static void RegisterAimAndPins()
    {
        // sub 1c 800b4888 -> 800b6808: the velocity aims at the destination +a0..+a4 in three dimensions: heading +32 =
        // -ratan2(dz, dx), pitch ratan2(dy, planar distance) (Square0 8004a414, SquareRoot0 80048c4c); the forward speed
        // ((+18 << 9) >> 16) along x is turned by RotMatrix(0, heading, pitch) (8003f738) and applied (80049cec, >> 12);
        // the velocity +0c/+10/+14 is that << 7.
        RegisterSub(static (vm, task, at, o) =>
        {
            var arctangent = vm.Arctangent ?? throw new BattleEffectException("The battle effect interpreter needs the kernel arctangent (8004b32c).");
            int dx = task.S16(0xa0) - task.S16(2), dy = task.S16(0xa2) - task.S16(6), dz = task.S16(0xa4) - task.S16(0xa);
            int planar = Xeno.Battling.BattlingMath.SquareRoot0(unchecked((short)dx * (short)dx + (short)dz * (short)dz));
            short heading = (short)-arctangent.Atan2(dz, dx), pitch = (short)arctangent.Atan2(dy, planar);
            task.Set16(0x32, heading);
            short speed = (short)((task.S32(0x18) << 9) >> 16);
            var matrix = new Xeno.Battling.BattlingMatrix(); Xeno.Battling.BattlingMath.RotMatrix(0, heading, pitch, ref matrix);
            task.Set32(0xc, (int)(((long)matrix.M00 * speed) >> 12) << 7);
            task.Set32(0x10, (int)(((long)matrix.M10 * speed) >> 12) << 7);
            task.Set32(0x14, (int)(((long)matrix.M20 * speed) >> 12) << 7);
        }, 0x1c);
        // sub 41 800b4e50: the camera frames the task's target and the actor (800bc404 with 1 << each slot).
        RegisterSub(static (vm, task, at, o) =>
        {
            var target = task.Target ?? throw new BattleEffectException($"Battle effect sub 41 at 0x{at:x} (task {task.Name}) has no target (+74).");
            var actor = vm.Actor ?? throw new BattleEffectException($"Battle effect sub 41 at 0x{at:x} (task {task.Name}): no actor (800c3e1c).");
            vm.Host.FrameCamera((1 << target.Slot) | (1 << actor.Slot));
        }, 0x41);
        // sub 03 800b4d38 -> 800b5c18: a pin of the task's target: the operand's low nibble names the task's subgroup,
        // the high nibble the target's; it runs once at once (800b5b3c).
        RegisterSub(static (vm, task, at, o) =>
        {
            var target = task.Target ?? throw new BattleEffectException($"Battle effect sub 03 at 0x{at:x} (task {task.Name}) has no target (+74).");
            var pin = new Pin(task, target, o[0] & 0xf, o[0] >> 4, task.Animation);
            vm._pins.Add(pin);
            if (!vm.TickPin(pin)) vm._pins.Remove(pin);
        }, 0x03);
        // sub 04 800b4d4c: every pin ends (8001d164 with tick 800b5b3c).
        RegisterSub(static (vm, task, at, o) => vm._pins.Clear(), 0x04);
        // sub 02 800b4d04: the task's trail (its child with tick 800b5588, made by 800b572c) ends (8001d0a4, its +0c);
        // trails are drawn by 800b572c's tasks, which this interpreter does not make, so the task has none.
        RegisterSub(static (vm, task, at, o) => { }, 0x02);

        // c2 800c1674: y = ground (+84) - 1; destination = the target's x + s8 * +2c / 4096 (on the far side unless the task
        // faces mirrored, +ac bit 2), y 0, the target's z; then the jump aim 800ba768.
        Register(static (vm, task, at, o) =>
        {
            var target = task.Target ?? throw new BattleEffectException($"Battle effect c2 at 0x{at:x} (task {task.Name}) has no target (+74).");
            task.Set32(4, (task.S16(0x84) - 1) << 16);
            int offset = (sbyte)o[0] * task.S16(0x2c); if (offset < 0) offset += 0xfff; offset >>= 12;
            if ((task.SpeedWord & 4) == 0) offset = -offset;
            SetDestination(task, target.S16(2) + offset, 0, target.S16(0xa));
            vm.AimJump(task); return Exit.Advance;
        }, 0xc2);
    }

    /// <summary>800b5b3c for one pin; false when it ended.</summary>
    private bool TickPin(Pin pin)
    {
        if (pin.Owner.Released || pin.Target.Released) return false;
        var (ax, ay) = PinPoint(pin.Owner, pin.OwnerGroup);
        var (bx, by) = PinPoint(pin.Target, pin.TargetGroup);
        pin.Target.Set32(0, pin.Target.S32(0) + ((short)(ax - bx) << 16));
        pin.Target.Set32(4, pin.Target.S32(4) + ((short)(ay - by) << 16));
        if (pin.Owner.Animation != pin.Animation) return false;
        int state = (int)((pin.Owner.VmWord >> 28) & 3);
        return state is 2 or 3;
    }

    /// <summary>800b5ac4 / 800b59bc: a sprite's place plus its subgroup's x / y (x negated when mirrored, +ac bit 2; scaled
    /// by +2c).</summary>
    private static (int X, int Y) PinPoint(BattleEffectTask sprite, int group)
    {
        if ((sprite.U32(0x3c) & 3) != 1) throw new BattleEffectException($"Battle effect pin: {sprite.Name} draws no sprite, so 800b59bc leaves its subgroup point unset.");
        var groups = sprite.FrameSet?.Subgroups(sprite.Frame) ?? new (int, int, int)[8];
        int x = groups[group & 7].X, y = groups[group & 7].Y;
        if ((sprite.SpeedWord & 4) != 0) x = -x;
        int scale = sprite.S16(0x2c);
        int sy = y * scale; if (sy < 0) sy += 0xfff; int sx = x * scale; if (sx < 0) sx += 0xfff;
        return ((short)(sprite.S16(2) + (short)(sx >> 12)), (short)(sprite.S16(6) + (short)(sy >> 12)));
    }

    /// <summary>One frame of the pins (their tasks were made after the sprites', so they run after them).</summary>
    private void TickPins() { foreach (var pin in _pins.ToArray()) if (!TickPin(pin)) _pins.Remove(pin); }
}
