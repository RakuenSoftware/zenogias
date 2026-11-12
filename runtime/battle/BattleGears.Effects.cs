using System;
using Xeno.Battling;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>The Gear timeline's effect records (type 1, 800ae34c -> 800afb4c): a battle effect task spawned on the one
/// effect interpreter at a point of a Gear's skeleton, optionally following it (800afc68).</summary>
public sealed partial class BattleGears
{
    /// <summary>The battle's effect interpreter (the playback's), where the timeline's effects run.</summary>
    public BattleEffectVm? Effects;
    /// <summary>The common effect bank (frame set 8006be10: its data at 8006be20, directory 44).</summary>
    public SpriteBank? CommonSet;

    /// <summary>
    /// 800ae34c: record (14h bytes) +3 effect n, +4 result mask (800b12d0 of the first target) and bit 80h (n from the
    /// combatant's entity, not traced), +5 skeleton record, +6..+a point, +c ground mode (bit 80h: from the first target's
    /// Gear, or its home without one; 1 the controller's +60, 2 the arena point +4dc's ground), +d heading absolute, +e
    /// heading (else + the root's +56 + 400h), +10 scale (times +1c &gt;&gt; 8), +12 frame set (0 common 8006be10, else the bundle's
    /// 8005a474), +13 follow the bone.
    /// </summary>
    private void TimelineEffect(GearController c, byte[] data, int at)
    {
        if ((data[at + 4] & 0x80) != 0) throw new GearProgramException($"Gear {c.Name}: timeline effect at 0x{at:x} takes its number from the combatant's entity (800ccde9 + slot*170h), not yet traced.");
        int effect = data[at + 3];
        if (GearVm.TraceGear) Console.WriteLine($"GTRACE effect {c.Name} records={c.Skeleton.Count} target={FirstTarget()} bytes={Convert.ToHexString(data, at, 0x14)}");
        var source = c; int home = -1;
        if ((data[at + 0xc] & 0x80) != 0)
        {
            int first = FirstTarget();
            if (Gear(first) is { } targetGear) source = targetGear; else home = first;
        }
        var matrix = Frame(source, data[at + 5]);
        if (home >= 0) { var h = Home(home); matrix.Tx = h.X & 0xffff; matrix.Ty = h.Y & 0xffff; matrix.Tz = h.Z & 0xffff; }
        var point = BattlingMath.ApplyShort(matrix, S16(data, at + 6), S16(data, at + 8), S16(data, at + 0xa), true);
        short x = (short)point.X, y = (short)point.Y, z = (short)point.Z;
        switch (data[at + 0xc] & 0x7f)
        {
            case 1: y = c.S16(0x60); break;
            case 2:
            {
                x = (short)ArenaWord(0x4dc); y = (short)ArenaWord(0x4de); z = (short)ArenaWord(0x4e0);
                int triangle = _terrain.Scan(x, z);
                y = (short)_terrain.PlaneHeight(triangle, x, y, z);
                break;
            }
        }
        int heading = data[at + 0xd] != 0 ? S16(data, at + 0xe) : c.Skeleton.S16(0, GearSkeleton.Rotation + 2) + S16(data, at + 0xe) + 0x400;
        int scale = S16(data, at + 0x10) * c.S16(0x1c) >> 8;
        var set = data[at + 0x12] != 0 ? Effects?.BoundSet ?? throw new GearProgramException($"Gear {c.Name}: timeline effect from frame set 8005a474 before anything was bound there (05's bundle, a cast).") : CommonSet ?? throw new GearProgramException("The common effect bank (8006be10) is not connected to the Gears.");
        if (!Passes(FirstTarget(), data[at + 4])) return;
        var effects = Effects ?? throw new GearProgramException("The Gears have no effect interpreter (80023fd8).");
        // 800afb4c: the task, its heading (80021fe0), view (800223b0) and scale (80022000).
        var task = effects.SpawnFree(set, effect, x, y, z, $"gear {c.Name} effect {effect}", data[at + 0x12] != 0 ? effects.FrameSetRecord : effects.CommonSetRecord);
        effects.SetHeading(task, (short)heading); effects.Direction(task, (short)heading); effects.SetScale(task, (short)scale);
        if (data[at + 0x13] == 0) return;
        // 800afc68 (installed by 8001cd6c before the task's own tick): each frame the point of the bone, its y the
        // controller's +60 when +c is set.
        int record = data[at + 5], px = S16(data, at + 6), py = S16(data, at + 8), pz = S16(data, at + 0xa), ground = data[at + 0xc];
        task.Follow = t =>
        {
            var m = Frame(c, record);
            var p = BattlingMath.ApplyShort(m, px, py, pz, true);
            int fy = ground != 0 ? c.S16(0x60) : p.Y;
            t.Set32(0, p.X << 16); t.Set32(4, fy << 16); t.Set32(8, p.Z << 16);
        };
    }

    /// <summary>The drawing matrix of a skeleton record: record 0's +0c, else it composed with the record's +2c (8004931c).</summary>
    private static BattlingMatrix Frame(GearController c, int record)
    {
        var s = c.Skeleton; var root = s.Matrix(0, 0x0c);
        if (record == 0) return root;
        // Retail (800ae42c / 800afc9c) indexes the skeleton block (80031bdc, count*7ch) without a bound: a record past it reads
        // the battle heap after the block, which is not modelled.
        if (record >= s.Count) throw new GearProgramException($"Gear {c.Name}: skeleton record {record} of {s.Count}: retail reads {(record - s.Count) * GearSkeleton.RecordSize:x}h bytes past the skeleton's heap block (80031bdc), the battle heap is not modelled.");
        BattlingMath.Compose(root, s.Matrix(record, 0x2c), out var composed);
        return composed;
    }

    private int FirstTarget() { int first = 0; while (first < 13 && ((Targets >> first) & 1) == 0) first++; return first; }
    private static short S16(byte[] data, int at) => (short)(data[at] | data[at + 1] << 8);
}
