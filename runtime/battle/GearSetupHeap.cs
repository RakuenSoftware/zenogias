using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>
/// The heap blocks one Gear set-up takes (800a8bf0, the battle's and the boarding's), in its order, on the battle's
/// <see cref="KernelHeap"/>:
/// <list type="number">
/// <item>800a8c8c: the controller, 11ch bytes (mode 0).</item>
/// <item>800a8e50: the model (resource part 1, up to part 2) copied from the top (mode 1), relocated by 8002c3e8.</item>
/// <item>8009eba8 (800a8ed0): the object table, 4 bytes per object (the model's u32 +0).</item>
/// <item>8009ec4c: the skeleton, 7ch per record (the links of resource part 2 while their object index is below the count
/// or ffffh, plus the root); then per record with an object: 8002cb54 its two GPU packet buffers, twice the object's
/// +34 (object record model +10h + 38h * n), and 8002c8cc (with the set-up's packet mode 2) the object's +30 bytes once
/// per object (its +0 bit 0 marks it given).</item>
/// <item>800aa6e0: 70h per emitter (configuration +0e); 800a915c: 30h per screen slot (+10); 800a91f8: 24h per +12.</item>
/// <item>Unless the set-up flag 2: 8002c644 cuts the copy after the model's u32 +24 bytes (80031f70) unless its +4 bit 1,
/// 8002c4bc undoes the relocation, 800a94b8 takes the copy's capacity
/// (80031894) from the bottom, 800a94e0 frees the copy and 8009f708 frees the object table (8009f81c) and takes it again
/// (8009ebe0) over the moved model.</item>
/// </list>
/// The packet buffers hold GPU packets the Gear draw (8002c700 and its primitive routines) rewrites every frame; their
/// bytes, like the controller's, the model copy's and the tables' pointers, are not modelled: a read there throws naming
/// the block. The skeleton's bytes are <see cref="GearSkeleton.Records"/> (its pointer fields excepted).
/// </summary>
public sealed class GearSetupHeap
{
    /// <summary>The set-up's blocks by role: data address and owner.</summary>
    public readonly List<(string Role, uint Address, uint Size, int Mode, IKernelHeapContents Owner)> Blocks = new();
    public uint Skeleton { get; private set; }
    private readonly List<uint> _live = new();

    /// <summary>800a9ff0's release frees the set-up's blocks (800320e8, 8009f794, 8009f708); the merged heap after the
    /// frees does not depend on their order.</summary>
    public void Release(KernelHeap heap)
    {
        foreach (uint at in _live) heap.Free(at);
        _live.Clear();
    }
    /// <summary>Whether a block named <paramref name="writer"/> (<see cref="KernelHeap.ByteAt"/>) is one of this set-up's.</summary>
    public bool Owns(string writer) => Blocks.Exists(b => b.Owner.Name == writer) || writer.StartsWith("heap header", StringComparison.Ordinal);

    private sealed class Opaque(string name) : IKernelHeapContents
    {
        public string Name { get; } = name;
        public byte? Byte(int offset) => null;
    }

    /// <summary>The skeleton block's bytes: the records, except the pointer fields (+00 parent, +68 / +6c packet buffers,
    /// +70..+7b tracks), whose heap addresses the model does not hold.</summary>
    private sealed class SkeletonContents(GearSkeleton skeleton, string name) : IKernelHeapContents
    {
        public string Name { get; } = name;
        public byte? Byte(int offset)
        {
            if ((uint)offset >= (uint)skeleton.Records.Length) return null;
            int within = offset % GearSkeleton.RecordSize;
            if (within < 4 || within >= 0x68) return null;
            return skeleton.Records[offset];
        }
    }

    /// <summary>800a8bf0's allocations for <paramref name="rig"/> with <paramref name="skeleton"/>; <paramref name="packetMode"/>
    /// is 8009ec4c's third argument (2 for a battle Gear, 0 with set-up flag 40h), <paramref name="moveModel"/> false with
    /// set-up flag 2.</summary>
    public static GearSetupHeap SetUp(KernelHeap heap, GearRigData rig, GearSkeleton skeleton, string name, int packetMode = 2, bool moveModel = true)
    {
        var setup = new GearSetupHeap();
        var model = rig.ModelParts.Length > 1 ? rig.ModelParts[1] : throw new GearProgramException($"Gear {name}: the model resource has no part 1 (800a8e50).");
        if (model.Length < 0x10) throw new GearProgramException($"Gear {name}: the model part is {model.Length} bytes; 8002c3e8 reads its header.");
        int objects = BinaryPrimitives.ReadInt32LittleEndian(model);
        if (objects < 0 || 0x10 + objects * 0x38 > model.Length) throw new GearProgramException($"Gear {name}: the model's {objects} object records run past its {model.Length} bytes (8002c3e8).");
        var config = rig.Configuration;
        if (config.Length < 0x13) throw new GearProgramException($"Gear {name}: the configuration record has {config.Length} bytes; 800a91cc reads +12.");
        if (skeleton.Count != rig.Bones.Length + 1) throw new GearProgramException($"Gear {name}: the skeleton has {skeleton.Count} records for {rig.Bones.Length} links (8009ec4c).");
        uint Take(string role, uint size, int mode, uint call, IKernelHeapContents owner)
        {
            uint at = heap.Allocate(size, mode, call + 8, owner);
            if (at == 0) throw new GearProgramException($"Gear {name}: no heap block for {role} ({size:x} bytes, 80031bdc at {call:x8}).");
            setup.Blocks.Add((role, at, size, mode, owner)); setup._live.Add(at); return at;
        }
        string Label(string role) => $"Gear {name} {role}";
        Take("controller", 0x11c, 0, 0x800a8c8c, new Opaque(Label("controller (800a8c8c)")));
        uint copy = Take("model copy", (uint)model.Length, 1, 0x800a8e50, new Opaque(Label("model copy (800a8e50, relocated by 8002c3e8)")));
        heap.Tag = 4;   // 8009eba8 and 8009ec4c start with 80032498(4)
        uint table = Take("object table", (uint)objects * 4, 0, 0x8009ebe0, new Opaque(Label("object table (8009eba8)")));
        setup.Skeleton = Take("skeleton", (uint)(skeleton.Count * GearSkeleton.RecordSize), 0, 0x8009ecfc, new SkeletonContents(skeleton, Label("skeleton (8009ec4c)")));
        var given = new bool[objects];
        for (int record = 1; record < skeleton.Count; record++)
        {
            int index = rig.Bones[record - 1].Model; if (index < 0) continue;
            int at = 0x10 + index * 0x38;
            uint packets = BinaryPrimitives.ReadUInt32LittleEndian(model.AsSpan(at + 0x34)), work = BinaryPrimitives.ReadUInt32LittleEndian(model.AsSpan(at + 0x30));
            Take($"record {record} packets", packets * 2, 0, 0x8002cb84,
                new Opaque(Label($"record {record} (object {index}) GPU packet buffers (8002cb54, 2 x {packets:x}h; built by 8002c8cc, their screen words rewritten by the Gear draw 8002c700 each frame)")));
            bool flagged = (BinaryPrimitives.ReadUInt16LittleEndian(model.AsSpan(at)) & 1) != 0 || given[index];
            if (packetMode != 0 && !flagged && work != 0) { Take($"object {index} work", work, 0, 0x8002c92c, new Opaque(Label($"object {index} work buffer (8002c8cc)"))); given[index] = true; }
        }
        if (config[0xe] != 0) Take("emitters", 0x70u * config[0xe], 0, 0x800aa708, new Opaque(Label("emitters (800aa6e0)")));
        if (config[0x10] != 0) Take("screen slots", 0x30u * config[0x10], 0, 0x800a915c, new Opaque(Label("screen slots (800a915c)")));
        if (config[0x12] != 0) Take("+114 records", 0x24u * config[0x12], 0, 0x800a91f8, new Opaque(Label("+114 records (800a91f8)")));
        if (moveModel)
        {
            // 8002c644: unless the model's +4 bit 1, the copy is cut (80031f70) after the model's u32 +24 bytes (object 0's
            // relocated +14: the data the objects keep), the model's +4 bit 1 then set.
            if ((BinaryPrimitives.ReadUInt32LittleEndian(model.AsSpan(4)) & 2) == 0) heap.Shrink(copy, BinaryPrimitives.ReadUInt32LittleEndian(model.AsSpan(0x24)));
            Take("model", heap.Capacity(copy), 0, 0x800a94b8, new Opaque(Label("model (800a94b8)")));
            heap.Free(copy); heap.Free(table); setup._live.Remove(copy); setup._live.Remove(table);
            Take("object table", (uint)objects * 4, 0, 0x8009ebe0, new Opaque(Label("object table (8009eba8 over the moved model)")));
        }
        return setup;
    }
}
