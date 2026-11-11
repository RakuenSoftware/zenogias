namespace Xeno.Field;

/// <summary>
/// The field's Gear rig slots (the mecha module's controllers 801f8670[slot]): 93 makes an actor a rig body in the next
/// slot, fe 3c starts a slot's Gear program. The programs run on the one Gear interpreter (<c>Xeno.Battle.GearVm</c>)
/// through the host.
/// </summary>
public sealed class FieldRigSlots
{
    public const int Capacity = 8;
    /// <summary>800b2264: slots taken this field.</summary>
    public int Count;
    /// <summary>800b21dc[slot]: the rig's file offset (resource * 2 from file 0x6ba); 800b21e4[slot]: the animation the
    /// slot starts with when the rigs load (800a24c4) and the last one fe 3c started; 800b225f[slot] (cleared by 93).</summary>
    public readonly int[] Resource = new int[Capacity], Animation = new int[Capacity];
    public readonly byte[] State = new byte[Capacity];
}

public sealed partial class FieldInterpreter
{
    public readonly FieldRigSlots Rigs = new();

    private void RegisterRigs()
    {
        // 93 800a1364: the running actor becomes a rig body: +58 = (+58 & f07f) | 200; 80076ac0 (actor, 0, the field's
        // model data, 0, 0, 80h, 1) and 800a0c94 set its model (the host's rig body); +00 |= 100h, +58 &= ~20h,
        // +04 = (+04 | 2000h) & ~801h; the next slot (800b2264) takes resource * 2 (800b21dc), its byte 800b225f = 0,
        // +12c bits 13..15 = slot & 7; the count advances.
        Register(0x93, static vm =>
        {
            var rigs = vm.Rigs; int slot = rigs.Count;
            if (slot >= FieldRigSlots.Capacity) throw vm.Error($"93 takes rig slot {slot}; the mecha module has {FieldRigSlots.Capacity}");
            int resource = vm.ImmediateOrVariable(1);
            var entity = vm.Entity;
            entity.ObjectFlags = (ushort)((entity.ObjectFlags & 0xf07f) | 0x200);
            vm.Host.ActorRig(vm.Actor, slot, resource);
            vm.Advance(3);
            entity.Flags0 |= 0x100;
            entity.ObjectFlags = (ushort)(entity.ObjectFlags & ~0x20);
            entity.Flags4 = (entity.Flags4 | 0x2000) & ~0x801u;
            rigs.Resource[slot] = resource * 2; rigs.State[slot] = 0;
            entity.Flags12C = (entity.Flags12C & 0xffff1fffu) | (uint)(slot & 7) << 13;
            rigs.Count = slot + 1;
        });
        // fe 3c 8008b180: once the startup scripts have run (800adb1c) slot (+2) starts animation (+4) (801e8330: +35 = 0,
        // target 0, 801e35d0 = the field copy of 800aa934) and 800b21e4[slot] keeps it.
        Register(0x13c, static vm =>
        {
            if (vm.Started)
            {
                int slot = vm.ImmediateOrVariable(2), animation = vm.ImmediateOrVariable(4);
                if ((uint)slot >= FieldRigSlots.Capacity) throw vm.Error($"fe 3c names rig slot {slot}");
                vm.Host.StartRigAnimation(slot, animation);
                vm.Rigs.Animation[slot] = animation;
            }
            vm.Advance(6);
        });
    }
}
