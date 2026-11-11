using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Xeno.Disc;

/// <summary>One row of the archive's object table, in engine units (source / 64, y up).</summary>
public sealed record FieldSceneObject(int Id, int Flags, int Model, double[] Position, double[] RotationRadians, bool Sprite, bool Grounded, double SurfaceOffset);

/// <summary>A field entrance from the script's entry table: (x, z) source units, walkmesh layer, camera, facing.</summary>
public readonly record struct FieldEntrance(short X, short Z, byte Layer, byte Camera, byte Facing);

/// <summary>A directional light of the view setup: direction (4096 = 1) and colour as stored (the loader shifts it left 3).</summary>
public readonly record struct FieldLight(short X, short Y, short Z, ushort Red, ushort Green, ushort Blue);

/// <summary>
/// The view setup at archive +0x154 read by 8006fdec: three 16-byte lights (direction s16 x3, pad, colour u16 x3, pad),
/// each set through 80030a30 with the colour shifted left 3, then the ambient colour u16 x3 shifted left 4.
/// </summary>
public sealed record FieldViewSetup(FieldLight[] Lights, ushort AmbientRed, ushort AmbientGreen, ushort AmbientBlue)
{
    public static FieldViewSetup Read(ReadOnlySpan<byte> source)
    {
        byte[] view = source.ToArray();
        if (view.Length < 0x36) throw new InvalidDataException("Field view setup is shorter than 0x36 bytes.");
        short S(int at) => BinaryPrimitives.ReadInt16LittleEndian(view.AsSpan(at));
        ushort U(int at) => BinaryPrimitives.ReadUInt16LittleEndian(view.AsSpan(at));
        var lights = new FieldLight[3];
        for (int index = 0; index < 3; index++) lights[index] = new(S(index * 16), S(index * 16 + 2), S(index * 16 + 4), U(index * 16 + 8), U(index * 16 + 10), U(index * 16 + 12));
        return new(lights, U(0x30), U(0x32), U(0x34));
    }
}

/// <summary>The field compass art: shared TIMs 0 (dial, 8-bit), 2 (letters and pointer, 4-bit) and 3 (shadow, 4-bit).</summary>
public sealed record FieldCompassArt(RgbaImage Dial, RgbaImage Letters, RgbaImage Pointer, RgbaImage Shadow);

/// <summary>Disc-wide inputs every field load shares: the field overlay and the shared field TIM bundle.</summary>
public sealed class FieldSharedResources
{
    public byte[] Overlay { get; }
    public byte[] SharedBundle { get; }
    public FieldVram.Placement[] Placements { get; }
    public PsxVram SharedVram { get; }
    public FieldCompassArt Compass { get; }

    public FieldSharedResources(XenoDisc disc)
    {
        Overlay = XenoDisc.Unpack(disc.DirectoryFile(FieldVram.OverlayDirectory, FieldVram.OverlayFile));
        SharedBundle = disc.DirectoryFile(XenoDisc.FileTableDirectory, FieldVram.SharedFile);
        Placements = FieldVram.ReadPlacements(Overlay);
        SharedVram = new PsxVram();
        FieldVram.UploadShared(SharedVram, SharedBundle, Placements);
        Compass = ReadCompass(SharedBundle);
    }

    /// <summary>
    /// 80070cc8 draws the compass from shared TIMs 0, 2 and 3 with their own palettes (the words the upload leaves on
    /// rows 251, 245 and 242). Letters are the glyph strip's top 40 rows, the pointer its last 24.
    /// </summary>
    private static FieldCompassArt ReadCompass(byte[] bundle)
    {
        RgbaImage Image(int index, int bits)
        {
            var tim = FieldVram.SharedTim(bundle, index);
            if (tim.Clut is not { } clut || tim.PixelMode != (bits == 8 ? 1 : 0)) throw new InvalidDataException($"Shared compass TIM {index} is not a {bits}-bit TIM with a CLUT.");
            if (clut.Width * clut.Height < 1 << bits) throw new InvalidDataException($"Shared compass TIM {index} CLUT holds fewer than {1 << bits} colours.");
            var palette = clut.Words.Span; var pixels = tim.Pixels; var words = pixels.Words.Span;
            int packing = 16 / bits, width = pixels.Width * packing;
            var image = new RgbaImage(width, pixels.Height);
            for (int row = 0; row < pixels.Height; row++)
                for (int column = 0; column < width; column++)
                {
                    int word = BinaryPrimitives.ReadUInt16LittleEndian(words[((row * pixels.Width + column / packing) * 2)..]);
                    int color = word >> (column % packing * bits) & ((1 << bits) - 1);
                    PsxVram.Color(BinaryPrimitives.ReadUInt16LittleEndian(palette[(color * 2)..]), image.Pixels.AsSpan((row * width + column) * 4, 4));
                }
            return image;
        }
        var dial = Image(0, 8); var glyphs = Image(2, 4); var shadow = Image(3, 4);
        if (dial.Width != 64 || dial.Height != 64 || glyphs.Width != 16 || glyphs.Height != 64 || shadow.Width != 32 || shadow.Height != 32) throw new InvalidDataException("Shared compass artwork has unexpected sizes.");
        return new(dial, glyphs.Crop(0, 0, 16, 40), glyphs.Crop(0, 40, 16, 24), shadow);
    }
}

/// <summary>Everything the field scene needs from one field's disc files: geometry, walkmesh, pictures and placements.</summary>
public sealed class FieldSceneData
{
    public required int Field { get; init; }
    public required FieldArchive Archive { get; init; }
    public required PsxVram Vram { get; init; }
    public required VramPictureSet Textures { get; init; }
    public required FieldModel[] SourceModels { get; init; }
    public required List<MeshModel> Models { get; init; }
    public required List<FieldSceneObject> Objects { get; init; }
    public required FieldWalkmesh Walkmesh { get; init; }
    public required List<FieldEntrance> Entrances { get; init; }
    public required FieldViewSetup View { get; init; }
    public required FieldCompassArt Compass { get; init; }
    public required int ArchiveImages { get; init; }
    public required string ArchiveSha256 { get; init; }
}

/// <summary>Builds <see cref="FieldSceneData"/> for any field index from the original files. No per-field cases.</summary>
public static class FieldSceneSource
{
    /// <param name="scrollingModels">Models drawn with whole texture pages because a script scrolls their UVs (the
    /// field interpreter knows which; empty means none).</param>
    public static FieldSceneData Load(XenoDisc disc, int field, FieldSharedResources shared, IReadOnlySet<int>? scrollingModels = null)
    {
        var archive = FieldArchive.Load(disc, field);
        var vram = shared.SharedVram.Clone();
        FieldVram.UploadStream(vram, archive.TextureStream);
        int archiveImages = FieldVram.UploadArchiveImages(vram, archive.Images);
        var textures = new VramPictureSet(vram);
        var sourceModels = FieldModelDecoder.DecodeSet(archive.Models);
        var view = FieldViewSetup.Read(archive.View); var lighting = new FieldLighting(view);
        var models = new List<MeshModel>(sourceModels.Length);
        for (int index = 0; index < sourceModels.Length; index++)
        {
            try { models.Add(FieldModelMeshes.Build(sourceModels[index], textures, scrollingModels?.Contains(index) ?? false, lighting: lighting)); }
            catch (InvalidDataException error) { throw new InvalidDataException($"Model {index}: {error.Message}", error); }
        }
        var objects = new List<FieldSceneObject>();
        foreach (var row in archive.Objects())
        {
            bool sprite = row.Sprite;
            var position = new[] { row.X / 64.0, -row.Y / 64.0, row.Z / 64.0 };
            var rotation = new[] { -row.RotationX * Math.Tau / 4096, row.RotationY * Math.Tau / 4096, -row.RotationZ * Math.Tau / 4096 };
            double offset = 0;
            if (!sprite && (row.Flags & 0x10) != 0 && row.Model < models.Count)
            {
                // Horizontal overlays share their floor's exact depth; a small lift replaces the PS1 draw order.
                double low = double.PositiveInfinity, high = double.NegativeInfinity;
                foreach (var block in models[row.Model].Blocks) foreach (var group in block.Groups) for (int at = 1; at < group.Vertices.Count; at += 3) { low = Math.Min(low, group.Vertices[at]); high = Math.Max(high, group.Vertices[at]); }
                if (low <= high && high - low < 1 / 4096.0) offset = 0.005;
            }
            objects.Add(new(row.Index, row.Flags, row.Model, position, rotation, sprite, sprite && (row.Flags & 0x80) == 0, offset));
        }
        foreach (var model in models) foreach (var block in model.Blocks) foreach (var group in block.Groups) group.Cull ??= "front";
        return new()
        {
            Field = field, Archive = archive, Vram = vram, Textures = textures, SourceModels = sourceModels, Models = models, Objects = objects,
            Walkmesh = new FieldWalkmesh(archive.Walkmesh), Entrances = Entrances(archive.Script), View = view,
            Compass = shared.Compass, ArchiveImages = archiveImages, ArchiveSha256 = Convert.ToHexStringLower(SHA256.HashData(archive.Raw)),
        };
    }

    /// <summary>
    /// The entrance table that opens the script code: after u32[32], the u32 actor count at +0x80 and 64-byte actor
    /// tables, code starting with 0xff holds (first script offset - 1) / 7 seven-byte rows (x, z s16; layer, camera,
    /// facing u8).
    /// </summary>
    public static List<FieldEntrance> Entrances(byte[] script)
    {
        var result = new List<FieldEntrance>();
        if (script.Length < 0x86) throw new InvalidDataException("Field script is shorter than its header.");
        int actors = BinaryPrimitives.ReadInt32LittleEndian(script.AsSpan(0x80));
        int code = 0x84 + 64 * actors;
        if (actors < 0 || code >= script.Length) throw new InvalidDataException($"Field script lists {actors} actors past its end.");
        int first = BinaryPrimitives.ReadUInt16LittleEndian(script.AsSpan(0x84));
        if (script[code] != 0xff || first == 0 || (first - 1) % 7 != 0) return result;
        for (int index = 0; index < (first - 1) / 7; index++)
        {
            int at = code + 1 + index * 7;
            if (at + 7 > script.Length) throw new InvalidDataException("Field entrance table runs past the script.");
            result.Add(new(BinaryPrimitives.ReadInt16LittleEndian(script.AsSpan(at)), BinaryPrimitives.ReadInt16LittleEndian(script.AsSpan(at + 2)), script[at + 4], script[at + 5], script[at + 6]));
        }
        return result;
    }
}
