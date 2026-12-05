// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Field;

/// <summary>
/// The mecha module's Gear slots of a field (801f8670): the one owner of each slot's controller, its root motion and its
/// motion scale, run by the one Gear interpreter every frame. Hosts draw the skeletons; this holds what retail computes.
/// 93 binds an actor to a rig (directory 4 files 0x6ba+2r / 0x6bb+2r through the one rig decoder), fe 3c starts a
/// slot's program, fe 5c pauses or frees it, and 801e72cc reads a record's world frame.
/// </summary>
public sealed class FieldGearRigs
{
    private readonly Dictionary<int, (int Actor, GearController Controller)> _slots = new();
    private readonly Dictionary<int, (int X, int Y, int Z)> _rootMotion = new();
    /// <summary>800b220c: per mecha slot, the motion scale its Gear was set up with (fe 5c 2).</summary>
    private readonly Dictionary<int, int> _scales = new();
    private readonly FieldGearHost _host;
    private readonly GearVm _vm;

    public FieldGearRigs(Xeno.Battling.BattlingArctangent? arctangent, Action<int, int, int, int, int, int> moveImage)
    {
        _host = new FieldGearHost(slot => _slots.TryGetValue(slot, out var rig) ? rig.Controller : null, moveImage);
        _vm = new GearVm(_host) { Arctangent = arctangent!, ConditionValue = GearVm.Distance };
    }

    /// <summary>The field's two ribbons (801e864e..).</summary>
    public GearRibbon[] Ribbons => _host.Ribbons;
    public long Instructions => _vm.Executed;
    public bool Has(int slot) => _slots.ContainsKey(slot);
    public IEnumerable<(int Slot, int Actor, GearController Controller)> Slots { get { foreach (var (slot, rig) in _slots) yield return (slot, rig.Actor, rig.Controller); } }

    /// <summary>93 / fe 5c 2: the slot's controller for <paramref name="rig"/> (801e75c4..801e7948 configure, 801e3534
    /// initialise, +34 = 1, the root's rotation order 1 (8009ec4c)); 800a1270..800a128c keep its motion scale +1c.</summary>
    public GearController Bind(int actor, int slot, int resource, GearRigData rig)
    {
        var controller = new GearController { Skeleton = GearSkeleton.FromRig(rig), Name = $"field rig slot {slot} (actor {actor}, rig {resource} with {rig.Programs.Length} animations)", Slot = slot };
        controller.Programs = rig.Program;
        controller.Configure(rig.Configuration);   // 801e75c4..801e7948: +1c is the configuration's +8 itself
        controller.Initialize();   // 801e3534
        controller.Set8(0x34, 1);
        controller.Skeleton.Set8(0, 6, 1);   // 8009ec4c: the root's rotation order
        _scales[slot] = controller.MotionScale;
        _slots[slot] = (actor, controller);
        return controller;
    }

    /// <summary>93 for a host that reads directory-4 files: the rig of <paramref name="resource"/> (0x6bb+2r models,
    /// 0x6ba+2r animations) bound to the slot.</summary>
    public GearController Bind(int actor, int slot, int resource, Func<int, byte[]> readFile) =>
        Bind(actor, slot, resource, GearRigSource.Load(resource, readFile(0x6bb + resource * 2), readFile(0x6ba + resource * 2)));

    /// <summary>801e8670[slot] +offset: the slot's controller word (a slot without a Gear is a null controller in retail).</summary>
    public int Word(int slot, int offset)
    {
        if (!_slots.TryGetValue(slot, out var rig)) throw new InvalidOperationException($"Gear slot {slot} has no controller (801e8670[{slot}] is empty) for its word +0x{offset:x}.");
        var motion = _rootMotion.GetValueOrDefault(slot);
        return offset switch { 0x128 => motion.X, 0x12c => motion.Y, 0x130 => motion.Z, < GearController.RecordSize - 3 => rig.Controller.S32(offset), _ => throw new InvalidOperationException($"Gear slot {slot}: controller word +0x{offset:x} is not modelled.") };
    }

    /// <summary>801e8030 (fe 5c 1): the slot's Gear is freed (its controller stops).</summary>
    public void Remove(int slot) => _slots.Remove(slot);
    /// <summary>fe 5c 0: the slot's controller byte +0x34 = 0.</summary>
    public void Pause(int slot) { if (_slots.TryGetValue(slot, out var rig)) rig.Controller.Set8(0x34, 0); }

    /// <summary>801e8330(slot, 0, animation): +35 = 0 and the program starts (801e35d0). For an empty slot (801f8670[slot]
    /// null) retail's +35 store goes through the null pointer to kernel RAM byte 0x35 (801e8360) and 801e836c starts
    /// nothing; the runtime starts nothing.</summary>
    public void Start(int slot, int animation)
    {
        if (!_slots.TryGetValue(slot, out var rig)) return;
        rig.Controller.Set8(0x35, 0);
        _vm.Start(rig.Controller, animation);
    }

    /// <summary>801e72cc(matrix, slot, record): an empty controller leaves the caller's whole matrix unwritten
    /// (801e72e8). A present controller writes the same record frame as <see cref="RecordFrame"/>; a refused lookup
    /// never manufactures an identity or a previous rig frame.</summary>
    public bool TryWriteRecordFrame(int slot, int record, ref GteMatrix frame)
    {
        if (RecordFrameIfWritten(slot, record) is not { } written) return false;
        frame = written;
        return true;
    }

    /// <summary>The helper's write, or no write. Unlike a return-value-only lookup this preserves the distinction
    /// between an absent controller and a matrix whose rotation or translation happens to contain zero.</summary>
    public GteMatrix? RecordFrameIfWritten(int slot, int record) => _slots.ContainsKey(slot) ? RecordFrame(slot, record) : null;

    /// <summary>801e72cc(matrix, slot, record): record 0's +0c (the root's drawing matrix), or it composed with record n's +2c
    /// (8004931c). An empty slot leaves the caller's matrix unwritten (801e72e8), which is refused.</summary>
    public GteMatrix RecordFrame(int slot, int record)
    {
        if (!_slots.TryGetValue(slot, out var rig)) throw new GearProgramException($"801e72cc: rig slot {slot} is empty (801f8670[{slot}]); retail leaves the caller's matrix unwritten.");
        var s = rig.Controller.Skeleton;
        if ((uint)record >= (uint)s.Count) throw new GearProgramException($"801e72cc: rig slot {slot} has {s.Count} skeleton records; record {record} asked.");
        var m = s.Matrix(0, 0x0c);
        if (record != 0) Xeno.Battling.BattlingMath.Compose(m, s.Matrix(record, 0x2c), out m);
        return new(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22, m.Tx, m.Ty, m.Tz);
    }

    /// <summary>
    /// One field frame of the slots. The actor draw pass (80075b44, at 80076418..80076454 for an actor whose +58 has bit
    /// 40h, the rigged ones) hands each rig its actor's place: the controller's ground +60 = the actor's y (+26), the root's
    /// x / z (+5c / +64) = the actor's (+22 / +2a); later in the frame (8007554c -> 8007520c -> 801e7d14) each controller
    /// updates (801e36bc: 801e7298 stands the root on +60 unless +36, the tracks, the program 801e39f0). The root's
    /// translation before the run less the one after is the frame's root motion (801e7e24..801e7e70 / 801e7f0c..801e7f60:
    /// +0x128 / +0x12c / +0x130). <paramref name="posed"/> receives each slot after its run.
    /// </summary>
    public void Frame(FieldInterpreter? vm, IFieldHost host, Action<int, int, GearController>? posed = null)
    {
        foreach (var (slot, (actor, controller)) in _slots)
        {
            Sync(vm, host, actor, controller);
            if (host.TryActorPosition(actor, out var place))
            {
                controller.Set16(0x60, (short)(place.Y >> 16));
                controller.Skeleton.Set32(0, GearSkeleton.Translation, (short)(place.X >> 16));
                controller.Skeleton.Set32(0, GearSkeleton.Translation + 8, (short)(place.Z >> 16));
            }
            Update(slot, controller, 1);
            posed?.Invoke(slot, actor, controller);
        }
    }

    /// <summary>801e7d14's update of every slot outside a field (the Gear merchant draws the module's Gear by 801e7d14 with its
    /// own tick count): each controller runs <paramref name="ticks"/> (801e36bc) and keeps its root motion.</summary>
    public void Frame(int ticks) { foreach (var (slot, (_, controller)) in _slots) Update(slot, controller, ticks); }

    /// <summary>801e36bc for one slot, the root's translation before the run less the one after kept as its root motion
    /// (801e7e24..801e7e70: +0x128 / +0x12c / +0x130).</summary>
    private void Update(int slot, GearController controller, int ticks)
    {
        int Root(int axis) => controller.Skeleton.S32(0, GearSkeleton.Translation + 4 * axis);
        int x = Root(0), y = Root(1), z = Root(2);
        _vm.Frame(controller, ticks, 0);
        _rootMotion[slot] = (unchecked(x - Root(0)), unchecked(y - Root(1)), unchecked(z - Root(2)));
    }

    /// <summary>80076300..80076414, the draw pass for an actor whose script entity +4 has bit 2000h (a rig): +4a bit 0 set
    /// when the entity is stopped (+0 bit 10000h), its material +14 has 200002h or +4 has 800h, else clear; +34 = 0 when
    /// the field entity's +58 has bit 20h, else 1; unless +4 has 20000h the root's heading +56 = the entity's +108 + c00h,
    /// otherwise the entity's +108 and +106 = the root's heading - c00h (the Gear turns its actor); 800763f0..80076414: the
    /// motion scale +1c = entity +f4 * [800b220c + n*4] >> 12, n the rig actor's ordinal, whose controller 801f8670[n] the
    /// pass also uses (the slot here: rig actors pair with their slots), the table written by fe 5c 2 (800a1280..800a128c);
    /// 80076458: +4 bit 200h clears.</summary>
    private void Sync(FieldInterpreter? vm, IFieldHost host, int actor, GearController controller)
    {
        if (vm is null || (uint)actor >= (uint)vm.Entities.Length) return;
        var entity = vm.Entities[actor]; var state = host.Actor(actor);
        if ((entity.ObjectFlags & 0x40) == 0 || (entity.Flags4 & 0x2000) == 0) return;   // 80075c0c / 80075c64: not drawn as a rig
        int flags = controller.U16(0x4a);
        bool held = (entity.Flags0 & 0x10000) != 0 || (state.Material & 0x200002) != 0 || (entity.Flags4 & 0x800) != 0;
        controller.Set16(0x4a, held ? flags | 1 : flags & 0xfffe);
        controller.Set8(0x34, (entity.ObjectFlags & 0x20) != 0 ? 0 : 1);
        if ((entity.Flags4 & 0x20000) == 0) controller.Skeleton.Set16(0, GearSkeleton.Rotation + 2, state.Direction108 + 0xc00);
        else { ushort heading = (ushort)(controller.Skeleton.U16(0, GearSkeleton.Rotation + 2) - 0xc00); state.Direction108 = heading; state.Direction106 = heading; }
        controller.MotionScale = (short)(state.ScaleX * _scales.GetValueOrDefault(controller.Slot) >> 12);
        entity.Flags4 &= ~0x200u;
    }

    /// <summary>The field's answers to the Gear interpreter.</summary>
    private sealed class FieldGearHost(Func<int, GearController?> slots, Action<int, int, int, int, int, int> move) : IGearHost
    {
        /// <summary>1a (field copy 801e44e4, the battle's 800abc08): MoveImage 8004495c on the field's one VRAM.</summary>
        public void MoveImage(int x, int y, int width, int height, int toX, int toY) => move(x, y, width, height, toX, toY);
        public (int Triangle, int Height) Ground(int x, int y, int z, int hint) => throw new GearProgramException("A field Gear's ground follow / goal height needs the mecha module's ground lookup, not yet traced.");
        /// <summary>801e3c6c / 801e7298: the field copy stands on the controller's own s16 +60, which the actor draw pass writes
        /// from the rig's actor each frame (80076418..80076424).</summary>
        public int LandingGround(GearController controller, int x, int z) => controller.S16(0x60);
        public int FollowGround(GearController controller, int x, int y, int z) => controller.S16(0x60);
        public int Random() => throw new GearProgramException("A field Gear's random branch (35) needs the field's kernel random, not yet wired.");
        /// <summary>801dc040: 1b and 1c are the loop's continuation 801e5974 in the field copy.</summary>
        public bool HasScreenSlots => false;
        /// <summary>801e5fd0 / 801e5974: the field copy passes record 6 and 3f (no hit display).</summary>
        public void HitCue() { }
        /// <summary>801e5fa8: the field copy stops the emitter and passes an enabled record 3/4 (no start).</summary>
        public void StartEmitter(GearController controller, int index, int mode, byte[] data, int offset) { }
        /// <summary>The field copy's timeline records (801e5d44, table 801dc208): 1 (801e5de4) and 5 (801e5fc4) only pass their
        /// records (no effect spawn, no sound); 2 (801e5df0) sets one of the field's two ribbons (801e864e..); 8 (801e6004)
        /// starts reactions on the other mecha slots (801e8330 / 801e8394 over 801f8670 by the +10a mask; see case 8).</summary>
        public void TimelineEvent(GearController controller, int type, byte[] data, int offset)
        {
            switch (type)
            {
                case 1 or 5: return;
                case 2:
                {
                    int n = data[offset + 3];
                    if (data[offset + 4] == 0) { if (n >= Ribbons.Length) throw new GearProgramException($"Field rig {controller.Name}: ribbon {n} switched off past the field's two (801e5f74 writes outside them)."); Ribbons[n].Width = 0; return; }
                    if (n >= Ribbons.Length) return;
                    var r = Ribbons[n];
                    r.Owner = data[offset + 5] != 0 ? -1 : controller.Slot; r.Bone = data[offset + 6];
                    for (int i = 0; i < 3; i++) { r.Colour[i] = data[offset + 7 + i] << 4; r.Offset[i] = (short)(data[offset + 0xa + i * 2] | data[offset + 0xb + i * 2] << 8); }
                    r.Width = data[offset + 0x10] | data[offset + 0x11] << 8;
                    return;
                }
                case 8:
                {
                    // 801e6004: for each of the eight mecha slots (801f8670) whose bit is set in the program's mask +10a, that
                    // holds a controller, with record +5 (the animation) above 0, a reaction starts: 801e8394 (the source's
                    // animation, unless the slot is the first of the mask) or 801e8330 (its own). The choice reads the
                    // halfword at 0x50($sp) of 801e5d44's frame (801e6014), which nothing in the frame's call tree writes
                    // (801e36bc's 801e7298, 801dc848 / 801dc5c0, 801ddbf8 and 801e39f0 leave that word alone, and 801e7d14
                    // calls only the leaf 8003f8cc before them): what earlier calls of 8007520c left there. It never
                    // matters: the mask is 801f863c at the program's start (801e36a0), which only 801e8330 (801e835c, = a1)
                    // and 801e8394 (801e83d4) write, and every caller outside case 8 passes a1 = 0 (fe 3c 8008b1b0, the Gear
                    // actor animation 800822dc, the rig load 800a2520), so no field program has a mask bit and no reaction
                    // starts. A set bit would be a state retail never reaches; it is refused.
                    int mask = controller.U16(0x10a);
                    for (int slot = 0; slot < 8; slot++)
                        if ((mask >> slot & 1) != 0 && slots(slot) != null && data[offset + 5] > 0)
                            throw new GearProgramException($"Field rig {controller.Name}: timeline record 8 at 0x{offset:x} starts a reaction on mecha slot {slot} (mask {mask:x}), whose kind 801e6014 reads from 801e5d44's never-written stack halfword 0x50($sp).");
                    return;
                }
                default: throw new GearProgramException($"Field rig {controller.Name}: timeline record type {type} at 0x{offset:x} (field copy 801e5d44 table 801dc208) is not modelled yet.");
            }
        }
        /// <summary>The field's two ribbons (801e864e.., the field copy of 800d330a).</summary>
        public readonly GearRibbon[] Ribbons = [new(), new()];
    }
}
