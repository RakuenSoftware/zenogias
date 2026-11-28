// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.World;

namespace Xeno;

/// <summary>Blacks out everything outside the retail draw-environment clip rectangle (fe 9e).
/// The 320x224 source frame maps onto the same fitted region as the dialogue layer.</summary>
public sealed partial class ScreenClipMask : Control
{
    private readonly FieldScene _scene;
    private Rect2 _source = new(0, 0, 320, 224);
    public Rect2 Source => _source;
    public ScreenClipMask(FieldScene scene)
    {
        _scene = scene; MouseFilter = MouseFilterEnum.Ignore; Visible = false; Name = "ScreenClip";
        if (scene.ScreenLayer == null) scene.CreateScreenLayer();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); scene.ScreenLayer!.AddChild(this);
        Resized += QueueRedraw; scene.DialogueLayer.Resized += QueueRedraw;
    }
    public void Show(int x, int y, int width, int height)
    {
        int right = Math.Clamp(x + Math.Max(0, width), 0, 320), bottom = Math.Clamp(y + Math.Max(0, height), 0, 224);
        x = Math.Clamp(x, 0, 320); y = Math.Clamp(y, 0, 224);
        _source = new(x, y, right - x, bottom - y);
        Visible = _source != new Rect2(0, 0, 320, 224); QueueRedraw();
    }
    public override void _Draw()
    {
        var scale = _scene.DialogueLayer.Scale; var origin = _scene.DialogueLayer.Position;
        var inner = new Rect2(origin + _source.Position * scale, _source.Size * scale); var size = Size;
        if (inner.Size.X <= 0 || inner.Size.Y <= 0) { DrawRect(new(Vector2.Zero, size), Colors.Black); return; }
        DrawRect(new(0, 0, size.X, inner.Position.Y), Colors.Black);
        DrawRect(new(0, inner.End.Y, size.X, size.Y - inner.End.Y), Colors.Black);
        DrawRect(new(0, inner.Position.Y, inner.Position.X, inner.Size.Y), Colors.Black);
        DrawRect(new(inner.End.X, inner.Position.Y, size.X - inner.End.X, inner.Size.Y), Colors.Black);
    }
}
