using System;

namespace Xeno.Disc;

/// <summary>A decoded picture, 8-bit RGBA rows top to bottom. Engine-free so decoders and checks run without Godot.</summary>
public sealed class RgbaImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public RgbaImage(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), $"Picture size {width}x{height} is empty.");
        Width = width; Height = height; Pixels = new byte[width * height * 4];
    }

    /// <summary>Copies <paramref name="source"/> with its top-left corner at (x, y), clipped to this picture.</summary>
    public void Paste(RgbaImage source, int x, int y)
    {
        for (int row = 0; row < source.Height; row++)
        {
            int ty = y + row; if (ty < 0 || ty >= Height) continue;
            int left = Math.Max(0, -x), right = Math.Min(source.Width, Width - x);
            if (left >= right) continue;
            Array.Copy(source.Pixels, (row * source.Width + left) * 4, Pixels, (ty * Width + x + left) * 4, (right - left) * 4);
        }
    }

    /// <summary>The picture surrounded by <paramref name="margin"/> pixels that repeat its edge (numpy pad mode 'edge').</summary>
    public RgbaImage EdgePadded(int margin)
    {
        var result = new RgbaImage(Width + margin * 2, Height + margin * 2);
        for (int row = 0; row < result.Height; row++)
        {
            int sy = Math.Clamp(row - margin, 0, Height - 1);
            for (int column = 0; column < result.Width; column++)
            {
                int sx = Math.Clamp(column - margin, 0, Width - 1);
                Array.Copy(Pixels, (sy * Width + sx) * 4, result.Pixels, (row * result.Width + column) * 4, 4);
            }
        }
        return result;
    }

    public RgbaImage Crop(int x, int y, int width, int height)
    {
        if (x < 0 || y < 0 || x + width > Width || y + height > Height) throw new ArgumentOutOfRangeException(nameof(x), $"Crop ({x},{y},{width},{height}) leaves the {Width}x{Height} picture.");
        var result = new RgbaImage(width, height);
        for (int row = 0; row < height; row++) Array.Copy(Pixels, ((y + row) * Width + x) * 4, result.Pixels, row * width * 4, width * 4);
        return result;
    }

    public bool SameAs(RgbaImage other) => other.Width == Width && other.Height == Height && Pixels.AsSpan().SequenceEqual(other.Pixels);
}
