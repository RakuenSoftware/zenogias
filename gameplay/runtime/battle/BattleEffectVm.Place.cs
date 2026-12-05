// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battle;

/// <summary>The positioning switch of kernel bc (800202f4, n &gt;= 80h): case n &amp; 3f through table 800185a8 makes a
/// point (s16 x, y, z); unless the case cleared it, a camera-space drawing (+3c bit 24) takes it into view space through
/// the frame's view matrix 8004fbb8 (80049d3c); with n bit 6 the point becomes the destination +a0/+a2/+a4, otherwise the position (whole units).</summary>
public sealed partial class BattleEffectVm
{
    private void Place(BattleEffectTask task, int at, int n)
    {
        int kind = n & 0x3f; bool transform = (task.U32(0x3c) & 0x01000000u) != 0;
        BattleEffectTask Need(BattleEffectTask? sprite, string what) => sprite ?? throw new BattleEffectException($"Battle effect bc {n:x2} at 0x{at:x} (task {task.Name}) reads {what}, which is empty.");
        (int X, int Y, int Z) Whole(BattleEffectTask s) => (s.S16(2), s.S16(6), s.S16(0xa));
        (int, int, int) point;
        switch (kind)
        {
            // 80020740: the target's (+74) place; 80020610 -> 80020744: the actor's (800c3e1c).
            case 0: point = Whole(Need(task.Target, "its target (+74)")); break;
            case 1: point = Whole(Need(Actor, "the actor (800c3e1c)")); break;
            // 8002076c: the mean of the targets' 16.16 places (800d363c), whole parts.
            case 2: point = Mean(task, at, n, false); break;
            // 8002081c: halfway between the actor and the task (16.16 sums, halved toward zero, whole parts).
            case 3:
            {
                var actor = Need(Actor, "the actor (800c3e1c)");
                static int Half(int sum) => (sum + (int)((uint)sum >> 31)) >> 17;
                point = (Half(actor.S32(0) + task.S32(0)), Half(actor.S32(4) + task.S32(4)), Half(actor.S32(8) + task.S32(8)));
                break;
            }
            // 800208c4: the mean of the targets' and the task's places.
            case 4: point = Mean(task, at, n, true); break;
            // 800205d4 / 800205e8: the eye / target controller's place (8006f99c / 8006f9ac), whole parts.
            case 6: case 7:
            {
                var camera = Camera ?? throw new BattleEffectException($"Battle effect bc {n:x2} at 0x{at:x} (task {task.Name}) reads a camera controller but the interpreter has no battle camera.");
                var c = kind == 6 ? camera.EyeController : camera.TargetController;
                point = (c.X >> 16, c.Y >> 16, c.Z >> 16); break;
            }
            // 80020620 / 80020628 / 80020630: the target's subgroup 1 / 2 / 3; 80020638: the parent's subgroup n - 0ah;
            // 80020730: the actor's subgroup n - 18h.
            case 9: point = Anchor(task, at, n, Need(task.Target, "its target (+74)"), 1); break;
            case 8: point = Anchor(task, at, n, Need(task.Target, "its target (+74)"), 2); break;
            case 0xa: point = Anchor(task, at, n, Need(task.Target, "its target (+74)"), 3); break;
            case >= 0xb and <= 0x11: point = Anchor(task, at, n, Need(task.Parent, "its parent (+70)"), kind - 0xa); break;
            case >= 0x19 and <= 0x1f: point = Anchor(task, at, n, Need(Actor, "the actor (800c3e1c)"), kind - 0x18); break;
            // 800204bc / 800204f4 / 8002054c / 8002058c: the target's place raised by +36, by +36 - (+36 - +38) / 2, by +38,
            // by +38 - +38 / 2; 8002047c..800204b4: the same four of the actor.
            case >= 0x12 and <= 0x15: point = Raised(Need(task.Target, "its target (+74)"), kind - 0x12); break;
            case >= 0x20 and <= 0x23: point = Raised(Need(Actor, "the actor (800c3e1c)"), kind - 0x20); break;
            // 8002044c: the parent's place, untransformed (if the parent already ended and 8001d034 cleared +70, PS1 reads 0 from address 0).
            case 0x16: point = task.Parent is { } parent ? Whole(parent) : (0, 0, 0); transform = false; break;
            // 800203e8: the screen centre against the GTE offset ((a0h - OFX) * 2, (70h - OFY) * 2) at the task's z.
            case 0x17: point = ((0xa0 - GeomOffset.X) * 2, (0x70 - GeomOffset.Y) * 2, task.S16(0xa)); transform = false; break;
            // 80020428: the task's own place, untransformed; 800203b0 / 800203cc first set / clear the kernel task's
            // bit 30 (+14), which keeps it from its parent's release (8001ce74).
            case 0x18: point = Whole(task); transform = false; break;
            case 0x24: task.KeepOnRelease = true; point = Whole(task); transform = false; break;
            case 0x25: task.KeepOnRelease = false; point = Whole(task); transform = false; break;
            // 8002033c: the combatant's home, x / z of its battle record (800c3eb0 + 1ch * slot + 0eh / 10h), y 0.
            case 0x26: { var (x, z) = Host.Home(task.Slot); point = (x, 0, z); break; }
            default: throw new BattleEffectException($"Battle effect bc {n:x2} at 0x{at:x} (task {task.Name}): case {kind:x} of 800185a8 leaves the point unset.");
        }
        var (px, py, pz) = point;
        if (transform)
        {
            // 80020a2c..80020a70: a camera-space drawing (+3c bit 24) takes the point into view space: the frame's view
            // matrix 8004fbb8 (800bb9d4: LookAt of the drawn eye and target, the shake 800c354c in its translation),
            // 80049d3c (MVMVA, IR saturated to s16) plus the translation, each a halfword.
            var camera = Camera ?? throw new BattleEffectException($"Battle effect bc {n:x2} at 0x{at:x} (task {task.Name}) places a camera-space drawing but the interpreter has no battle camera.");
            var view = camera.View(); var shake = camera.ShakeOffset;
            short Row(short a, short b, short c) => (short)Math.Clamp(((long)a * (short)px + (long)b * (short)py + (long)c * (short)pz) >> 12, -0x8000, 0x7fff);
            px = (short)(Row(view.M11, view.M12, view.M13) + view.TX + shake.X);
            py = (short)(Row(view.M21, view.M22, view.M23) + view.TY + shake.Y);
            pz = (short)(Row(view.M31, view.M32, view.M33) + view.TZ + shake.Z);
        }
        if ((n & 0x40) != 0) { SetDestination(task, px, py, pz); return; }
        task.Set32(0, (short)px << 16); task.Set32(4, (short)py << 16); task.Set32(8, (short)pz << 16);
    }

    private (int, int, int) Mean(BattleEffectTask task, int at, int n, bool withTask)
    {
        long x = 0, y = 0, z = 0; int count = 0;
        foreach (var target in Targets) { x += target.S32(0); y += target.S32(4); z += target.S32(8); count++; }
        if (withTask) { x += task.S32(0); y += task.S32(4); z += task.S32(8); count++; }
        if (count == 0) throw new BattleEffectException($"Battle effect bc {n:x2} at 0x{at:x} (task {task.Name}): the target list 800d363c is empty (a division by zero).");
        int X = unchecked((int)x) / count, Y = unchecked((int)y) / count, Z = unchecked((int)z) / count;
        return (X >> 16, Y >> 16, Z >> 16);
    }

    /// <summary>80020650..80020728: subgroup <paramref name="group"/> of the sprite's current frame (object +34 x, y bytes;
    /// x negated when the sprite faces mirrored, +ac bit 2; scaled by its +2c) added to its whole place.</summary>
    private static (int, int, int) Anchor(BattleEffectTask task, int at, int n, BattleEffectTask sprite, int group)
    {
        // A Gear target has no 2D sprite (+3c & 3 != 1); retail 80020674 skips the subgroup offset, so fall back to its whole place.
        if ((sprite.U32(0x3c) & 3) != 1) return (sprite.S16(2), sprite.S16(6), sprite.S16(0xa));
        var groups = sprite.FrameSet?.Subgroups(sprite.Frame) ?? new (int, int, int)[8];
        int x = groups[group].X, y = groups[group].Y;
        if ((sprite.SpeedWord & 4) != 0) x = -x;
        int scale = sprite.S16(0x2c);
        int dx = x * scale; if (dx < 0) dx += 0xfff; dx >>= 12;
        int dy = y * scale; if (dy < 0) dy += 0xfff; dy >>= 12;
        return ((short)(dx + sprite.S16(2)), (short)(dy + sprite.S16(6)), sprite.S16(0xa));
    }

    private static (int, int, int) Raised(BattleEffectTask sprite, int which)
    {
        int y = sprite.S16(6), top = sprite.U16(0x36), side = sprite.U16(0x38);
        int lift = which switch
        {
            0 => top,
            1 => top - (top - side) / 2,
            2 => side,
            _ => side - (side >> 1),
        };
        return (sprite.S16(2), (short)(y - lift), sprite.S16(0xa));
    }
}
