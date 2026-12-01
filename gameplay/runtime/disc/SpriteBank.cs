// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>Where a bank's sheet pictures live when its frames are pre-placed in VRAM (frame table bit 0x8000).</summary>
/// <param name="Vram">The field's VRAM words after its texture uploads.</param>
/// <param name="Origin">The bank origin (x, y) in VRAM words: the field archive's per-bank placement, page-table entry 0 (8002303c).</param>
/// <param name="Pages">Script page table (fe a6/a7 -> [obj+7c]+18) for pages 1 and 2; null when the actor has none.</param>
/// <param name="Clut">Where the bank's palettes were uploaded (sprite record +8/+a): the drawing samples palette p at
/// (x + 16p, y) in VRAM (8001d984 sheet pieces, 8001dffc stored pieces), as the GPU does; null reads the bank's own
/// palettes (hosts that upload none).</param>
public sealed record SpriteSheet(PsxVram Vram, (int X, int Y) Origin, IReadOnlyDictionary<int, (int X, int Y)>? Pages = null, (int X, int Y)? Clut = null);

/// <summary>One piece of a composed frame, at its position in source pixels relative to the sprite origin.</summary>
public sealed record SpritePiece(int X, int Y, RgbaImage Image, int Subgroup);

/// <summary>A composed frame: every piece placed, subgroup translations and rotations applied.</summary>
public sealed class SpriteFrame
{
    public required int Number { get; init; }
    public required int Left { get; init; }
    public required int Top { get; init; }
    public required RgbaImage Image { get; init; }
    public required IReadOnlyList<SpritePiece> Pieces { get; init; }
    /// <summary>Frame header bytes +1 and +3.</summary>
    public int SourceExtent { get; init; }
    public int SourceHeight { get; init; }
    /// <summary>Subgroup 0..7 translation (x, y) and angle (1/256 turn) after the frame's controls.</summary>
    public required (int X, int Y, int Angle)[] Subgroups { get; init; }
    /// <summary>The VRAM rectangles (x, y, width, height in words) the frame sampled: sheet texels and palette rows.</summary>
    public IReadOnlyList<(int X, int Y, int Width, int Height)> Reads { get; init; } = [];
    public bool Empty => Pieces.Count == 0;

    /// <summary>Only the pieces whose subgroup bit is in <paramref name="mask"/>, on this frame's canvas (kernel 8001e3d8 part mask test).</summary>
    public RgbaImage Layer(int mask)
    {
        var result = new RgbaImage(Image.Width, Image.Height);
        foreach (var piece in Pieces) if ((mask & 1 << piece.Subgroup) != 0) result.PaintOpaque(piece.Image, piece.X - Left, piece.Y - Top);
        return result;
    }
}

/// <summary>
/// The one sprite-bank decoder: party, NPC, Gear, special-animation, battle and world-map drawings all use this format.
/// Layout: u32 section count (&gt;= 3), u32 offsets of the animation table, the frame table and the palettes.
/// Animation table: u16 count (low 6 bits), u16 offset per animation (relative to the table), then the frame alias bytes.
/// Frame table: u16 count (low 9 bits; bit 15 = sheet pictures already in VRAM), u16 offset per frame (1-based).
/// Palettes: u16 palette count, u16 variant count, then 16-colour (32-byte) palettes.
/// </summary>
public sealed partial class SpriteBank
{
    public byte[] Data { get; private set; } = null!;
    public int AnimationTable { get; private set; }
    public int FrameTable { get; private set; }
    public int PaletteTable { get; private set; }
    public int AnimationCount { get; private set; }
    public int FrameCount { get; private set; }
    /// <summary>Frame table bit 0x8000: pieces are rectangles of pictures already in VRAM.</summary>
    public bool SheetPictures { get; private set; }
    public byte[] FrameAliases { get; private set; } = [];
    public int PaletteCount { get; private set; }
    public int PaletteVariants { get; private set; }

    public SpriteBank(byte[] data) => Reload(data);

    /// <summary>Decode replacement bytes in the same native sprite-buffer owner. Existing references to this set remain valid.</summary>
    public void Reload(byte[] data)
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        if (data.Length < 16) throw new InvalidDataException("Sprite bank is shorter than its header.");
        uint count = U32(0);
        if (count < 3 || count > 64) throw new InvalidDataException($"Invalid sprite bank section count {count}.");
        AnimationTable = (int)U32(4); FrameTable = (int)U32(8); PaletteTable = (int)U32(12);
        // 80022258..80022290 add each section offset to the bank base without a check. A bank without palettes stores 0
        // for that section (directory 14's ability 221: sections 1c, 3320, 0): its palette words are then the bank's own
        // first words, as in retail.
        foreach (int offset in new[] { AnimationTable, FrameTable })
            if (offset < 16 || offset + 4 > data.Length) throw new InvalidDataException($"Sprite bank section offset 0x{offset:x} is outside the bank (0x{data.Length:x} bytes).");
        if (PaletteTable != 0 && PaletteTable < 16 || PaletteTable + 4 > data.Length) throw new InvalidDataException($"Sprite bank palette section offset 0x{PaletteTable:x} is outside the bank (0x{data.Length:x} bytes).");
        AnimationCount = U16(AnimationTable) & 63;
        int firstHeader = AnimationCount == 0 ? 2 : int.MaxValue;
        for (int index = 0; index < AnimationCount; index++) firstHeader = Math.Min(firstHeader, U16(AnimationTable + 2 + index * 2));
        int aliasStart = AnimationTable + (AnimationCount + 1) * 2, aliasEnd = AnimationTable + firstHeader;
        FrameAliases = aliasEnd > aliasStart ? data.AsSpan(aliasStart, Math.Min(aliasEnd, data.Length) - aliasStart).ToArray() : [];
        int frames = U16(FrameTable);
        FrameCount = frames & 0x1ff; SheetPictures = (frames & 0x8000) != 0;
        PaletteCount = U16(PaletteTable); PaletteVariants = U16(PaletteTable + 2);
    }

    public uint U32(int at) => at >= 0 && at + 4 <= Data.Length ? BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(at)) : throw Outside(at, 4);
    public ushort U16(int at) => at >= 0 && at + 2 <= Data.Length ? BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(at)) : throw Outside(at, 2);
    public short S16(int at) => (short)U16(at);
    public byte U8(int at) => at >= 0 && at < Data.Length ? Data[at] : throw Outside(at, 1);
    public sbyte S8(int at) => (sbyte)U8(at);
    private InvalidDataException Outside(int at, int size) => new($"Sprite bank read of {size} bytes at 0x{at:x} is outside the bank (0x{Data.Length:x} bytes).");

    /// <summary>800245d8 reads the raw table word, including entries beyond the declared enumeration count
    /// (field material 0x200000 requests animation 6 on sets declaring only 5). Reads remain bounded by this bank.</summary>
    public int AnimationHeader(int animation)
    {
        if (animation < 0) throw new ArgumentOutOfRangeException(nameof(animation));
        long entry = (long)AnimationTable + 2 + (long)animation * 2;
        if (entry > Data.Length - 2) throw new InvalidDataException($"Sprite animation table entry {animation} is outside the bank (0x{Data.Length:x} bytes).");
        int header = AnimationTable + U16((int)entry);
        if (header > Data.Length - 6) throw Outside(header, 6);
        return header;
    }

    /// <summary>The bytes that follow this bank where it is loaded (the rest of its field section after the member), which
    /// a palette read past the bank's end continues into; empty for a bank loaded on its own.</summary>
    public ReadOnlyMemory<byte> Following { get; init; }

    /// <summary>Colour <paramref name="index"/> of palette <paramref name="palette"/> in variant <paramref name="variant"/> (a variant is PaletteCount palettes further).</summary>
    public ushort Color(int palette, int variant, int index)
    {
        if (palette < 0 || variant < 0 || index < 0) throw new ArgumentOutOfRangeException(nameof(variant));
        return PaletteWord(PaletteTable + 4 + ((long)palette + (long)variant * PaletteCount) * 32 + index * 2);
    }

    /// <summary>The palette words of <paramref name="variant"/> as the draw uploads them (8001dbb4..8001dc10: PaletteCount
    /// x 16 words from table + 4 + variant x PaletteCount x 32 bytes). The draw never reads the declared variant count
    /// (table + 2): field 236's third bank declares none beyond 0 and is drawn with variant 1, whose words run past the
    /// bank (<see cref="PaletteWord"/>).</summary>
    public ushort[] PaletteWords(int variant)
    {
        if (variant < 0) throw new ArgumentOutOfRangeException(nameof(variant));
        var words = new ushort[PaletteCount * 16];
        for (int index = 0; index < words.Length; index++) words[index] = PaletteWord(PaletteTable + 4 + ((long)variant * PaletteCount * 16 + index) * 2);
        return words;
    }

    /// <summary>A palette word at bank offset <paramref name="at"/>, read as the console reads memory: past the bank's end
    /// it continues into <see cref="Following"/>. Past that lies whatever the heap holds after the section's allocation
    /// (80031bdc), which the disc does not define; those bytes read as 0 (transparent black).</summary>
    private ushort PaletteWord(long at)
    {
        if (at < 0) throw Outside((int)Math.Min(at, int.MaxValue), 2);
        int low = PaletteByte(at), high = PaletteByte(at + 1);
        return (ushort)(low | high << 8);
    }

    /// <summary>A byte at bank offset <paramref name="at"/> as the console reads memory where the bank is loaded: past the
    /// bank's end it continues into <see cref="Following"/>, and past that the heap's undefined bytes read as 0.</summary>
    public byte LoadedByte(long at) => at >= 0 ? PaletteByte(at) : throw Outside((int)Math.Max(at, int.MinValue), 1);
    /// <summary>A halfword as <see cref="LoadedByte"/> reads it.</summary>
    public ushort LoadedU16(long at) => (ushort)(LoadedByte(at) | LoadedByte(at + 1) << 8);

    private byte PaletteByte(long at)
    {
        if (at < Data.Length) return Data[at];
        long following = at - Data.Length;
        return following < Following.Length ? Following.Span[(int)following] : (byte)0;
    }

    /// <summary>Colour <paramref name="index"/> of palette <paramref name="palette"/>: from VRAM where the sheet says the
    /// palettes were uploaded, else the bank's own.</summary>
    private Func<int, ushort> Colors(int palette, int variant, SpriteSheet? sheet, List<(int, int, int, int)> reads, int count)
    {
        if (sheet?.Clut is not { } clut) return index => Color(palette, variant, index);
        int x = clut.X + palette * 16, y = clut.Y;
        if ((uint)y >= PsxVram.Height || x < 0 || x >= PsxVram.Width) throw new InvalidDataException($"Sprite palette {palette} at VRAM ({x}, {y}) is outside the frame buffer.");
        reads.Add((x, y, Math.Min(count, PsxVram.Width - x), 1));
        return index => Word(sheet.Vram, x + index, y);
    }

    /// <summary>
    /// Compose frame <paramref name="number"/> (1-based; 0 and frames with no pieces draw nothing). Sheet-picture banks need
    /// <paramref name="sheet"/>; <paramref name="variant"/> selects a palette variant (fe palette commands).
    /// </summary>
    public SpriteFrame Frame(int number, SpriteSheet? sheet = null, int variant = 0)
    {
        var none = new (int, int, int)[8];
        if (number == 0) return new() { Number = 0, Left = 0, Top = 0, Image = new RgbaImage(1, 1), Pieces = [], Subgroups = none };
        if (number < 1 || number > FrameCount) throw new InvalidDataException($"Sprite frame {number} is outside the bank's {FrameCount} frames.");
        if (variant < 0) throw new ArgumentOutOfRangeException(nameof(variant));
        if (SheetPictures && sheet == null) throw new InvalidDataException("This sprite bank's pictures are already in VRAM: its field VRAM and bank origin are required.");
        int frames = FrameTable, data = frames + U16(frames + number * 2);
        int header = U8(data), count = header & 63;
        if (count == 0) return new() { Number = number, Left = 0, Top = 0, Image = new RgbaImage(1, 1), Pieces = [], Subgroups = none };
        int cursor = data + (SheetPictures ? 4 + count * 2 : 6 + count * 4);
        var groups = new (int X, int Y, int Angle)[8];
        var placed = new List<(int X, int Y, RgbaImage Image, int Group)>();
        int group = 4;
        var reads = new List<(int, int, int, int)>();
        for (int piece = 0; piece < count; piece++)
        {
            bool flipY = false;
            while ((U8(cursor) & 0x80) != 0)
            {
                int control = U8(cursor++);
                if ((control & 0x40) != 0)
                {
                    group = control & 7;
                    if ((control & 0x20) != 0) { groups[group].X = S8(cursor); groups[group].Y = S8(cursor + 1); cursor += 2; }
                    groups[group].Angle = (control & 0x10) != 0 ? U8(cursor++) : 0;
                    continue;
                }
                flipY = (control & 4) != 0;
                if ((control & 1) != 0) cursor++;
                if ((control & 2) != 0) cursor++;
            }
            int flags = U8(cursor);
            var image = SheetPictures ? SheetPiece(data, piece, flags, sheet!, variant, reads) : PackedPiece(data, piece, flags, variant, sheet, reads);
            if ((flags & 64) != 0) image = image.FlippedX();
            if (flipY) image = image.FlippedY();
            int x, y;
            if ((header & 0x80) != 0) { x = S16(cursor + 1); y = S16(cursor + 3); cursor += 5; }
            else { x = S8(cursor + 1); y = S8(cursor + 2); cursor += 3; }
            placed.Add((x, y, image, group));
        }
        // Subgroup transforms apply after the whole frame is parsed: a later control can move a group already used.
        var pieces = new List<SpritePiece>(placed.Count);
        foreach (var (x0, y0, picture, g) in placed)
        {
            int x = x0, y = y0; var image = picture;
            var (tx, ty, angle) = groups[g];
            if (angle != 0) (image, x, y) = Rotate(image, x, y, angle);
            pieces.Add(new(x + tx, y + ty, image, g));
        }
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        foreach (var piece in pieces)
        {
            left = Math.Min(left, piece.X); top = Math.Min(top, piece.Y);
            right = Math.Max(right, piece.X + piece.Image.Width); bottom = Math.Max(bottom, piece.Y + piece.Image.Height);
        }
        var composed = new RgbaImage(right - left, bottom - top);
        foreach (var piece in pieces) composed.PaintOpaque(piece.Image, piece.X - left, piece.Y - top);
        return new() { Number = number, Left = left, Top = top, Image = composed, Pieces = pieces, SourceExtent = U8(data + 1), SourceHeight = U8(data + 3), Subgroups = groups, Reads = reads };
    }

    /// <summary>Frame <paramref name="number"/>'s header bytes 1 and 3 (the composer scales them into the drawing's +38 and
    /// +36, 8001d5e0 / 8001dcdc).</summary>
    public (int Byte1, int Byte3) FrameExtent(int number)
    {
        int data = FrameTable + U16(FrameTable + number * 2);
        return (U8(data + 1), U8(data + 3));
    }

    /// <summary>The subgroup offsets (x, y, angle) frame <paramref name="number"/>'s controls set, without composing its
    /// pictures: the table a battle sprite's drawing object keeps for its current frame (object +34, read by kernel bc).</summary>
    public (int X, int Y, int Angle)[] Subgroups(int number)
    {
        var groups = new (int X, int Y, int Angle)[8];
        if (number < 1 || number > FrameCount) return groups;
        int data = FrameTable + U16(FrameTable + number * 2), header = U8(data), count = header & 63;
        int cursor = data + (SheetPictures ? 4 + count * 2 : 6 + count * 4);
        for (int piece = 0; piece < count; piece++)
        {
            while ((U8(cursor) & 0x80) != 0)
            {
                int control = U8(cursor++);
                if ((control & 0x40) != 0)
                {
                    int group = control & 7;
                    if ((control & 0x20) != 0) { groups[group].X = S8(cursor); groups[group].Y = S8(cursor + 1); cursor += 2; }
                    groups[group].Angle = (control & 0x10) != 0 ? U8(cursor++) : 0;
                    continue;
                }
                if ((control & 1) != 0) cursor++;
                if ((control & 2) != 0) cursor++;
            }
            cursor += (header & 0x80) != 0 ? 5 : 3;
        }
        return groups;
    }

    /// <summary>A piece stored in the bank: u8 width, u8 height, u16 depth (bit 0: 8-bit), then 4- or 8-bit indices.</summary>
    private RgbaImage PackedPiece(int frame, int piece, int flags, int variant, SpriteSheet? sheet, List<(int, int, int, int)> reads)
    {
        int tile = FrameTable + U16(frame + 6 + piece * 4) * 4;
        int width = U8(tile), height = U8(tile + 1), depth = U16(tile + 2) & 1;
        var image = new RgbaImage(width, height);
        int pixels = tile + 4;
        if (pixels + (depth == 1 ? width * height : (width * height + 1) / 2) > Data.Length) throw Outside(pixels, width * height);
        var color = Colors(flags & 15, variant, sheet, reads, depth == 1 ? 256 : 16);
        for (int index = 0; index < width * height; index++)
        {
            int value = depth == 1 ? Data[pixels + index] : (Data[pixels + index / 2] >> (index % 2 * 4)) & 15;
            PsxVram.Color(color(value), image.Pixels.AsSpan(index * 4, 4));
        }
        return image;
    }

    /// <summary>
    /// A piece already in VRAM: format byte (bit 0 8-bit, bits 1..3 page, bit 4 = 16-bit format with its own CLUT), then u, v,
    /// width, height. Kernel 8001d8b8..8001d97c places the page from the bank origin or the actor's page table.
    /// </summary>
    private RgbaImage SheetPiece(int frame, int piece, int flags, SpriteSheet sheet, int variant, List<(int, int, int, int)> reads)
    {
        int tile = FrameTable + U16(frame + 4 + piece * 2);
        int format = U8(tile);
        bool embedded = (format & 16) != 0;
        if (embedded) { format = U8(tile) | U8(tile + 1) << 8; tile++; }
        int u = U8(tile + 1), v = U8(tile + 2), width = U8(tile + 3), height = U8(tile + 4);
        int depth = format & 1, packing = depth == 1 ? 2 : 4, bits = depth == 1 ? 8 : 4;
        int tx, ty; Func<int, ushort> color;
        if (embedded)
        {
            int page = (format >> 1) & 7;
            tx = 768 + (page & 3) * 64; ty = (page >> 2) * 256;
            int cx = (format >> 1) & 240, cy = ((format >> 9) & 15) + 460;
            color = index => Word(sheet.Vram, cx + index, cy);
            reads.Add((cx, cy, Math.Min(depth == 1 ? 256 : 16, PsxVram.Width - cx), 1));
        }
        else if (sheet.Pages != null)
        {
            int page = (format & 14) >> 1;
            (int X, int Y) place;
            if (page == 0) place = sheet.Origin;
            else if (!sheet.Pages.TryGetValue(page, out place)) throw new InvalidDataException($"Sprite sheet page {page} has no entry in its actor page table.");
            if ((place.Y & ~0x1ff) != 0) throw new InvalidDataException("Sprite page table row is outside VRAM.");
            tx = (place.X & 0x3ff) & ~63; ty = place.Y & 0x100;
            u = (u + ((place.X & 63) >> 2)) & 255; v = (v + (place.Y & 255)) & 255;
            color = Colors(flags & 15, variant, sheet, reads, depth == 1 ? 256 : 16);
        }
        else
        {
            // 8001d934..8001d97c: without an actor page table the origin plus page offset wraps to ten VRAM X bits.
            tx = ((sheet.Origin.X + (format & 14) * 32) & 0x3ff) & ~63; ty = sheet.Origin.Y & ~255;
            u = (u + ((sheet.Origin.X & 63) >> (depth == 1 ? 1 : 2))) & 255; v = (v + (sheet.Origin.Y & 255)) & 255;
            color = Colors(flags & 15, variant, sheet, reads, depth == 1 ? 256 : 16);
        }
        // The texels the piece samples: its rectangle of the page, or the whole page when its u/v wrap.
        int pageWords = 256 / packing;
        if (u + width <= 256 && v + height <= 256) reads.Add((tx + u / packing, ty + v, (u + width + packing - 1) / packing - u / packing, height));
        else reads.Add((tx, ty, Math.Min(pageWords, PsxVram.Width - tx), Math.Min(256, PsxVram.Height - ty)));
        var image = new RgbaImage(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int xs = (u + x) & 255, ys = (v + y) & 255;
                ushort word = Word(sheet.Vram, tx + xs / packing, ty + ys);
                int index = (word >> (xs % packing * bits)) & ((1 << bits) - 1);
                PsxVram.Color(color(index), image.Pixels.AsSpan((y * width + x) * 4, 4));
            }
        return image;
    }

    private static ushort Word(PsxVram vram, int x, int y) => (uint)x < PsxVram.Width && (uint)y < PsxVram.Height ? vram[x, y] : throw new InvalidDataException($"Sprite sheet read of VRAM word ({x}, {y}) is outside the frame buffer.");

    /// <summary>Rotates a piece about the sprite origin by angle/256 turn, nearest sampling at pixel centres.</summary>
    private static (RgbaImage, int, int) Rotate(RgbaImage image, int x, int y, int angle)
    {
        double radians = angle * Math.Tau / 256, c = Math.Cos(radians), s = Math.Sin(radians);
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (int px in new[] { x, x + image.Width })
            foreach (int py in new[] { y, y + image.Height })
            {
                double rx = c * px - s * py, ry = s * px + c * py;
                minX = Math.Min(minX, rx); maxX = Math.Max(maxX, rx); minY = Math.Min(minY, ry); maxY = Math.Max(maxY, ry);
            }
        int left = (int)Math.Floor(minX + 1e-8), top = (int)Math.Floor(minY + 1e-8), right = (int)Math.Ceiling(maxX - 1e-8), bottom = (int)Math.Ceiling(maxY - 1e-8);
        var result = new RgbaImage(right - left, bottom - top);
        for (int oy = 0; oy < result.Height; oy++)
            for (int ox = 0; ox < result.Width; ox++)
            {
                double px = ox + .5 + left, py = oy + .5 + top;
                // Inverse rotation back into the piece.
                double sx = c * px + s * py - x, sy = -s * px + c * py - y;
                int ix = (int)Math.Floor(sx), iy = (int)Math.Floor(sy);
                if (ix < 0 || iy < 0 || ix >= image.Width || iy >= image.Height) continue;
                Buffer.BlockCopy(image.Pixels, (iy * image.Width + ix) * 4, result.Pixels, (oy * result.Width + ox) * 4, 4);
            }
        return (result, left, top);
    }
}
