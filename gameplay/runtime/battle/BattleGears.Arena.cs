// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>
/// The arena as Gear slot 1fh (800d33e4). The battle start (directory 12 file 2 at 801e4000) sets it up from the arena's
/// model resource: 800a8bf0(1fh, flags c4h, resource, resource) (801e72f0..801e7310: flag 40h keeps the configuration's
/// motion scale and skips the rig's own programs, flag 4 its texture upload, which the arena's loader made), the parts'
/// places from part 4 (801e7364..801e73a4: record n+1 +5c/+60/+64 = s16 x, y, z, +52 the presentation mode), then
/// 800aa898 / 800aa934 with the program table at the arena configuration + u32 +514 (801e73f8..801e7488: a resource
/// container whose part 0 is the pose table and parts 1.. the programs; animation 0 starts). The Gear frame (800a9d88)
/// runs it with the combatants' controllers every battle frame, so its programs animate the arena: 1a VRAM moves step
/// texture frames (arena 18's smoke and fire, arena 8), 1b its screen slots, 1d its parts' tracks (arena 20).
/// </summary>
public sealed partial class BattleGears
{
    /// <summary>800d33e4: the arena's controller slot.</summary>
    public const int ArenaSlot = 0x1f;

    /// <summary>801e72d0..801e7488 with the arena's model resource (<paramref name="model"/>, five parts) and configuration.</summary>
    public GearController SetUpArena(byte[][] model)
    {
        var controller = ArenaController(model, _arena);
        Controllers[ArenaSlot] = controller;
        Vm.Start(controller, 0);   // 800aa934 (801e7484)
        return controller;
    }

    /// <summary>800a8bf0(1fh, c4h, ...) and 800aa898 for the arena: the controller before its animation 0 starts.</summary>
    public static GearController ArenaController(byte[][] model, byte[] configuration)
    {
        if (model.Length != 5) throw new GearProgramException($"The arena's model resource has {model.Length} parts; 800a8bf0 reads five (801e7310).");
        var links = model[2]; int parts = 0;
        while (parts * 4 + 4 <= links.Length && BinaryPrimitives.ReadInt16LittleEndian(links.AsSpan(parts * 4)) != -2) parts++;
        var skeleton = new GearSkeleton(parts + 1);
        for (int part = 0; part < parts; part++)
        {
            int record = part + 1, at = part * 8;
            if (at + 8 > model[4].Length) throw new GearProgramException($"Arena part {part} has no place in part 4 ({model[4].Length} bytes; 801e7368 reads 8 per part).");
            short parent = BinaryPrimitives.ReadInt16LittleEndian(links.AsSpan(part * 4 + 2));
            skeleton.Parents[record] = parent >= 0 ? parent + 1 : -1;
            for (int axis = 0; axis < 3; axis++) skeleton.Set32(record, GearSkeleton.Translation + axis * 4, BinaryPrimitives.ReadInt16LittleEndian(model[4].AsSpan(at + axis * 2)));
            skeleton.Set16(record, 0x52, BinaryPrimitives.ReadUInt16LittleEndian(model[4].AsSpan(at + 6)));
            skeleton.Set8(record, 4, 1); skeleton.Set8(record, 5, 1);
        }
        for (int record = 0; record < skeleton.Count; record++) skeleton.Set8(record, 7, 1);
        skeleton.Set8(0, 6, 1);   // 8009ec4c: the root's rotation order
        var controller = new GearController { Skeleton = skeleton, Name = "arena", Slot = ArenaSlot };
        var programs = ArenaPrograms(configuration);
        controller.Programs = animation => (uint)animation < (uint)programs.Length && programs[animation].Length > 0 ? programs[animation] : null;
        // 800a8bf0 with flag 40h: the configuration record (part 3, entry 0) without the arena's scale (800a90ec).
        controller.Configure(ResourceContainer.Split(model[3])[0]);
        // 800a9400..800a941c: +34 = 1 for a slot from 0bh on.
        controller.Set8(0x34, 1);
        controller.Initialize();   // 800aa898 (801e7470)
        return controller;
    }

    /// <summary>The arena configuration's program table (u32 +514, relative to the configuration): parts 1.. of the
    /// container are animations 0.. (part 0 is the pose table).</summary>
    public static byte[][] ArenaPrograms(byte[] configuration)
    {
        if (configuration.Length < 0x518) throw new GearProgramException($"The arena configuration is {configuration.Length} bytes; 801e7428 reads its +514.");
        int at = BinaryPrimitives.ReadInt32LittleEndian(configuration.AsSpan(0x514));
        if (at < 0x518 || at + 8 > configuration.Length) throw new GearProgramException($"The arena configuration's program table +514 = 0x{at:x} lies outside its {configuration.Length} bytes.");
        var parts = ResourceContainer.Split(configuration[at..]);
        if (parts.Length < 2) throw new GearProgramException($"The arena's program table holds {parts.Length} parts; animation 0 (800aa934) is part 1.");
        return parts[1..];
    }
}
