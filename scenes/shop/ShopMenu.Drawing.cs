using Godot;
using System;
using Wol.Engine.Ui;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// The disc merchant drawn as the merchant program draws it (<see cref="MenuShopScreen"/> over <see cref="MenuVram"/>), through
/// the engine's polygon canvas over the 320 x 224 frame, for the screens whose retail drawing is reimplemented: the first
/// screen (Buy / Sell / Exit). The other pages still show the merchant drawings of <see cref="ShopGraphics"/>.
/// </summary>
public partial class ShopMenu
{
    private MenuProgram? _merchant;
    private XenoFont? _merchantFont;
    private MenuVram? _merchantVram;
    private CanvasLayer? _retailLayer;
    private ScreenPolygonCanvas? _retailCanvas;
    private readonly MenuFramePresenter _retailPresenter = new();
    /// <summary>The packets of the merchant frame shown last (null while a page without its retail drawing is shown).</summary>
    public MenuOrderTable? DrawnFrame { get; private set; }

    /// <summary>The merchant program, its bundle and the font from the disc (once), and the VRAM its start fills: the bundle
    /// images, the text palette and the first screen's text items (801cbc88 -> 801c5cbc, row base 2).</summary>
    private void PrepareRetail(XenoDisc disc)
    {
        if (_merchant == null)
        {
            _merchant = MenuProgram.Load(disc, 7); _merchantFont = XenoFont.Load(disc);
            var vram = new MenuVram(_merchant, _merchantFont, disc);
            vram.MenuTexts(MenuShopScreen.ItemTextIds(_merchant), MenuShopScreen.ItemRowBase);
            _merchantVram = vram; _retailPresenter.Vram = vram.Vram;
        }
        if (_retailLayer == null || !IsInstanceValid(_retailLayer))
        {
            // Above the field's scene and dialogue layers, as the main menu.
            _retailLayer = new CanvasLayer { Layer = 60, Visible = false }; AddChild(_retailLayer);
            _retailCanvas = new ScreenPolygonCanvas(); _retailCanvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); _retailLayer.AddChild(_retailCanvas);
        }
    }

    /// <summary>Draws <paramref name="state"/>'s page through the retail drawing when it has one; false when it has none (the
    /// retail canvas is then hidden and the field's merchant drawings are used).</summary>
    private bool DrawRetail(FieldScene field, ShopState state)
    {
        if (_merchant == null || _retailCanvas == null || state.Page != ShopPage.Main)
        {
            HideRetail();
            if (_merchant != null) field.ShowScreenQuads("shop.backdrop");
            return false;
        }
        var table = new MenuOrderTable(); MenuShopScreen.Main(_merchant, _merchantFont!, state.Selection, table);
        var shown = _retailCanvas.Show(_retailPresenter.Polygons(table.Drawn()), MenuFramePresenter.Frame);
        if (shown != Error.Ok) throw new InvalidOperationException($"The merchant frame was refused by the canvas: {shown}.");
        DrawnFrame = table; _retailLayer!.Visible = true;
        // The merchant darkens the frame itself (801ca388); the field's black backdrop and drawings stay hidden.
        field.HideScreenQuads("shop.menu"); field.HideScreenQuads("shop.backdrop");
        return true;
    }

    private void HideRetail()
    {
        DrawnFrame = null;
        if (_retailLayer != null && IsInstanceValid(_retailLayer)) _retailLayer.Visible = false;
    }
}
