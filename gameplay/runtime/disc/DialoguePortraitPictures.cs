// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;

namespace Xeno.Disc;

/// <summary>
/// The dialogue portraits (8009c154 / 80070340): file b of the pair at field overlay table 800ae1e0 is directory 4 file
/// 0x46 + b in the engine's numbering (80028470(4, 0)), <see cref="XenoDisc.DirectoryFile"/>(4, 0x44 + b). Each is an
/// uncompressed 8bpp TIM: a 256-colour CLUT and a 64x64 picture (word 0 transparent, as the GPU skips it). The second
/// file of a pair is the picture drawn mirrored (a redrawn eyepatch side).
/// </summary>
public static class DialoguePortraitPictures
{
    public const int Size = 64;

    public static byte[] File(XenoDisc disc, int file) => disc.DirectoryFile(4, 0x44 + file);

    /// <summary>The picture of one portrait file through the one TIM reader and colour conversion.</summary>
    public static RgbaImage Picture(byte[] file)
    {
        var tim = PsxTim.Read(file);
        if (tim.PixelMode != 1 || tim.Clut is not { } clut || clut.Width * clut.Height < 256) throw new InvalidDataException($"Portrait TIM: pixel mode {tim.PixelMode} with {(tim.Clut is { } c ? c.Width * c.Height : 0)} CLUT colours, retail uploads an 8bpp picture with 256 (80070340).");
        int width = tim.Pixels.Width * 2, height = tim.Pixels.Height;
        if (width != Size || height != Size) throw new InvalidDataException($"Portrait TIM is {width}x{height}, retail draws 64x64 (8007f4d0).");
        var image = new RgbaImage(width, height); var pixels = tim.Pixels.Words.Span; var colours = clut.Words.Span;
        for (int index = 0; index < width * height; index++)
            PsxVram.Color(BinaryPrimitives.ReadUInt16LittleEndian(colours[(pixels[index] * 2)..]), image.Pixels.AsSpan(index * 4, 4));
        return image;
    }
}
