// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>Root motion of the Gear interpreter: the root's angular and linear velocity/acceleration that 800aad54
/// integrates every update, its position, turn and goal (battle overlay addresses; the field mecha module's copies are
/// the same code).</summary>
public sealed partial class GearVm
{
    /// <summary>Kernel ratan2 8004b32c (75); from the boot executable.</summary>
    public Xeno.Battling.BattlingArctangent? Arctangent;

    partial void RegisterMotion()
    {
        // 41 800acc24: turn the root (record 0) to its rotation + the three s16 operands over `argument` updates
        // (800adf1c); the frame's flags become -1, so a following wait yields this frame.
        Set(0x41, (c, f) =>
        {
            int dx = f.U16(), dy = f.U16(), dz = f.U16();
            f.Flags = -1;
            var s = c.Skeleton;
            Turn(s, 0, f.Argument, (short)(s.U16(0, GearSkeleton.Rotation) + dx), (short)(s.U16(0, GearSkeleton.Rotation + 2) + dy), (short)(s.U16(0, GearSkeleton.Rotation + 4) + dz));
        });
        // 42/43 800acc98: face the goal (+88..+8c): yaw ratan2(-dx, -dz) of the goal minus the root; 42 also pitches by
        // ratan2(dy, SquareRoot0(dx*dx + dz*dz)), 43 keeps pitch 0 (and ignores dy); nothing when the goal is the root;
        // then the root turns over `argument` updates (800adf1c, roll 0) and the frame's flags become -1.
        Handler face = (c, f) =>
        {
            var s = c.Skeleton; var arctangent = Arctangent ?? throw new GearProgramException("Gear 42/43 need the kernel arctangent table (ratan2 8004b32c).");
            int dx = c.S16(0x88) - s.S32(0, GearSkeleton.Translation), dy = c.S16(0x8a) - s.S32(0, GearSkeleton.Translation + 4), dz = c.S16(0x8c) - s.S32(0, GearSkeleton.Translation + 8);
            int pitch = 0;
            if (f.Opcode == 0x43) dy = 0;
            else pitch = arctangent.Atan2(dy, Root(unchecked(dx * dx + dz * dz)));
            int yaw = arctangent.Atan2(-dx, -dz);
            if (dx == 0 && dy == 0 && dz == 0) return;
            f.Flags = -1;
            Turn(s, 0, f.Argument, (short)pitch, (short)yaw, 0);
        };
        Set(0x42, face); Set(0x43, face);
        // 44 800acd64 / 45 800acd8c: angular velocity +70..+74 = / += the operands; 46 800acdcc: its acceleration +76..+7a.
        Set(0x44, static (c, f) => { for (int axis = 0; axis < 3; axis++) c.Set16(0x70 + axis * 2, f.U16()); });
        Set(0x45, static (c, f) => { for (int axis = 0; axis < 3; axis++) c.Set16(0x70 + axis * 2, c.U16(0x70 + axis * 2) + f.U16()); });
        Set(0x46, static (c, f) => { for (int axis = 0; axis < 3; axis++) c.Set16(0x76 + axis * 2, f.U16()); });
        // 48 800ace34: +36 = argument.
        Set(0x48, static (c, f) => c.Set8(0x36, f.Argument));
        // 49 800ace3c: the root position (+5c..+64) = the s16 operands.
        Set(0x49, static (c, f) => { for (int axis = 0; axis < 3; axis++) c.Skeleton.Set32(0, GearSkeleton.Translation + axis * 4, f.S16()); });
        // 4b 800ad020 / 4c 800ad048: root velocity +7c..+80 = / += the operands; 4d 800ad088 / 4e 800ad0b0: its
        // acceleration +82..+86 = / +=.
        Set(0x4b, static (c, f) => { for (int axis = 0; axis < 3; axis++) c.Set16(0x7c + axis * 2, f.U16()); });
        Set(0x4c, static (c, f) => { for (int axis = 0; axis < 3; axis++) c.Set16(0x7c + axis * 2, c.U16(0x7c + axis * 2) + f.U16()); });
        Set(0x4d, static (c, f) => { for (int axis = 0; axis < 3; axis++) c.Set16(0x82 + axis * 2, f.U16()); });
        Set(0x4e, static (c, f) => { for (int axis = 0; axis < 3; axis++) c.Set16(0x82 + axis * 2, c.U16(0x82 + axis * 2) + f.U16()); });
        // 50 800ad230: +58 = 0 and the goal +88..+8c = the operands.
        Set(0x50, static (c, f) => { c.Set16(0x58, 0); for (int axis = 0; axis < 3; axis++) c.Set16(0x88 + axis * 2, f.U16()); });
        // 75 800ade60: jump to the instruction + s16 when the root's heading (+56, 12 bits) equals the direction from the
        // goal to the root (ratan2 8004b32c of the x and z differences, 12 bits).
        Set(0x75, (c, f) =>
        {
            int offset = f.S16(); var s = c.Skeleton;
            var arctangent = Arctangent ?? throw new GearProgramException("Gear 75 needs the kernel arctangent table (ratan2 8004b32c).");
            int angle = arctangent.Atan2(s.S32(0, GearSkeleton.Translation) - c.S16(0x88), s.S32(0, GearSkeleton.Translation + 8) - c.S16(0x8c));
            if ((angle & 0xfff) == (s.U16(0, GearSkeleton.Rotation + 2) & 0xfff)) f.Cursor = f.Start + offset;
        });
    }

    /// <summary>
    /// 800adf1c(pool, record, ticks, x, y, z): below two ticks the rotation is set at once (+54..+58, rotation dirty +05 =
    /// 1); otherwise, unless it is already there, the record's rotation track (+70, or a new one from the pool 800a2330)
    /// becomes kind 3 (linear over ticks: +00 1, +01 0, +02 3, +03 fe, start +04..+08 the current rotation, delta
    /// +0a..+0e the shortest turn to the target (12 bits, -800h..7ffh), elapsed +10 0, ticks +12).
    /// </summary>
    public void Turn(GearSkeleton s, int record, int ticks, short x, short y, short z)
    {
        int at = GearSkeleton.Rotation;
        if (ticks < 2) { s.Set16(record, at, x); s.Set16(record, at + 2, y); s.Set16(record, at + 4, z); s.Set8(record, 5, 1); return; }
        if (s.S16(record, at) == x && s.S16(record, at + 2) == y && s.S16(record, at + 4) == z) return;
        var track = s.Track(record, 0) ?? TrackPool.Allocate();
        if (track == null) return;   // the pool is exhausted (800a2330 returns 0)
        s.Tracks[record, 0] = track;
        track.Set8(0, 1); track.Set8(1, 0); track.Set8(2, 3); track.Set8(3, 0xfe);
        int[] target = [x, y, z];
        for (int axis = 0; axis < 3; axis++)
        {
            int current = s.S16(record, at + axis * 2);
            track.Set16(4 + axis * 2, current);
            int delta = (target[axis] - current) & 0xfff; if (delta >= 0x800) delta -= 0x1000;
            track.Set16(0xa + axis * 2, delta);
        }
        track.Set16(0x10, 0); track.Set16(0x12, ticks);
    }
}
