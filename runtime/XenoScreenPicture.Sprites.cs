// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The screen sprites of fe d4 (disc path): each SPRT a script linked this frame (<see cref="FieldPictures.ScreenSpritesDrawn"/>)
/// is drawn at its screen position from the 4-bit page at VRAM (960, 256) through CLUT (256, 247), its texels times its
/// colour / 0x80. Retail links each one at the head of one ordering-table slot, so the last linked is drawn first.
/// The page is decoded by the live VRAM owner whenever its words or the CLUT row change.
/// </summary>
public sealed partial class XenoScreenPicture
{
    private Control? _sprites;
    private Texture2D? _spritePage;
    private readonly System.Collections.Generic.List<(FieldPictures.ScreenSprite Sprite, Rect2 Source)> _spritesDrawn = new();

    private void StepSprites()
    {
        if (_vram is not { } vram) return;
        _spritesDrawn.Clear();
        if (_words.ScreenSprites is { } sprites && !_words.ScreenSpritesFreed)
            for (int index = _words.ScreenSpritesDrawn.Count - 1; index >= 0; index--)
            {
                var sprite = sprites[_words.ScreenSpritesDrawn[index]];
                _spritesDrawn.Add((sprite, new Rect2(sprite.U, sprite.V, sprite.Width, sprite.Height)));
            }
        if (_spritesDrawn.Count > 0 && _sprites == null)
        {
            var words = vram.Words; int clut = FieldPictures.ScreenSpriteClut;
            var texture = FieldDiscDocument.Texture(words.DecodeSpan(FieldPictures.ScreenSpritePageX, FieldPictures.ScreenSpritePageY, 256, 256, 0, clut));
            vram.Bind("screen-sprites", texture, [new Rect2I(FieldPictures.ScreenSpritePageX, FieldPictures.ScreenSpritePageY, 64, 256), new Rect2I((clut & 0x3f) << 4, clut >> 6, 16, 1)],
                () => words.DecodeSpan(FieldPictures.ScreenSpritePageX, FieldPictures.ScreenSpritePageY, 256, 256, 0, clut).Pixels, Image.Format.Rgba8, false);
            _spritePage = texture;
            _sprites = new Control { Name = "ScreenSprites", MouseFilter = MouseFilterEnum.Ignore };
            _sprites.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _sprites.Draw += DrawSprites;
            GetParent().AddChild(_sprites); GetParent().MoveChild(_sprites, _backdrop.GetIndex());
        }
        _sprites?.QueueRedraw();
    }

    /// <summary>The sprites drawn this frame (for checks): the record and its texel rectangle, in draw order.</summary>
    public int ScreenSpritesShown => _spritesDrawn.Count;

    private void DrawSprites()
    {
        if (_sprites == null || _spritePage == null) return;
        var frame = Frame; float scale = frame.Size.X / 320f;
        _sprites.TextureFilter = _scene.DialogueLayer.TextureFilter;
        foreach (var (sprite, source) in _spritesDrawn)
        {
            var colour = new Color(sprite.Red / 128f, sprite.Green / 128f, sprite.Blue / 128f);
            _sprites.DrawTextureRectRegion(_spritePage, new Rect2(frame.Position + new Vector2(sprite.X, sprite.Y) * scale, source.Size * scale), source, colour);
        }
    }
}
