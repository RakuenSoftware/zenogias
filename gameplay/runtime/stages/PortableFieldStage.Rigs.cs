// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battle;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Stages;

public sealed partial class PortableFieldStage
{
    private FieldGearRigs? _gearRigs;
    public FieldGearRigs GearRigs => _gearRigs ??= new FieldGearRigs(_arctangent, MoveImage);

    public new void ActorRig(int actor, int slot, int resource)
    {
        var rig = GearRigSource.Load(resource, ReadFieldFile(0x6bb + resource * 2), ReadFieldFile(0x6ba + resource * 2));
        GearRigs.Bind(actor, slot, resource, rig);
    }

    public new int RigWord(int slot, int offset) => GearRigs.Word(slot, offset);
    public new void RemoveRig(int slot) => GearRigs.Remove(slot);
    public new void PauseRig(int slot) => GearRigs.Pause(slot);
    public new void StartRigAnimation(int slot, int animation) => GearRigs.Start(slot, animation);

    internal GteMatrix RigRecordFrame(int slot, int record) => GearRigs.RecordFrame(slot, record);
    internal GteMatrix? RigRecordFrameIfWritten(int slot, int record) => GearRigs.RecordFrameIfWritten(slot, record);

    private void RigFrame()
    {
        if (_gearRigs == null) return;
        _gearRigs.Frame(_interpreter, this, static (_, _, _) => { });
    }
}
