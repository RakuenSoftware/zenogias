using System;
using System.Collections.Generic;
using Godot;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// The field's Gear rig bodies (the mecha module's slots): 93 binds an actor to a rig (directory 4 files 0x6ba+2r and
/// 0x6bb+2r through the one rig decoder and the one rig builder), fe 3c starts a slot's program, and every field frame
/// the one Gear interpreter runs each slot's controller and the bones show its skeleton.
/// </summary>
public sealed partial class XenoFieldHost
{
    private readonly Dictionary<int, (int Actor, GearController Controller, Node3D Body)> _rigs = new();
    private GearVm? _gearVm;
    private GearVm Gears => _gearVm ??= new GearVm(new FieldGearHost()) { Arctangent = Arctangent, ConditionValue = GearVm.Distance };

    public void ActorRig(int actor, int slot, int resource)
    {
        var rig = GearRigSource.Load(resource, ReadFieldFile(0x6bb + resource * 2), ReadFieldFile(0x6ba + resource * 2));
        string id = actor.ToString();
        // One bank per rig resource: fe 5c gives an actor another rig in its slot.
        string bank = "gear." + resource.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!Scene.RigBanks.ContainsKey((id, bank)) && Scene.PrepareRigBank(id, bank, GearRigScene.Build(rig, Scene)) != Error.Ok || Scene.ActivateRig(Scene.RigBanks[(id, bank)]) != Error.Ok)
            throw new InvalidOperationException($"Field actor {actor} cannot take rig {resource}.");
        Scene.Rigs[id].Visible = true;
        var controller = new GearController { Skeleton = GearSkeleton.FromRig(rig), Name = $"field rig slot {slot} (actor {actor}, rig {resource} with {rig.Programs.Length} animations)", Slot = slot };
        controller.Programs = rig.Program;
        controller.MotionScale = (int)Math.Round(rig.Scale * 4096);
        controller.Set8(0x34, 1);
        controller.Skeleton.Set8(0, 6, 1);   // 8009ec4c: the root's rotation order
        _rigs[slot] = (actor, controller, Scene.Rigs[id]);
    }

    /// <summary>801e8670[slot] +offset: the slot's controller word (a slot without a Gear is a null controller in retail).</summary>
    public int RigWord(int slot, int offset)
    {
        if (!_rigs.TryGetValue(slot, out var rig)) throw new InvalidOperationException($"Gear slot {slot} has no controller (801e8670[{slot}] is empty) for its word +0x{offset:x}.");
        var motion = _rootMotion.GetValueOrDefault(slot);
        return offset switch { 0x128 => motion.X, 0x12c => motion.Y, 0x130 => motion.Z, < GearController.RecordSize - 3 => rig.Controller.S32(offset), _ => throw new InvalidOperationException($"Gear slot {slot}: controller word +0x{offset:x} is not modelled.") };
    }
    private readonly Dictionary<int, (int X, int Y, int Z)> _rootMotion = new();
    /// <summary>801e8030 (fe 5c 1): the slot's Gear is freed (its controller stops; the body stays until the next rig).</summary>
    public void RemoveRig(int slot) => _rigs.Remove(slot);
    /// <summary>fe 5c 0: the slot's controller byte +0x34 = 0.</summary>
    public void PauseRig(int slot) { if (_rigs.TryGetValue(slot, out var rig)) rig.Controller.Set8(0x34, 0); }

    public void StartRigAnimation(int slot, int animation)
    {
        if (!_rigs.TryGetValue(slot, out var rig)) throw new GearProgramException($"Field rig slot {slot} has no rig body (93).");
        rig.Controller.Set8(0x35, 0);
        Gears.Start(rig.Controller, animation);
    }

    /// <summary>801e72cc(matrix, slot, record): the world frame of a rig slot's skeleton record (0 the root drawing matrix,
    /// n composed with record n's +2c), as the actor and anchor node the engine follows; the anchor is bound once.</summary>
    public (string Actor, string Anchor) RigRecordAnchor(int slot, int record)
    {
        if (!_rigs.TryGetValue(slot, out var rig)) throw new GearProgramException($"Field rig slot {slot} has no rig body (801f8670[{slot}] is empty).");
        if ((uint)record >= (uint)rig.Controller.Skeleton.Count) throw new GearProgramException($"Field rig slot {slot} has {rig.Controller.Skeleton.Count} skeleton records; record {record} asked.");
        string actor = Id(rig.Actor), anchor = GearRigScene.RecordAnchor(record);
        var bound = Scene.BindAttachmentAnchor(actor, anchor, out _);
        if (bound != Error.Ok) throw new InvalidOperationException($"Field rig slot {slot} record {record}: the engine has no anchor {anchor} on actor {actor} ({bound}).");
        return (actor, anchor);
    }

    /// <summary>The bound slots for reports: slot, actor, controller.</summary>
    public IEnumerable<(int Slot, int Actor, GearController Controller)> RigSlots { get { foreach (var (slot, rig) in _rigs) yield return (slot, rig.Actor, rig.Controller); } }
    public long GearInstructions => _gearVm?.Executed ?? 0;

    /// <summary>One field frame of the rigs: each controller's update and run, then its pose on the bones.</summary>
    public void RigFrame()
    {
        foreach (var (slot, (_, controller, body)) in _rigs)
        {
            // 801e7e24..801e7e70 / 801e7f0c..801e7f60: the root's translation before the run (+0x11c..+0x124) less the one
            // after it is the frame's root motion (+0x128 / +0x12c / +0x130).
            int Root(int axis) => controller.Skeleton.S32(0, GearSkeleton.Translation + 4 * axis);
            int x = Root(0), y = Root(1), z = Root(2);
            Gears.Frame(controller, 1, 0);
            _rootMotion[slot] = (unchecked(x - Root(0)), unchecked(y - Root(1)), unchecked(z - Root(2)));
            GearRigScene.Pose(body, controller.Skeleton);
        }
    }

    /// <summary>The field's answers to the Gear interpreter.</summary>
    private sealed class FieldGearHost : IGearHost
    {
        public (int Triangle, int Height) Ground(int x, int y, int z, int hint) => throw new GearProgramException("A field Gear's ground follow / goal height needs the mecha module's ground lookup, not yet traced.");
        /// <summary>801e3c6c: the field copy lands on the controller's own s16 +60 (its writer is not yet traced).</summary>
        public int LandingGround(GearController controller, int x, int z) => controller.S16(0x60);
        public int FollowGround(GearController controller, int x, int y, int z) => controller.S16(0x60);
        public int Random() => throw new GearProgramException("A field Gear's random branch (35) needs the field's kernel random, not yet wired.");
    }
}
