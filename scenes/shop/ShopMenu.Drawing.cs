// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.Ui;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// The disc merchant drawn as the merchant program draws it (kernel directory 16 file 7, <see cref="MenuShopScreen"/>,
/// <see cref="MenuShopBuyScreen"/>, <see cref="MenuShopSellScreen"/>, <see cref="MenuShopQuestionScreen"/> over
/// <see cref="MenuVram"/>), through the engine's polygon canvas over the 320 x 224 frame: every page.
/// </summary>
public partial class ShopMenu
{
    private MenuProgram? _merchant;
    private XenoFont? _merchantFont;
    private MenuVram? _merchantVram;
    private XenoDisc? _merchantDisc;
    private bool _portraitsLoaded;
    private ShopPage _drawnPage = ShopPage.Closed;
    private CanvasLayer? _retailLayer;
    private ScreenPolygonCanvas? _retailCanvas;
    private readonly MenuFramePresenter _retailPresenter = new();
    /// <summary>The packets of the merchant frame shown last.</summary>
    public MenuOrderTable? DrawnFrame { get; private set; }

    /// <summary>The merchant program, its bundle and the font from the disc (once), and the VRAM its start fills: the bundle
    /// images and the text palette.</summary>
    private void PrepareRetail(XenoDisc disc)
    {
        if (_merchant == null || _merchantDisc != disc)
        {
            _merchant = MenuProgram.Load(disc, 7); _merchantFont = XenoFont.Load(disc);
            _merchantVram = new MenuVram(_merchant, _merchantFont, disc); _merchantDisc = disc;
            _retailPresenter.Vram = _merchantVram.Vram;
        }
        _portraitsLoaded = false; _drawnPage = ShopPage.Closed;
        if (_retailLayer == null || !IsInstanceValid(_retailLayer))
        {
            // Above the field's scene and dialogue layers, as the main menu.
            _retailLayer = new CanvasLayer { Layer = 60, Visible = false }; AddChild(_retailLayer);
            _retailCanvas = MenuFramePresenter.Canvas(); _retailLayer.AddChild(_retailCanvas);
        }
    }

    /// <summary>
    /// Draws <paramref name="state"/>'s page: the VRAM the page's builders render (text items, labels, rows, names and the
    /// question's lines, all sharing the strips at 140h and 180h) is rendered before each frame is linked, as the builders run
    /// before 801cb014 links their packets.
    /// </summary>
    private void DrawRetail(ShopState state)
    {
        var program = _merchant ?? throw new InvalidOperationException("The merchant program is not loaded.");
        var vram = _merchantVram!; var text = MenuText.For(_merchantDisc!); var table = new MenuOrderTable();
        if (!_portraitsLoaded)
        {
            // 801c55e0..801c5814: the party slots' portraits (work[33ch]+30h..), as the main menu loads them.
            var party = new MainMenuState(); party.Open(state.Campaign!, 0);
            for (int slot = 0; slot < 3; slot++) if (party.Party[slot] >= 0) vram.Portrait(slot, party.Party[slot]);
            _portraitsLoaded = true;
        }
        switch (state.Page)
        {
            case ShopPage.Main:
                // 801cbc88(1, 4, ..., 801d1fcc) -> 801c5cbc: the first screen's text items (vbase 2).
                if (_drawnPage != ShopPage.Main && _leaveFrame != 0) vram.MenuTexts(MenuShopScreen.ItemTextIds(program), MenuShopScreen.ItemRowBase);
                if (_openingFrame >= 0) { if (MenuShopScreen.Opening(program, _merchantFont!, state.Selection, _openingFrame, table)) _openingFrame = -1; }
                // Buy's leaving frame: the list as the Cancel found it, its label gone (the strips still hold Buy's).
                else if (_leaveFrame == 0 && _leftBuy is { } left) MenuShopBuyScreen.Draw(program, left, table, label: false);
                else MenuShopScreen.Main(program, _merchantFont!, state.Selection, table, _arcUndimmed);
                break;
            case ShopPage.Categories:
                // 801d1ca4: 801cbc88(1, 4, ..., 801d1fd0), Sell's text items over the same strips.
                if (_drawnPage != ShopPage.Categories) vram.MenuTexts(MenuShopScreen.CategoryTextIds(program), MenuShopScreen.ItemRowBase);
                if (_categoriesFrame >= 0) { if (MenuShopScreen.CategoriesOpening(program, _merchantFont!, state.Category, _categoriesFrame, table)) _categoriesFrame = -1; }
                else MenuShopScreen.SellCategories(program, _merchantFont!, state.Category, table, item: _leaveFrame != 0);
                break;
            case ShopPage.Buy:
            {
                // 801cf780: the list's labels, rows, description and stored count rendered as the builders render them.
                var view = MenuShopBuyScreen.View(_merchantDisc!, program, state, _sourceTick);
                vram.ShopBuyPage(view, text);
                if (_buyFrame >= 0) { if (MenuShopBuyScreen.Entering(program, view, _buyFrame, table)) { _buyFrame = -1; _sourceTick = 0; _accumulator = 0; } }
                else MenuShopBuyScreen.Draw(program, view, table);
                break;
            }
            case ShopPage.Sell:
            {
                // 801d0e68: the rows (801d05bc) and the name and price under the cursor (801cff58).
                var view = MenuShopSellScreen.View(_merchantDisc!, state, _sourceTick);
                vram.ShopSellPage(view, text);
                if (_sellFrame >= 0) { if (MenuShopSellScreen.Entering(program, view, _sellFrame, table)) { _sellFrame = -1; _sourceTick = 0; _accumulator = 0; } }
                else MenuShopSellScreen.Draw(program, view, table);
                break;
            }
            case ShopPage.Equipped:
            {
                if (_drawnPage != ShopPage.Equipped) vram.MessageLines(MenuShopQuestionScreen.ChooseMember);
                var shown = new int[state.EquippedCount]; for (int i = 0; i < shown.Length; i++) shown[i] = state.EquippedChoices[i]!.Id;
                MenuShopQuestionScreen.Equipped(program, _merchantFont!, shown, state.EquippedCursor, table); break;
            }
            default:
            {
                // 801cba50 -> 801cb384: the question's three lines rendered into the message strips (140h, 4eh / 5bh).
                int message = MenuShopQuestionScreen.Message(state.Page) ?? throw new InvalidOperationException($"The merchant page {state.Page} has no drawing.");
                if (_drawnPage != state.Page) vram.MessageLines(message);
                uint? total = state.Page == ShopPage.BuyConfirm ? state.PurchaseTotal : state.Page == ShopPage.SellConfirm ? state.SaleTotal : null;
                MenuShopQuestionScreen.Draw(program, _merchantFont!, message, state.Confirmation, total, state.Selection, table); break;
            }
        }
        _retailPresenter.Invalidate();
        var shownFrame = _retailCanvas!.Show(_retailPresenter.Polygons(table.Drawn()), MenuFramePresenter.Frame);
        if (shownFrame != Error.Ok) throw new InvalidOperationException($"The merchant frame was refused by the canvas: {shownFrame}.");
        DrawnFrame = table; _retailLayer!.Visible = true; _drawnPage = _leaveFrame == 0 && state.Page == ShopPage.Main ? ShopPage.Buy : state.Page;
    }

    private void HideRetail()
    {
        DrawnFrame = null; _drawnPage = ShopPage.Closed;
        if (_retailLayer != null && IsInstanceValid(_retailLayer)) _retailLayer.Visible = false;
    }
}
