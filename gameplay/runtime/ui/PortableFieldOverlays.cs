// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Numerics;
using Wol.Engine.Display;
using Wol.Engine.Imaging;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Field;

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

    private enum Stage : byte { Idle, In, Hold, Still, Out, Leaving }
    private Stage _stage;
    private int _ticks, _step, _frame;
    public bool Frozen => _stage == Stage.Still;

    public void EndTick(FieldPictures words, PsxVram vram, IPortableFieldPresentation presentation)
    {
        switch (_stage)
        {
            case Stage.Idle:
                if (words.ScreenMode != 0) Arm(words, vram);
                break;
            case Stage.In:
                if (++_frame == 0) presentation.FadeScreen(false, _ticks);
                UpdateFromVram(vram, Math.Max(0, _frame - 1) * _step >> 16, backdropBlack: false);
                if (_frame < _ticks - 1) break;
                if (words.ScreenMode != 3) Arm(words, vram); else { _stage = Stage.Hold; _frame = -1; }
                break;
            case Stage.Hold:
                UpdateFromVram(vram, Math.Max(0, ((++_frame & 1) == 0 ? _ticks - 1 : _ticks - 2)) * _step >> 16, backdropBlack: false);
                if (words.ScreenMode != 3) Arm(words, vram);
                break;
            case Stage.Still:
                if (++_frame == 0) UpdateFromVram(vram, 0x80, backdropBlack: true);
                if (_frame >= 3) { _stage = Stage.Out; _frame = -1; }
                break;
            case Stage.Out:
                if (++_frame == 0) presentation.FadeScreen(true, _ticks);
                UpdateFromVram(vram, Math.Max(0, (_ticks - 1 - _frame)) * _step >> 16, backdropBlack: false);
                if (_frame < _ticks - 1) break;
                _stage = Stage.Leaving;
                break;
            case Stage.Leaving:
                Clear();
                words.ScreenMode = 0;
                _stage = Stage.Idle;
                break;
        }
    }

    private void Arm(FieldPictures words, PsxVram vram)
    {
        _ticks = Math.Max(1, words.ScreenTicks);
        _step = 0x800000 / _ticks;
        _frame = -1;
        if (words.ScreenMode == 3)
        {
            var data = vram.Read(PictureX, PictureY, PictureWidth, PictureHeight);
            for (int i = 0; i < data.Length; i++) data[i] |= 0x8000;
            vram.Write(PictureX, PictureY, PictureWidth, PictureHeight, data);
            _stage = Stage.In;
        }
        else
        {
            _stage = Stage.Still;
        }
    }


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
