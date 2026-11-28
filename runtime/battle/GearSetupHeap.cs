// SPDX-License-Identifier: AGPL-3.0-only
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
    /// <summary>The model (part 1) the objects index, and per object its flags and work buffer (8002c8cc).</summary>
    public byte[] Model = [];
    public GearPackets.ObjectState[] Objects = [];
    /// <summary>Per skeleton record with an object: its two GPU packet buffers (8002cb54: +68 the first half, +6c the
    /// second, each the object's +34 bytes), as 8002c8cc built them and the Gear draw (<see cref="BattleGears"/>) rewrites them.</summary>
    public GearPacketMemory?[] Packets = [];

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

    /// <summary>
    /// The model block's bytes (the copy 800a8e50 takes, and the block 800a94b8 moves it into: 8003f968 copies the cut copy,
    /// 8009eba8 relocates it again): <see cref="Model"/>, the set-up's own copy, which the Gear draw reads (8002c700, the
    /// bounding box +20..+2c of 8003101c among it). Not modelled (null, and a store there throws): the words the set-up
    /// rewrites, the header's +4 (8002c3e8 / 8002c644 set bits 0 and 1), each object's flags +0 (8002c8cc: bits 0 and 1,
    /// <see cref="Objects"/>) and its pointers +8 +c +10 +14 +1c (relocated by 8002c3e8 to absolute addresses) and +18 (the
    /// work buffer 8002c8cc gives), and in the table +1c points to (when nonzero) its count + 1 entries of 0ch bytes from +4,
    /// whose +4 and +8 are relocated too (8002c454..8002c494).
    /// </summary>
    private sealed class ModelContents : IKernelHeapContents
    {
        private readonly byte[] _model;
        private readonly HashSet<int> _rewritten = new();
        public string Name { get; }
        public ModelContents(byte[] model, string name)
        {
            _model = model; Name = name;
            void Word(int at) { for (int k = 0; k < 4; k++) _rewritten.Add(at + k); }
            Word(4);
            int objects = BinaryPrimitives.ReadInt32LittleEndian(model);
            for (int i = 0; i < objects; i++)
            {
                int h = 0x10 + i * GearPackets.ObjectHeader;
                _rewritten.Add(h); _rewritten.Add(h + 1);
                foreach (int field in new[] { 8, 0xc, 0x10, 0x14, 0x18, 0x1c }) Word(h + field);
                uint table = BinaryPrimitives.ReadUInt32LittleEndian(model.AsSpan(h + 0x1c));
                if (table == 0) continue;
                if (table + 4 > (uint)model.Length) throw new GearProgramException($"{name}: object {i}'s table +1c ({table:x}) lies past the {model.Length:x}-byte model (8002c3e8 reads it).");
                int count = BinaryPrimitives.ReadInt32LittleEndian(model.AsSpan((int)table));
                if (count == -1) continue;
                for (int e = count; e >= 0; e--)
                {
                    int entry = (int)table + 4 + e * 0xc;
                    if (entry + 0xc > model.Length) throw new GearProgramException($"{name}: object {i}'s table entry {e} at {entry:x} lies past the {model.Length:x}-byte model (8002c3e8 relocates its +4 / +8).");
                    Word(entry + 4); Word(entry + 8);
                }
            }
        }
        public byte? Byte(int offset) => (uint)offset < (uint)_model.Length && !_rewritten.Contains(offset) ? _model[offset] : null;
        public bool Write(int offset, byte value)
        {
            if ((uint)offset >= (uint)_model.Length || _rewritten.Contains(offset)) return false;
            _model[offset] = value; return true;
        }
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
    /// <para>With <paramref name="kernel"/> the packets are built (8002c8cc): before each build, when the set-up relocates
    /// textures (8009ec4c's fourth argument: unless controller +4a bit 2 or set-up flag 40h), 8002cc10 / 8002cc74 set the page
    /// base GetTPage(0, 0, x, y) &amp; 1fh and the CLUT base GetClut(cx, cy) &amp; fff0h from <paramref name="places"/> (null: the
    /// set-up's places are not modelled, the bases unknown); then the second half is the first's copy (8003f968).</para>
    public static GearSetupHeap SetUp(KernelHeap heap, GearRigData rig, GearSkeleton skeleton, string name, int packetMode = 2, bool moveModel = true,
        GearPacketKernel? kernel = null, bool relocate = false, (int X, int Y, int ClutX, int ClutY)? places = null)
    {
        var setup = new GearSetupHeap();
        // The set-up's own copy of the model (800a8e50): a store into the block (a routine writing past its own) changes this
        // Gear's model only.
        var model = rig.ModelParts.Length > 1 ? (byte[])rig.ModelParts[1].Clone() : throw new GearProgramException($"Gear {name}: the model resource has no part 1 (800a8e50).");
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
        heap.Tag = 4;   // 800a8c24: 80032498(4)
        Take("controller", 0x11c, 0, 0x800a8c8c, new Opaque(Label("controller (800a8c8c)")));
        var modelBytes = new ModelContents(model, Label("model (800a8e50, relocated by 8002c3e8; moved by 800a94b8)"));
        uint copy = Take("model copy", (uint)model.Length, 1, 0x800a8e50, modelBytes);
        uint table = Take("object table", (uint)objects * 4, 0, 0x8009ebe0, new Opaque(Label("object table (8009eba8)")));
        setup.Skeleton = Take("skeleton", (uint)(skeleton.Count * GearSkeleton.RecordSize), 0, 0x8009ecfc, new SkeletonContents(skeleton, Label("skeleton (8009ec4c)")));
        setup.Model = model;
        setup.Objects = new GearPackets.ObjectState[objects];
        for (int i = 0; i < objects; i++) setup.Objects[i] = new GearPackets.ObjectState { Flags = BinaryPrimitives.ReadUInt16LittleEndian(model.AsSpan(0x10 + i * 0x38)) };
        setup.Packets = new GearPacketMemory?[skeleton.Count];
        for (int record = 1; record < skeleton.Count; record++)
        {
            int index = rig.Bones[record - 1].Model; if (index < 0) continue;
            var obj = new GearPackets.ModelObject(model, index);
            uint packets = obj.PacketSize, work = obj.WorkSize;
            var buffers = new GearPacketMemory(Label($"record {record} (object {index}) GPU packet buffers (8002cb54, 2 x {packets:x}h; built by 8002c8cc, rewritten by the Gear draw 8002c700)"), checked((int)packets * 2));
            Take($"record {record} packets", packets * 2, 0, 0x8002cb84, buffers);
            setup.Packets[record] = buffers;
            var state = setup.Objects[index];
            GearPacketMemory? TakeWork()
            {
                var memory = new GearPacketMemory(Label($"object {index} work buffer (8002c8cc)"), checked((int)work));
                Take($"object {index} work", work, 0, 0x8002c92c, memory); return memory;
            }
            if (kernel == null)
            {
                if (packetMode != 0 && (state.Flags & 1) == 0 && work != 0) { state.Work = TakeWork(); state.Flags |= 1; }
                continue;
            }
            if (relocate)
            {
                // 8002cc10(x, y): GetTPage(0, 0, x, y) & 1fh, mode 1; 8002cc74(cx, cy): GetClut(cx, cy) & fff0h, relocated.
                kernel.PageBase = places is { } p ? (uint)(Xeno.Menu.MenuPacket.Page(0, 0, p.X, p.Y) & 0x1f) : null; kernel.PageMode = 1;
                kernel.ClutBase = places is { } q ? (uint)(Xeno.Menu.MenuPacket.Clut(q.ClutX, q.ClutY) & 0xfff0) : null; kernel.ClutAsIs = 0;
            }
            GearPackets.Build(kernel, obj, state, buffers, packetMode, TakeWork, Label($"record {record} (object {index})"));
            buffers.CopyTo(0, buffers, (int)packets, (int)packets);   // 8009ee9c: 8003f968(+6c, +68, +34)
        }
        if (config[0xe] != 0) Take("emitters", 0x70u * config[0xe], 0, 0x800aa708, new Opaque(Label("emitters (800aa6e0)")));
        if (config[0x10] != 0) Take("screen slots", 0x30u * config[0x10], 0, 0x800a915c, new Opaque(Label("screen slots (800a915c)")));
        if (config[0x12] != 0) Take("+114 records", 0x24u * config[0x12], 0, 0x800a91f8, new Opaque(Label("+114 records (800a91f8)")));
        if (moveModel)
        {
            // 8002c644: unless the model's +4 bit 1, the copy is cut (80031f70) after the model's u32 +24 bytes (object 0's
            // relocated +14: the data the objects keep), the model's +4 bit 1 then set.
            if ((BinaryPrimitives.ReadUInt32LittleEndian(model.AsSpan(4)) & 2) == 0) heap.Shrink(copy, BinaryPrimitives.ReadUInt32LittleEndian(model.AsSpan(0x24)));
            Take("model", heap.Capacity(copy), 0, 0x800a94b8, modelBytes);
            heap.Free(copy); heap.Free(table); setup._live.Remove(copy); setup._live.Remove(table);
            Take("object table", (uint)objects * 4, 0, 0x8009ebe0, new Opaque(Label("object table (8009eba8 over the moved model)")));
        }
        return setup;
    }
}
