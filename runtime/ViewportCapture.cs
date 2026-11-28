// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;

namespace Xeno;

/// <summary>
/// A viewport's picture as the display shows it. An HDR 2D viewport (Forward+ with viewport/hdr_2d) holds linear values
/// that the display encodes to sRGB; saved as they are, Forward+ captures come out far too dark. The result is RGBA8.
/// </summary>
public static class ViewportCapture
{
    public static Image Take(Viewport viewport)
    {
        var image = viewport.GetTexture().GetImage();
        if (viewport.UseHdr2D) image = Encoded(image);
        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        return image;
    }

    private static Image Encoded(Image linear)
    {
        int width = linear.GetWidth(), height = linear.GetHeight();
        var format = linear.GetFormat();
        if (format is not (Image.Format.Rgbah or Image.Format.Rgbaf))
        {
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) linear.SetPixel(x, y, linear.GetPixel(x, y).LinearToSrgb());
            return linear;
        }
        byte[] data = linear.GetData(); var bytes = new byte[width * height * 4];
        int size = format == Image.Format.Rgbah ? 2 : 4;
        for (int pixel = 0, at = 0; pixel < width * height; pixel++)
            for (int channel = 0; channel < 4; channel++, at += size)
            {
                float value = size == 2 ? (float)BitConverter.ToHalf(data, at) : BitConverter.ToSingle(data, at);
                value = Math.Clamp(value, 0f, 1f);
                if (channel < 3) value = value <= 0.0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1f / 2.4f) - 0.055f;
                bytes[pixel * 4 + channel] = (byte)Math.Round(value * 255f);
            }
        linear.Dispose();
        return Image.CreateFromData(width, height, false, Image.Format.Rgba8, bytes);
    }
}
