using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>A u32-count, u32-offset container as the Gear resources use it. A null offset is an empty slot; an empty slot
/// keeps its place (battle tables have null animation slots).</summary>
public static class ResourceContainer
{
    public static byte[][] Parts(byte[] data)
    {
        if (data.Length < 4) throw new InvalidDataException("Gear resource container has no count.");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (count == 0 || count >= 256 || 4 + count * 4 > data.Length) throw new InvalidDataException($"Invalid Gear resource container count {count}.");
        var offsets = new int[count];
        for (int index = 0; index < count; index++)
        {
            offsets[index] = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4 + index * 4));
            if (offsets[index] != 0 && (offsets[index] < 4 + count * 4 || offsets[index] > data.Length)) throw new InvalidDataException($"Gear resource offset {offsets[index]:x} of part {index} is outside its container.");
        }
        int previous = 0;
        foreach (int offset in offsets) if (offset != 0) { if (offset < previous) throw new InvalidDataException("Gear resource offsets are not ascending."); previous = offset; }
        var parts = new byte[count][];
        for (int index = 0; index < count; index++)
        {
            if (offsets[index] == 0) { parts[index] = []; continue; }
            int end = data.Length;
            for (int next = index + 1; next < count; next++) if (offsets[next] != 0) { end = offsets[next]; break; }
            parts[index] = data[offsets[index]..end];
        }
        return parts;
    }
}

/// <summary>One bone pose sample: rotation (x, y, z; 4096 = one turn) and translation (source units) per bone.</summary>
public sealed record RigPoseSample(int[,] Rotations, int[,] Translations);

/// <summary>One mecha program instruction: opcode (low byte), argument (high byte), operand bytes and program offset.</summary>
public readonly record struct RigInstruction(int Offset, int Opcode, int Argument, byte[] Operands);

/// <summary>
/// The one rig decoder (field and battle Gears, and every other model with node tracks): the model resource (part 0 textures,
/// part 1 model blocks for the model decoder, part 2 node links: s16 model block (-1 none), s16 parent; part 3 configuration)
/// and the animation resource (second-to-last part: part 0 the poses, then one mecha program per animation).
/// Programs are kept as source for the Gear action interpreter; <see cref="Disassemble"/> splits them into instructions.
/// </summary>
public sealed class RigData
{
    public byte[][] Model { get; }
    public byte[][] Animation { get; }
    public byte[] Textures => Model[0];
    public byte[] ModelBlocks => Model[1];
    public int ModelBlockCount { get; }
    public IReadOnlyList<(int Model, int Parent)> Nodes { get; }
    /// <summary>Configuration +8: s16 scale (4096 = 1).</summary>
    public double Scale { get; }
    /// <summary>Configuration +10 bits 0..6 and bit 7.</summary>
    public int DefaultPose { get; }
    public bool DefaultPoseDynamic { get; }
    /// <summary>Configuration +12 bit 2 clear: textures are relocated to the Gear texture pages (576,256)/(0,252).</summary>
    public bool RelocatedTextures { get; }
    public byte[][] Poses { get; }
    /// <summary>Program of animation n is <c>Programs[n]</c> (animation part n+1); empty when the slot is null.</summary>
    public byte[][] Programs { get; }

    /// <summary>Field Gear rig <paramref name="resource"/>: directory 4 files 0x6b8+2r (animation) and 0x6b9+2r (model).</summary>
    public static RigData Field(XenoDisc disc, int resource) => new(disc.DirectoryFile(4, 0x6b9 + resource * 2), disc.DirectoryFile(4, 0x6b8 + resource * 2));

    public RigData(byte[] model, byte[] animation)
    {
        Model = ResourceContainer.Parts(model);
        var animations = ResourceContainer.Parts(animation);
        if (Model.Length < 4) throw new InvalidDataException($"Gear model resource has {Model.Length} parts; textures, blocks, links and configuration are required.");
        if (animations.Length < 2) throw new InvalidDataException("Gear animation resource has no animation container.");
        Animation = ResourceContainer.Parts(animations[^2]);
        if (ModelBlocks.Length < 4) throw new InvalidDataException("Gear model blocks have no count.");
        ModelBlockCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(ModelBlocks);
        var nodes = new List<(int, int)>();
        for (int offset = 0; offset + 4 <= Model[2].Length; offset += 4)
        {
            int block = BinaryPrimitives.ReadInt16LittleEndian(Model[2].AsSpan(offset)), parent = BinaryPrimitives.ReadInt16LittleEndian(Model[2].AsSpan(offset + 2));
            if (block != -1 && (block < 0 || block >= ModelBlockCount)) break;
            nodes.Add((block, parent));
        }
        for (int index = 0; index < nodes.Count; index++)
            if (nodes[index].Item2 >= nodes.Count || nodes[index].Item2 == index) throw new InvalidDataException($"Gear node {index} has an invalid parent {nodes[index].Item2}.");
        Nodes = nodes;
        var configuration = ResourceContainer.Parts(Model[3])[0];
        if (configuration.Length < 14) throw new InvalidDataException("Truncated Gear configuration.");
        Scale = BinaryPrimitives.ReadInt16LittleEndian(configuration.AsSpan(8)) / 4096.0;
        DefaultPose = configuration[10] & 127; DefaultPoseDynamic = (configuration[10] & 128) != 0;
        RelocatedTextures = (BinaryPrimitives.ReadUInt16LittleEndian(configuration.AsSpan(12)) & 4) == 0;
        Poses = Animation[0].Length == 0 ? [] : ResourceContainer.Parts(Animation[0]);
        Programs = Animation[1..];
    }

    private static ushort U16(byte[] data, int at) => at >= 0 && at + 2 <= data.Length ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at)) : throw new InvalidDataException($"Gear pose read at 0x{at:x} is outside its {data.Length} bytes.");
    private static short S16(byte[] data, int at) => (short)U16(data, at);

    /// <summary>The base pose: pose 0, which must be complete and uncompressed (encoding 1, flags 0).</summary>
    public RigPoseSample BasePose()
    {
        if (Poses.Length == 0) throw new InvalidDataException("Gear has no poses.");
        var pose = Poses[0];
        if (U16(pose, 6) != 1 || (U16(pose, 4) & 3) != 0) throw new InvalidDataException("Gear base pose requires a complete uncompressed pose.");
        return Pose(pose, new RigPoseSample(new int[Nodes.Count, 3], new int[Nodes.Count, 3])).Sample;
    }

    /// <summary>A pose record's first sample over <paramref name="from"/>: header u16 duration +2, flags +4 (bit 0 keeps rotations,
    /// bit 1 translations), encoding +6, rotation and translation bone counts +12/+14; samples from +24 (after the track
    /// descriptors for encoding 0).</summary>
    public (RigPoseSample Sample, int Cursor) Pose(byte[] data, RigPoseSample from)
    {
        var rotations = (int[,])from.Rotations.Clone(); var translations = (int[,])from.Translations.Clone();
        int flags = U16(data, 4), encoding = U16(data, 6), nr = U16(data, 12), nt = U16(data, 14);
        int cursor = encoding == 0 ? 24 + (nr + 1) * 6 : 24;
        for (int bone = 0; bone < rotations.GetLength(0); bone++)
        {
            if ((flags & 1) == 0 && bone < nr) { for (int axis = 0; axis < 3; axis++) rotations[bone, axis] = S16(data, cursor + axis * 2); cursor += 6; }
            if ((flags & 2) == 0 && bone < nt) { for (int axis = 0; axis < 3; axis++) translations[bone, axis] = S16(data, cursor + axis * 2); cursor += 6; }
        }
        return (new(rotations, translations), cursor);
    }

    /// <summary>
    /// Every sample of a pose record (encoding 0 carries per-bone delta tracks: s16 rotation offset, s16 translation offset,
    /// u8 modes; mode low nibble 0 absolute s16, 1 s8 delta with -128 escaping to an absolute s16; bits 4..6 skip an axis).
    /// US battle overlay 0x800a08cc..0934 assigns absolute values.
    /// </summary>
    public List<RigPoseSample> Keyframes(byte[] data, RigPoseSample from, bool loop)
    {
        int duration = U16(data, 2), encoding = U16(data, 6);
        var (first, payload) = Pose(data, from);
        var samples = new List<RigPoseSample> { first };
        if (encoding != 0) return samples;
        int nr = U16(data, 12), bones = first.Rotations.GetLength(0);
        var tracks = new List<(int Bone, int Kind, int Cursor, int Mode)>();
        for (int bone = 0; bone < Math.Min(bones, nr); bone++)
        {
            int at = 24 + (bone + 1) * 6;
            int rotation = S16(data, at), translation = S16(data, at + 2), rotationMode = data[at + 4], translationMode = data[at + 5];
            foreach (var (kind, offset, mode) in new[] { (0, rotation, rotationMode), (1, translation, translationMode) })
            {
                if (offset < 0) continue;
                if ((mode & 15) is not (0 or 1)) throw new InvalidDataException($"Gear animation channel mode {mode & 15} (bone {bone}, {(kind == 0 ? "rotation" : "translation")}) is not decoded.");
                tracks.Add((bone, kind, payload + offset, mode));
            }
        }
        var r = (int[,])first.Rotations.Clone(); var p = (int[,])first.Translations.Clone();
        for (int tick = 0; tick < Math.Max(1, loop ? duration : duration - 1); tick++)
        {
            for (int index = 0; index < tracks.Count; index++)
            {
                var (bone, kind, cursor, mode) = tracks[index];
                var values = kind == 0 ? r : p;
                for (int axis = 0; axis < 3; axis++)
                {
                    if ((mode & (16 << axis)) != 0) continue;
                    bool absolute = (mode & 15) == 0; int value;
                    if (absolute) { value = S16(data, cursor); cursor += 2; }
                    else
                    {
                        if (cursor >= data.Length) throw new InvalidDataException("Gear animation track runs past its pose.");
                        value = (sbyte)data[cursor++];
                        if (value == -128) { value = S16(data, cursor); cursor += 2; absolute = true; }
                    }
                    values[bone, axis] = (absolute ? value : values[bone, axis] + value);
                }
                tracks[index] = (bone, kind, cursor, mode);
            }
            samples.Add(new((int[,])r.Clone(), (int[,])p.Clone()));
        }
        return samples;
    }

    /// <summary>
    /// The root's delta stream (first descriptor of an encoding-0 pose, mode 2): per sample (x, y, z) source units before the
    /// Gear scale; null when the pose has no root translation stream.
    /// </summary>
    public List<(short X, short Y, short Z)>? RootMotion(byte[] data, bool loop)
    {
        if (data.Length < 24) throw new InvalidDataException("Truncated Gear root-motion header.");
        int duration = U16(data, 2), flags = U16(data, 4), encoding = U16(data, 6);
        if (encoding != 0) return null;
        int rotation = S16(data, 24), offset = S16(data, 26), mode = data[29];
        if (rotation >= 0) throw new InvalidDataException("A Gear root rotation stream is not decoded.");
        if (offset < 0) return null;
        if ((mode & 15) != 2) throw new InvalidDataException($"Gear root translation stream mode {mode & 15} is not decoded.");
        int nr = U16(data, 12), nt = U16(data, 14);
        int cursor = 24 + (nr + 1) * 6 + ((flags & 1) != 0 ? 0 : nr * 6) + ((flags & 2) != 0 ? 0 : nt * 6) + offset;
        var deltas = new List<(short, short, short)>();
        for (int sample = 0; sample < Math.Max(1, loop ? duration : duration - 1); sample++)
        {
            var point = new short[3];
            for (int axis = 0; axis < 3; axis++) if ((mode & (16 << axis)) == 0) { point[axis] = S16(data, cursor); cursor += 2; }
            deltas.Add((point[0], point[1], point[2]));
        }
        return deltas;
    }

    /// <summary>Operand bytes per field mecha opcode (handler table 801dc040; operands after the u16 opcode/argument word).</summary>
    public static readonly IReadOnlyDictionary<int, int> OperandBytes = new Dictionary<int, int>
    {
        [0x00] = 0, [0x01] = 2, [0x08] = 0, [0x09] = 0, [0x0a] = 0, [0x0c] = 0, [0x10] = 0, [0x11] = 2, [0x13] = 4, [0x19] = 0, [0x1d] = 18,
        [0x1e] = 0, [0x21] = 0, [0x23] = 2, [0x32] = 2, [0x37] = 2, [0x41] = 6, [0x48] = 0, [0x4b] = 6, [0x4c] = 6, [0x4d] = 6, [0x62] = 8,
    };

    /// <summary>Splits a program into instructions up to its first 00 (end); an opcode without a known operand size stops with its offset.</summary>
    public static List<RigInstruction> Disassemble(byte[] program)
    {
        var result = new List<RigInstruction>(); int pc = 0;
        while (pc + 2 <= program.Length)
        {
            int op = program[pc], argument = program[pc + 1];
            if (!OperandBytes.TryGetValue(op, out int size)) throw new InvalidDataException($"Gear program opcode 0x{op:x2} at 0x{pc:x} has no known operand size.");
            if (pc + 2 + size > program.Length) throw new InvalidDataException($"Gear program opcode 0x{op:x2} at 0x{pc:x} runs past the program.");
            result.Add(new(pc, op, argument, program[(pc + 2)..(pc + 2 + size)]));
            pc += 2 + size;
            if (op == 0) break;
        }
        return result;
    }
}
