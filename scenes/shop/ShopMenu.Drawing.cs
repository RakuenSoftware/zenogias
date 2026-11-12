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
    private XenoDisc? _merchantDisc;
    private bool _portraitsLoaded;
    private ShopPage _drawnPage = ShopPage.Main;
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
            _merchantDisc = disc;
            _merchantVram = vram; _retailPresenter.Vram = vram.Vram;
        }
        _portraitsLoaded = false; _drawnPage = ShopPage.Main;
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
        var table = new MenuOrderTable();
        if (_merchant != null && _retailCanvas != null && state.Page == ShopPage.Main)
        {
            // 801cbc88(1, 4, ..., 801d1fcc): the first screen renders its labels again over the page's (vbase 2).
            if (_drawnPage != ShopPage.Main) { _merchantVram!.MenuTexts(MenuShopScreen.ItemTextIds(_merchant), MenuShopScreen.ItemRowBase); _retailPresenter.Invalidate(); }
            MenuShopScreen.Main(_merchant, _merchantFont!, state.Selection, table);
        }
        else if (_merchant != null && _retailCanvas != null && state.Page == ShopPage.Buy && BuyView(state) is { } buy)
        {
            // The list's labels share the strips of the first screen's and the question's (140h): rendered on every draw.
            if (!_portraitsLoaded)
            {
                // 801c55e0..801c5814: the party slots' portraits (work[33ch]+30h..), as the main menu loads them.
                var party = new MainMenuState(); party.Open(state.Campaign!, 0, 0);
                for (int slot = 0; slot < 3; slot++) if (party.Party[slot] >= 0) _merchantVram!.Portrait(slot, party.Party[slot]);
                // The first screen drew its labels over 140h; the Buy list renders its own there (vbase 2).
                _portraitsLoaded = true;
            }
            // 801cf780: the list's labels, rows, description and stored count are rendered into the menu VRAM as the
            // builders render them, then the frame is linked.
            _merchantVram!.ShopBuyPage(buy, MenuText.For(_merchantDisc!)); _retailPresenter.Invalidate();
            MenuShopBuyScreen.Draw(_merchant, buy, table);
        }
        // Only the Buy questions have retail cases (a New Game bag has nothing to sell); the Sell ones keep the field drawings.
        else if (_merchant != null && _retailCanvas != null && state.Page is ShopPage.BuyConfirm or ShopPage.BuyCancel && MenuShopQuestionScreen.Message(state.Page) is int message)
        {
            // 801cba50 -> 801cb384: the question's three lines rendered into the message strips (140h, 4eh / 5bh).
            if (_drawnPage != state.Page) { _merchantVram!.MessageLines(message); _retailPresenter.Invalidate(); }
            uint? total = state.Page == ShopPage.BuyConfirm ? state.PurchaseTotal : state.Page == ShopPage.SellConfirm ? state.SaleTotal : null;
            MenuShopQuestionScreen.Draw(_merchant, _merchantFont!, message, state.Confirmation, total, state.Selection, table);
        }
        else
        {
            HideRetail();
            if (_merchant != null) field.ShowScreenQuads("shop.backdrop");
            return false;
        }
        var shown = _retailCanvas.Show(_retailPresenter.Polygons(table.Drawn()), MenuFramePresenter.Frame);
        if (shown != Error.Ok) throw new InvalidOperationException($"The merchant frame was refused by the canvas: {shown}.");
        DrawnFrame = table; _retailLayer!.Visible = true; _drawnPage = state.Page;
        // The merchant darkens the frame itself (801ca388); the field's black backdrop and drawings stay hidden.
        field.HideScreenQuads("shop.menu"); field.HideScreenQuads("shop.backdrop");
        return true;
    }

    /// <summary>The Buy list's view, or null where its drawing is not reproduced (801ceb3c / 801ce480 for character 4's
    /// weapon slots): that page keeps the field's merchant drawings.</summary>
    private MenuShopBuyView? BuyView(ShopState state)
    {
        try { return MenuShopBuyScreen.View(_merchantDisc!, _merchant!, state, _sourceTick); }
        catch (NotSupportedException) { return null; }
    }

    private void HideRetail()
    {
        DrawnFrame = null;
        if (_retailLayer != null && IsInstanceValid(_retailLayer)) _retailLayer.Visible = false;
    }
}
