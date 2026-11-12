using System;
using System.Buffers.Binary;
using System.IO;
using Xeno.Disc;

namespace Xeno.Menu;

/// <summary>
/// The VRAM the menu program draws from, filled the way it fills it: the menu bundle's images and palette (801c65f4 -> 8002dd20,
/// the container of 33 image TIMs then the palette TIM), the text palette (801c6e0c -> 80033698(0, 1d1h): the executable's 32
/// colours at 80050190, CLUTs GetClut(0,1d1h) for even and GetClut(10h,1d1h) for odd characters), the listed members' portraits
/// (801c65f4: bundle part 4, one 8-bit TIM of b20h bytes per character, loaded at the page and CLUT of glyph 14bh + slot) and
/// their name strips (801e8da8). One <see cref="PsxVram"/>; the presenter decodes the packets' texels from it.
/// </summary>
public sealed class MenuVram
{
    public PsxVram Vram { get; } = new();
    private readonly MenuProgram _program;
    private readonly XenoFont _font;
    private readonly XenoDisc? _disc;

    public MenuVram(MenuProgram program, XenoFont font, XenoDisc? disc = null)
    {
        _program = program; _font = font; _disc = disc;
        var images = ResourceContainer.Split(XenoDisc.Unpack(program.Bundle[1]));
        if (images.Length != 33) throw new InvalidDataException($"The menu image bundle holds {images.Length} TIMs, not 33.");
        foreach (var tim in images) Vram.Upload(PsxTim.Read(tim));
        // 80033698(0, 1d1h): LoadImage of the 32 halfwords at 80050190.
        var palette = new ushort[32];
        for (int i = 0; i < 32; i++) palette[i] = (ushort)program.UHalf(0x80050190 + (uint)i * 2);
        Vram.Write(0, 0x1d1, 32, 1, palette);
    }

    /// <summary>801c65f4 (801c6904..801c69c4): the portrait TIM of <paramref name="character"/> (bundle part 4, b20h bytes each)
    /// with its pixels at glyph 14bh+slot's texels (in its 64-word page) and its CLUT at that glyph's CLUT.</summary>
    public void Portrait(int slot, int character)
    {
        var portraits = XenoDisc.Unpack(_program.Bundle[4]);
        var tim = PsxTim.Read(portraits, character * 0xb20);
        var piece = _program.Glyphs[0x14b + slot][0];
        int perWord = piece.Depth switch { 0 => 4, 1 => 2, _ => 1 };
        Vram.Upload(tim, ((piece.PageX & ~0x3f) + piece.U / perWord, (piece.PageY & ~0xff) + piece.V), (piece.ClutX, piece.ClutY));
    }

    /// <summary>
    /// 801e8da8(character, slot*2): the names of the pair (character &amp; ~1, character | 1) rendered by the executable's text
    /// renderer 80034eac into one 4-bit strip (the even name in bits 0-1, the odd one in bits 2-3 of each texel; ink bit 0,
    /// outline bit 1), uploaded as 28h x dh words at (180h + 801ea578[slot], 801ea5c4[slot]).
    /// </summary>
    public void NameStrip(int slot, int character, Func<int, string> name)
    {
        const int Words = 0x28, Rows = 0xd;
        var texels = new ushort[Words * Rows];
        for (int plane = 0; plane < 2; plane++)
        {
            var cells = LabelRaster.Cells(_font, XenoText.Encode(name(character & ~1 | plane))[..^1], _disc, out int width);
            for (int row = 0; row < Rows; row++)
                for (int column = 0; column < Math.Min(width, Words * 4); column++)
                    texels[row * Words + column / 4] |= (ushort)((cells[row, column] & 3) << (plane * 2) << (column % 4 * 4));
        }
        Vram.Write(0x180 + _program.UHalf(0x801ea578 + (uint)slot * 4), _program.UHalf(0x801ea5c4 + (uint)slot * 4), Words, Rows, texels);
    }
}
