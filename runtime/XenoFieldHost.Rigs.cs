// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Godot;
using Xeno.Battle;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The field's Gear rig bodies (the mecha module's slots): 93 binds an actor to a rig (directory 4 files 0x6ba+2r and
/// 0x6bb+2r through the one rig decoder and the one rig builder), fe 3c starts a slot's program, and every field frame
/// the one Gear interpreter runs each slot's controller and the bones show its skeleton.
/// </summary>
public sealed partial class XenoFieldHost
{
    private readonly Dictionary<int, Node3D> _rigBodies = new();
    private FieldGearRigs? _gearRigs;
    /// <summary>The field's Gear slots (the one owner, shared with every host): controllers, root motion, motion scales.</summary>
    public FieldGearRigs GearRigs => _gearRigs ??= new FieldGearRigs(Arctangent, MoveImage);

    public void ActorRig(int actor, int slot, int resource)
    {
        var timing = LoadTimings.Measure("rig_source");
        var rig = GearRigSource.Load(resource, ReadFieldFile(0x6bb + resource * 2), ReadFieldFile(0x6ba + resource * 2)); timing.Dispose();
        string id = actor.ToString();
        // One bank per rig resource: fe 5c gives an actor another rig in its slot.
        string bank = "gear." + resource.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!Scene.RigBanks.ContainsKey((id, bank)) && Scene.PrepareRigBank(id, bank, GearRigScene.Build(rig, Scene)) != Error.Ok || Scene.ActivateRig(Scene.RigBanks[(id, bank)]) != Error.Ok)
            throw new InvalidOperationException($"Field actor {actor} cannot take rig {resource}.");
        Scene.Rigs[id].Visible = true;
        GearRigs.Bind(actor, slot, resource, rig);
        _rigBodies[slot] = Scene.Rigs[id];
    }

    public int RigWord(int slot, int offset) => GearRigs.Word(slot, offset);
    public void RemoveRig(int slot) { GearRigs.Remove(slot); _rigBodies.Remove(slot); }
    public void PauseRig(int slot) => GearRigs.Pause(slot);
    public void StartRigAnimation(int slot, int animation) => GearRigs.Start(slot, animation);

    /// <summary>801e72cc(matrix, slot, record): the world frame of a rig slot's skeleton record (0 the root drawing matrix,
    /// n composed with record n's +2c), as the actor and anchor node the engine follows; the anchor is bound once.</summary>
    public (string Actor, string Anchor) RigRecordAnchor(int slot, int record)
    {
        var found = default((int Slot, int Actor, GearController Controller)?);
        foreach (var entry in GearRigs.Slots) if (entry.Slot == slot) found = entry;
        if (found is not { } rig) throw new GearProgramException($"Field rig slot {slot} has no rig body (801f8670[{slot}] is empty).");
        if ((uint)record >= (uint)rig.Controller.Skeleton.Count) throw new GearProgramException($"Field rig slot {slot} has {rig.Controller.Skeleton.Count} skeleton records; record {record} asked.");
        string actor = Id(rig.Actor), anchor = GearRigScene.RecordAnchor(record);
        var bound = Scene.BindAttachmentAnchor(actor, anchor, out _);
        if (bound != Error.Ok) throw new InvalidOperationException($"Field rig slot {slot} record {record}: the engine has no anchor {anchor} on actor {actor} ({bound}).");
        return (actor, anchor);
    }

    private int RigRecordCount(int slot)
    {
        foreach (var entry in GearRigs.Slots) if (entry.Slot == slot) return entry.Controller.Skeleton.Count;
        return 0;
    }

    public Xeno.Field.GteMatrix RigRecordFrame(int slot, int record) => GearRigs.RecordFrame(slot, record);
    public Xeno.Field.GteMatrix? RigRecordFrameIfWritten(int slot, int record) => GearRigs.RecordFrameIfWritten(slot, record);

    /// <summary>The bound slots for reports: slot, actor, controller.</summary>
    public IEnumerable<(int Slot, int Actor, GearController Controller)> RigSlots => GearRigs.Slots;
    public long GearInstructions => _gearRigs?.Instructions ?? 0;

    /// <summary>One field frame of the rigs (<see cref="FieldGearRigs.Frame"/>); each slot's pose shows on its bones, and the
    /// models drawn on a rig record follow it.</summary>
    public void RigFrame()
    {
        GearRigs.Frame(Interpreter, this, (slot, _, controller) => { if (_rigBodies.TryGetValue(slot, out var body)) GearRigScene.Pose(body, controller.Skeleton); });
        PresentRigRecords();
    }

    private readonly HashSet<int> _rigRecordsPending = new(), _onRigRecords = new();

    /// <summary>
    /// fe c5's rig record (script entity +0x128 = slot &lt;&lt; 12 | record): the draw pass (80074bf4..80074c68) makes the actor's
    /// model matrix the record's world frame (801e72cc) composed with the actor's own matrix (8004931c), so the actor's
    /// place and turn are taken in the record's frame: the actor node goes under the record's anchor (its own transform kept
    /// as the local one); 0xffff puts it back in the field. A record of an empty slot (retail composes the matrix 801e72cc
    /// left unwritten) waits for its rig and is reported.
    /// </summary>
    private void PresentRigRecords()
    {
        if (_rigRecordsPending.Count == 0) return;
        foreach (int actor in new List<int>(_rigRecordsPending))
        {
            ushort record = Actor(actor).RigRecord; string id = Id(actor);
            if (record == 0xffff)
            {
                if (_onRigRecords.Remove(actor) && Scene.ParentActor(id, "") != Error.Ok) throw new InvalidOperationException($"Field actor {actor} cannot return to the field from its rig record.");
                _rigRecordsPending.Remove(actor); continue;
            }
            // The engine needs an attachment only for a model that will draw. Native sprites bypass the model
            // transform pass (80074ad0); hidden models are rejected at 80075040 after the native matrix lookup.
            // Defer that presentation binding rather than resolving unused (possibly out-of-range) hidden records.
            // Keep it pending so showing the model retries the strict anchor lookup with the current rig.
            if (Interpreter is { } vm && (vm.Entities[actor].ObjectFlags & 0x60) != 0) continue;
            int slot = record >> 12;
            if (!GearRigs.Has(slot)) { Report($"rigrecord{actor}", $"rig_record actor={actor} record={record:x4} reason=\"its rig slot {slot} is empty (801e72cc leaves the matrix unwritten)\""); continue; }
            // 801e72cc (801e72f0..801e7314) has no bound check: record n composes the skeleton's base (+4) + n * 7ch + 2ch, so
            // a record past the rig's count reads the bytes after its records (a field that rebinds the slot to a smaller rig
            // while the actors that named the larger one's records are still shown, until the script switches them off).
            // That matrix is not modelled: the actor waits (undrawn) for a rig with that record and is reported.
            int count = RigRecordCount(slot);
            if ((record & 0xfff) >= count)
            { Report($"rigrecord{actor}", $"rig_record actor={actor} record={record:x4} reason=\"slot {slot}'s rig has {count} records (801e72cc reads past them)\""); continue; }
            var (parent, anchor) = RigRecordAnchor(slot, record & 0xfff);
            var placed = Scene.ParentActor(id, parent, anchor);
            if (placed != Error.Ok) throw new InvalidOperationException($"Field actor {actor}: the engine cannot draw it on rig record {record:x4} ({placed}).");
            _onRigRecords.Add(actor); _rigRecordsPending.Remove(actor);
            GD.Print($"XENO_FIELD_DRAWING rig_record actor={actor} record={record:x4} on={parent}/{anchor}");
        }
    }
}
