// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Wol.Engine.Imaging;
using Wol.Engine.World;
using Xeno.Disc;

namespace Xeno.Ui;

/// <summary>
/// Backend-free live PlayStation VRAM picture owner: subscribes to <see cref="PsxVram.Written"/>,
/// tracks dirty VRAM rectangles, and re-uploads only affected decoded textures to
/// <see cref="IPortableFieldPresentation.UpdateTexture"/> on <see cref="Flush"/>. Zero Godot references.
/// </summary>
public sealed class PortableVramPictures : IDisposable
{
    private readonly IPortableFieldPresentation _presentation;
    private readonly VramPictureSet _textures;
    private readonly List<(int X, int Y, int W, int H)> _dirty = new();
    private bool _overflow;
    private bool _disposed;

    public PsxVram Words => _textures.Vram;
    public VramPictureSet Textures => _textures;

    public PortableVramPictures(IPortableFieldPresentation presentation, VramPictureSet textures)
    {
        _presentation = presentation;
        _textures = textures;
        _textures.Vram.Written += OnWritten;
    }

    private void OnWritten(int x, int y, int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        if (_dirty.Count < 128)
            _dirty.Add((x, y, width, height));
        else
            _overflow = true;
    }

    public void Flush()
    {
        if (!_overflow && _dirty.Count == 0) return;
        foreach (string key in _textures.Order)
        {
            if (!_overflow && !IntersectsAny(_textures.Reads(key))) continue;
            var img = _textures.Render(key);
            _presentation.UpdateTexture(key, new RasterImage(img.Width, img.Height, RasterFormat.Rgba8, img.Pixels));
        }
        _dirty.Clear();
        _overflow = false;
    }

    private bool IntersectsAny(IReadOnlyList<(int X, int Y, int Width, int Height)> reads)
    {
        for (int r = 0; r < reads.Count; r++)
        {
            var (rx, ry, rw, rh) = reads[r];
            for (int d = 0; d < _dirty.Count; d++)
            {
                var (dx, dy, dw, dh) = _dirty[d];
                if (rx < dx + dw && rx + rw > dx && ry < dy + dh && ry + rh > dy)
                    return true;
            }
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _textures.Vram.Written -= OnWritten;
    }
}
