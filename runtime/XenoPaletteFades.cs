using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>Original palette-row fades (fe dd) over the installed field textures.
/// Each installed texture reads one VRAM palette row, so scaling that row's
/// 5-bit channels is the same per-colour function applied to the texture's
/// decoded pixels. A row owns that function; the pictures bound to materials
/// are redrawn through it. A palette upload (fe 77) starts the row afresh.</summary>
public sealed class XenoPaletteFades
{
    private sealed class Picture
    {
        public required Texture2D Source; public required Row Owner;
        public ImageTexture? Drawn; public Image? Canvas; public byte[] Pixels = [], Work = []; public bool Needed;
    }
    private sealed class Row
    {
        public readonly List<Picture> Pictures = new();
        /// <summary>Channel value now in VRAM, and at the last capture, for each original 5-bit channel value.</summary>
        public readonly byte[] Current = new byte[32], Captured = new byte[32];
        public bool Scaled, CapturedScaled, Replaced;
        public Row() { for (int value = 0; value < 32; value++) Current[value] = Captured[value] = (byte)value; }
    }
    private readonly FieldScene _scene;
    private readonly Dictionary<int, Row> _rows = new();
    private readonly Dictionary<Texture2D, Picture> _pictures = new();
    private readonly Dictionary<string, int[]> _uploads = new();
    private readonly byte[] _map = new byte[256];
    private int _origin = -1, _count;
    private XenoPaletteFades(FieldScene scene) { _scene = scene; }
    /// <summary>Bind the installed palette rows to their loaded pictures.</summary>
    public static XenoPaletteFades? Load(FieldScene scene, GDictionary document, GDictionary textures)
    {
        if (!document.TryGetValue("palette_rows", out var source)) return null;
        var fades = new XenoPaletteFades(scene); using var rows = source.AsGodotDictionary();
        foreach (var entry in rows)
        {
            var row = new Row(); using var names = entry.Value.AsGodotArray();
            foreach (var name in names)
            {
                if (!textures.TryGetValue(name, out var resource) || resource.AsGodotObject() is not Texture2D texture) throw new ArgumentException("A palette row names a missing texture: " + name.AsString());
                var picture = new Picture { Source = texture, Owner = row };
                if (!fades._pictures.TryAdd(texture, picture)) throw new ArgumentException("A texture belongs to two palette rows: " + name.AsString());
                row.Pictures.Add(picture);
            }
            if (row.Pictures.Count == 0 || !fades._rows.TryAdd(int.Parse(entry.Key.AsString(), System.Globalization.CultureInfo.InvariantCulture), row)) throw new ArgumentException("Invalid installed palette row.");
        }
        if (document.TryGetValue("palette_uploads", out var uploads))
        {
            using var patches = uploads.AsGodotDictionary();
            foreach (var patch in patches) { using var written = patch.Value.AsGodotArray(); var list = new int[written.Count]; for (int index = 0; index < list.Length; index++) list[index] = written[index].AsInt32(); fades._uploads.Add(patch.Key.AsString(), list); }
        }
        return fades;
    }
    /// <summary>Mode 0: remember what rows first..first+count-1 hold now.</summary>
    public Error Capture(int first, int count)
    {
        if (first < 0 || count < 1 || first + count > 512) return Error.InvalidParameter;
        _origin = first; _count = count;
        foreach (var entry in _rows)
        {
            if (entry.Key < first || entry.Key >= first + count) continue;
            var row = entry.Value; row.Current.CopyTo(row.Captured, 0); row.CapturedScaled = row.Scaled; row.Replaced = false;
        }
        return Error.Ok;
    }
    /// <summary>Mode 1: captured row index, scaled by min(factor,32)/32 per 5-bit channel.</summary>
    public Error Fade(long index, long factor)
    {
        if (_origin < 0) return Error.Unconfigured;
        if (index < 0 || index >= _count || factor < 0) return Error.InvalidParameter;
        if (!_rows.TryGetValue(_origin + (int)index, out var row)) return Error.FileMissingDependencies;
        // Retail would write the captured, older palette under the uploaded picture.
        if (row.Replaced) return Error.Unavailable;
        int scale = (int)Math.Min(factor, 32);
        for (int value = 0; value < 32; value++) row.Current[value] = (byte)(row.Captured[value] * scale >> 5);
        row.Scaled = true; Redraw(row); return Error.Ok;
    }
    /// <summary>A texture upload replaced these palette rows: their pictures show the new file unscaled.</summary>
    public void Uploaded(string patch)
    {
        if (!_uploads.TryGetValue(patch, out var rows)) return;
        foreach (int key in rows)
        {
            if (!_rows.TryGetValue(key, out var row)) continue;
            for (int value = 0; value < 32; value++) row.Current[value] = (byte)value;
            row.Scaled = false; row.Replaced = true;
            foreach (var material in _scene.Materials)
                if (material.AlbedoTexture is { } bound && _pictures.TryGetValue(bound, out var picture) && picture.Owner == row && bound == picture.Drawn) material.AlbedoTexture = picture.Source;
        }
    }
    private void Redraw(Row row)
    {
        // An installed channel is c*255/31; that division inverts exactly.
        for (int value = 0; value < 256; value++) _map[value] = (byte)(row.Current[(value * 31 + 127) / 255] * 255 / 31);
        foreach (var material in _scene.Materials)
            if (material.AlbedoTexture is { } bound && _pictures.TryGetValue(bound, out var picture) && picture.Owner == row) picture.Needed = true;
        foreach (var picture in row.Pictures)
        {
            if (!picture.Needed) continue;
            if (picture.Drawn == null)
            {
                var image = picture.Source.GetImage();
                if (image.IsCompressed() && image.Decompress() != Error.Ok) throw new InvalidOperationException("Cannot read an installed palette texture.");
                image.Convert(Image.Format.Rgba8); image.ClearMipmaps();
                picture.Pixels = image.GetData(); picture.Work = new byte[picture.Pixels.Length]; picture.Canvas = image;
                picture.Drawn = ImageTexture.CreateFromImage(image); _pictures.Add(picture.Drawn, picture);
            }
            byte[] pixels = picture.Pixels, work = picture.Work;
            for (int offset = 0; offset < pixels.Length; offset += 4)
            {
                byte alpha = pixels[offset + 3], red = _map[pixels[offset]], green = _map[pixels[offset + 1]], blue = _map[pixels[offset + 2]];
                // Colour zero is transparent and stays zero; any other colour keeps at least red 1.
                if (alpha == 0) { red = pixels[offset]; green = pixels[offset + 1]; blue = pixels[offset + 2]; }
                else if ((red | green | blue) == 0) red = 8;
                work[offset] = red; work[offset + 1] = green; work[offset + 2] = blue; work[offset + 3] = alpha;
            }
            picture.Canvas!.SetData(picture.Canvas.GetWidth(), picture.Canvas.GetHeight(), false, Image.Format.Rgba8, work);
            picture.Drawn.Update(picture.Canvas);
        }
        foreach (var material in _scene.Materials)
            if (material.AlbedoTexture is { } bound && _pictures.TryGetValue(bound, out var picture) && picture.Owner == row && picture.Needed && bound != picture.Drawn) material.AlbedoTexture = picture.Drawn;
        foreach (var picture in row.Pictures) picture.Needed = false;
    }
    /// <summary>The picture a row currently draws for an installed texture, for checks.</summary>
    public ImageTexture? Drawn(Texture2D source) => _pictures.TryGetValue(source, out var picture) ? picture.Drawn : null;
}
