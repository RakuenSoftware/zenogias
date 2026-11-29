// SPDX-License-Identifier: AGPL-3.0-only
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
    /// <summary>Set by a sub-opcode that steps the cursor back by the dispatcher's advance (it runs again).</summary>
    private bool _repeat;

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
                task.Model = task.Code; task.ModelAt = model; task.ModelKind = SpriteModelKind.Tmd;
                // 800c1aec..800c1b10: with a motion scale the first object's vertices are scaled first (800b1ea0, shift 3).
                if (task.U16(0x3a) != 0 && vm.ScaleTmdVertices(task.Code, model, 3)) vm._tmds.Remove((task.Code, model));
            }
            task.PacketColours[0] = task.PacketColours[1] = null; task.PacketLightsUnknown[0] = task.PacketLightsUnknown[1] = false;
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
        // sub 2e 800b48d8 -> 800b6990: the destination +a0/+a2/+a4 = the three s16 at operand + s16.
        RegisterSub(static (vm, task, at, o) =>
        {
            int record = o.At + o.S16(0); var d = o.Data;
            for (int axis = 0; axis < 3; axis++) task.Set16(0xa0 + axis * 2, d[record + axis * 2] | d[record + axis * 2 + 1] << 8);
        }, 0x2e);
        // subs 31 / 32 (800b45dc / 800b45f0): SetGeomOffset (8004a12c) 0xa0, 0x70 / 0xa0, 0xa4.
        RegisterSub(static (vm, task, at, o) => vm.SetGeomOffset(0xa0, 0x70), 0x31);
        RegisterSub(static (vm, task, at, o) => vm.SetGeomOffset(0xa0, 0xa4), 0x32);
        // 9d 800c14a0: an eye controller (drawing type 0a) puts the drawn eye 800d3354, any other task the drawn target
        // 800d335c, on its place (whole units).
        Register(static (vm, task, at, o) =>
        {
            var camera = vm.Camera ?? throw new BattleEffectException($"Battle effect 9d on {task.Name} moves the drawn camera, and the interpreter has no camera.");
            var point = new BattlePoint(task.S16(2), task.S16(6), task.S16(0xa));
            if ((task.U32(0x40) >> 13 & 15) == 0xa) camera.Eye = point; else camera.Target = point;
            return Exit.Advance;
        }, 0x9d);
        // eb 800213dc: the object's z scale (+0a) += s16 * 2 (with an object), then +3c bit 28 (800215a4).
        Register(static (vm, task, at, o) => { task.SetObject16(0xa, task.ObjectS16(0xa) + (o.S16(0) << 1)); task.Set32(0x3c, task.U32(0x3c) | 0x10000000u); vm.Host.Drew(task); return Exit.Advance; }, 0xeb);
        // ed 80021a44: x = s16 (whole units); ee 80021a60: y = ground +84 + s16 * +2c / 4096.
        Register(static (vm, task, at, o) => { task.Set32(0, o.S16(0) << 16); return Exit.Advance; }, 0xed);
        Register(static (vm, task, at, o) =>
        {
            int lift = o.S16(0) * task.S16(0x2c); if (lift < 0) lift += 0xfff;
            task.Set32(4, (task.S16(0x84) + (lift >> 12)) << 16); return Exit.Advance;
        }, 0xee);
        // 90 800210f0: the drawing switches set: from the primary (+44 == +48) to the alternate (+4c, +b0 bit 10 set), else
        // back to the primary (bit 10 clear), through 800222bc.
        Register(static (vm, task, at, o) =>
        {
            if (!task.OnAlternate) { task.OnAlternate = true; task.Set32(0xb0, task.U32(0xb0) | 0x400u); }
            else { task.OnAlternate = false; task.Set32(0xb0, task.U32(0xb0) & ~0x400u); }
            vm.AttachSet(task, task.FrameSet);
            vm.Host.Drew(task); return Exit.Advance;
        }, 0x90);
        // d6 80020c50: local (8001fba4) += operand byte 2.
        Register(static (vm, task, at, o) => { var local = Local(task, o[0]); WriteLocal(task, local, ReadLocal(task, local) + o[1]); return Exit.Advance; }, 0xd6);
        // a2 8001ff00: +3d (the drawing byte, +3c bits 8..15) = operand.
        Register(static (vm, task, at, o) => { task.Set8(0x3d, o[0]); return Exit.Advance; }, 0xa2);
        // 8c 8001fd50: the task faces its target (+74): heading 80021fe0 and view 800223b0 of 80023124.
        Register(static (vm, task, at, o) =>
        {
            var target = task.Target ?? throw new BattleEffectException($"Battle effect 8c at 0x{at:x} (task {task.Name}) has no target (+74).");
            int heading = (short)vm.Angle(task.S16(2), task.S16(0xa), target.S16(2), target.S16(0xa));
            vm.SetHeading(task, heading); vm.Direction(task, heading); return Exit.Advance;
        }, 0x8c);
        // e6 80020dcc: the 16-bit local (8001fba4) = operand byte 2 (high byte 0).
        Register(static (vm, task, at, o) =>
        {
            var local = Local(task, o[0]); WriteLocal(task, local, o[1]); WriteLocal(task, (local.Local, local.Address + 1), 0); return Exit.Advance;
        }, 0xe6);
        // db 80020d0c: the 16-bit local (8001fba4) shifted left by the signed operand byte 2.
        Register(static (vm, task, at, o) =>
        {
            var local = Local(task, o[0]); var high = (local.Local, local.Address + 1);
            int value = (ReadLocal(task, local) | ReadLocal(task, high) << 8) << (sbyte)o[1];
            WriteLocal(task, local, value); WriteLocal(task, high, value >> 8); return Exit.Advance;
        }, 0xdb);
        // sub 0f 800b4b44: not mirrored (+ac bits 2/3, +3c bits 3/4 clear) and heading 0 (80021fe0).
        RegisterSub(static (vm, task, at, o) => { task.SpeedWord &= ~0xcu; task.Set32(0x3c, task.U32(0x3c) & ~0x18u); vm.SetHeading(task, 0); vm.Host.Drew(task); }, 0x0f);
        // sub 0e 800b4b84: heading = s8 &lt;&lt; 4 (80021fe0).
        RegisterSub(static (vm, task, at, o) => vm.SetHeading(task, (sbyte)o[0] << 4), 0x0e);
        // sub 4e 800b42f8: the battle's common set (8005919c) stops its sound n (8003a14c), when there is one.
        RegisterSub(static (vm, task, at, o) => { if (vm.CommonSounds != null) vm.Host.StopSound(task, vm.CommonSounds, o[0]); }, 0x4e);
        // sub 0c 800b4c6c -> 800b6cec: the object turns along the velocity: v = velocity &gt;&gt; 8 (z 4 when 0), yaw (object
        // +2) = -ratan2(vz, vx), pitch (+4) = ratan2(vy, planar length) (Square0, SquareRoot0), roll (+0) 0; +3c bit 28.
        RegisterSub(static (vm, task, at, o) =>
        {
            var arctangent = vm.Arctangent ?? throw new BattleEffectException("The battle effect interpreter needs the kernel arctangent (8004b32c).");
            int vx = task.S32(0xc) >> 8, vy = task.S32(0x10) >> 8, vz = task.S32(0x14) >> 8; if (vz == 0) vz = 4;
            int planar = Xeno.Battling.BattlingMath.SquareRoot0(unchecked((short)vx * (short)vx + (short)vz * (short)vz));
            task.SetObject16(2, -arctangent.Atan2(vz, vx)); task.SetObject16(4, arctangent.Atan2(vy, planar)); task.SetObject16(0, 0);
            task.Set32(0x3c, task.U32(0x3c) | 0x10000000u); vm.Host.Drew(task);
        }, 0x0c);
        // 98 800c1e14: while the parent (+70) still runs the animation the task was spawned in (+8d) with its program
        // running (end state 2), the task waits a tick on this instruction; otherwise it goes on (no parent: on).
        Register(static (vm, task, at, o) =>
        {
            var parent = task.Parent; if (parent == null) return Exit.Advance;
            task.Wait = 1;
            if (parent.S8(0xaf) != task.S8(0x8d)) return Exit.Advance;
            if (((parent.VmWord >> 28) & 3) == 2) return Exit.Stop;
            return Exit.Advance;
        }, 0x98);
        // sub 67 800b4350: a tick's wait; the instruction repeats (cursor - 2, 800b4464) until the camera's drawn eye and
        // target (800d3354 / 800d335c) lie within 4 of their goals (800d30a0 / 800d30a8) (Square0, SquareRoot0).
        RegisterSub(static (vm, task, at, o) =>
        {
            var camera = vm.Camera ?? throw new BattleEffectException($"Battle effect sub 67 at 0x{at:x} (task {task.Name}) waits on the battle camera, which the interpreter does not have.");
            task.Wait = task.Wait + 1;
            static int Gap(BattlePoint goal, BattlePoint drawn)
            {
                int dx = (short)(goal.X - drawn.X), dy = (short)(goal.Y - drawn.Y), dz = (short)(goal.Z - drawn.Z);
                return Xeno.Battling.BattlingMath.SquareRoot0(unchecked(dx * dx + dy * dy + dz * dz));
            }
            if (Gap(camera.EyeGoal, camera.Eye) >= 4 || Gap(camera.TargetGoal, camera.Target) >= 4) vm._repeat = true;
        }, 0x67);
        // 99 800c14f4: the object's rotation = the camera's view angles (800d30b0 pitch, 800d30b2 yaw, 800d30b4 - never
        // written: 0).
        Register(static (vm, task, at, o) =>
        {
            var camera = vm.Camera ?? throw new BattleEffectException($"Battle effect 99 at 0x{at:x} (task {task.Name}) reads the battle camera, which the interpreter does not have.");
            task.SetObject16(0, camera.ViewPitch); task.SetObject16(2, camera.ViewYaw); task.SetObject16(4, 0); vm.Host.Drew(task);
            return Exit.Advance;
        }, 0x99);
        // 9a 800c1528 / 9c 800c1570: a camera controller is placed along the view (RotMatrix of 800d30b0, 80049cec) at the
        // view range 800d30b8 (9a) or at (the framing distance 80059454 &lt;&lt; 12) / +2c (9c): an eye controller (type 10)
        // that far from the target controller, a target controller (type 11) that far from the eye controller.
        Register(static (vm, task, at, o) => { vm.AlongView(task, at, vm.Camera!.ViewRange); return Exit.Advance; }, 0x9a);
        Register(static (vm, task, at, o) =>
        {
            var camera = vm.Camera ?? throw new BattleEffectException($"Battle effect 9c at 0x{at:x} (task {task.Name}) reads the battle camera, which the interpreter does not have.");
            if (task.S16(0x2c) == 0) throw new BattleEffectException($"Battle effect 9c at 0x{at:x} (task {task.Name}): scale +2c is 0 (a division by zero).");
            vm.AlongView(task, at, (camera.SharedDistance << 12) / task.S16(0x2c)); return Exit.Advance;
        }, 0x9c);
        // subs 0a / 0b (800b6c44 / 800b6c98): the object's z / x rotation = ratan2(vy / vz >> 8, vx >> 8); +3c bit 28.
        RegisterSub(static (vm, task, at, o) => vm.ObjectFromVelocity(task, 4, task.S32(0x10) >> 8), 0x0a);
        RegisterSub(static (vm, task, at, o) => vm.ObjectFromVelocity(task, 0, task.S32(0x14) >> 8), 0x0b);
        // sub 2c 800b4684 -> 800b6438: the drawing routine (kernel task +1c) becomes 80025a88.
        RegisterSub(static (vm, task, at, o) => { task.DrawRoutine = 0x80025a88; vm.Host.Drew(task); }, 0x2c);
        // sub 42 800b4530: +ac bit 5 clear.
        RegisterSub(static (vm, task, at, o) => task.SpeedWord &= ~0x20u, 0x42);
        // sub 64 800b4008: +b0 bit 9 (children inherit the motion scale), then sub 63 800b4018: with the framing distance
        // 80059454 above 200h, the motion scale +3a = it, +40 bits 8..12 = 3, +3c bit 28.
        static void Distance(BattleEffectVm vm, BattleEffectTask task)
        {
            var camera = vm.Camera ?? throw new BattleEffectException($"Battle effect sub 63 (task {task.Name}) reads the framing distance 80059454 of the battle camera, which the interpreter does not have.");
            if (camera.SharedDistance < 0x201) return;
            task.Set16(0x3a, camera.SharedDistance); task.Set32(0x40, (task.U32(0x40) & ~0x1f00u) | 0x300u); task.Set32(0x3c, task.U32(0x3c) | 0x10000000u);
        }
        RegisterSub(static (vm, task, at, o) => Distance(vm, task), 0x63);
        RegisterSub(static (vm, task, at, o) => { task.Set32(0xb0, task.U32(0xb0) | 0x200u); Distance(vm, task); }, 0x64);
        // sub 66 800b3ff8: the camera leaves Gear heights out of its framing (800c3688 = 1).
        RegisterSub(static (vm, task, at, o) => (vm.Camera ?? throw new BattleEffectException($"Battle effect sub 66 (task {task.Name}) needs the battle camera.")).GearHeightsOff = true, 0x66);
        // subs 69 / 68 (800b3f88 / 800b3fa8): the drawing set again (800222bc): the alternate (+4c, +b0 bit 10) when +b0
        // bit 10 is set (69) or the animation +af is negative (68), else the primary (+48, bit 10 clear).
        static void SetAgain(BattleEffectVm vm, BattleEffectTask task, bool alternate)
        {
            task.OnAlternate = alternate; vm.AttachSet(task, task.FrameSet);
            task.Set32(0xb0, alternate ? task.U32(0xb0) | 0x400u : task.U32(0xb0) & ~0x400u); vm.Host.Drew(task);
        }
        RegisterSub(static (vm, task, at, o) => SetAgain(vm, task, (task.U32(0xb0) & 0x400u) != 0), 0x69);
        RegisterSub(static (vm, task, at, o) => SetAgain(vm, task, task.S8(0xaf) < 0), 0x68);
        // sub 40 800b4874 -> 800b65b0: homing: the velocity's direction (yaw -ratan2(vz, vx), pitch ratan2(vy, planar) of
        // velocity &gt;&gt; 7) turns toward the destination's (+a0..+a4) by at most operand * 4 per angle (12-bit
        // differences); the velocity keeps its length (SquareRoot0 of Square0) along RotMatrix(0, yaw, pitch), &lt;&lt; 7.
        RegisterSub(static (vm, task, at, o) =>
        {
            var arctangent = vm.Arctangent ?? throw new BattleEffectException("The battle effect interpreter needs the kernel arctangent (8004b32c).");
            static int Sq(int v) => (short)v * (short)v;
            int dx = task.S16(0xa0) - task.S16(2), dy = task.S16(0xa2) - task.S16(6), dz = task.S16(0xa4) - task.S16(0xa);
            int flat = Xeno.Battling.BattlingMath.SquareRoot0(unchecked(Sq(dx) + Sq(dz)));
            short goalYaw = (short)-arctangent.Atan2(dz, dx), goalPitch = (short)arctangent.Atan2(dy, flat);
            int vx = task.S32(0xc) >> 7, vy = task.S32(0x10) >> 7, vz = task.S32(0x14) >> 7;
            int speed = Xeno.Battling.BattlingMath.SquareRoot0(unchecked(Sq(vy) + Sq(vx) + Sq(vz)));
            int flatV = Xeno.Battling.BattlingMath.SquareRoot0(unchecked(Sq(vx) + Sq(vz)));
            short yaw = (short)-arctangent.Atan2(vz, vx), pitch = (short)arctangent.Atan2(vy, flatV);
            int limit = o[0] << 2;
            static int Turn(int goal, int current, int limit) { int d = (goal - current) << 20 >> 20; return Math.Abs(d) > limit ? (d < 0 ? -limit : limit) : d; }
            yaw = (short)(yaw + Turn(goalYaw, yaw, limit)); pitch = (short)(pitch + Turn(goalPitch, pitch, limit));
            var matrix = new Xeno.Battling.BattlingMatrix(); Xeno.Battling.BattlingMath.RotMatrix(0, yaw, pitch, ref matrix);
            short s = (short)speed;
            task.Set32(0xc, (int)(((long)matrix.M00 * s) >> 12) << 7); task.Set32(0x10, (int)(((long)matrix.M10 * s) >> 12) << 7); task.Set32(0x14, (int)(((long)matrix.M20 * s) >> 12) << 7);
        }, 0x40);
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
            if (task.SubgroupTable is not { } table) return;
            Array.Clear(table); task.Object[0x3c] = 0; task.Object[0x3d] = 0; vm.Host.Drew(task);
        }, 0x08);
    }

    private void ObjectFromVelocity(BattleEffectTask task, int rotation, int numerator)
    {
        var arctangent = Arctangent ?? throw new BattleEffectException("The battle effect interpreter needs the kernel arctangent (8004b32c).");
        task.SetObject16(rotation, arctangent.Atan2(numerator, task.S32(0xc) >> 8));
        task.Set32(0x3c, task.U32(0x3c) | 0x10000000u); Host.Drew(task);
    }

    private void AlongView(BattleEffectTask task, int at, int distance)
    {
        var camera = Camera ?? throw new BattleEffectException($"Battle effect at 0x{at:x} (task {task.Name}) places a camera controller but the interpreter has no battle camera.");
        var matrix = new Xeno.Battling.BattlingMatrix(); Xeno.Battling.BattlingMath.RotMatrix(camera.ViewPitch, camera.ViewYaw, 0, ref matrix);
        short d = (short)distance;
        int ox = (int)(((long)matrix.M00 * d) >> 12), oy = (int)(((long)matrix.M10 * d) >> 12), oz = (int)(((long)matrix.M20 * d) >> 12);
        int type = (int)((task.U32(0x40) >> 13) & 0xf);
        if (type == BattleCamera.EyeType)
        {
            var t = camera.TargetController; task.Set32(0, t.X - (ox << 16)); task.Set32(4, t.Y - (oy << 16)); task.Set32(8, t.Z - (oz << 16));
        }
        else if (type == BattleCamera.TargetType)
        {
            var e = camera.EyeController; task.Set32(0, e.X + (ox << 16)); task.Set32(4, e.Y + (oy << 16)); task.Set32(8, e.Z + (oz << 16));
        }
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
        // A Gear target has no 2D sprite (+3c & 3 != 1); retail 800b59bc skips the subgroup offset, so fall back to its whole place.
        if ((sprite.U32(0x3c) & 3) != 1) return (sprite.S16(2), sprite.S16(6));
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
