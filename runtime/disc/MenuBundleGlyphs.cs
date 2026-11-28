// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Xeno.Disc;

/// <summary>
/// The kernel menu bundle's glyphs (kernel directory file -1): part 2 is the glyph table (385 glyphs), part 1 the 33 image
/// TIMs and part 0 the palette TIM, uploaded in that order as one container (801c7370: the palette goes up after the
/// images) through the one VRAM loader (<see cref="BattleInterfaceSource.Glyphs"/>). One decoder for every program that
/// draws from the bundle: the merchant (16/7), the Gear merchant, and the title's load screen (module 7).
/// </summary>
public sealed class MenuBundleGlyphs
{
    public required Dictionary<string, RgbaImage> Textures { get; init; }
    public required InterfaceQuad[]?[] Glyphs { get; init; }
    /// <summary>The uploaded container (33 image TIMs, then the palette TIM).</summary>
    public required byte[] Container { get; init; }
    /// <summary>The bundle's parts, still packed.</summary>
    public required byte[][] Parts { get; init; }

    public static MenuBundleGlyphs Load(XenoDisc disc, string prefix)
    {
        var bundle = ResourceContainer.Split(disc.DirectoryFile(XenoDisc.KernelDirectory, -1));
        byte[] palette = XenoDisc.Unpack(bundle[0]), images = XenoDisc.Unpack(bundle[1]), glyphFont = XenoDisc.Unpack(bundle[2]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(glyphFont) != 385) throw new InvalidDataException("Unverified original menu glyph table.");
        var uploads = ResourceContainer.Split(images);
        if (uploads.Length != 33) throw new InvalidDataException($"The menu image bundle holds {uploads.Length} TIMs, not 33.");
        uploads = uploads.Append(palette).ToArray();
        var container = new List<byte>(); container.AddRange(BitConverter.GetBytes(uploads.Length));
        int cursor = 4 + 4 * uploads.Length;
        foreach (var upload in uploads) { container.AddRange(BitConverter.GetBytes(cursor)); cursor += upload.Length; }
        foreach (var upload in uploads) container.AddRange(upload);
        var bytes = container.ToArray();
        var (textures, glyphs) = BattleInterfaceSource.Glyphs(glyphFont, bytes, prefix);
        return new() { Textures = textures, Glyphs = glyphs, Container = bytes, Parts = bundle };
    }

    /// <summary>Glyph <paramref name="id"/> drawn into one picture at its quads' offsets (the origin is its top-left quad
    /// corner); flips applied as the GPU draws them. Returns the picture and the glyph's offset from its draw point.</summary>
    public (RgbaImage Image, int X, int Y) Picture(int id)
    {
        if ((uint)id >= (uint)Glyphs.Length || Glyphs[id] is not { Length: > 0 } quads) throw new InvalidDataException($"Menu glyph {id:#x} has no polygon.");
        int left = quads.Min(q => q.X), top = quads.Min(q => q.Y), right = quads.Max(q => q.X + q.Width), bottom = quads.Max(q => q.Y + q.Height);
        var image = new RgbaImage(right - left, bottom - top);
        foreach (var quad in quads)
        {
            if (quad.Texture == null) continue;
            var source = Textures[quad.Texture];
            for (int row = 0; row < quad.Height; row++)
                for (int column = 0; column < quad.Width; column++)
                {
                    int sx = quad.FlipX ? quad.Width - 1 - column : column, sy = quad.FlipY ? quad.Height - 1 - row : row;
                    int from = (sy * source.Width + sx) * 4, to = ((quad.Y - top + row) * image.Width + quad.X - left + column) * 4;
                    if (source.Pixels[from + 3] == 0) continue;
                    Array.Copy(source.Pixels, from, image.Pixels, to, 4);
                }
        }
        return (image, left, top);
    }
}
