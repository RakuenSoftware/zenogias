using System;

namespace Xeno.Battle;

/// <summary>Controller clones and releases (15 800ab898, 16 800abb48, 17 800abbb8; 800af180, 800af270, 800a9ff0): a clone
/// takes a sub-tree of its Gear's skeleton as a separate controller in slots 13h..1eh, and gives it back when it ends.</summary>
public sealed partial class GearVm
{
    partial void RegisterClones()
    {
        // 15 800ab898: a clone of this controller in the first free slot from 13h; the sub-tree at skeleton record (s16
        // operand) moves to it (800af180); with an argument other than ffh the clone starts that animation of its programs.
        Set(0x15, (c, f) =>
        {
            int record = f.S16();
            var clone = Clone(c);
            clone.Slot = Host.AddGear(clone);
            if ((uint)record >= (uint)c.Skeleton.Count) throw new GearProgramException($"Gear {c.Name} 15 at 0x{f.Start:x}: skeleton record {record} of {c.Skeleton.Count}.");
            MoveSubtree(c.Skeleton, clone.Skeleton, record);
            if (f.Argument != 0xff) Start(clone, f.Argument, Host.Targets, clone);
        });
        // 16 800abb48: the shown records go back to the owner (+21, 800af270), this controller is released (800a9ff0), the
        // owner starts the argument's animation unless ffh; the run leaves without storing its cursor.
        Set(0x16, (c, f) =>
        {
            var owner = Host.Gear(c.U8(0x21)) ?? throw new GearProgramException($"Gear {c.Name} 16 at 0x{f.Start:x}: its owner slot {c.U8(0x21)} has no controller.");
            int count = c.Skeleton.Count;
            for (int r = 1; r < count; r++)
                if (c.Skeleton.U8(r, 7) != 0) { c.Skeleton.Set8(r, 7, 0); owner.Skeleton.Set8(r, 7, 1); }
            Release(c.Slot);
            if (f.Argument != 0xff) Start(owner, f.Argument, Host.Targets, owner);
            f.Left = true;
        });
        // 17 800abbb8: this controller is released (800a9ff0) and the run leaves.
        Set(0x17, (c, f) => { Release(c.Slot); f.Left = true; });
    }

    /// <summary>800ab8e0..800abb04: the record copied (11ch bytes) with +3c ffffh, +98 -1, +40 / +58 0, +5c ffh, +90 -1, +62 0,
    /// +a8 / +ac none, +39 6bh, no program (+10 = 0), owner +21 = this slot, +10d / +10e 0; the skeleton copied record by
    /// record, parents within the copy, every record hidden (+7 = 0), rotation and translation tracks none, the scale
    /// track shared (+78 kept).</summary>
    private static GearController Clone(GearController c)
    {
        var s = c.Skeleton;
        var copy = new GearSkeleton(s.Count) { Rig = s.Rig };
        Array.Copy(s.Records, copy.Records, s.Records.Length);
        Array.Copy(s.Parents, copy.Parents, s.Parents.Length);
        for (int r = 0; r < s.Count; r++) { copy.Set8(r, 7, 0); copy.Tracks[r, 2] = s.Tracks[r, 2]; }
        var clone = new GearController
        {
            Skeleton = copy, Name = $"{c.Name} clone", Programs = c.Programs, Program = c.Program, Cursor = -1, Bundle = c.Bundle,
            ConditionResume = c.ConditionResume, TimerResume = c.TimerResume, LandingResume = c.LandingResume, CallReturn = c.CallReturn,
            TimelineData = c.TimelineData, TimelineStart = c.TimelineStart, Animation = c.Animation, Emitters = c.Emitters,
        };
        Array.Copy(c.Record, clone.Record, GearController.RecordSize);
        clone.Set16(0x3c, 0xffff); clone.Set16(0x98, -1); clone.Set16(0x40, 0); clone.Set16(0x58, 0); clone.Set8(0x5c, 0xff);
        clone.Set16(0x90, -1); clone.Set8(0x62, 0); clone.Set8(0x39, 0x6b); clone.Set8(0x21, c.Slot);
        clone.Set8(0x10d, 0); clone.Set8(0x10e, 0);
        return clone;
    }

    /// <summary>800af180(pool, record, from, to): the record is hidden in <paramref name="from"/> (+7 = 0) and shown in
    /// <paramref name="to"/> (+7 = 1), its tracks in <paramref name="from"/> are released; then each record whose parent it
    /// is, in order.</summary>
    private void MoveSubtree(GearSkeleton from, GearSkeleton to, int record)
    {
        from.Set8(record, 7, 0); to.Set8(record, 7, 1);
        for (int channel = 0; channel < 3; channel++)
            if (from.Tracks[record, channel] is { } t) { TrackPool.Free(t); from.Tracks[record, channel] = null; }
        for (int r = 1; r < from.Count; r++) if (from.Parents[r] == record) MoveSubtree(from, to, r);
    }

    /// <summary>800a9ff0(slot): a slot's controller is released: every track of its skeleton returns to the pool (800a2acc,
    /// 800a2bb8 ffh); a combatant's own controller (not a clone slot 13h..1eh) also gives back its bundle (800b0060); the slot
    /// empties. For a party slot (below 3) its slots 2n+0dh and 2n+0eh are released too.</summary>
    public void Release(int slot)
    {
        if (Host.Gear(slot) is { } c)
        {
            var s = c.Skeleton;
            for (int r = 0; r < s.Count; r++)
                for (int channel = 0; channel < 3; channel++)
                    if (s.Tracks[r, channel] is { } t) { TrackPool.Free(t); s.Tracks[r, channel] = null; }
            if ((uint)(slot - 0x13) >= 0xc && c.Bundle != null) { Host.ReleaseBundle(c); c.Set8(0x63, 0); c.Bundle = null; }
            c.Cursor = -1;
            Host.RemoveGear(slot);
        }
        if (slot < 3) { Release(slot * 2 + 0xd); Release(slot * 2 + 0xe); }
    }
}
