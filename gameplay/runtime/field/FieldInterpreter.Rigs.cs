// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The field's Gear rig slots (the mecha module's controllers 801e8670[slot]): 93 makes an actor a rig body in the next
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
    /// <summary>800b234a (s16): the word the field frame hands the mecha module each frame (80077b08 -> 801e738c); 0x40 at
    /// field entry (80070688), fe ce writes it.</summary>
    public short FrameWord = 0x40;
}

public sealed partial class FieldInterpreter
{
    public readonly FieldRigSlots Rigs = new();

    private void RegisterRigs()
    {
        // 93 800a1364: the running actor becomes a rig body: +58 = (+58 & f07f) | 200; 80076ac0 (actor, 0, the field's
        // model data, 0, 0, 80h, 1) and 800a0c94 set its model (the host's rig body); +00 |= 100h, +58 &= ~20h,
        // +04 = (+04 | 2000h) & ~800h (-801h); the next slot (800b2264) takes resource * 2 (800b21dc), its byte 800b225f = 0,
        // +12c bits 13..15 = slot & 7; the count advances.
        Register(0x93, static vm =>
        {
            var rigs = vm.Rigs; int slot = rigs.Count;
            if (slot >= FieldRigSlots.Capacity) throw vm.Error($"93 takes rig slot {slot}; the mecha module has {FieldRigSlots.Capacity}");
            // 800a1498: the slot's byte 800b225f + slot = 0 lies on the count 800b2264 itself from slot 5 on.
            if (slot >= 5) throw vm.Error($"93 takes rig slot {slot}: retail's byte 800b225f + {slot} clears the slot count 800b2264");
            int resource = vm.ImmediateOrVariable(1);
            var entity = vm.Entity;
            entity.ObjectFlags = (ushort)((entity.ObjectFlags & 0xf07f) | 0x200);
            vm.Host.ActorRig(vm.Actor, slot, resource);
            vm.Advance(3);
            entity.Flags0 |= 0x100;
            entity.ObjectFlags = (ushort)(entity.ObjectFlags & ~0x20);
            entity.Flags4 = (entity.Flags4 | 0x2000) & ~0x800u;   // 800a1458: and with -0x801, that is ~0x800 (bit 0 kept)
            rigs.Resource[slot] = resource * 2; rigs.State[slot] = 0;
            entity.Flags12C = (entity.Flags12C & 0xffff1fffu) | (uint)(slot & 7) << 13;
            rigs.Count = slot + 1;
        });
        // fe af (8008800c): the world frame of rig slot (+2) record (+4) (801e72cc, flagged operands 8009cf78 / 8009cfbc on flags
        // byte +c) becomes the rotation and translation (80049efc / 80049f8c); the point (+6, +8, +a; 8009d000 / 8009d044 /
        // 8009d088) goes through it (8004a54c: MVMVA, IR1..IR3 saturated to s16) and the three results are stored in the
        // variables named by the u16s at +d, +f, +11 (800acdb8, 800a3074); 19 bytes.
        Register(0x1af, static vm =>
        {
            int flags = vm.U8(0xc);
            var written = vm.Host.RigRecordFrameIfWritten(vm.Operand(2, flags, 0x80), vm.Operand(4, flags, 0x40));
            int x = vm.Operand(6, flags, 0x20), y = vm.Operand(8, flags, 0x10), z = vm.Operand(10, flags, 0x08);
            // 8008800c clears the stack matrix's translation (80088028..80088030: sp+24..sp+2c) but never initialises its
            // rotation (sp+10..sp+21); an empty slot (801e72cc: 801f8670[slot] == 0 branches to 801e7368) writes nothing.
            // 8004a54c is MVMVA 4a480012 (TR + RT * V0, IR saturated), so the result is TR = (0, 0, 0) plus RT * point,
            // RT being whatever older calls left 0x78..0x64 below the interpreter run's sp (8007554c > 800739c0 >
            // 8008110c > 800a2030 > 800a1ec8 > fe dispatcher 800869b8 > 8008800c). The stores that reach those words are
            // callee-save spills and stack arguments of the handlers and start-up calls that ran before (8009e574's
            // s0..s2 and 80076ac0's arguments under 16 / 800a08b8, 80079288's s0..s2 under a7 / 8009f5f4, 80042ddc /
            // 8004b694 under 80075910 and 800a732c): RAM-dependent residue, never a matrix. Field 537 entry 0 (field
            // 520's exit) reaches this: actor 14 skips its 93 there and actors 4..11 place their sprites (fe 1c, the only
            // readers of these variables) on rig slot 0's records. The defined part is kept and the undefined rotation
            // contributes nothing: every point gives the cleared translation (0, 0, 0), exact for the origin (actor 4).
            var point = written is { } frame ? PsxGte.RotTransShort(frame, x, y, z) : default;   // (0, 0, 0)
            vm.Set(vm.U16(0xd), point.X); vm.Set(vm.U16(0xf), point.Y); vm.Set(vm.U16(0x11), point.Z);
            vm.Advance(0x13);
        });
        // fe 46 (8008ae5c): byte +2 zero sets the running entity's +4 bit 20000h, otherwise clears it; 3 bytes. With the bit
        // a rig actor's Gear turns the actor (80076300..) and its motion comes from its slot's root motion (80082158).
        Register(0x146, static vm =>
        {
            if (vm.U8(2) == 0) vm.Entity.Flags4 |= 0x20000; else vm.Entity.Flags4 &= ~0x20000u;
            vm.Advance(3);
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
        // fe 5c 800a0fd8: another rig in the running actor's slot (+0x12c bits 13..15). It waits while 800adb2c is set or the
        // disc reader is busy (8008a558). Mode 0: the slot's controller +0x34 = 0. Mode 1: the slot's Gear is freed
        // (801e8030); the resource is the operand of the instruction after it (800acdec(5), the fe 5c 2 that follows):
        // 800b21dc[slot] = resource * 2 and directory 4 files 0x6ba / 0x6bb + resource * 2 are read; the frame yields.
        // Mode 2: once the read is done (80028a60(1)) the slot's Gear is built from them (801e742c; its operand is not read
        // again) and +4 |= 0x2000; the frame yields. +4 loses 0x2000 first in every mode. The wait undoes the fe dispatcher's
        // advance (800a1028); any other mode leaves it, one byte past the fe (as fe ca does).
        Register(0x15c, static vm =>
        {
            if (vm.Host.MusicStreaming || vm.Host.DiscBusy) { vm.Yielded = true; return; }
            var entity = vm.Entity; int slot = (int)(entity.Flags12C >> 13) & 7;
            entity.Flags4 &= ~0x2000u;
            switch (vm.U8(2))
            {
                case 0: vm.Host.PauseRig(slot); vm.Advance(3); break;
                case 1:
                    vm.Host.RemoveRig(slot);
                    vm.Rigs.Resource[slot] = vm.ImmediateOrVariable(6) * 2;
                    vm.Advance(3); break;
                case 2:
                    vm.Host.ActorRig(vm.Actor, slot, vm.Rigs.Resource[slot] / 2);
                    entity.Flags4 |= 0x2000;
                    vm.Advance(5); break;
                default: vm.Advance(1); break;   // 800a10a0 / 800a10b4 -> 800a133c: other modes only yield; the fe dispatcher's advance (800869d0) stays: the PC is on the sub-opcode
            }
            vm.Yielded = true;
        });
        // fe ca mode (800a0ee8): the running actor's rig slot (+0x12c bits 13..15), +4 loses 0x2000. Mode 0: the slot's
        // controller +0x34 = 0; mode 1: the slot's Gear is freed (801e8030) and 800b2264 counts one slot fewer; both 3 bytes.
        // Other modes leave the PC one past the fe byte (the dispatcher's advance). The frame yields.
        Register(0x1ca, static vm =>
        {
            var entity = vm.Entity; int slot = (int)(entity.Flags12C >> 13) & 7;
            entity.Flags4 &= ~0x2000u;
            switch (vm.U8(2))
            {
                case 0: vm.Host.PauseRig(slot); vm.Advance(3); break;
                case 1: vm.Host.RemoveRig(slot); vm.Rigs.Count--; vm.Advance(3); break;
                default: vm.Advance(1); break;   // the fe dispatcher's own advance (800869b8) stays: the PC is on the sub-opcode
            }
            vm.Yielded = true;
        });
    }
}
