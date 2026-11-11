using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>One bone of a rig: the model block it draws (-1 none), its parent (-1 root) and its base pose (source units).</summary>
public readonly record struct RigBone(int Model, int Parent, short RotationX, short RotationY, short RotationZ, short X, short Y, short Z);

public sealed class GearRigData
{
    public required int Resource { get; init; }
    public required PsxVram Vram { get; init; }
    public required VramPictureSet Textures { get; init; }
    public required MeshModel Geometry { get; init; }
    public required RigBone[] Bones { get; init; }
    /// <summary>Config s16 at +8 / 4096.</summary>
    public required double Scale { get; init; }
    /// <summary>Config flag 4 clear: textures and pages move to (576,256) / CLUT row 252.</summary>
    public required bool Relocated { get; init; }
    public required int DefaultPose { get; init; }
    /// <summary>The animation resource's parts (programs from part 1 of its second-to-last part), for the Gear program interpreter.</summary>
    public required byte[][] Animation { get; init; }
}

/// <summary>
/// A Gear/3D rig from the disc: directory 4 file 0x6bb+2r (model resource: textures, model, bone links, config) and
/// 0x6ba+2r (animation resource), file numbers counted from 2 as the disc's tables are. Geometry goes through the one
/// field-model decoder and mesh builder; the textures through the one model-texture loader.
/// </summary>
public static class GearRigSource
{
    public const int ModelFile = 0x6bb - 2, AnimationFile = 0x6ba - 2;
    /// <summary>Rig pairs run from file 0x6ba up to the special sprite resources at 0x77a: 96 rig numbers.</summary>
    public const int Count = (0x77a - 0x6ba) / 2;

    public static GearRigData Load(XenoDisc disc, int resource) =>
        Load(resource, disc.DirectoryFile(XenoDisc.FileTableDirectory, ModelFile + resource * 2), disc.DirectoryFile(XenoDisc.FileTableDirectory, AnimationFile + resource * 2));

    public static GearRigData Load(int resource, byte[] modelResource, byte[] animationResource)
    {
        var model = ResourceContainer.Split(modelResource); var animation = ResourceContainer.Split(animationResource);
        if (model.Length < 4) throw new InvalidDataException($"Rig {resource} model resource has {model.Length} parts; four expected.");
        var config = ResourceContainer.Split(model[3])[0];
        if (config.Length < 14) throw new InvalidDataException($"Rig {resource} config is {config.Length} bytes.");
        bool relocate = (BinaryPrimitives.ReadUInt16LittleEndian(config.AsSpan(12)) & 4) == 0;
        var vram = new PsxVram();
        ModelTextures.Upload(vram, model[0], relocate);
        var textures = new VramPictureSet(vram, relocate);
        var geometry = FieldModelMeshes.Build(FieldModelDecoder.Decode(model[1]), textures);
        var links = new List<(int Model, int Parent)>();
        for (int offset = 0; offset + 4 <= model[2].Length; offset += 4)
        {
            short block = BinaryPrimitives.ReadInt16LittleEndian(model[2].AsSpan(offset)), parent = BinaryPrimitives.ReadInt16LittleEndian(model[2].AsSpan(offset + 2));
            if (block != -1 && (block < 0 || block >= geometry.Blocks.Count)) break;
            links.Add((block, parent));
        }
        if (animation.Length < 2) throw new InvalidDataException($"Rig {resource} animation resource has {animation.Length} parts.");
        var programs = ResourceContainer.Split(animation[^2]);
        var pose = ResourceContainer.Split(programs[0])[0];
        int flags = BinaryPrimitives.ReadUInt16LittleEndian(pose.AsSpan(4)), encoding = BinaryPrimitives.ReadUInt16LittleEndian(pose.AsSpan(6));
        if (encoding != 1 || (flags & 3) != 0) throw new InvalidDataException($"Rig {resource} base pose uses encoding {encoding} with flags {flags:#x}; a complete uncompressed pose (encoding 1) is required.");
        int rotations = BinaryPrimitives.ReadUInt16LittleEndian(pose.AsSpan(12)), translations = BinaryPrimitives.ReadUInt16LittleEndian(pose.AsSpan(14)), cursor = 24;
        var bones = new RigBone[links.Count];
        for (int index = 0; index < links.Count; index++)
        {
            short rx = 0, ry = 0, rz = 0, x = 0, y = 0, z = 0;
            if (index < rotations) { rx = S(pose, cursor); ry = S(pose, cursor + 2); rz = S(pose, cursor + 4); cursor += 6; }
            if (index < translations) { x = S(pose, cursor); y = S(pose, cursor + 2); z = S(pose, cursor + 4); cursor += 6; }
            var (block, parent) = links[index];
            if (parent >= links.Count || parent == index) throw new InvalidDataException($"Rig {resource} bone {index} has parent {parent}.");
            bones[index] = new(block, parent, rx, ry, rz, x, y, z);
        }
        return new()
        {
            Resource = resource, Vram = vram, Textures = textures, Geometry = geometry, Bones = bones, Scale = BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(8)) / 4096.0,
            Relocated = relocate, DefaultPose = config[10] & 127, Animation = programs,
        };
    }

    /// <summary>Battle overlay: directory 1 file 0x10 (LZSS), loaded at 8006faf0.</summary>
    public const int BattleOverlayDirectory = 1, BattleOverlayFile = 0x10 - 2;
    /// <summary>800c3508: per party Gear, the directory 41 file number of its battle control data (model = number - 1).</summary>
    public const uint PartyGearTable = 0x800c3508, BattleOverlayBase = 0x8006faf0;
    public const int PartyGearDirectory = 41, EnemyDirectory = 13;

    /// <summary>A party Gear's battle rig (800c3508 table of the battle overlay).</summary>
    public static GearRigData PartyGear(XenoDisc disc, byte[] battleOverlay, int gear)
    {
        int at = checked((int)(PartyGearTable - BattleOverlayBase)) + gear * 2;
        if (gear < 0 || at >= battleOverlay.Length) throw new InvalidDataException($"Party Gear {gear} is outside the battle overlay's table at 800c3508.");
        int start = battleOverlay[at];
        if (start == 0) throw new InvalidDataException($"Party Gear {gear} has no battle model bank (800c3508 entry 0).");
        return Load(gear, disc.DirectoryFile(PartyGearDirectory, start - 1), disc.DirectoryFile(PartyGearDirectory, start));
    }

    /// <summary>
    /// The roster entry whose model and control data each Gear entry of an enemy set uses, as 801e6314 resolves it:
    /// twelve-byte entries from +8 (control offset, model offset, Gear byte at +8). A model word of 8 or more is a model;
    /// a smaller one names the entry it shares (801e64a8), and the walk ends there (801e66c8).
    /// </summary>
    public static Dictionary<int, int> EnemyGearModels(byte[] roster)
    {
        if (roster.Length < 8 || roster[0] is < 1 or > 8 || 8 + roster[0] * 12 > roster.Length) throw new InvalidDataException("Enemy roster header is invalid.");
        var models = new Dictionary<int, int>(); bool ended = false;
        for (int index = 0; index < roster[0]; index++)
        {
            int control = BinaryPrimitives.ReadInt32LittleEndian(roster.AsSpan(8 + index * 12)), model = BinaryPrimitives.ReadInt32LittleEndian(roster.AsSpan(12 + index * 12));
            bool gear = roster[16 + index * 12] != 0;
            if (!gear) { if (ended && model >= 8) throw new InvalidDataException($"Enemy roster entry {index} follows a shared Gear entry and is never loaded."); continue; }
            if (model >= 8)
            {
                if (ended) throw new InvalidDataException($"Enemy roster entry {index} follows a shared Gear entry and is never loaded.");
                if (!(8 + roster[0] * 12 <= control && control < model && model < roster.Length)) throw new InvalidDataException($"Enemy roster entry {index} has control {control:#x} and model {model:#x} outside its roster.");
                models[index] = index;
            }
            else
            {
                if (!models.TryGetValue(model, out int owner) || owner != model) throw new InvalidDataException($"Shared enemy Gear entry {index} names entry {model}, which loads no model.");
                models[index] = model; ended = true;
            }
        }
        return models;
    }

    /// <summary>An enemy Gear's rig: entry <paramref name="entry"/> of enemy set <paramref name="set"/> (directory 13 file 2s+1).</summary>
    public static GearRigData EnemyGear(XenoDisc disc, int set, int entry)
    {
        var roster = disc.DirectoryFile(EnemyDirectory, set * 2 + 1);
        int control = BinaryPrimitives.ReadInt32LittleEndian(roster.AsSpan(8 + entry * 12)), model = BinaryPrimitives.ReadInt32LittleEndian(roster.AsSpan(12 + entry * 12));
        return Load(entry, roster[model..], roster[control..]);
    }

    private static short S(byte[] data, int at) => at + 2 <= data.Length ? BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(at)) : throw new InvalidDataException($"Rig pose read at {at:#x} leaves its {data.Length} bytes.");
}
