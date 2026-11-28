// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The observer tiles of fe b1 (disc path): the tiles 800a84c0 linked this frame, drawn last-linked first as engine screen
/// quads from the 4-bit page at VRAM (0x380, 0) through CLUT (0, 0xe8) (decoded by the live VRAM owner whenever its words
/// change), each its corners' texel rectangle (mirrored where the corners run backwards) at its screen rectangle, with the
/// page's semi-transparency: rate 1 adds, 2 subtracts, 0 averages, 3 adds a quarter.
/// </summary>
public sealed partial class XenoScreenPicture
{
    public const string ObserverKey = "field.observer";
    private ImageTexture? _observerPage;
    private readonly List<FieldScene.ScreenQuad> _observerQuads = new();
    private bool _observerShown;
    private readonly Dictionary<Rect2I, AtlasTexture> _observerRegions = new();

    /// <summary>The observer tiles drawn this frame (for checks).</summary>
    public int ObserverTilesShown => _observerShown ? _observerQuads.Count : 0;

    private void StepObserver()
    {
        if (_vram is not { } vram) return;
        if (_words.Observer is not { } hud || hud.Linked.Count == 0)
        {
            if (_observerShown) { _scene.HideScreenQuads(ObserverKey); _observerShown = false; }
            return;
        }
        if (_observerPage == null)
        {
            var words = vram.Words; int clut = FieldObserverHud.Clut;
            var texture = FieldDiscDocument.Texture(words.DecodeSpan(FieldObserverHud.PageX, FieldObserverHud.PageY, 256, 256, 0, clut));
            vram.Bind("observer-page", texture, [new Rect2I(FieldObserverHud.PageX, FieldObserverHud.PageY, 64, 256), new Rect2I(FieldObserverHud.ClutX, FieldObserverHud.ClutY, 16, 1)],
                () => words.DecodeSpan(FieldObserverHud.PageX, FieldObserverHud.PageY, 256, 256, 0, clut).Pixels, Image.Format.Rgba8, false);
            _observerPage = texture;
        }
        _observerQuads.Clear();
        for (int index = hud.Linked.Count - 1; index >= 0; index--)
        {
            var tile = hud.Tiles[hud.Linked[index]];
            bool flipX = tile.U[1] < tile.U[0], flipY = tile.V[2] < tile.V[0];
            int u = flipX ? tile.U[1] + 1 : tile.U[0], v = flipY ? tile.V[2] + 1 : tile.V[0];
            int width = System.Math.Abs(tile.U[1] - tile.U[0]), height = System.Math.Abs(tile.V[2] - tile.V[0]);
            if (width == 0 || height == 0 || tile.Width <= 0 || tile.Height <= 0) continue;
            var rect = new Rect2I(u, v, width, height);
            if (!_observerRegions.TryGetValue(rect, out var region)) _observerRegions[rect] = region = new AtlasTexture { Atlas = _observerPage, Region = rect };
            var (blend, strength) = tile.Rate switch { 1 => (CanvasItemMaterial.BlendModeEnum.Add, 1f), 2 => (CanvasItemMaterial.BlendModeEnum.Sub, 1f), 3 => (CanvasItemMaterial.BlendModeEnum.Add, 0.25f), _ => (CanvasItemMaterial.BlendModeEnum.Mix, 0.5f) };
            var tint = tile.Rate == 0 ? new Color(1, 1, 1, strength) : new Color(strength, strength, strength);
            _observerQuads.Add(new FieldScene.ScreenQuad(region, new Vector2(tile.X, tile.Y), new Vector2(tile.Width, tile.Height), tint, flipX, flipY, blend));
        }
        if (_scene.ShowScreenQuads(ObserverKey, _observerQuads, Vector2.Zero) != Error.Ok) throw new System.InvalidOperationException("The observer tiles cannot be drawn as screen quads.");
        _observerShown = true;
    }
}
