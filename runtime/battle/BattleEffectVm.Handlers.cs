using System;

namespace Xeno.Battle;

/// <summary>Opcode handlers of the battle effect VM. Each names its retail routine; s1 in the comments is the operand
/// pointer (instruction + 1).</summary>
public sealed partial class BattleEffectVm
{
    static BattleEffectVm()
    {
        // ---- program flow ----
        // 80 800c1dbc: clear the end state (+a8 &= cfffffff); the cycle callback +68, or else the default animation +b0.
        Register(static (vm, task, at, o) =>
        {
            task.VmWord &= 0xcfffffffu;
            if (task.Cycle != null) { task.Cycle(task); return Exit.Stop; }
            if (task.S8(0xb0) >= 0) vm.StartAnimation(task, task.S8(0xb0));
            task.VmWord &= 0xcfffffffu;
            return Exit.Stop;
        }, 0x80);
        // 81 800c1e9c: animation 3f behaves as 80; else wait 0, the cycle callback, end state 1 (held).
        Register(static (vm, task, at, o) =>
        {
            if (task.Animation == 0x3f) return Main[0x80]!(vm, task, at, o);
            task.Wait = 0; task.Cycle?.Invoke(task);
            task.VmWord = (task.VmWord & 0xcfffffffu) | 0x10000000u;
            return Exit.Stop;
        }, 0x81);
        // 82 800c1e5c: the cycle callback, the task's animation +af again (800245d8, +10 kept), wait 0 and a step.
        Register(static (vm, task, at, o) =>
        {
            task.Cycle?.Invoke(task);
            int velocity = task.S32(0x10);
            vm.StartAnimation(task, task.Animation);
            task.Set32(0x10, velocity); task.Wait = 0; vm.Step(task);
            return Exit.Stop;
        }, 0x82);
        // 85 800c1d00: pop the three-byte return address (80021c6c) into the cursor's low 24 bits.
        Register(static (vm, task, at, o) =>
        {
            int sp = task.LocalStack, value = task.Record[0x8e + sp] | task.Record[0x8f + sp] << 8 | task.Record[0x90 + sp] << 16;
            task.LocalStack = sp + 3; task.Cursor = value; return Exit.Continue;
        }, 0x85);
        // 86 800c1d84: wait (one tick, again) while the vertical velocity +10 is negative.
        Register(static (vm, task, at, o) => { if (task.S32(0x10) >= 0) return Exit.Advance; task.Wait = 1; return Exit.Stop; }, 0x86);
        // 87 800c1d9c: wait while the height +06 is above the ground +84 (y grows downwards).
        Register(static (vm, task, at, o) => { if (task.S16(6) >= task.S16(0x84)) return Exit.Advance; task.Wait = 1; return Exit.Stop; }, 0x87);
        // 8e 800c1cbc: the program ends (cursor 0).
        Register(static (vm, task, at, o) => { task.Cursor = -1; return Exit.Stop; }, 0x8e);
        // 8f 800c18fc: 800c3624 = 1, cursor 0, end state cleared.
        Register(static (vm, task, at, o) => { vm.SignalRaised = true; task.Cursor = -1; task.VmWord &= 0xcfffffffu; return Exit.Stop; }, 0x8f);
        // e1 800c1f08: jump to instruction + s16.
        Register(static (vm, task, at, o) => { task.Cursor = at + o.S16(0); return Exit.Continue; }, 0xe1);
        // d4 800c1d4c: jump as e1, then the cycle callback.
        Register(static (vm, task, at, o) => { task.Cursor = at + o.S16(0); task.Cycle?.Invoke(task); return Exit.Continue; }, 0xd4);
        // e2 800c1cc4: push instruction + 3 as three local bytes (80021cf8), jump to instruction + s16.
        Register(static (vm, task, at, o) =>
        {
            int ret = at + 3, sp = task.LocalStack - 3; task.LocalStack = sp;
            task.Record[0x8e + sp] = (byte)ret; task.Record[0x8f + sp] = (byte)(ret >> 8); task.Record[0x90 + sp] = (byte)(ret >> 16);
            task.Cursor = at + o.S16(0); return Exit.Continue;
        }, 0xe2);
        // e4 800c1ee4: pop the counter (80021c20); non-zero: push counter - 1 (80021ca0) and jump to instruction + s16.
        Register(static (vm, task, at, o) =>
        {
            int sp = task.LocalStack, counter = task.Record[0x8e + sp]; task.LocalStack = sp + 1;
            if (counter == 0) return Exit.Advance;
            task.LocalStack = sp; task.Record[0x8e + sp] = (byte)(counter - 1);
            task.Cursor = at + o.S16(0); return Exit.Continue;
        }, 0xe4);
        // fa 800c1d20: jump to instruction + s16 (+2) when the local (8001fba4) is non-zero.
        Register(static (vm, task, at, o) =>
        {
            if (ReadLocal(task, Local(task, o[0])) == 0) return Exit.Advance;
            task.Cursor = at + o.S16(1); return Exit.Continue;
        }, 0xfa);
        // f8 800c1924: branch on the action (table 80070e04): kinds 0..3, 5, 6 result byte equals the kind, 4 result 4 or 7,
        // 8 the Combo flag; bit 7 inverts.
        Register(static (vm, task, at, o) =>
        {
            int kind = o[2] & 0x7f; bool taken;
            switch (kind)
            {
                case 0: case 1: case 2: case 3: case 5: case 6: taken = vm.Host.ActionResult(task) == kind; break;
                case 4: { int result = vm.Host.ActionResult(task); taken = result is 4 or 7; break; }
                case 8: taken = vm.Host.ComboActive; break;
                default: throw new BattleEffectException($"Battle effect f8 kind {kind} (800c1924 table 80070e04) not implemented; task {task.Name} at bank offset 0x{at:x}.");
            }
            if ((o[2] & 0x80) != 0) taken = !taken;
            if (!taken) return Exit.Advance;
            task.Cursor = at + o.S16(0); return Exit.Continue;
        }, 0xf8);

        // fb 800c1454: an approach callback (800b5924) at instruction + s16 with radius byte 3 * 2.
        Register(static (vm, task, at, o) => { vm.WatchApproach(task, o[2] << 1, at + o.S16(0)); return Exit.Advance; }, 0xfb);

        // bc 800202f4: below 80h the task is placed at its parent's (+70) frame subgroup anchor n (object +34 table: x, y
        // bytes, scaled by the parent's +2c, x negated when the parent is mirrored, +3c bit 3), at the parent's z; the
        // 39-entry positioning switch (table 800185a8) of 80h.. is not ported.
        Register(static (vm, task, at, o) =>
        {
            int n = o[0];
            if ((n & 0x80) != 0) throw new BattleEffectException($"Battle effect bc {n:x2} (positioning switch 800185a8 entry {n & 0x3f:x}) not implemented; task {task.Name} at bank offset 0x{at:x}.");
            var parent = task.Parent; if (parent == null || (parent.U32(0x3c) & 3) != 1) return Exit.Advance;
            var groups = parent.FrameSet?.Subgroups(parent.Frame) ?? new (int, int, int)[8];
            int x = (uint)n < groups.Length ? groups[n].X : 0, y = (uint)n < groups.Length ? groups[n].Y : 0;
            if ((parent.U32(0x3c) & 8) != 0) x = -x;
            int scale = parent.S16(0x2c);
            int dy = y * scale; if (dy < 0) dy += 0xfff; dy >>= 12;
            int dx = x * scale; if (dx < 0) dx += 0xfff; dx >>= 12;
            task.Set32(8, parent.S32(8)); task.Set32(0, parent.S32(0) + (dx << 16)); task.Set32(4, parent.S32(4) + (dy << 16));
            return Exit.Advance;
        }, 0xbc);

        // ac 80021644: heading +32 += (((rand & ff) * n) >> 8 - n / 2) << 4 (80021fe0).
        Register(static (vm, task, at, o) =>
        {
            int n = o[0], spread = ((vm.Host.Random() & 0xff) * n) >> 8; spread -= n >> 1;
            vm.SetHeading(task, (short)(task.U16(0x32) + (spread << 4))); return Exit.Advance;
        }, 0xac);
        // a8 8002176c: heading +32 += s8 << 4, then the velocity (80022974).
        Register(static (vm, task, at, o) => { task.Set16(0x32, task.U16(0x32) + ((sbyte)o[0] << 4)); vm.Velocity(task); return Exit.Advance; }, 0xa8);
        // ad 80021468: the bounce elasticity +a8 bits 1..10 = operand.
        Register(static (vm, task, at, o) => { task.VmWord = (task.VmWord & 0xfffff801u) | (uint)o[0] << 1; return Exit.Advance; }, 0xad);

        // c4 800215b8: the velocity (+0c/+10/+14) turned about z by ((rand & ff) * n >> 8 - n / 2) * 16 (RotMatrix 8003f738,
        // ApplyMatrixLV 8004947c).
        Register(static (vm, task, at, o) =>
        {
            int n = o[0], spread = ((vm.Host.Random() & 0xff) * n) >> 8; spread -= n >> 1;
            var matrix = new Xeno.Battling.BattlingMatrix(); Xeno.Battling.BattlingMath.RotMatrix(0, 0, (short)(spread << 4), ref matrix);
            Xeno.Battling.BattlingMath.Apply(in matrix, new Xeno.Battling.BattlingVector(task.S32(0xc), task.S32(0x10), task.S32(0x14)), out var turned);
            task.Set32(0xc, turned.X); task.Set32(0x10, turned.Y); task.Set32(0x14, turned.Z); return Exit.Advance;
        }, 0xc4);

        // c1 800201f0: a random place around the task: distance (rand & ff) * n >> 8, scaled by +2c and +3a (80022cac), along
        // x turned by RotMatrix(rand, rand, 0) and translated to the position (RotTrans 8004a54c, IR saturated to s16).
        Register(static (vm, task, at, o) =>
        {
            int n = o[0], distance = ((vm.Host.Random() & 0xff) * n) >> 8;
            int scaled = distance * task.S16(0x2c); if (scaled < 0) scaled += 0xfff;
            int v = (short)MotionScale(task, scaled >> 12);
            int ax = (short)vm.Host.Random(), ay = (short)vm.Host.Random();
            var matrix = new Xeno.Battling.BattlingMatrix(); Xeno.Battling.BattlingMath.RotMatrix(ax, ay, 0, ref matrix);
            int Axis(short column, int t) => (int)Math.Clamp((((long)t << 12) + (long)column * v) >> 12, -0x8000, 0x7fff);
            task.Set32(0, Axis(matrix.M00, task.S16(2)) << 16); task.Set32(4, Axis(matrix.M10, task.S16(6)) << 16); task.Set32(8, Axis(matrix.M20, task.S16(0xa)) << 16);
            return Exit.Advance;
        }, 0xc1);

        // cd 8001ff0c / ce 8001ffc0 / cf 8002008c: a rotation step (u16: bits 0..8 * 8, negated for y and z when mirrored, +ac
        // bit 2; subgroup bits 9..11; bit 12 absolute): subgroup 0 is the object's rotation x/y/z (+00/+02/+04, then +3c
        // bit 28), others the subgroup table's +2/+4/+6.
        for (int axis = 0; axis < 3; axis++)
        {
            int a = axis;
            Register((vm, task, at, o) =>
            {
                int word = (ushort)o.S16(0), step = (word & 0x1ff) << 3, group = (word >> 9) & 7; bool absolute = (word >> 12 & 1) != 0;
                if (a > 0 && (task.SpeedWord & 4) != 0) step = -step;
                if (group != 0) { ref short entry = ref task.SubgroupRotations[group * 3 + a]; entry = (short)(absolute ? step : entry + step); vm.Host.Drew(task); return Exit.Advance; }
                task.SetObject16(a * 2, absolute ? step : task.ObjectS16(a * 2) + step);
                task.Set32(0x3c, task.U32(0x3c) | 0x10000000u); vm.Host.Drew(task); return Exit.Advance;
            }, 0xcd + a);
        }

        // 8b 800c1b90: the hit cue (800bd2e4).
        Register(static (vm, task, at, o) => { vm.Host.HitCue(task); return Exit.Advance; }, 0x8b);

        // 89 800c18dc -> 800ba768: aim a jump at the destination: flight time t = -(2 vy / g); fractions of the position
        // cleared; speed +18 = (planar distance << 16) / t; vy += ((min(destination y, ground under it) << 16) - y) / t;
        // heading -ratan2(dz, dx) with the velocity (800ba59c); one vertical step (80022b2c). (min of the two: y grows down)
        Register(static (vm, task, at, o) => { vm.AimJump(task); return Exit.Advance; }, 0x89);

        // ---- sub-opcodes ----
        // c3 / ec / f9 800c1488: sub-opcode (operand byte 1) through 800b3f04 with the bytes after it; e8 800c136c: the
        // same with the local its byte 2 names (8001fba4). The dispatcher then advances by 8004fc40[op].
        Register(static (vm, task, at, o) => vm.Sub(task, at, o[0], new Operands(task.Code, at + 2)), 0xc3, 0xec, 0xf9);
        Register(static (vm, task, at, o) =>
        {
            var local = Local(task, o[1]);
            return vm.Sub(task, at, o[0], local.Local ? new Operands(task.Record, local.Address) : new Operands(task.Code, local.Address));
        }, 0xe8);
        // c8 800c1fc8: the kernel handler (8001fbe4) of opcode o[0] with its operand bytes at the local o[1] names; then
        // the cursor advances by c8's length. Only kernel opcodes reach 8001fbe4.
        Register(static (vm, task, at, o) =>
        {
            int op = o[0];
            if (op < 0x8a || BattleEffectOpcodes.KernelHandler(op) == 0) throw new BattleEffectException($"Battle effect c8 at 0x{at:x} (task {task.Name}) names opcode {op:x2}, which 8001fbe4 does not dispatch.");
            var handler = BattleEffectOpcodes.BattleHandler(op) == BattleEffectOpcodes.DefaultHandler ? Main[op] ?? throw vm.Unimplemented(task, at, op, -1)
                : KernelOnly[op] ?? throw new BattleEffectException($"Battle effect c8 at 0x{at:x} (task {task.Name}) runs the kernel handler {BattleEffectOpcodes.KernelHandler(op):x8} of opcode {op:x2}, which this interpreter only has as the battle's {BattleEffectOpcodes.BattleHandler(op):x8}.");
            var local = Local(task, o[1]);
            var exit = handler(vm, task, at, local.Local ? new Operands(task.Record, local.Address) : new Operands(task.Code, local.Address));
            if (exit != Exit.Advance) throw new BattleEffectException($"Battle effect c8 at 0x{at:x} (task {task.Name}): opcode {op:x2} moves the cursor, which 800c1ff8 would overwrite.");
            return Exit.Advance;
        }, 0xc8);
        // Kernel a7 8001fdf0 (reached through c8 only; the battle's is 800c1f2c): bit 7 a global pause of (n &amp; 7f) + 1
        // frames; else wait += (n + 1) ticks time-scaled, at least one.
        KernelOnly[0xa7] = static (vm, task, at, o) =>
        {
            int n = o[0];
            if ((n & 0x80) != 0) { vm.GlobalPause = (n & 0x7f) + 1; return Exit.Advance; }
            int ticks = (n + 1) * task.TimeFactor; if (ticks < 0) ticks += 0xff; ticks >>= 8; if (ticks == 0) ticks = 1;
            task.Wait = task.Wait + ticks; return Exit.Advance;
        };
        // sub 56 800b41b8: the attack voice: with the voice bank loaded (800c3622) and the task's slot not yet voiced in this
        // action (800c3626, cleared as an attack starts, 800b9904), the slot's character (ids 9, 10, 8 use 2, 6, 15) speaks
        // sound id + 52h of the resident battle set (80039e60).
        RegisterSub(static (vm, task, at, o) =>
        {
            if (!vm.VoiceLoaded) return;
            int slot = task.Slot; if ((vm.VoicedMask >> slot & 1) != 0) return;
            int character = vm.Host.Character(slot); character = character switch { 9 => 2, 10 => 6, 8 => 15, _ => character };
            vm.VoicedMask |= 1 << slot;
            if (vm.CommonSounds != null) vm.Host.Sound(task, vm.CommonSounds, character + 0x52, 0x80039e60);
        }, 0x56);
        // sub 1f 800b47f8: ground following on (+3c bit 26 cleared), then the ground lookup 800ba8f4.
        RegisterSub(static (vm, task, at, o) => { task.Set32(0x3c, task.U32(0x3c) & ~0x04000000u); vm.Ground(task); }, 0x1f);
        // sub 30 800b4604: a drawn sprite's object pivot (+3c / +3d) = subgroup n's x / y of the current frame (object +34 table).
        RegisterSub(static (vm, task, at, o) =>
        {
            if ((task.U32(0x3c) & 3) != 1 || task.FrameSet == null) return;
            var groups = task.FrameSet.Subgroups(task.Frame); int n = o[0];
            if ((uint)n >= groups.Length) throw new BattleEffectException($"Battle effect sub 30 at 0x{at:x} (task {task.Name}) names subgroup {n} of 8.");
            task.Object[0x3c] = (byte)groups[n].X; task.Object[0x3d] = (byte)groups[n].Y;
        }, 0x30);
        // sub 34 800b4568: gravity +1c = ((s8 * 2 * +82) >> 12 << 5) * (skip + 1)^2.
        RegisterSub(static (vm, task, at, o) =>
        {
            int g = ((sbyte)o[0] << 1) * task.S16(0x82); if (g < 0) g += 0xfff;
            task.Set32(0x1c, ((g >> 12) << 5) * (vm.FrameSkip + 1) * (vm.FrameSkip + 1));
        }, 0x34);
        // sub 4f 800b4280: a sound of the task's sound set (+50, its id word +14 << 16 | operand byte) through 80039db8;
        // nothing without a set.
        RegisterSub(static (vm, task, at, o) => { if (task.SoundSet != null) vm.Host.Sound(task, task.SoundSet, o[0], 0x80039db8); }, 0x4f);

        // b9 8001fcf0: a sound of the task's set (+50) through 80039e60; b0 8001fcfc: of the battle's common set 8005919c.
        Register(static (vm, task, at, o) => { if (task.SoundSet != null) vm.Host.Sound(task, task.SoundSet, o[0], 0x80039e60); return Exit.Advance; }, 0xb9);
        Register(static (vm, task, at, o) => { if (vm.CommonSounds != null) vm.Host.Sound(task, vm.CommonSounds, o[0], 0x80039e60); return Exit.Advance; }, 0xb0);

        // ca 800c1390: fader record at instruction + 1 + s16: r, g, b, duration, mode + 1 (0: the running fader's, 800b3b6c).
        Register(static (vm, task, at, o) =>
        {
            int record = at + 1 + o.S16(0); var c = task.Code;
            int mode = c[record + 4] == 0 ? vm.FaderMode ?? 1 : c[record + 4] - 1;
            vm.FaderMode = mode; vm.Host.Fade(mode, c[record], c[record + 1], c[record + 2], c[record + 3] >> 1);
            return Exit.Advance;
        }, 0xca);
        // cb 800c13e4: tremor record at instruction + 1 + s16: x, y, z, duration (800b3658).
        Register(static (vm, task, at, o) =>
        {
            int record = at + 1 + o.S16(0); var c = task.Code;
            vm.Host.Shake(c[record], c[record + 1], c[record + 2], c[record + 3]); return Exit.Advance;
        }, 0xcb);

        // e0 80021440 -> 80023b84: a child task on the header at instruction + 1 + s16 (same bank and sets), linked to the
        // parent (+70) and its owner (+74), inheriting position, velocity, speed, heading, scale, frame, speed scale, sound
        // set, time factor and the parent's animation (+8d).
        Register(static (vm, task, at, o) => { vm.Spawn(task, task.Code, at + 1 + o.S16(0)); return Exit.Advance; }, 0xe0);
        // bd 80021410: a child task (80023b84) on animation n of the common effect bank (the table at 8006be20, directory 44
        // file 0), drawing from the parent's set (+24).
        Register(static (vm, task, at, o) =>
        {
            var common = vm.CommonBank ?? throw new BattleEffectException($"Battle effect bd at 0x{at:x} (task {task.Name}) needs the common effect bank (directory 44).");
            vm.Spawn(task, common.Data, common.AnimationHeader(o[0])); return Exit.Advance;
        }, 0xbd);
        // 93 80020e30: a drawn child takes its parent's (+70) drawing: a set without sheet pictures (8001ee68: frame table
        // byte 1 bit 7 clear) makes it drawing type 14 (+40 bits 13..16); the parent's subgroup table is copied; the frame
        // counter is set again (8001d2b0).
        Register(static (vm, task, at, o) =>
        {
            var parent = task.Parent; if (parent == null || (task.U32(0x3c) & 3) == 0) return Exit.Advance;
            if (task.FrameSet is { SheetPictures: false }) task.Set32(0x40, (task.U32(0x40) & 0xfffe1fffu) | 0xeu << 13);
            Array.Copy(parent.SubgroupRotations, task.SubgroupRotations, task.SubgroupRotations.Length);
            task.Object[0x3c] = parent.Object[0x3c]; task.Object[0x3d] = parent.Object[0x3d];
            vm.SetFrame(task, task.Frame); return Exit.Advance;
        }, 0x93);
        // a9 80021698 / aa 800216f4 / ab 80021730: x / y / z += (s8 * +2c >> 12, scaled by +3a) << 16; x negated when
        // mirrored (+ac bit 2).
        for (int axis = 0; axis < 3; axis++)
        {
            int a = axis;
            Register((vm, task, at, o) =>
            {
                int v = (sbyte)o[0] * task.S16(0x2c); if (v < 0) v += 0xfff;
                int step = MotionScale(task, v >> 12) << 16; if (a == 0 && (task.SpeedWord & 4) != 0) step = -step;
                task.Set32(a * 4, task.S32(a * 4) + step); return Exit.Advance;
            }, 0xa9 + a);
        }
        // 96 8001feec -> 8001ce74: release the tasks the task spawned.
        Register(static (vm, task, at, o) => { vm.ReleaseChildren(task); return Exit.Advance; }, 0x96);

        // a4 800c181c: the target task (+74) plays reaction animation s8: a sprite (+48 set) through 800245d8; a body
        // without a sprite set (a Gear) through 800aa454 (the Gear controller), not modelled here.
        Register(static (vm, task, at, o) =>
        {
            var target = task.Target ?? throw new BattleEffectException($"Battle effect a4 at 0x{at:x} (task {task.Name}) has no target task (+74).");
            if (target.Animations == null) throw new BattleEffectException($"Battle effect a4 at 0x{at:x} (task {task.Name}): the target slot {target.Slot} has no sprite set; 800aa454 drives its Gear controller, which is not modelled.");
            vm.StartAnimation(target, (sbyte)o[0]); return Exit.Advance;
        }, 0xa4);

        // e9 80021374 / ea 800213a8: the object's x / y scale (+06 / +08) += s16 * 2; +3c bit 28 (redraw, 800215a4).
        Register(static (vm, task, at, o) => { task.SetObject16(6, task.ObjectS16(6) + (o.S16(0) << 1)); task.Set32(0x3c, task.U32(0x3c) | 0x10000000u); vm.Host.Drew(task); return Exit.Advance; }, 0xe9);
        Register(static (vm, task, at, o) => { task.SetObject16(8, task.ObjectS16(8) + (o.S16(0) << 1)); task.Set32(0x3c, task.U32(0x3c) | 0x10000000u); vm.Host.Drew(task); return Exit.Advance; }, 0xea);

        // ---- locals ----
        // b4 80021480: push the operand byte (80021ca0).
        Register(static (vm, task, at, o) => { int sp = task.LocalStack - 1; task.LocalStack = sp; task.Record[0x8e + sp] = o[0]; return Exit.Advance; }, 0xb4);
        // b8 80021494: the local stack byte -= the signed operand.
        Register(static (vm, task, at, o) => { task.LocalStack = task.LocalStack - (sbyte)o[0]; return Exit.Advance; }, 0xb8);
        // e5 80020c20: local = ((rand & ff) * operand byte 2) >> 8.
        Register(static (vm, task, at, o) =>
        {
            var local = Local(task, o[0]); int value = ((vm.Host.Random() & 0xff) * o[1]) >> 8;
            WriteLocal(task, local, value);
            return Exit.Advance;
        }, 0xe5);
        // df 80020db4: local (8001fba4) = operand byte 2.
        Register(static (vm, task, at, o) => { WriteLocal(task, Local(task, o[0]), o[1]); return Exit.Advance; }, 0xdf);
        // bf 8001fee0: +36 = operand byte.
        Register(static (vm, task, at, o) => { task.Set16(0x36, o[0]); return Exit.Advance; }, 0xbf);
        // 9f 800c1ff8: nothing; the cursor advances.
        Register(static (vm, task, at, o) => Exit.Advance, 0x9f);
        // cc 8001fd2c: the local-data window +88 = instruction + s16.
        Register(static (vm, task, at, o) => { task.Window = at + o.S16(0); return Exit.Advance; }, 0xcc);

        // ---- motion registers ----
        // 8a 80021794: stop horizontal motion (+0c, +14, +18 = 0).
        Register(static (vm, task, at, o) => { task.Set32(0xc, 0); task.Set32(0x14, 0); task.Set32(0x18, 0); return Exit.Advance; }, 0x8a);
        // a0 80021958 / a5 80021884: forward speed +18 = / += ((s8 << 4) * (skip+1) * +82) >> 12 << 8, then 80022974.
        Register(static (vm, task, at, o) => { task.Set32(0x18, vm.Speed(task, o[0])); vm.Velocity(task); return Exit.Advance; }, 0xa0);
        Register(static (vm, task, at, o) => { task.Set32(0x18, task.S32(0x18) + vm.Speed(task, o[0])); vm.Velocity(task); return Exit.Advance; }, 0xa5);
        // a1 800219ac: vertical velocity +10 = (speed << 8) / time factor (a travel's own value when +a8 bit 0 and +7c set;
        // no task here carries a travel record).
        Register(static (vm, task, at, o) =>
        {
            RequireNoTravel(task, at);
            int v = vm.Speed(task, o[0]); task.Set32(0x10, (v << 8) / Math.Max(1, task.TimeFactor)); return Exit.Advance;
        }, 0xa1);
        // a6 800218dc: +10 += (((s8 << 4) * (skip+1) * +82) >> 12 << 16) / time factor, unless travelling (+a8 bit 0).
        Register(static (vm, task, at, o) =>
        {
            if ((task.VmWord & 1) != 0) return Exit.Advance;
            int v = (sbyte)o[0] << 4; v *= vm.FrameSkip + 1; v *= task.S16(0x82); if (v < 0) v += 0xfff; v >>= 12;
            task.Set32(0x10, task.S32(0x10) + (v << 16) / Math.Max(1, task.TimeFactor)); return Exit.Advance;
        }, 0xa6);
        // a3 800217a4: gravity +1c from the operand (scaled by +82, the inverse time factor squared and (skip+1)^2).
        Register(static (vm, task, at, o) =>
        {
            RequireNoTravel(task, at);
            int a0 = ((sbyte)o[0] << 6) * task.S16(0x82); if (a0 < 0) a0 += 0xfff; a0 = (a0 >> 12) << 5;
            int inverse = 0x10000 / Math.Max(1, task.TimeFactor), square = inverse * inverse; if (square < 0) square += 0xff;
            int g = a0 * (square >> 8); if (g < 0) g += 0xff; g >>= 8;
            task.Set32(0x1c, g * (vm.FrameSkip + 1) * (vm.FrameSkip + 1)); return Exit.Advance;
        }, 0xa3);
        // a7 800c1f2c: advance, then bit 7: a global pause of (n & 7f) + 1 frames and one tick; else wait (n + 2) ticks
        // scaled by the time factor (at least one).
        Register(static (vm, task, at, o) =>
        {
            task.Cursor = at + 2; int n = o[0];
            if ((n & 0x80) != 0) { vm.GlobalPause = (n & 0x7f) + 1; task.Wait = task.Wait + 1; return Exit.Stop; }
            int ticks = (n + 2) * task.TimeFactor; if (ticks < 0) ticks += 0xff; ticks >>= 8; if (ticks == 0) ticks = 1;
            task.Wait = task.Wait + ticks; return Exit.Stop;
        }, 0xa7);

        // ---- drawing registers ----
        // 91 80020de8 / 92 80020df8: +2b bit 0 (raw texture) clear / set, then the colour applies (8001f6b0).
        Register(static (vm, task, at, o) => { task.Set8(0x2b, task.U8(0x2b) & 0xfe); vm.Host.Drew(task); return Exit.Advance; }, 0x91);
        Register(static (vm, task, at, o) => { task.Set8(0x2b, task.U8(0x2b) | 1); vm.Host.Drew(task); return Exit.Advance; }, 0x92);
        // f1 80020f4c: colour +28..+2a; a model task (+3c mode 2) copies it into its object, a sprite (mode 1) applies it.
        Register(static (vm, task, at, o) =>
        {
            for (int i = 0; i < 3; i++) task.Set8(0x28 + i, o[i]);
            if ((task.U32(0x3c) & 3) == 2) throw new BattleEffectException($"Battle effect f1 on a model task (+3c mode 2) needs its object record; task {task.Name} at 0x{at:x}.");
            if ((task.U32(0x3c) & 3) == 1) vm.Host.Drew(task);
            return Exit.Advance;
        }, 0xf1);
        // f2 80020fc8: colour += signed bytes, each clamped to 0..ff (80021ad8).
        Register(static (vm, task, at, o) =>
        {
            for (int i = 0; i < 3; i++) task.Set8(0x28 + i, Math.Clamp(task.U8(0x28 + i) + (sbyte)o[i], 0, 0xff));
            if ((task.U32(0x3c) & 3) == 2) throw new BattleEffectException($"Battle effect f2 on a model task (+3c mode 2) needs its object record; task {task.Name} at 0x{at:x}.");
            if ((task.U32(0x3c) & 3) == 1) vm.Host.Drew(task);
            if (((task.U32(0x40) >> 13) & 0xf) == 0xf) throw new BattleEffectException($"Battle effect f2 on a mode-15 model task (80021080..800210e0) not implemented; task {task.Name} at 0x{at:x}.");
            return Exit.Advance;
        }, 0xf2);
        // ba 80020f38 -> 80023290: blend mode +3c bits 5..7 = n &amp; 7, +2b bit 1 = (n &amp; 7) != 0; drawing modes 8/9 step the
        // mode down, others apply the drawing (8001f6b0).
        Register(static (vm, task, at, o) =>
        {
            int n = o[0] & 7; uint mode = (task.U32(0x3c) & ~0xe0u) | (uint)n << 5; task.Set32(0x3c, mode);
            task.Set8(0x2b, n != 0 ? task.U8(0x2b) | 2 : task.U8(0x2b) & 0xfd);
            int drawing = (int)((task.U32(0x40) >> 13) & 0xf);
            if (drawing is 8 or 9) { int bits = (int)((mode >> 5) & 7); if (bits != 0) task.Set32(0x3c, (mode & ~0xe0u) | (uint)((bits - 1) & 7) << 5); }
            else vm.Host.Drew(task);
            return Exit.Advance;
        }, 0xba);
        // bb 80020e14: roll +30 += signed operand.
        Register(static (vm, task, at, o) => { task.Set16(0x30, task.U16(0x30) + (sbyte)o[0]); return Exit.Advance; }, 0xbb);
        // b5 80021318: a drawn task (+3c mode != 0) takes scale s8 << 8 (80022000).
        Register(static (vm, task, at, o) => { if ((task.U32(0x3c) & 3) != 0) vm.SetScale(task, (sbyte)o[0] << 8); return Exit.Advance; }, 0xb5);
        // e7 80021340: scale += s16 * 2 (80022000).
        Register(static (vm, task, at, o) => { vm.SetScale(task, (short)(task.S16(0x2c) + (o.S16(0) << 1))); return Exit.Advance; }, 0xe7);
        // be 800c1ba0: a packed frame word: frame (1ff, aliased through the bank's table +60 with 8000h), mirror (200h),
        // flip (400h), hold ((w >> 11) &amp; f) + 1 ticks; the cursor advances 3 and the step stops.
        Register(static (vm, task, at, o) =>
        {
            int word = o.S16(0), ticks = ((word >> 11) & 0xf) + 1, frame = word & 0x1ff;
            ticks *= task.TimeFactor; if (ticks < 0) ticks += 0xff; ticks >>= 8; if (ticks == 0) ticks = 1;
            if ((task.U32(0x3c) & 3) != 1) task.Frame = frame;
            else
            {
                if (word < 0 && frame != 0)
                {
                    if (task.AliasTable < 0) throw new BattleEffectException($"Battle effect be with an aliased frame needs the bank's alias table (+60); task {task.Name} at 0x{at:x}.");
                    frame = task.Code[task.AliasTable + frame - 1];
                }
                uint speed = (task.SpeedWord & ~8u) | (uint)((word >> 6) & 8); task.SpeedWord = speed;
                uint mode = (task.U32(0x3c) & ~8u) | ((((speed >> 3) ^ (speed >> 2)) & 1u) << 3);
                mode = ((word >> 10) & 1) != 0 ? mode | 0x10 : mode & ~0x10u; task.Set32(0x3c, mode);
                vm.SetFrame(task, frame);
            }
            task.Wait = task.Wait + ticks; task.Cursor = at + 3; return Exit.Stop;
        }, 0xbe);
    }

    private Exit Sub(BattleEffectTask task, int at, int sub, Operands operands)
    {
        if (sub < 1 || sub > BattleEffectOpcodes.SubCount) throw new BattleEffectException($"Battle effect sub-opcode {sub:x2} at 0x{at:x} (task {task.Name}) is outside 800b3f04's 1..6b.");
        var handler = Subs[sub] ?? throw Unimplemented(task, at, task.Code[at], sub);
        handler(this, task, at, operands);
        return Exit.Advance;
    }

    /// <summary>80023b84: a child task of <paramref name="parent"/> running the program of <paramref name="header"/>.</summary>
    public BattleEffectTask Spawn(BattleEffectTask parent, byte[] bank, int header)
    {
        var child = new BattleEffectTask { Name = $"{parent.Name}/{header:x}", Parent = parent, Target = parent.Target, Animations = parent.Animations, Primary = parent.Primary, Alternate = parent.Alternate, OnAlternate = parent.OnAlternate, AliasTable = parent.AliasTable, SoundSet = parent.SoundSet };
        foreach (int field in new[] { 0x0, 0x4, 0x8, 0xc, 0x10, 0x14, 0x18 }) child.Set32(field, parent.S32(field));
        child.Set16(0x32, parent.S16(0x32)); child.Set16(0x2c, parent.S16(0x2c)); child.Set16(0x34, parent.U16(0x34)); child.Set16(0x82, parent.S16(0x82));
        child.Set8(0x8d, parent.U8(0xaf));
        child.SpeedWord = parent.SpeedWord & 0x7ff80u | (parent.SpeedWord & 0x44u);
        int type = ((bank[header + 1] >> 0) & 7) + ((bank[header + 1] & 0x40) != 0 ? 8 : 0);
        // 80023440: the header's type (flags >> 8 & 7, +8 with bit 14); type 3 keeps the parent's drawing type. Sprite
        // children (+3c mode 1) are what the battle sprites spawn; other types need their own drawing objects.
        if (type == 3) type = (int)((parent.U32(0x40) >> 13) & 0xf);
        child.Set32(0x40, (uint)type << 13);
        child.Set32(0x3c, (parent.U32(0x3c) & 0x18u) | 0x04000000u | 1u);
        child.Set8(0xb0, 0xff);
        Start(child, bank, header);
        parent.Children.Add(child); Tasks.Add(child); Host.Spawned(child);
        return child;
    }

    /// <summary>8001ce74: release every task <paramref name="parent"/> spawned.</summary>
    public void ReleaseChildren(BattleEffectTask parent)
    {
        foreach (var child in parent.Children) { child.Released = true; child.Cursor = -1; Host.Released(child); }
        parent.Children.Clear();
    }

    /// <summary>800ba768.</summary>
    public void AimJump(BattleEffectTask task)
    {
        int gravity = task.S32(0x1c); if (gravity == 0) throw new BattleEffectException($"Battle effect 89 on {task.Name}: a jump aimed without gravity divides by zero (800ba790).");
        int time = -(task.S32(0x10) * 2 / gravity);
        task.Set32(4, (int)(task.U32(4) & 0xffff0000u)); task.Set32(0, (int)(task.U32(0) & 0xffff0000u)); task.Set32(8, (int)(task.U32(8) & 0xffff0000u));
        int dx = task.S16(0xa0) - task.S16(2), dz = task.S16(0xa4) - task.S16(0xa);
        var arctangent = Arctangent ?? throw new BattleEffectException("The battle effect interpreter needs the kernel arctangent (8004b32c).");
        int heading = -arctangent.Atan2(dz, dx);
        int distance = Xeno.Battling.BattlingMath.SquareRoot0(unchecked((short)dx * (short)dx + (short)dz * (short)dz));
        task.Set32(0x18, time != 0 ? (distance << 16) / time : 0);
        int ground = Terrain == null ? task.S16(0xa2) : Terrain.Ground(task.S16(0xa0), task.S16(0xa2), task.S16(0xa4), task.S32(0x78)).Height;
        int height = task.S16(0xa2) < ground ? task.S16(0xa2) : ground;  // 800ba870..800ba88c: the higher of the two (y down)
        if (time != 0) task.Set32(0x10, task.S32(0x10) + ((height << 16) - task.S32(4)) / time);
        // 800ba59c: heading +32 and the velocity from +18 >> 3 (cos/sin >> 1, >> 8).
        task.Set16(0x32, heading); int speed = task.S32(0x18) >> 3;
        task.Set32(0xc, ((Xeno.Battling.BattlingMath.Cos((short)heading) >> 1) * speed) >> 8);
        task.Set32(0x14, -((Xeno.Battling.BattlingMath.Sin((short)heading) >> 1) * speed) >> 8);
        Motion(task, verticalOnly: true);
    }

    private static void RequireNoTravel(BattleEffectTask task, int at)
    {
        if ((task.VmWord & 1) != 0) throw new BattleEffectException($"Battle effect task {task.Name} at 0x{at:x}: a travelling task (+a8 bit 0) reads its travel record +7c, which is not modelled.");
    }

    /// <summary>The a0/a1/a5 speed term: ((s8 operand &lt;&lt; 4) * (skip + 1) * +82) &gt;&gt; 12 &lt;&lt; 8, rounded toward zero.</summary>
    private int Speed(BattleEffectTask task, byte operand)
    {
        int v = (sbyte)operand << 4; v *= FrameSkip + 1; v *= task.S16(0x82); if (v < 0) v += 0xfff; return (v >> 12) << 8;
    }

    /// <summary>80022974: velocity +0c / +14 from the forward speed +18 and heading +32 (kernel cosine 8003f8cc, sine 8003f8b0).</summary>
    internal void Velocity(BattleEffectTask task)
    {
        int s0 = (task.S32(0x18) >> 4) << 8; s0 /= Math.Max(1, task.TimeFactor);
        int heading = task.S16(0x32);
        task.Set32(0xc, ((Xeno.Battling.BattlingMath.Cos(heading) >> 2) * s0) >> 6);
        task.Set32(0x14, -((Xeno.Battling.BattlingMath.Sin(heading) >> 2) * s0) >> 6);
    }

    /// <summary>80022000: with a drawing object, scale +2c and the object's three scale words; +3c bit 28 (redraw).</summary>
    internal void SetScale(BattleEffectTask task, int scale)
    {
        task.Set16(0x2c, scale); task.SetObject16(6, scale); task.SetObject16(8, scale); task.SetObject16(0xa, scale);
        task.Set32(0x3c, task.U32(0x3c) | 0x10000000u); Host.Drew(task);
    }

    /// <summary>800245d8 for a sprite task: animation n of its set (negative: the alternate set), via
    /// <see cref="BattleEffectTask.Animations"/>, started at its header (80023538).</summary>
    public void StartAnimation(BattleEffectTask task, int animation)
    {
        if (task.Animations == null) throw new BattleEffectException($"Battle effect task {task.Name} restarts animation {animation} but has no animation set (+48/+4c).");
        var (bank, header) = task.Animations(animation);
        task.Animation = animation; task.OnAlternate = animation < 0;
        Start(task, bank, header);
    }
}
