using System;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>The dry run's host: the recording host with the disc's directory-4 files (as XenoFieldHost reads them) and the
/// field's Gear slots run by the one shared owner (<see cref="FieldGearRigs"/>), as the real host runs them.</summary>
internal sealed class DryRunHost : UnboundFieldHost, IFieldHost
{
    public required Func<int, byte[]> FieldFile { get; init; }
    public FieldGearRigs Rigs { get; }

    public DryRunHost(Xeno.Battling.BattlingArctangent arctangent, int party0, int party1, int party2) : base(party0, party1, party2)
    {
        Atan2 = arctangent.Atan2;
        Rigs = new FieldGearRigs(arctangent, MoveImage);
    }

    public override byte[] ReadFieldFile(int number) { base.ReadFieldFile(number); return FieldFile(number); }
    public override void ActorRig(int actor, int slot, int resource) { base.ActorRig(actor, slot, resource); Rigs.Bind(actor, slot, resource, ReadFieldFile); }
    public override int RigWord(int slot, int offset) => Rigs.Word(slot, offset);
    public override void RemoveRig(int slot) { base.RemoveRig(slot); Rigs.Remove(slot); }
    public override void PauseRig(int slot) { base.PauseRig(slot); Rigs.Pause(slot); }
    public override void StartRigAnimation(int slot, int animation) { base.StartRigAnimation(slot, animation); Rigs.Start(slot, animation); }
    public GteMatrix RigRecordFrame(int slot, int record) => Rigs.RecordFrame(slot, record);
}
