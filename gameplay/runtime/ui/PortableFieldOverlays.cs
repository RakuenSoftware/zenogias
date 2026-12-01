// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Numerics;
using Wol.Engine.Display;
using Wol.Engine.Imaging;
using Xeno.Disc;

namespace Xeno.Ui;

/// <summary>Backend-free full-screen VRAM picture overlay (fe 9b / 9c / 9d) rendered via <see cref="IScreenOverlay"/>.</summary>
public sealed class PortableScreenPicture : IDisposable
{
    public const int PictureX = 704, PictureY = 256, PictureWidth = 320, PictureHeight = 224;
    private readonly IScreenOverlay _overlay;
    private readonly string _atlasId = "xeno_screen_picture";
    private readonly string _layerId = "xeno_screen_picture_layer";

    public int Brightness { get; private set; }
    public bool Shown { get; private set; }

    public PortableScreenPicture(IScreenOverlay overlay) => _overlay = overlay;

    public void UpdateFromVram(PsxVram vram, int brightness, bool backdropBlack = false)
    {
        Brightness = Math.Clamp(brightness, 0, 0x80);
        Shown = Brightness > 0 || backdropBlack;
        if (!Shown) { _overlay.ClearLayer(_layerId); return; }
        var pic = vram.DecodeDirect(PictureX, PictureY, PictureWidth, PictureHeight);
        _overlay.RegisterAtlas(_atlasId, new RasterImage(pic.Width, pic.Height, RasterFormat.Rgba8, pic.Pixels));
        var layer = new OverlayLayer { VirtualWidth = PictureWidth, VirtualHeight = PictureHeight, Order = 40 };
        layer.Pin(OverlayPin.Center);
        if (backdropBlack) layer.Rect(0, 0, PictureWidth, PictureHeight, new Rgba32(0, 0, 0, 255));
        if (Brightness > 0)
        {
            float s = Brightness / 128f;
            layer.Sprite(_atlasId, 0, 0, PictureWidth, PictureHeight, 0, 0, PictureWidth, PictureHeight, new Vector4(s, s, s, 1f), OverlayBlend.Add);
        }
        _overlay.SetLayer(_layerId, layer);
    }

    public void Clear()
    {
        Brightness = 0;
        Shown = false;
        _overlay.ClearLayer(_layerId);
    }

    public void Dispose()
    {
        Clear();
        _overlay.UnregisterAtlas(_atlasId);
    }
}

/// <summary>Backend-free world map minimap overlay rendered via <see cref="IScreenOverlay"/>.</summary>
public sealed class PortableWorldMapMinimap : IDisposable
{
    private readonly IScreenOverlay _overlay;
    private readonly string _atlasId = "xeno_worldmap_minimap";
    private readonly string _layerId = "xeno_worldmap_minimap_layer";

    public PortableWorldMapMinimap(IScreenOverlay overlay) => _overlay = overlay;

    public void Show(RgbaImage image, Vector2 screenPos, Vector2 size, Vector2? playerMarker = null)
    {
        if (image.Width <= 0 || image.Height <= 0) { Clear(); return; }
        _overlay.RegisterAtlas(_atlasId, new RasterImage(image.Width, image.Height, RasterFormat.Rgba8, image.Pixels));
        var layer = new OverlayLayer { VirtualWidth = 320, VirtualHeight = 224, Order = 30 };
        layer.Pin(OverlayPin.Center);
        layer.Sprite(_atlasId, 0, 0, image.Width, image.Height, screenPos.X, screenPos.Y, size.X, size.Y);
        if (playerMarker is { } m)
            layer.Rect(screenPos.X + m.X - 1, screenPos.Y + m.Y - 1, 3, 3, new Rgba32(255, 240, 80, 255));
        _overlay.SetLayer(_layerId, layer);
    }

    public void Clear() => _overlay.ClearLayer(_layerId);
    public void Dispose() { Clear(); _overlay.UnregisterAtlas(_atlasId); }
}
