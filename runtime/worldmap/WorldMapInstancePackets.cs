// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>
/// What the draw-only writers leave in a landmark instance's model packets (instance +0x48 / +0x4c, the two draw buffers'
/// packet lists, each one packet per primitive of the model +0x40, count at model +4). Every writer sets the same fields in
/// every packet; the setters copy buffer +0x48 to +0x4c afterwards (8003f968), the colour writers change one buffer. A field
/// left null keeps the model's own value.
/// <para>Packets: +3 the word count (9 a POLY_FT4 of 0x28 bytes, 7 a POLY_FT3 of 0x20), +4..+6 the colour, +7 the code (bit 1
/// semi-transparent), +0xe the CLUT, +0x16 the draw word (texture page: bits 0..3 x / 64, 4 y / 256, 5..6 abr, 7..8 depth).</para>
/// </summary>
public sealed class WorldMapInstancePackets
{
    /// <summary>The packet size the writers stepped by (0x28 or 0x20).</summary>
    public int Stride { get; private set; }
    public int? Length { get; private set; }
    /// <summary>The code byte of buffer 0 and buffer 1.</summary>
    public readonly int?[] Code = new int?[2];
    public int? Page { get; private set; }
    public int? Clut { get; private set; }
    /// <summary>The colour (r, g, b) of buffer 0 (+0x48) and buffer 1 (+0x4c).</summary>
    public readonly (byte R, byte G, byte B)?[] Colour = new (byte, byte, byte)?[2];

    /// <summary>Whether the packets are semi-transparent (code bit 1) and then their blend (the draw word's abr).</summary>
    public bool SemiTransparent(int buffer) => Code[buffer & 1] is int code ? (code & 2) != 0 : ModelSemi;
    public int Abr => Page is int page ? page >> 5 & 3 : 0;

    /// <summary>The kernel's GetTPage 80043a1c(depth, abr, x, y) and GetClut 80043a58(x, y) (<see cref="Xeno.Menu.MenuPacket"/>).</summary>
    public static int TexturePage(int depth, int abr, int x, int y) => Xeno.Menu.MenuPacket.Page(depth, abr, x, y);
    public static int ClutWord(int x, int y) => Xeno.Menu.MenuPacket.Clut(x, y) & 0xffff;
    /// <summary>Whether a writer set the semi-transparency bit over the model's own code byte (80087904), so the code is the
    /// model's with bit 1 set wherever <see cref="Code"/> is null.</summary>
    public bool ModelSemi { get; private set; }

    private void Set(int stride, int length, int code, int page, int? clut, (byte, byte, byte)? colour)
    {
        Stride = stride; Length = length; Code[0] = Code[1] = code; Page = page; if (clut is int c) Clut = c;
        if (colour is { } rgb) Colour[0] = Colour[1] = rgb;
    }

    /// <summary>8007a06c(instance, packets, count): POLY_FT4, semi-transparent (0x2c | 2), the 8-bit page at (0x340, 0x100)
    /// with abr 3 (GetTPage(1, 3, 0x340, 0x100)), the CLUT at (0x100, 0x1ff), colour 0x80 each; copied to the second buffer.</summary>
    public void Glow() => Set(0x28, 9, 0x2e, TexturePage(1, 3, 0x340, 0x100), ClutWord(0x100, 0x1ff), (0x80, 0x80, 0x80));

    /// <summary>8007ebbc(instance, packets, count, abr): POLY_FT4, semi-transparent, the 4-bit page at (0x300, 0x100) with the
    /// caller's abr, the CLUT at (0, 0x1ff), colour (0x3c, 0x3c, 0xc0); copied to the second buffer.</summary>
    public void Beam(int abr) => Set(0x28, 9, 0x2e, TexturePage(0, abr, 0x300, 0x100), ClutWord(0, 0x1ff), (0x3c, 0x3c, 0xc0));

    /// <summary>800816dc(instance, packets, count, abr): POLY_FT4, semi-transparent, the 4-bit page at (0x180, 0) with the
    /// caller's abr; CLUT and colour kept; copied to the second buffer.</summary>
    public void Veil(int abr) => Set(0x28, 9, 0x2e, TexturePage(0, abr, 0x180, 0), null, null);

    /// <summary>80083108(instance, packets, count, abr): POLY_FT3 (0x20 bytes), semi-transparent (0x24 | 2), the 4-bit page at
    /// (0x2c0, 0x100) with the caller's abr, colour 0; CLUT kept; copied to the second buffer.</summary>
    public void Light(int abr) => Set(0x20, 7, 0x26, TexturePage(0, abr, 0x2c0, 0x100), null, (0, 0, 0));

    /// <summary>80087904(instance, packets, count, abr) (the sea objects' spinning pair): every POLY_FT4 of the first buffer has
    /// its code's bit 1 set and its draw word replaced by <paramref name="page"/> (GetTPage of the caller's depth, abr and
    /// origin); length, colour and CLUT kept; copied to the second buffer.</summary>
    public void SemiTransparentPage(int page) { Stride = 0x28; Page = page; ModelSemi = true; }

    /// <summary>800809ec(packets, count, r, g, b) (POLY_FT4, stride 0x28) and 800831d8 (POLY_FT3, stride 0x20): the colour of
    /// every packet of one buffer (the callers pass +0x48 + the draw buffer 8009d7f0 * 4).</summary>
    public void Tint(int buffer, int stride, int r, int g, int b)
    {
        if (Stride != 0 && Stride != stride) throw new InvalidOperationException($"A colour writer of {stride:x}-byte packets ran over packets of {Stride:x} bytes.");
        Stride = stride; Colour[buffer & 1] = ((byte)r, (byte)g, (byte)b);
    }

    /// <summary>80081904..8008191c (the colour ramp's message 2, written in place): every packet of one buffer opaque (code bit
    /// 1 cleared) at colour 0x80 each.</summary>
    public void Opaque(int buffer, int stride)
    {
        if (Stride != stride) throw new InvalidOperationException($"The opaque write of {stride:x}-byte packets ran over packets of {Stride:x} bytes.");
        Code[buffer & 1] = Code[buffer & 1] is int code ? code & 0xfd : null; Colour[buffer & 1] = (0x80, 0x80, 0x80);
    }

    /// <summary>The first two packets of both buffers as the writers leave them over cleared buffers (the oracle's model gives
    /// each instance two packets and 0x50-byte buffers): the state the cutscene contract compares.</summary>
    public byte[] Bytes()
    {
        var bytes = new byte[0xa0];
        for (int buffer = 0; buffer < 2; buffer++)
            for (int packet = 0; packet < 2; packet++)
            {
                int at = buffer * 0x50 + packet * Stride;
                if (Length is int length) bytes[at + 3] = (byte)length;
                if (Colour[buffer] is { } rgb) { bytes[at + 4] = rgb.R; bytes[at + 5] = rgb.G; bytes[at + 6] = rgb.B; }
                if (Code[buffer] is int code) bytes[at + 7] = (byte)code; else if (ModelSemi) bytes[at + 7] = 2;
                if (Clut is int clut) { bytes[at + 0xe] = (byte)clut; bytes[at + 0xf] = (byte)(clut >> 8); }
                if (Page is int page) { bytes[at + 0x16] = (byte)page; bytes[at + 0x17] = (byte)(page >> 8); }
            }
        return bytes;
    }
}
