using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Xeno.Disc;

/// <summary>
/// The merchant program's drawings read from the disc at load time (program 16/7, base 801c5000): the menu glyph table
/// (menu bundle 16/-1 part 2) over the 33 TIMs of part 1 and the palette TIM of part 0, uploaded through the one VRAM loader
/// (<see cref="BattleInterfaceSource.Glyphs"/>), and the raster labels the merchant draws as text through the one font
/// (<see cref="LabelRaster"/>): item, weapon and accessory names (system banks 22 / 23 / 17), prices, sale prices and counts
/// in the digit codes of system bank 27, shop descriptions (menu table members 41 / 39 / 40) and menu text (part 3: 124,
/// 140..154). Reference: asset_pipeline/shop_assets.py.
/// </summary>
public sealed class ShopInterfaceData
{
    public required Dictionary<string, RgbaImage> Textures { get; init; }
    public required InterfaceQuad[]?[] Glyphs { get; init; }
    /// <summary>Raster labels by group ("names", "prices", "sale_prices", "descriptions", "text", "counts", "row_counts") and id.</summary>
    public required Dictionary<string, Dictionary<int, RgbaImage>> Labels { get; init; }
    public required HashSet<int> EmptyDescriptions { get; init; }
    /// <summary>The window pieces' semi-transparent variants (key + "-average": STP colours half-opaque, 801c875c).</summary>
    public required Dictionary<string, RgbaImage> Averages { get; init; }
    /// <summary>801d2194 / 801d21b0: the cursor points, three for the main menu, then four for the sell categories.</summary>
    public required (int X, int Y)[] Cursors { get; init; }
}

public static class ShopInterfaceSource
{
    private const long Base = 0x801c5000;

    public static ShopInterfaceData Load(XenoDisc disc, XenoFont font)
    {
        var bundle = ResourceContainer.Split(disc.DirectoryFile(XenoDisc.KernelDirectory, -1));
        byte[] palette = XenoDisc.Unpack(bundle[0]), images = XenoDisc.Unpack(bundle[1]), glyphFont = XenoDisc.Unpack(bundle[2]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(glyphFont) != 385) throw new InvalidDataException("Unverified original menu glyph table.");
        // The palette TIM goes up after the 33 image TIMs (one container: 801c7370).
        var uploads = ResourceContainer.Split(images).Append(palette).ToArray();
        var container = new List<byte>(); container.AddRange(BitConverter.GetBytes(uploads.Length));
        int cursor = 4 + 4 * uploads.Length;
        foreach (var upload in uploads) { container.AddRange(BitConverter.GetBytes(cursor)); cursor += upload.Length; }
        foreach (var upload in uploads) container.AddRange(upload);
        var (textures, glyphs) = BattleInterfaceSource.Glyphs(glyphFont, container.ToArray(), "shop.ui.");
        // Window pieces 253..260 are drawn semi-transparent (801c875c): their texels with STP set are half-opaque.
        var vram = new PsxVram(); ModelTextures.Upload(vram, container.ToArray(), relocate: false);
        var averages = new Dictionary<string, RgbaImage>(StringComparer.Ordinal);
        for (int glyph = 253; glyph <= 260; glyph++)
        {
            var quad = glyphs[glyph]![0]; var key = quad.Texture!;
            var parts = key["shop.ui.".Length..].Split('-');
            int status = Convert.ToInt32(parts[0], 16), clut = Convert.ToInt32(parts[1], 16), u = int.Parse(parts[2]), v = int.Parse(parts[3]);
            averages.TryAdd(key + "-average", vram.DecodePage(status, clut, u, v, quad.Width, quad.Height, semiTransparent: true));
        }

        var overlay = disc.DirectoryFile(XenoDisc.KernelDirectory, 7);
        int At(long address) => (int)(address - Base);
        if (!Enumerable.Range(0, 8).Select(i => BinaryPrimitives.ReadInt32LittleEndian(overlay.AsSpan(At(0x801d1f54) + i * 4))).SequenceEqual(new[] { 265, 309, 266, 310, 267, 311, 65535, 65535 })) throw new InvalidDataException("Unverified original shop main menu.");
        if (!Enumerable.Range(0, 8).Select(i => BinaryPrimitives.ReadInt32LittleEndian(overlay.AsSpan(At(0x801d1f8c) + i * 4))).SequenceEqual(new[] { 272, 315, 273, 314, 274, 313, 275, 312 })) throw new InvalidDataException("Unverified original sell categories.");
        if (!Enumerable.Range(0, 6).Select(i => BinaryPrimitives.ReadInt32LittleEndian(overlay.AsSpan(At(0x801d2248) + i * 4))).SequenceEqual(new[] { 232, 78, 232, 88, 232, 100 })) throw new InvalidDataException("Unverified original shop money positions.");
        if (!Enumerable.Range(0, 9).Select(i => BinaryPrimitives.ReadInt32LittleEndian(overlay.AsSpan(At(0x801d21cc) + i * 4))).SequenceEqual(Enumerable.Range(0, 9).Select(i => 72 + 26 * i))) throw new InvalidDataException("Unverified original shop portrait positions.");

        var system = ResourceContainer.Split(XenoDisc.Unpack(disc.DirectoryFile(1, 5)));
        var tables = ResourceContainer.Split(disc.DirectoryFile(XenoDisc.KernelDirectory, 0));
        var items = XenoDisc.Unpack(ResourceContainer.Split(disc.DirectoryFile(12, 1), maxCount: 1024)[2]);
        var records = new Dictionary<int, byte[]> { [0] = items, [1] = XenoDisc.Unpack(tables[1]), [2] = XenoDisc.Unpack(tables[2]) };
        var names = new Dictionary<int, byte[]> { [0] = system[22], [1] = system[23], [2] = system[17] };
        var priceOffsets = new Dictionary<int, int> { [0] = 2, [1] = 4, [2] = 2 };
        var codes = system[27];
        var bundleStock = XenoDisc.Unpack(bundle[6]);
        var labels = new Dictionary<string, Dictionary<int, byte[]>>(StringComparer.Ordinal);
        Dictionary<int, byte[]> Group(string name) => labels.TryGetValue(name, out var group) ? group : labels[name] = new();
        byte[] Number(long value, int width)
        {
            var text = new List<byte>();
            foreach (char c in value.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(width))
            {
                int code = c == ' ' ? 195 : 16 + (c - '0');
                text.AddRange(codes.AsSpan(code * 2, 2).ToArray().SkipWhile(b => b == 0));
            }
            return text.ToArray();
        }
        foreach (var (bank, table) in names)
        {
            int count = BattleInterfaceSource.Entries(table, 1024), limit = Math.Min(256, Math.Min(records[bank].Length / 16, count));
            for (int item = 1; item < limit; item++) if (BattleInterfaceSource.Entry(table, item) is { } text) Group("names")[bank * 256 + item] = text;
        }
        // Prices of every stocked item (merchant records: 40 x 92 bytes; weapons +0, accessories +30, items +60).
        var stocked = new SortedSet<int>();
        foreach (var (bank, offset) in new[] { (1, 0), (2, 30), (0, 60) })
            for (int merchant = 0; merchant < 40; merchant++) foreach (byte item in bundleStock.AsSpan(merchant * 92 + offset, 30)) if (item != 0) stocked.Add(bank * 256 + item);
        foreach (int item in stocked) Group("prices")[item] = Number(BinaryPrimitives.ReadUInt16LittleEndian(records[item >> 8].AsSpan((item & 255) * 16 + priceOffsets[item >> 8])), 5);
        for (int quantity = 0; quantity < 100; quantity++) { Group("counts")[quantity] = Number(quantity, 2); Group("row_counts")[quantity] = Number(quantity, 5); }
        Group("sale_prices")[0] = Number(0, 5);
        foreach (var (bank, data) in records)
            for (int item = 1; item < Math.Min(256, data.Length / 16); item++) Group("sale_prices")[bank * 256 + item] = Number(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(item * 16 + priceOffsets[bank])) >> 1, 5);
        var descriptions = new Dictionary<int, byte[]> { [0] = XenoDisc.Unpack(tables[41]), [1] = XenoDisc.Unpack(tables[39]), [2] = XenoDisc.Unpack(tables[40]) };
        var empty = new HashSet<int>();
        foreach (int item in stocked)
        {
            var table = descriptions[item >> 8];
            if ((item & 255) >= BattleInterfaceSource.Entries(table, 1024)) throw new InvalidDataException($"Missing original shop description {item}.");
            if (BattleInterfaceSource.Entry(table, item & 255) is { } text) Group("descriptions")[item] = text; else empty.Add(item);
        }
        var menuText = XenoDisc.Unpack(bundle[3]);
        foreach (int id in new[] { 124 }.Concat(Enumerable.Range(140, 15)))
            Group("text")[id] = BattleInterfaceSource.Entry(menuText, id) ?? throw new InvalidDataException($"Missing original shop text {id}.");

        var rasters = new Dictionary<string, Dictionary<int, RgbaImage>>(StringComparer.Ordinal);
        foreach (var (group, entries) in labels)
        {
            var target = rasters[group] = new();
            foreach (var (id, text) in entries) if (LabelRaster.Render(font, text, disc) is { } image) target[id] = image;
        }
        var cursors = Enumerable.Range(0, 7).Select(i => (BinaryPrimitives.ReadInt32LittleEndian(overlay.AsSpan(At(0x801d2194) + i * 4)), BinaryPrimitives.ReadInt32LittleEndian(overlay.AsSpan(At(0x801d21b0) + i * 4)))).ToArray();
        return new() { Textures = textures, Glyphs = glyphs, Labels = rasters, EmptyDescriptions = empty, Averages = averages, Cursors = cursors };
    }
}
