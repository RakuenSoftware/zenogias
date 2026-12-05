// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Xeno.Disc;

/// <summary>
/// Pictures decoded from one VRAM state and named by what they read: "texture-PPPP-CCCC[-u-v-w-h]" for a page
/// rectangle through a CLUT, "texture-PPPP-CCCC-atlas-HASH" for packed rectangles. One name per distinct read.
/// </summary>
public sealed class VramPictureSet
{
    public readonly record struct Region(int U, int V, int Width, int Height, int X, int Y);
    public sealed record AtlasLayout(int Width, int Height, Region[] Regions);

    private readonly PsxVram _vram;
    /// <summary>Decoded pictures in creation order.</summary>
    public Dictionary<string, RgbaImage> Pictures { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, AtlasLayout> Layouts { get; } = new(StringComparer.Ordinal);
    public List<string> Order { get; } = new();

    public VramPictureSet(PsxVram vram, bool relocate = false) { _vram = vram; Relocate = relocate; }
    /// <summary>Every page and CLUT is moved as a relocated rig's are (<see cref="ModelTextures.RelocatePage"/>).</summary>
    public bool Relocate { get; }
    public PsxVram Vram => _vram;

    private void Add(string key, RgbaImage image) { Pictures[key] = image; Order.Add(key); }

    /// <summary>A picture this set decodes with its own reader (a cut of a page, a span across pages, a composed sprite
    /// frame): <c>Render</c> decodes it from the VRAM as it is now, <c>Reads</c> are the rectangles it samples.</summary>
    private sealed record Reader(Func<PsxVram, RgbaImage> Render, (int X, int Y, int Width, int Height)[] Reads);
    private readonly Dictionary<string, Reader> _readers = new(StringComparer.Ordinal);

    /// <summary>Adds the picture <paramref name="key"/> decoded by <paramref name="render"/> from this set's VRAM, sampling
    /// <paramref name="reads"/>; the live owner decodes it again like every other picture of the set when a write touches
    /// one of them.</summary>
    public string Picture(string key, Func<PsxVram, RgbaImage> render, params (int X, int Y, int Width, int Height)[] reads)
    {
        if (Pictures.ContainsKey(key)) return key;
        _readers[key] = new(render, reads);
        Add(key, render(_vram));
        return key;
    }
    public void Remove(string key) { if (Pictures.Remove(key)) { Order.Remove(key); _readers.Remove(key); } }

    public static string Name(int status, int clut, (int U, int V, int Width, int Height)? rect = null) =>
        $"texture-{status:x4}-{clut:x4}" + (rect is { } r ? FormattableString.Invariant($"-{r.U}-{r.V}-{r.Width}-{r.Height}") : "");

    /// <summary>The page rectangle through the CLUT (the whole page when <paramref name="rect"/> is null).</summary>
    public string Page(int status, int clut, (int U, int V, int Width, int Height)? rect = null)
    {
        if (Relocate) (status, clut) = ModelTextures.RelocatePage(status, clut);
        string key = Name(status, clut, rect);
        if (Pictures.ContainsKey(key)) return key;
        var (u, v, width, height) = rect ?? (0, 0, 256, 256);
        Add(key, _vram.DecodePage(status, clut, u, v, width, height));
        return key;
    }

    /// <summary>The name <see cref="Page"/> gives the page rectangle through the CLUT, without decoding it (a caller that only
    /// packs the rectangle into an atlas).</summary>
    public string PageName(int status, int clut, (int U, int V, int Width, int Height)? rect = null)
    {
        if (Relocate) (status, clut) = ModelTextures.RelocatePage(status, clut);
        return Name(status, clut, rect);
    }

    /// <summary>Rectangles of one page and CLUT packed into one picture, each with an 8-pixel edge-repeated gutter.
    /// <paramref name="regionPictures"/> also adds each rectangle as its own picture.</summary>
    public string Atlas(int status, int clut, AtlasLayout layout, bool regionPictures = true)
    {
        if (Relocate) (status, clut) = ModelTextures.RelocatePage(status, clut);
        string key = $"texture-{status:x4}-{clut:x4}-atlas-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(Repr(layout))))[..16];
        if (Pictures.ContainsKey(key)) return key;
        Layouts[key] = layout;
        if (regionPictures) foreach (var region in layout.Regions) Page(status, clut, (region.U, region.V, region.Width, region.Height));
        Add(key, Compose(status, clut, layout));
        return key;
    }

    private RgbaImage Compose(int status, int clut, AtlasLayout layout)
    {
        var image = new RgbaImage(layout.Width, layout.Height);
        foreach (var region in layout.Regions) image.Paste(_vram.DecodePage(status, clut, region.U, region.V, region.Width, region.Height).EdgePadded(8), region.X, region.Y);
        return image;
    }

    /// <summary>The picture <paramref name="key"/> decoded again from the VRAM as it is now (same name, same size).</summary>
    public RgbaImage Render(string key)
    {
        if (_readers.TryGetValue(key, out var reader)) return reader.Render(_vram);
        var (status, clut, rect) = ParseAny(key);
        if (Layouts.TryGetValue(key, out var layout)) return Compose(status, clut, layout);
        var (u, v, width, height) = rect ?? (0, 0, 256, 256);
        return _vram.DecodePage(status, clut, u, v, width, height);
    }

    /// <summary>The VRAM rectangles (x, y, width, height in words) picture <paramref name="key"/> samples: its texels and,
    /// for 4/8-bit pages, its CLUT row. A write that touches one of them changes the picture.</summary>
    public IReadOnlyList<(int X, int Y, int Width, int Height)> Reads(string key)
    {
        if (_readers.TryGetValue(key, out var reader)) return reader.Reads;
        var (status, clut, rect) = ParseAny(key);
        var result = new List<(int, int, int, int)>();
        IEnumerable<(int U, int V, int Width, int Height)> rects = Layouts.TryGetValue(key, out var layout)
            ? layout.Regions.Select(r => (r.U, r.V, r.Width, r.Height)) : [rect ?? (0, 0, 256, 256)];
        foreach (var r in rects) result.Add(PageWords(status, r.U, r.V, r.Width, r.Height));
        int depth = status >> 7 & 3;
        if (depth < 2) result.Add(((clut & 63) * 16, clut >> 6 & 0x3ff, Math.Min(depth == 0 ? 16 : 256, PsxVram.Width - (clut & 63) * 16), 1));
        return result;
    }

    /// <summary>The words texels (u..u+w, v..v+h) of a page occupy.</summary>
    public static (int X, int Y, int Width, int Height) PageWords(int status, int u, int v, int width, int height)
    {
        int packing = (status >> 7 & 3) switch { 0 => 4, 1 => 2, _ => 1 };
        int left = u / packing, right = (u + width + packing - 1) / packing;
        return ((status & 15) * 64 + left, (status >> 4 & 1) * 256 + v, right - left, height);
    }

    private static (int Status, int Clut, (int U, int V, int Width, int Height)? Rect) ParseAny(string key)
    {
        int atlas = key.IndexOf("-atlas-", StringComparison.Ordinal);
        return Parse(atlas < 0 ? key : key[..atlas]);
    }

    /// <summary>Python's repr of the converter's layout tuple, so atlas names agree between the two paths.</summary>
    private static string Repr(AtlasLayout layout)
    {
        var regions = layout.Regions.Select(r => FormattableString.Invariant($"({r.U}, {r.V}, {r.Width}, {r.Height}, {r.X}, {r.Y})")).ToArray();
        string tuple = regions.Length == 1 ? $"({regions[0]},)" : $"({string.Join(", ", regions)})";
        return FormattableString.Invariant($"({layout.Width}, {layout.Height}, {tuple})");
    }

    /// <summary>Parses "texture-PPPP-CCCC-u-v-w-h" back into its page, CLUT and rectangle.</summary>
    public static (int Status, int Clut, (int U, int V, int Width, int Height)? Rect) Parse(string key)
    {
        var parts = key.Split('-');
        if (parts.Length < 3 || parts[0] != "texture") throw new InvalidDataException($"Not a page picture name: {key}.");
        int status = int.Parse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture), clut = int.Parse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (parts.Length == 7) return (status, clut, (int.Parse(parts[3], CultureInfo.InvariantCulture), int.Parse(parts[4], CultureInfo.InvariantCulture), int.Parse(parts[5], CultureInfo.InvariantCulture), int.Parse(parts[6], CultureInfo.InvariantCulture)));
        if (parts.Length == 3) return (status, clut, null);
        throw new InvalidDataException($"Not a page rectangle name: {key}.");
    }
}
