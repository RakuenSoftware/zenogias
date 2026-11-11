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
        // subs 06 / 07 / 55 / 65 (800b4db4 / 800b4e04 / 800b4dc4 / 800b4e38): the camera frames the actor, the task's
        // target, the actor with the action's target mask 800d3634, or that mask (800bc404).
        RegisterSub(static (vm, task, at, o) => vm.Host.FrameCamera(1 << (vm.Actor ?? throw new BattleEffectException($"Battle effect sub 06 at 0x{at:x} (task {task.Name}): no actor (800c3e1c).")).Slot), 0x06);
        RegisterSub(static (vm, task, at, o) => vm.Host.FrameCamera(1 << (task.Target ?? throw new BattleEffectException($"Battle effect sub 07 at 0x{at:x} (task {task.Name}) has no target (+74).")).Slot), 0x07);
        RegisterSub(static (vm, task, at, o) => vm.Host.FrameCamera((1 << (vm.Actor ?? throw new BattleEffectException($"Battle effect sub 55 at 0x{at:x} (task {task.Name}): no actor (800c3e1c).")).Slot) | vm.TargetMask), 0x55);
        RegisterSub(static (vm, task, at, o) => vm.Host.FrameCamera(vm.TargetMask), 0x65);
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

    private static void RegisterFacingAndMotion()
    {
        // 97 800c16f4: while the task is above its ground (+06 &lt; +84) it waits a tick on this instruction; landed, its
        // forward speed stops (80021fc0), it faces its target (+74) and the target faces it (80023124, 80021fe0, 800223b0).
        Register(static (vm, task, at, o) =>
        {
            if (task.S16(6) < task.S16(0x84)) { task.Wait = 1; return Exit.Stop; }
            var target = task.Target ?? throw new BattleEffectException($"Battle effect 97 at 0x{at:x} (task {task.Name}) has no target (+74).");
            task.Set32(0x18, 0); vm.Velocity(task);
            int toTarget = vm.Angle(task.S16(2), task.S16(0xa), target.S16(2), target.S16(0xa));
            vm.SetHeading(task, (short)toTarget); vm.Direction(task, (short)toTarget);
            int toTask = vm.Angle(target.S16(2), target.S16(0xa), task.S16(2), task.S16(0xa));
            vm.SetHeading(target, (short)toTask); vm.Direction(target, (short)toTask);
            return Exit.Advance;
        }, 0x97);
        // c5 8001fcac: the motion (80022cdc) steps operand / (skip + 1) times at once.
        Register(static (vm, task, at, o) =>
        {
            int steps = o[0] / (vm.FrameSkip + 1);
            for (int step = 0; step < steps; step++) vm.Motion(task);
            return Exit.Advance;
        }, 0xc5);
        // e3 800c1420: the target (+74) runs the program of the header at instruction + s16 of this bank (80023538), its
        // animation +af = 3fh (81 then ends it like 80).
        Register(static (vm, task, at, o) =>
        {
            var target = task.Target ?? throw new BattleEffectException($"Battle effect e3 at 0x{at:x} (task {task.Name}) has no target (+74).");
            target.Set8(0xaf, 0x3f);
            vm.Start(target, task.Code, at + o.S16(0)); return Exit.Advance;
        }, 0xe3);
        // f3 800c1a84: the drawing object's model: a TMD at operand address + s24 (0: none, object +2c / +34 cleared); its
        // first object's packets are built (800b1720 with the blend rate +3c bits 5..7 and the raw bit +2b bit 0; with a
        // motion scale +3a the model is scaled first, 800b1ea0), the object's +2c/+30 the packets and +34 the TMD object.
        Register(static (vm, task, at, o) =>
        {
            int offset = o[0] | o[1] << 8 | (sbyte)o[2] << 16;
            if (offset == 0) { task.Model = null; task.ModelAt = -1; }
            else
            {
                int model = at + 1 + offset;
                if (model < 0 || model + 0x10 > task.Code.Length) throw new BattleEffectException($"Battle effect f3 at 0x{at:x} (task {task.Name}) names a model at 0x{model:x}, outside its bank.");
                task.Model = task.Code; task.ModelAt = model;
            }
            vm.Host.Drew(task); return Exit.Advance;
        }, 0xf3);
        // sub 2f 800b4674 -> 800bf730: the task asks for the loaded ability's cast (800c3628), which the action driver
        // starts on its next frame (800b9fb4 -> 800b7e94).
        RegisterSub(static (vm, task, at, o) => vm.CastRequest = task, 0x2f);
        // sub 17 800b4988: the velocity +0c/+10/+14 is scaled by (s8 * 4) / 256 (32-bit products, rounded toward zero).
        RegisterSub(static (vm, task, at, o) =>
        {
            int factor = (sbyte)o[0] << 2;
            for (int axis = 0; axis < 3; axis++) { int v = unchecked(task.S32(0xc + axis * 4) * factor); if (v < 0) v += 0xff; task.Set32(0xc + axis * 4, v >> 8); }
        }, 0x17);
        // 9b 800c154c: scale +2c = (the framing distance 80059454 &lt;&lt; 12) / the view range 800d30b8.
        Register(static (vm, task, at, o) =>
        {
            var camera = vm.Camera ?? throw new BattleEffectException($"Battle effect 9b at 0x{at:x} (task {task.Name}) reads the battle camera, which the interpreter does not have.");
            if (camera.ViewRange == 0) throw new BattleEffectException($"Battle effect 9b at 0x{at:x} (task {task.Name}): the view range 800d30b8 is 0 (a division by zero).");
            task.Set16(0x2c, (camera.SharedDistance << 12) / camera.ViewRange); return Exit.Advance;
        }, 0x9b);
        // c0 80020158: a random step in the ground plane: distance ((rand &amp; ff) * n &gt;&gt; 8) * +2c / 4096, direction rand;
        // x += (cos scaled by +3a, 80022cac) * distance &lt;&lt; 4, z -= (sin scaled) * distance &lt;&lt; 4.
        Register(static (vm, task, at, o) =>
        {
            int distance = ((vm.Host.Random() & 0xff) * o[0]) >> 8; distance *= task.S16(0x2c); if (distance < 0) distance += 0xfff; distance >>= 12;
            int angle = vm.Host.Random();
            int cos = MotionScale(task, Xeno.Battling.BattlingMath.Cos((short)angle)), sin = MotionScale(task, Xeno.Battling.BattlingMath.Sin((short)angle));
            task.Set32(0, task.S32(0) + ((cos * distance) << 4)); task.Set32(8, task.S32(8) - ((sin * distance) << 4));
            return Exit.Advance;
        }, 0xc0);
        // sub 15 800b4a00: the drawing is in camera space (+3c bit 24; bc places it in view coordinates).
        RegisterSub(static (vm, task, at, o) => task.Set32(0x3c, task.U32(0x3c) | 0x01000000u), 0x15);
        // sub 48 800b433c: +40 bit 0.
        RegisterSub(static (vm, task, at, o) => task.Set32(0x40, task.U32(0x40) | 1u), 0x48);
        // sub 53 800b4b14: not mirrored (+ac bits 2 and 3, +3c bits 3 and 4 clear).
        RegisterSub(static (vm, task, at, o) => { task.SpeedWord &= ~0xcu; task.Set32(0x3c, task.U32(0x3c) & ~0x18u); vm.Host.Drew(task); }, 0x53);
        // sub 09 800b4c80: the heading turns half a circle (+32 += 800h) and the velocity reverses.
        RegisterSub(static (vm, task, at, o) =>
        {
            task.Set16(0x32, task.U16(0x32) + 0x800);
            for (int axis = 0; axis < 3; axis++) task.Set32(0xc + axis * 4, -task.S32(0xc + axis * 4));
        }, 0x09);
        // sub 2d 800b48c4 -> 800b6930: the position +00/+04/+08 = the three s16 at operand + s16 (whole units).
        RegisterSub(static (vm, task, at, o) =>
        {
            int record = o.At + o.S16(0); var d = o.Data;
            for (int axis = 0; axis < 3; axis++) task.Set32(axis * 4, (short)(d[record + axis * 2] | d[record + axis * 2 + 1] << 8) << 16);
        }, 0x2d);
        // sub 23 800b4860 -> 800b6518: the task faces its destination (+a0, +a4): heading 80021fe0 and view 800223b0.
        RegisterSub(static (vm, task, at, o) =>
        {
            int heading = (short)vm.Angle(task.S16(2), task.S16(0xa), task.S16(0xa0), task.S16(0xa4));
            vm.SetHeading(task, heading); vm.Direction(task, heading);
        }, 0x23);
        // sub 08 800b4ea8: +40 bit 19; 800b6dc0: with a subgroup table (object +34) every subgroup's offsets and rotations
        // and the object pivot (+3c / +3d) clear.
        RegisterSub(static (vm, task, at, o) =>
        {
            task.Set32(0x40, task.U32(0x40) | 0x80000u);
            if (task.FrameSet == null) return;
            Array.Clear(task.SubgroupRotations); task.Object[0x3c] = 0; task.Object[0x3d] = 0; vm.Host.Drew(task);
        }, 0x08);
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
