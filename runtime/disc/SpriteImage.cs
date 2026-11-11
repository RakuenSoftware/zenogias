using System;

namespace Xeno.Disc;

/// <summary>A decoded picture: RGBA8, row-major, top row first. Alpha is 0 or 255 (PlayStation colour 0 is transparent).</summary>
public sealed class SpriteImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }

    public SpriteImage(int width, int height)
    {
        if (width < 0 || height < 0) throw new ArgumentException("Negative picture size.");
        Width = width; Height = height; Rgba = new byte[width * height * 4];
    }

    /// <summary>PlayStation 15-bit colour to RGBA: each channel c*255/31; the word 0 (and only 0) is transparent.</summary>
    public static void Put(byte[] rgba, int at, ushort color)
    {
        rgba[at] = (byte)((color & 31) * 255 / 31);
        rgba[at + 1] = (byte)(((color >> 5) & 31) * 255 / 31);
        rgba[at + 2] = (byte)(((color >> 10) & 31) * 255 / 31);
        rgba[at + 3] = color == 0 ? (byte)0 : (byte)255;
    }

    public SpriteImage FlipX()
    {
        var result = new SpriteImage(Width, Height);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++) Buffer.BlockCopy(Rgba, (y * Width + x) * 4, result.Rgba, (y * Width + Width - 1 - x) * 4, 4);
        return result;
    }

    public SpriteImage FlipY()
    {
        var result = new SpriteImage(Width, Height);
        for (int y = 0; y < Height; y++) Buffer.BlockCopy(Rgba, y * Width * 4, result.Rgba, (Height - 1 - y) * Width * 4, Width * 4);
        return result;
    }

    /// <summary>Copies opaque pixels of <paramref name="source"/> over this picture at (x, y). Alpha is binary, so this equals alpha compositing.</summary>
    public void Paint(SpriteImage source, int left, int top)
    {
        for (int y = 0; y < source.Height; y++)
        {
            int ty = top + y; if (ty < 0 || ty >= Height) continue;
            for (int x = 0; x < source.Width; x++)
            {
                int tx = left + x; if (tx < 0 || tx >= Width) continue;
                int from = (y * source.Width + x) * 4;
                if (source.Rgba[from + 3] == 0) continue;
                Buffer.BlockCopy(source.Rgba, from, Rgba, (ty * Width + tx) * 4, 4);
            }
        }
    }
}

/// <summary>VRAM as 1024x512 16-bit words. The texture/VRAM loader fills it; sprite and glyph decoders only read it.</summary>
public interface IVramWords
{
    ushort Word(int x, int y);
}

/// <summary>A plain VRAM word image.</summary>
public sealed class VramWords : IVramWords
{
    public const int Width = 1024, Height = 512;
    public readonly ushort[] Words = new ushort[Width * Height];
    public ushort Word(int x, int y)
    {
        if ((uint)x >= Width || (uint)y >= Height) throw new ArgumentOutOfRangeException(nameof(x), $"VRAM word ({x}, {y}) is outside the frame buffer.");
        return Words[y * Width + x];
    }
    public void Upload(int x, int y, int width, int height, ReadOnlySpan<byte> data)
    {
        if (x < 0 || y < 0 || width < 0 || height < 0 || x + width > Width || y + height > Height) throw new ArgumentOutOfRangeException(nameof(x), $"VRAM upload ({x}, {y}, {width}x{height}) exceeds the frame buffer.");
        if (data.Length < width * height * 2) throw new ArgumentException("VRAM upload data is shorter than its rectangle.");
        for (int row = 0; row < height; row++)
            for (int column = 0; column < width; column++)
                Words[(y + row) * Width + x + column] = (ushort)(data[(row * width + column) * 2] | data[(row * width + column) * 2 + 1] << 8);
    }
}
