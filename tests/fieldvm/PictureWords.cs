// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>The retail picture words as retail_field_picture_cases.py writes them, loaded into and compared with
/// <see cref="FieldPictures"/> and the host's recorded VRAM calls.</summary>
internal static class PictureWords
{
    public static void Load(UnboundFieldHost host, JsonElement e)
    {
        var p = host.Pictures;
        var rect = e.GetProperty("palette_rect");
        p.PaletteX = (short)rect[0].GetInt32(); p.PaletteY = (short)rect[1].GetInt32(); p.PaletteWidth = (short)rect[2].GetInt32(); p.PaletteHeight = (short)rect[3].GetInt32();
        p.Capture = Words(e.GetProperty("capture")); p.Scaled = Words(e.GetProperty("scaled"));
        p.PaletteUpload = e.GetProperty("upload").GetInt32() != 0;
        foreach (var s in e.GetProperty("strips").EnumerateArray())
            p.Strips.Add(new TextureStrip
            {
                X = (short)s.GetProperty("x").GetInt32(), Y = (short)s.GetProperty("y").GetInt32(), Width = (short)s.GetProperty("width").GetInt32(), Height = (short)s.GetProperty("height").GetInt32(),
                Rows = (short)s.GetProperty("rows").GetInt32(), Strips = (short)s.GetProperty("strips").GetInt32(), TargetX = (short)s.GetProperty("tx").GetInt32(), TargetY = (short)s.GetProperty("ty").GetInt32(),
                Velocities = s.GetProperty("velocities").EnumerateArray().Select(v => (byte)v.GetInt32()).ToArray(), Accumulators = s.GetProperty("accumulators").EnumerateArray().Select(v => (short)v.GetInt32()).ToArray(),
            });
        p.ScriptRerun = e.GetProperty("rerun").GetInt32() != 0;
        p.ScreenMode = e.GetProperty("mode").GetInt32(); p.ScreenTicks = e.GetProperty("ticks").GetInt32();
        p.ParticlePageSaved = e.GetProperty("saved").GetInt32() != 0; if (p.ParticlePageSaved) p.ParticlePage = new ushort[FieldPictures.ParticleWidth * FieldPictures.ParticleHeight];
        p.TextureFile = BitConverter.GetBytes(e.GetProperty("file").GetUInt32());
        Background(p, Convert.FromHexString(e.GetProperty("background").GetString()!));
        var display = e.GetProperty("display");
        p.WideColumns = display.GetProperty("wide").GetInt32() != 0;
        if (e.TryGetProperty("observer", out var observer)) p.ObserverCounter = observer.GetProperty("counter").GetInt32();
        if (e.TryGetProperty("sprites", out var sprites))
        {
            var records = sprites.GetProperty("records"); int buffer = sprites.GetProperty("buffer").GetInt32();
            p.ScreenSprites = records.ValueKind == JsonValueKind.Null ? null : records.EnumerateArray().Select(pair => Sprite(pair[buffer])).ToArray();
        }
        Shorts(display.GetProperty("draw")).CopyTo(p.DrawAreas, 0); Shorts(display.GetProperty("display")).CopyTo(p.Displays, 0); Shorts(display.GetProperty("screen")).CopyTo(p.Screens, 0);
    }

    private static FieldPictures.ScreenSprite Sprite(JsonElement r) => new()
    {
        X = (short)r[0].GetInt32(), Y = (short)r[1].GetInt32(), Red = (byte)r[2].GetInt32(), Green = (byte)r[3].GetInt32(), Blue = (byte)r[4].GetInt32(),
        U = (byte)r[5].GetInt32(), V = (byte)r[6].GetInt32(), Clut = (ushort)r[7].GetInt32(), Width = (short)r[8].GetInt32(), Height = (short)r[9].GetInt32(),
    };

    private static int[] Words(FieldPictures.ScreenSprite s) => [s.X, s.Y, s.Red, s.Green, s.Blue, s.U, s.V, s.Clut, s.Width, s.Height];

    /// <summary>fe d4: the drawn buffer's records are the model's; the other buffer shares colour, texels and size, and its
    /// position is the model's after a build (mode 0) and untouched otherwise. Retail's ordering-table chain is the drawn
    /// list last to first.</summary>
    private static string? SpritesDiff(FieldPictures p, JsonElement before, JsonElement after, int mode)
    {
        var records = after.GetProperty("records");
        if ((records.ValueKind == JsonValueKind.Null) != (p.ScreenSprites == null)) return $"screen sprite block 800afc68 retail {(records.ValueKind == JsonValueKind.Null ? "null" : "set")}, runtime {(p.ScreenSprites == null ? "null" : "set")}";
        if (p.ScreenSprites is { } sprites)
        {
            int buffer = before.GetProperty("buffer").GetInt32(); var old = before.GetProperty("records");
            for (int n = 0; n < sprites.Length; n++)
            {
                var model = Words(sprites[n]);
                var drawn = records[n][buffer].EnumerateArray().Select(v => v.GetInt32()).ToArray();
                var other = records[n][buffer ^ 1].EnumerateArray().Select(v => v.GetInt32()).ToArray();
                if (!drawn.SequenceEqual(model)) return $"screen sprite {n} (buffer {buffer}) retail [{string.Join(",", drawn)}], runtime [{string.Join(",", model)}]";
                var expected = (int[])model.Clone();
                if (mode != 0 && old.ValueKind != JsonValueKind.Null) { expected[0] = old[n][buffer ^ 1][0].GetInt32(); expected[1] = old[n][buffer ^ 1][1].GetInt32(); }
                if (!other.SequenceEqual(expected)) return $"screen sprite {n} (other buffer) retail [{string.Join(",", other)}], runtime [{string.Join(",", expected)}]";
            }
        }
        var chain = after.GetProperty("chain").EnumerateArray().Select(v => v.ToString()).ToArray();
        var linked = Enumerable.Reverse(p.ScreenSpritesDrawn).Select(n => n.ToString()).ToArray();
        return chain.SequenceEqual(linked) ? null : $"ordering-table slot retail [{string.Join(",", chain)}], runtime [{string.Join(",", linked)}]";
    }

    /// <summary>fe b1 / 800a84c0: 800af278, the counter and blink row, every tile of the drawn buffer as a POLY_FT4 (colour
    /// 0x80, code 0x2e: textured, semi-transparent), both buffers equal after the setup, and the slot's chain (last linked first).</summary>
    private static string? ObserverDiff(FieldPictures p, JsonElement after)
    {
        var hud = p.Observer;
        if ((after.GetProperty("set").GetInt32() != 0) != (hud != null)) return $"observer 800af278 retail {after.GetProperty("set").GetInt32()}, runtime {(hud != null ? 1 : 0)}";
        if (hud == null) return null;
        if (after.GetProperty("counter").GetInt32() != p.ObserverCounter || after.GetProperty("blink").GetInt32() != hud.Blink) return $"observer counter / blink retail {after.GetProperty("counter")} / {after.GetProperty("blink")}, runtime {p.ObserverCounter} / {hud.Blink}";
        var tiles = after.GetProperty("tiles");
        for (int n = 0; n < FieldObserverHud.TileCount; n++)
        {
            var t = hud.Tiles[n]; int x0 = t.X, y0 = t.Y, x1 = t.X + t.Width, y1 = t.Y + t.Height;
            int[] model = [0x80, 0x80, 0x80, 0x2e, x0, y0, t.U[0], t.V[0], FieldObserverHud.Clut, x1, y0, t.U[1], t.V[1], 0xe | t.Rate << 5, x0, y1, t.U[2], t.V[2], x1, y1, t.U[3], t.V[3]];
            var retail = tiles[n].EnumerateArray().Select(v => v.GetInt32()).ToArray();
            if (!retail.SequenceEqual(model)) return $"observer tile {n} retail [{string.Join(",", retail)}], runtime [{string.Join(",", model)}]";
        }
        var chain = after.GetProperty("chain").EnumerateArray().Select(v => v.ToString()).ToArray();
        var linked = Enumerable.Reverse(hud.Linked).Select(n => n.ToString()).ToArray();
        if (!chain.SequenceEqual(linked)) return $"observer slot retail [{string.Join(",", chain)}], runtime [{string.Join(",", linked)}]";
        return null;
    }

    private static short[] Shorts(JsonElement list) => list.EnumerateArray().Select(v => (short)v.GetInt32()).ToArray();

    private static ushort[]? Words(JsonElement hex)
    {
        if (hex.ValueKind == JsonValueKind.Null) return null;
        var bytes = Convert.FromHexString(hex.GetString()!); var words = new ushort[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, words, 0, bytes.Length); return words;
    }

    private static void Background(FieldPictures p, byte[] b)
    {
        ushort H(int at) => BitConverter.ToUInt16(b, at);
        p.PanoramaX = H(0); p.PanoramaY = H(2); p.PanoramaWidth = H(4); p.PanoramaHeight = H(6); p.Panorama88 = H(8); p.PanoramaPalette = H(0xa); p.PanoramaDepth = H(0xc); p.PanoramaTurns = H(0xe);
        p.Anchor90 = BitConverter.ToInt32(b, 0x10); p.Anchor94 = BitConverter.ToInt32(b, 0x14); p.Anchor98 = BitConverter.ToInt32(b, 0x18);
        b.AsSpan(0x20, 12).CopyTo(p.Gradient); p.GradientAc = H(0x2c); p.GradientAe = H(0x2e); p.GradientB0 = H(0x30); p.GradientSet = H(0x32);
    }

    private static byte[] BackgroundBytes(FieldPictures p, byte[] before)
    {
        var b = (byte[])before.Clone();
        void H(int at, ushort v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        H(0, p.PanoramaX); H(2, p.PanoramaY); H(4, p.PanoramaWidth); H(6, p.PanoramaHeight); H(8, p.Panorama88); H(0xa, p.PanoramaPalette); H(0xc, p.PanoramaDepth); H(0xe, p.PanoramaTurns);
        BitConverter.TryWriteBytes(b.AsSpan(0x10), p.Anchor90); BitConverter.TryWriteBytes(b.AsSpan(0x14), p.Anchor94); BitConverter.TryWriteBytes(b.AsSpan(0x18), p.Anchor98);
        p.Gradient.CopyTo(b, 0x20); H(0x2c, p.GradientAc); H(0x2e, p.GradientAe); H(0x30, p.GradientB0); H(0x32, p.GradientSet);
        return b;
    }

    public static string? Diff(UnboundFieldHost host, JsonElement before, JsonElement e, int mode = -1)
    {
        var p = host.Pictures;
        var calls = e.GetProperty("calls").EnumerateArray().Select(c => c.GetString()!).ToArray();
        if (!calls.SequenceEqual(host.VramCalls)) return $"VRAM calls retail [{string.Join("; ", calls)}], runtime [{string.Join("; ", host.VramCalls)}]";
        var rect = e.GetProperty("palette_rect").EnumerateArray().Select(v => v.GetInt32()).ToArray();
        if (!rect.SequenceEqual(new int[] { p.PaletteX, p.PaletteY, p.PaletteWidth, p.PaletteHeight })) return $"palette rectangle 800afc58 retail [{string.Join(",", rect)}], runtime [{p.PaletteX},{p.PaletteY},{p.PaletteWidth},{p.PaletteHeight}]";
        if ((e.GetProperty("upload").GetInt32() != 0) != p.PaletteUpload) return $"palette upload 800adbb4 retail {e.GetProperty("upload").GetInt32()}, runtime {p.PaletteUpload}";
        if (Words(e.GetProperty("scaled")) is { } scaled)
        {
            if (p.Scaled is null || !scaled.SequenceEqual(p.Scaled))
            {
                int at = p.Scaled is null ? -1 : Enumerable.Range(0, scaled.Length).First(i => i >= p.Scaled.Length || scaled[i] != p.Scaled[i]);
                return at < 0 ? "scaled palette freed" : $"scaled palette word {at}: retail {scaled[at]:x4}, runtime {(at < p.Scaled!.Length ? p.Scaled[at] : -1):x4} (captured {(p.Capture is { } c && at < c.Length ? c[at] : -1):x4})";
            }
        }
        var strips = e.GetProperty("strips");
        if (strips.GetArrayLength() != p.Strips.Count) return $"strip animations 800afea8 retail {strips.GetArrayLength()}, runtime {p.Strips.Count}";
        for (int index = 0; index < p.Strips.Count; index++)
        {
            var s = strips[index]; var r = p.Strips[index];
            var expected = (s.GetProperty("x").GetInt32(), s.GetProperty("y").GetInt32(), s.GetProperty("width").GetInt32(), s.GetProperty("height").GetInt32(), s.GetProperty("rows").GetInt32(), s.GetProperty("strips").GetInt32(), s.GetProperty("tx").GetInt32(), s.GetProperty("ty").GetInt32(), s.GetProperty("count").GetInt32());
            var actual = ((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height, (int)r.Rows, (int)r.Strips, (int)r.TargetX, (int)r.TargetY, (int)r.Strips);
            if (expected != actual) return $"strip record {index} retail {expected}, runtime {actual}";
            if (!s.GetProperty("velocities").EnumerateArray().Select(v => (byte)v.GetInt32()).SequenceEqual(r.Velocities)) return $"strip {index} velocities";
            if (!s.GetProperty("accumulators").EnumerateArray().Select(v => (short)v.GetInt32()).SequenceEqual(r.Accumulators)) return $"strip {index} accumulators";
        }
        if (e.GetProperty("mode").GetInt32() != p.ScreenMode || e.GetProperty("ticks").GetInt32() != p.ScreenTicks) return $"screen picture 800adb38/800adb3c retail {e.GetProperty("mode").GetInt32()}/{e.GetProperty("ticks").GetInt32()}, runtime {p.ScreenMode}/{p.ScreenTicks}";
        if ((e.GetProperty("saved").GetInt32() != 0) != p.ParticlePageSaved) return $"particle page 800adb34 retail {e.GetProperty("saved").GetInt32()}, runtime {p.ParticlePageSaved}";
        var display = e.GetProperty("display");
        if ((display.GetProperty("wide").GetInt32() != 0) != p.WideColumns) return $"wide picture 800adb54 retail {display.GetProperty("wide").GetInt32()}, runtime {p.WideColumns}";
        foreach (var (name, words) in new[] { ("draw", p.DrawAreas), ("display", p.Displays), ("screen", p.Screens) })
            if (!Shorts(display.GetProperty(name)).SequenceEqual(words)) return $"{name} environments retail [{string.Join(",", Shorts(display.GetProperty(name)))}], runtime [{string.Join(",", words)}]";
        if (e.TryGetProperty("observer", out var observerAfter) && ObserverDiff(p, observerAfter) is { } observerDifference) return observerDifference;
        if (e.TryGetProperty("sprites", out var spritesAfter) && SpritesDiff(p, before.GetProperty("sprites"), spritesAfter, mode) is { } spriteDifference) return spriteDifference;
        var background = Convert.FromHexString(e.GetProperty("background").GetString()!);
        var mine = BackgroundBytes(p, Convert.FromHexString(before.GetProperty("background").GetString()!));
        for (int at = 0; at < background.Length; at++) if (background[at] != mine[at]) return $"background word 800b{0x80 + at:x4}: retail {background[at]:x2}, runtime {mine[at]:x2}";
        return null;
    }
}
