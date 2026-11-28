// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;

namespace Xeno;

/// <summary>
/// The 640-wide picture of fe df (disc path): while 800adb54 is set the frame links five sprites prepared at field start
/// (800abd18): sprite i is 128x224 texels of the 8-bit page at VRAM (640 + 64i, 0) through CLUT (0, 0xe8), drawn at screen
/// x = 128i, y = 0, texel colour 0x80 (the texels as they are). The picture is the 640x224 texels at VRAM word (640, 0),
/// decoded by the live owner whenever its words or palette row change, and is drawn on the displayed frame whose width
/// is the display environment's (<see cref="Xeno.Field.FieldPictures.DisplayWidth"/>: 640 after fe df mode 0).
/// </summary>
public sealed partial class XenoScreenPicture
{
    public const int WideX = 640, WideY = 0, WideTexels = 640, WideHeight = 224, WideDepth = 1, WideClut = 0xe8 << 6;
    private Control? _wide;
    private Texture2D? _wideTexture;

    /// <summary>The 640-wide picture is linked into this frame.</summary>
    public bool WideShown => _wide?.Visible == true;

    /// <summary>Show or hide the picture columns as 800adb54 says; the picture is bound to the live VRAM owner when first shown.</summary>
    private void StepWide()
    {
        if (_vram is not { } vram) return;
        bool shown = _words.WideColumns;
        if (shown && _wide == null)
        {
            var words = vram.Words;
            var texture = FieldDiscDocument.Texture(words.DecodeSpan(WideX, WideY, WideTexels, WideHeight, WideDepth, WideClut));
            vram.Bind("wide-picture", texture, [new Rect2I(WideX, WideY, WideTexels / 2, WideHeight), new Rect2I(0, WideClut >> 6, 256, 1)],
                () => words.DecodeSpan(WideX, WideY, WideTexels, WideHeight, WideDepth, WideClut).Pixels, Image.Format.Rgba8, false);
            _wideTexture = texture;
            _wide = new Control { Name = "WidePicture", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
            _wide.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _wide.Draw += DrawWide;
            // Below the screen picture's backdrop and columns: retail links them after the field's own primitives.
            GetParent().AddChild(_wide); GetParent().MoveChild(_wide, _backdrop.GetIndex());
        }
        if (_wide == null) return;
        if (_wide.Visible != shown) _wide.Visible = shown;
        if (shown) _wide.QueueRedraw();
    }

    private void DrawWide()
    {
        if (_wide == null || _wideTexture == null) return;
        int width = Math.Max(1, _words.DisplayWidth);
        var frame = Frame; float scale = frame.Size.X / width;
        _wide.TextureFilter = _scene.DialogueLayer.TextureFilter;
        // The display shows its first DisplayWidth pixels: the columns past it are not on screen.
        int shown = Math.Min(WideTexels, width);
        _wide.DrawTextureRectRegion(_wideTexture, new Rect2(frame.Position, new Vector2(shown * scale, frame.Size.Y * WideHeight / 224f)), new Rect2(0, 0, shown, WideHeight));
    }
}
