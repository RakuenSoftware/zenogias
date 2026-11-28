// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Wol.Engine.Flow;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>Pictures composed from VRAM words while the field runs. The installer hands over the field's VRAM words and,
/// for each picture whose words a script, a texture movie or a field change writes, the word (and texel within it) every
/// pixel reads. Writes are applied to the words in execution order and every picture that reads a written word or
/// palette entry is decoded again, as the GPU samples the page: 4/8-bit texels through their palette row with a zero
/// colour transparent, 16-bit texels directly with a zero word transparent.
/// <list type="bullet">
/// <item>e1 (80091bbc -> MoveImage 80091adc) copies a rectangle; a copy from a draw buffer reads the frame on screen.</item>
/// <item>fe 67 (8008ee14) decodes a movie into a rectangle while the field runs (movie loop 800a7c58, state 2).</item>
/// <item>A mode-5 field change (800a62a4) moves the old frame at (704,256,320,255) to (320,255).</item>
/// </list></summary>
public sealed class XenoVramPictures
{
    public const int Width = Xeno.Disc.PsxVram.Width, Height = Xeno.Disc.PsxVram.Height;
    private sealed class Picture
    {
        public required string Name; public required ImageTexture Texture; public int[] Map = []; public required int PictureWidth, PictureHeight; public int Depth, Palette;
        public required Image.Format Format; public required bool Mipmaps; public Rect2I Words, Colours; public byte[] Pixels = []; public bool Dirty;
        /// <summary>A picture decoded by its own reader (disc path: a page rectangle or atlas through its CLUT) and the
        /// VRAM rectangles that reader samples.</summary>
        public Func<byte[]>? Render; public Rect2I[] Reads = [];
    }
    private sealed class Movie { public required string Data; public required Rect2I Rectangle; public required int[] Ticks; public ushort[]? Frames; }
    public enum MovieWait : byte { Started, Stopped }
    private readonly FieldScene _scene;
    /// <summary>The one VRAM word store (<see cref="Xeno.Disc.PsxVram"/>): the field's load-time VRAM, then every write a script makes.</summary>
    public Xeno.Disc.PsxVram Words { get; }
    private ushort[] _words => Words.Words;
    private readonly List<Picture> _pictures = new();
    /// <summary>The bound pictures by name (a field binds thousands of sprite frames: a rebind finds its predecessor at once).</summary>
    private readonly Dictionary<string, Picture> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Rect2I> _copySources = new();
    private readonly Dictionary<string, Vector2I> _copyTargets = new();
    private readonly HashSet<string> _captures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Movie> _movies = new(StringComparer.Ordinal);
    private readonly Func<string, byte[]?> _data;
    private readonly List<(PresentationReceipt Receipt, MovieWait Until)> _waits = new();
    private Movie? _movie, _requested;
    private int _movieTick, _movieFrame;
    private bool _stopRequested;
    /// <summary>800adb7c: set once the movie loop runs the stream, cleared by fe 61.</summary>
    public bool MovieStarted { get; private set; }
    /// <summary>800adb74 = 2 from fe 67 until the movie loop leaves.</summary>
    public bool MoviePlaying => _movie != null || _requested != null;
    /// <summary>The last frame the latest movie wrote, counted from its first (-1 before one is written).</summary>
    public int MovieFrame => _movieFrame - 1;
    public bool OldFrame { get; private set; }
    /// <summary>Completes an awaited movie wait; the bindings set it to the field's event runtime.</summary>
    public Func<PresentationReceipt, bool>? Complete;
    /// <summary>Reads the displayed 320x224 frame as RGBA8 (draw-buffer copies, mode-5 field change); null when no frame is drawn.</summary>
    public Func<Image?>? Display;

    private XenoVramPictures(FieldScene scene, Func<string, byte[]?> data, Xeno.Disc.PsxVram? words = null)
    {
        _scene = scene; _data = data; Words = words ?? new Xeno.Disc.PsxVram();
        Words.Written += (x, y, width, height) => Written(new Rect2I(x, y, width, height));
    }

    /// <summary>The disc path: the field's VRAM as its loader left it (<see cref="Xeno.Disc.FieldSceneData.Vram"/>) becomes
    /// the live word store. Every picture of <paramref name="set"/> is bound to the texture the scene loaded under its
    /// name; a write to a rectangle it samples decodes it again (<see cref="Xeno.Disc.VramPictureSet.Render"/>) and
    /// updates that texture in place, so every material drawing it shows the new texels.</summary>
    public static XenoVramPictures ForDisc(FieldScene scene, Xeno.Disc.VramPictureSet set, GDictionary textures)
    {
        var owner = new XenoVramPictures(scene, static _ => null, set.Vram);
        foreach (string key in set.Order)
        {
            if (!textures.TryGetValue(key, out var resource) || resource.AsGodotObject() is not ImageTexture texture) throw new ArgumentException("A VRAM picture has no loaded texture: " + key);
            var reads = new List<Rect2I>(); foreach (var (x, y, width, height) in set.Reads(key)) reads.Add(new Rect2I(x, y, width, height));
            // FieldDiscDocument.Texture made every picture as RGBA8 without mipmaps: no read back of its image.
            owner.Bind(key, texture, reads.ToArray(), () => set.Render(key).Pixels, texture.GetFormat(), false);
        }
        return owner;
    }

    /// <summary>Binds a live picture: <paramref name="render"/> decodes it from the words (RGBA8, the texture's size) whenever
    /// a write touches one of <paramref name="reads"/>.</summary>
    public void Bind(string name, ImageTexture texture, Rect2I[] reads, Func<byte[]> render)
    {
        using var image = texture.GetImage();
        Bind(name, texture, reads, render, image.GetFormat(), image.HasMipmaps());
    }
    /// <summary><see cref="Bind(string, ImageTexture, Rect2I[], Func{byte[]})"/> for a texture whose format the caller
    /// made (no read back of its image).</summary>
    public void Bind(string name, ImageTexture texture, Rect2I[] reads, Func<byte[]> render, Image.Format format, bool mipmaps)
    {
        if (_byName.Remove(name, out var previous)) _pictures.RemoveAll(picture => picture.Name == name || ReferenceEquals(picture, previous));
        var bound = new Picture { Name = name, Texture = texture, PictureWidth = texture.GetWidth(), PictureHeight = texture.GetHeight(), Format = format, Mipmaps = mipmaps, Render = render, Reads = reads };
        _pictures.Add(bound); _byName[name] = bound;
    }

    private static byte[] Inflate(byte[] packed)
    {
        using var input = new MemoryStream(packed); using var gzip = new GZipStream(input, CompressionMode.Decompress); using var output = new MemoryStream();
        gzip.CopyTo(output); return output.ToArray();
    }
    /// <summary>Bind the installed VRAM composition of a field, if it has one. data resolves an installed data name to its bytes.</summary>
    public static XenoVramPictures? Load(FieldScene scene, GDictionary document, GDictionary textures, Func<string, byte[]?> data)
    {
        if (!document.TryGetValue("vram", out var source)) return null;
        using var vram = source.AsGodotDictionary(); var composer = new XenoVramPictures(scene, data);
        byte[] raw = Inflate(data(vram["data"].AsString()) ?? throw new ArgumentException("Missing installed VRAM words."));
        int offset = Width * Height * 2; if (raw.Length < offset) throw new ArgumentException("Truncated installed VRAM words.");
        MemoryMarshal.Cast<byte, ushort>(raw.AsSpan(0, offset)).CopyTo(composer._words);
        using var pictures = vram["pictures"].AsGodotArray();
        foreach (var value in pictures)
        {
            using var entry = value.AsGodotDictionary(); string name = entry["texture"].AsString(); using var size = entry["size"].AsGodotArray(); using var palette = entry["palette"].AsGodotArray();
            int width = size[0].AsInt32(), height = size[1].AsInt32(), depth = entry["depth"].AsInt32();
            if (!textures.TryGetValue(name, out var resource) || resource.AsGodotObject() is not ImageTexture texture || texture.GetWidth() != width || texture.GetHeight() != height) throw new ArgumentException("A composed picture names a missing texture: " + name);
            if (depth is < 0 or > 2 || offset + width * height * 4 > raw.Length) throw new ArgumentException("Invalid composed picture: " + name);
            var map = MemoryMarshal.Cast<byte, int>(raw.AsSpan(offset, width * height * 4)).ToArray(); offset += width * height * 4;
            int left = Width, top = Height, right = 0, bottom = 0;
            foreach (int texel in map)
            {
                if (texel < 0) continue; int word = texel >> 2; if (word >= Width * Height) throw new ArgumentException("A composed texel lies outside VRAM.");
                int x = word % Width, y = word / Width; left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
            }
            int px = palette[0].AsInt32(), py = palette[1].AsInt32(); using var image = texture.GetImage();
            var picture = new Picture { Name = name, Texture = texture, Map = map, Depth = depth, Palette = py * Width + px, PictureWidth = width, PictureHeight = height, Format = image.GetFormat(), Mipmaps = image.HasMipmaps(),
                Words = right > left ? new Rect2I(left, top, right - left, bottom - top) : default, Colours = depth == 2 ? default : new Rect2I(px, py, depth == 0 ? 16 : 256, 1) };
            if (depth != 2 && (py >= Height || px + picture.Colours.Size.X > Width)) throw new ArgumentException("A composed palette lies outside VRAM.");
            composer._pictures.Add(picture); composer._byName[name] = picture;
        }
        if (offset != raw.Length) throw new ArgumentException("Installed VRAM data has unread bytes.");
        using var copies = vram["copies"].AsGodotDictionary();
        foreach (var pair in copies)
        {
            using var rectangle = pair.Value.AsGodotArray(); if (rectangle.Count != 6) throw new ArgumentException("A composed copy needs six coordinates.");
            int sx = rectangle[0].AsInt32(), sy = rectangle[1].AsInt32(), w = rectangle[2].AsInt32(), h = rectangle[3].AsInt32(), dx = rectangle[4].AsInt32(), dy = rectangle[5].AsInt32();
            if (w <= 0 || h <= 0 || sx < 0 || sy < 0 || dx < 0 || dy < 0 || sx + w > Width || dx + w > Width || sy + h > Height || dy + h > Height) throw new ArgumentException("A composed copy lies outside VRAM.");
            composer._copySources.Add(pair.Key.AsString(), new(sx, sy, w, h)); composer._copyTargets.Add(pair.Key.AsString(), new(dx, dy));
        }
        foreach (var patch in vram["captures"].AsGodotArray()) if (!composer._copySources.ContainsKey(patch.AsString()) || !composer._captures.Add(patch.AsString())) throw new ArgumentException("A frame capture names no composed copy.");
        composer.OldFrame = vram["old_frame"].AsBool();
        using var movies = vram["movies"].AsGodotDictionary();
        foreach (var pair in movies)
        {
            using var movie = pair.Value.AsGodotDictionary(); using var rectangle = movie["rectangle"].AsGodotArray(); using var ticks = movie["ticks"].AsGodotArray();
            var area = new Rect2I(rectangle[0].AsInt32(), rectangle[1].AsInt32(), rectangle[2].AsInt32(), rectangle[3].AsInt32());
            if (area.Position.X < 0 || area.Position.Y < 0 || area.End.X > Width || area.End.Y > Height || ticks.Count == 0 || ticks.Count != movie["frames"].AsInt32()) throw new ArgumentException("Invalid installed texture movie.");
            var schedule = new int[ticks.Count]; for (int index = 0; index < schedule.Length; index++) { schedule[index] = ticks[index].AsInt32(); if (schedule[index] < 1 || index > 0 && schedule[index] < schedule[index - 1]) throw new ArgumentException("Invalid texture movie frame schedule."); }
            composer._movies.Add(pair.Key.AsString(), new Movie { Data = movie["data"].AsString(), Rectangle = area, Ticks = schedule });
        }
        foreach (var picture in composer._pictures) composer.Decode(picture);
        return composer;
    }
    /// <summary>The displayed field frame, cropped to the 320x224 screen and read back as RGBA8; null without a drawn frame (headless).</summary>
    public static Image? CaptureDisplay(FieldScene scene)
    {
        if (DisplayServer.GetName() == "headless" || !scene.IsInsideTree()) return null;
        var viewport = scene.GetViewport(); using var image = viewport.GetTexture().GetImage(); if (image == null || image.IsEmpty()) return null;
        image.Convert(Image.Format.Rgba8); if (viewport.UseHdr2D) image.LinearToSrgb();
        var shown = viewport.GetScreenTransform() * (scene.DialogueLayer.GetGlobalTransformWithCanvas() * new Rect2(0, 0, 320, 224));
        var region = new Rect2I((Vector2I)shown.Position.Round(), (Vector2I)shown.Size.Round()).Intersection(new Rect2I(Vector2I.Zero, image.GetSize()));
        return region.Size.X > 0 && region.Size.Y > 0 ? image.GetRegion(region) : null;
    }
    public bool HasCopy(string patch) => _copySources.ContainsKey(patch);
    public bool HasMovie(string movie) => _movies.ContainsKey(movie);
    public ushort Word(int x, int y) => _words[y * Width + x];
    /// <summary>The RGBA8 pixels of a composed picture as last flushed, or null.</summary>
    public byte[]? Pixels(string texture) => _byName.TryGetValue(texture, out var picture) ? picture.Pixels : null;
    /// <summary>Names of the live pictures that sample a word of <paramref name="area"/> (diagnostics).</summary>
    public List<string> PicturesReading(Rect2I area)
    {
        var names = new List<string>();
        foreach (var picture in _pictures)
        {
            bool reads = picture.Words.Intersects(area) || picture.Colours.Size.X > 0 && picture.Colours.Intersects(area);
            foreach (var read in picture.Reads) reads |= read.Intersects(area);
            if (reads) names.Add(picture.Name);
        }
        return names;
    }
    /// <summary>The texture a live picture updates.</summary>
    public ImageTexture? Texture(string name) => _byName.TryGetValue(name, out var picture) ? picture.Texture : null;
    public IEnumerable<string> PictureNames { get { foreach (var picture in _pictures) yield return picture.Name; } }

    private void Decode(Picture picture)
    {
        if (picture.Render is { } render)
        {
            picture.Pixels = render();
            if (picture.Pixels.Length != picture.PictureWidth * picture.PictureHeight * 4) throw new InvalidOperationException("A live VRAM picture changed size: " + picture.Name);
            return;
        }
        var pixels = picture.Pixels.Length == picture.Map.Length * 4 ? picture.Pixels : new byte[picture.Map.Length * 4];
        int bits = picture.Depth == 0 ? 4 : 8, mask = (1 << bits) - 1;
        for (int index = 0; index < picture.Map.Length; index++)
        {
            int texel = picture.Map[index], at = index * 4;
            if (texel < 0) { pixels[at] = pixels[at + 1] = pixels[at + 2] = pixels[at + 3] = 0; continue; }
            int word = _words[texel >> 2], colour = picture.Depth == 2 ? word : _words[picture.Palette + ((word >> ((texel & 3) * bits)) & mask)];
            Xeno.Disc.PsxVram.Color((ushort)colour, pixels.AsSpan(at, 4));
        }
        picture.Pixels = pixels;
    }
    private Error Present(Picture picture)
    {
        Decode(picture);
        using var image = Image.CreateFromData(picture.PictureWidth, picture.PictureHeight, false, Image.Format.Rgba8, picture.Pixels);
        if (picture.Format != Image.Format.Rgba8) image.Convert(picture.Format);
        if (picture.Mipmaps && image.GenerateMipmaps() != Error.Ok) return Error.Failed;
        picture.Texture.Update(image); return Error.Ok;
    }
    /// <summary>Mark every picture that reads a word of the written rectangle; Flush decodes them again.</summary>
    private Error Written(Rect2I area)
    {
        foreach (var picture in _pictures)
        {
            if (picture.Dirty) continue;
            if (picture.Words.Intersects(area) || picture.Colours.Size.X > 0 && picture.Colours.Intersects(area)) { picture.Dirty = true; continue; }
            foreach (var read in picture.Reads) if (read.Intersects(area)) { picture.Dirty = true; break; }
        }
        return Error.Ok;
    }
    /// <summary>Decode the pictures written since the last flush; the GPU samples them when the frame is drawn.</summary>
    /// <summary>Pictures decoded again since the owner was made (diagnostics).</summary>
    public long Redecoded { get; private set; }
    public Error Flush()
    {
        foreach (var picture in _pictures) if (picture.Dirty) { picture.Dirty = false; Redecoded++; var shown = Present(picture); if (shown != Error.Ok) return shown; }
        return Error.Ok;
    }
    /// <summary>MoveImage: the source words are read whole before any is written.</summary>
    public Error MoveImage(Rect2I source, Vector2I target)
    {
        if (source.Position.X < 0 || source.Position.Y < 0 || source.End.X > Width || source.End.Y > Height || target.X < 0 || target.Y < 0 || target.X + source.Size.X > Width || target.Y + source.Size.Y > Height) return Error.InvalidParameter;
        Words.Copy(source.Position.X, source.Position.Y, source.Size.X, source.Size.Y, target.X, target.Y);
        return Error.Ok;
    }
    /// <summary>LoadImage of 16-bit words, row by row.</summary>
    public Error LoadImage(Rect2I area, ReadOnlySpan<ushort> words, bool present = true)
    {
        if (area.Position.X < 0 || area.Position.Y < 0 || area.End.X > Width || area.End.Y > Height || words.Length != area.Size.X * area.Size.Y) return Error.InvalidParameter;
        if (present) { Words.Write(area.Position.X, area.Position.Y, area.Size.X, area.Size.Y, words); return Error.Ok; }
        for (int row = 0; row < area.Size.Y; row++) words.Slice(row * area.Size.X, area.Size.X).CopyTo(_words.AsSpan((area.Position.Y + row) * Width + area.Position.X, area.Size.X));
        return Error.Ok;
    }
    /// <summary>800a4748 / 800a476c: the displayed frame as the picture a MoveImage of the frame buffer leaves, a 320x224 opaque
    /// texture of the frame's 15-bit words (<see cref="FrameWords"/>, each channel widened back to eight bits). A frame
    /// buffer has no alpha: the viewport's alpha (0 where subtractive or additive effects drew) is not carried, so a
    /// picture drawn additively over the next field adds the whole frame, dark pixels included. A word of 0 draws nothing
    /// in retail; here it is black, which adds nothing and covers the cleared screen as black. Null without a drawn frame.</summary>
    public static ImageTexture? CaptureDisplayPicture(FieldScene scene)
    {
        using var frame = CaptureDisplay(scene); if (frame == null) return null;
        var words = FrameWords(frame); var pixels = new byte[words.Length * 4];
        static byte Wide(int channel) => (byte)(channel << 3 | channel >> 2);
        for (int index = 0; index < words.Length; index++)
        {
            int word = words[index];
            pixels[index * 4] = Wide(word & 31); pixels[index * 4 + 1] = Wide(word >> 5 & 31); pixels[index * 4 + 2] = Wide(word >> 10 & 31); pixels[index * 4 + 3] = 255;
        }
        return ImageTexture.CreateFromImage(Image.CreateFromData(320, 224, false, Image.Format.Rgba8, pixels));
    }
    /// <summary>The 15-bit words of a 320x224 frame: each channel keeps its top five bits, bit 15 clear.</summary>
    public static ushort[] FrameWords(Image frame)
    {
        using var image = (Image)frame.Duplicate(); if (image.IsCompressed() && image.Decompress() != Error.Ok) throw new InvalidDataException("Cannot read a captured frame.");
        image.ClearMipmaps(); image.Convert(Image.Format.Rgba8);
        if (image.GetWidth() != 320 || image.GetHeight() != 224) image.Resize(320, 224, Image.Interpolation.Bilinear);
        byte[] pixels = image.GetData(); var words = new ushort[320 * 224];
        for (int index = 0; index < words.Length; index++) words[index] = (ushort)((pixels[index * 4] >> 3) | ((pixels[index * 4 + 1] >> 3) << 5) | ((pixels[index * 4 + 2] >> 3) << 10));
        return words;
    }
    /// <summary>e1: copy the patch's rectangle. A copy out of a draw buffer reads the frame on screen, which is first
    /// written into the buffer (the frame of either parity; the field draws into (0,0) and (0,256)).</summary>
    public Error Copy(string patch)
    {
        if (!_copySources.TryGetValue(patch, out var source)) return Error.DoesNotExist;
        if (_captures.Contains(patch) && Display?.Invoke() is { } frame)
        {
            using (frame)
            {
                var words = FrameWords(frame);
                foreach (var buffer in new[] { new Rect2I(0, 0, 320, 224), new Rect2I(0, 256, 320, 224) })
                    if (buffer.Intersects(source)) { var loaded = LoadImage(buffer, words, present: false); if (loaded != Error.Ok) return loaded; }
            }
        }
        return MoveImage(source, _copyTargets[patch]);
    }
    /// <summary>800a62a4: the old frame (MoveImage of the displayed frame to (704,256) by 800a4748) moves from
    /// (704,256,320,255) to (320,255) after the new field is loaded; the frame's 31 lower rows are the words below it.
    /// The screen picture page is restored later (800a91f0), so the words at (704,256) stay as installed.</summary>
    public Error WriteOldFrame(Image frame)
    {
        if (!OldFrame) return Error.Ok;
        var saved = new ushort[320 * 224]; for (int row = 0; row < 224; row++) Array.Copy(_words, (256 + row) * Width + 704, saved, row * 320, 320);
        var loaded = LoadImage(new Rect2I(704, 256, 320, 224), FrameWords(frame), present: false); if (loaded != Error.Ok) return loaded;
        var moved = MoveImage(new Rect2I(704, 256, 320, 255), new Vector2I(320, 255));
        var restored = LoadImage(new Rect2I(704, 256, 320, 224), saved); return moved != Error.Ok ? moved : restored != Error.Ok ? restored : Flush();
    }
    /// <summary>fe 67: state 2 and a request; the movie loop starts the stream after the frame.</summary>
    public Error RequestMovie(string movie)
    {
        if (!_movies.TryGetValue(movie, out var requested)) return Error.DoesNotExist;
        _requested = requested; return Error.Ok;
    }
    /// <summary>fe cb: the stop request 800adb84.</summary>
    public Error StopMovie() { _stopRequested = true; return Error.Ok; }
    public Error Wait(in PresentationReceipt receipt, MovieWait until)
    {
        if (!receipt.Awaited) return Error.InvalidParameter;
        _waits.Add((receipt, until)); return Error.Ok;
    }
    public void Cancel(in PresentationReceipt receipt)
    {
        for (int index = _waits.Count - 1; index >= 0; index--) if (_waits[index].Receipt == receipt) _waits.RemoveAt(index);
    }
    private Error ShowFrame(Movie movie, int frame)
    {
        int size = movie.Rectangle.Size.X * movie.Rectangle.Size.Y;
        return LoadImage(movie.Rectangle, movie.Frames.AsSpan(frame * size, size));
    }
    /// <summary>After a field frame's scripts: the waits read the movie state the scripts saw, then the movie loop runs.</summary>
    public Error EndTick()
    {
        var served = ServeTick(); return served != Error.Ok ? served : Flush();
    }
    private Error ServeTick()
    {
        for (int index = 0; index < _waits.Count;)
        {
            var (receipt, until) = _waits[index];
            bool done = until == MovieWait.Stopped ? !MoviePlaying : MovieStarted;
            if (!done) { index++; continue; }
            if (until == MovieWait.Started) MovieStarted = false;
            _waits.RemoveAt(index); if (Complete?.Invoke(receipt) != true) return Error.Failed;
        }
        if (_requested is { } next)
        {
            // 800a7c58 clears the stop request on entry and sets 800adb7c once the stream runs (800a7e54).
            _requested = null; _movie = next; _movieTick = 0; _movieFrame = 0; _stopRequested = false; MovieStarted = true;
            if (next.Frames == null)
            {
                byte[] raw = Inflate(_data(next.Data) ?? throw new InvalidDataException("Missing installed texture movie: " + next.Data));
                int size = next.Rectangle.Size.X * next.Rectangle.Size.Y * 2;
                if (raw.Length != size * next.Ticks.Length) return Error.InvalidData;
                next.Frames = MemoryMarshal.Cast<byte, ushort>(raw).ToArray();
            }
            return Error.Ok;
        }
        if (_movie is not { } movie) return Error.Ok;
        // 800a8060: the stop request ends a state-2 movie before its last frame.
        if (_stopRequested) { _movie = null; _stopRequested = false; return Error.Ok; }
        _movieTick++;
        while (_movieFrame < movie.Ticks.Length && movie.Ticks[_movieFrame] <= _movieTick) { var shown = ShowFrame(movie, _movieFrame++); if (shown != Error.Ok) return shown; }
        // 800a8098: the loop leaves once the decoded frame number reaches the last; state 2 keeps the frame in VRAM.
        if (_movieFrame == movie.Ticks.Length) _movie = null;
        return Error.Ok;
    }
}
