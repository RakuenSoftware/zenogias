using System;
using Xeno.Disc;

namespace Xeno.Menu;

/// <summary>One row of the merchant's Sell list as 801d05bc builds it: the encoded item (category * 100h + id), the widths
/// 80034eac returned for its name and its quantity (five font codes as the Buy prices), and the count chosen for sale.</summary>
public sealed record MenuShopSellRow(int Item, int Held, int NameWidth, int QuantityWidth, int Chosen);

/// <summary>
/// The Sell list (801d0e68) of an open merchant: the eight rows from the list's first, the cursor row, the row count, the list
/// cursor's ticks, the item under the cursor with the widths of its name and its sale price (801cff58), the characters shown
/// (work+30ch) against it, and the gold panel's three figures (gold, the sale total, gold after the sale).
/// </summary>
public sealed record MenuShopSellView(MenuShopSellRow?[] Rows, int Cursor, int Scroll, int Count, int ListTicks, int Item, int NameWidth,
    int Price, int PriceWidth, MenuShopWearer[] Shown, uint Gold, uint Total, uint After);

/// <summary>
/// The merchant's Sell list (801d0e68), linked by 801cb014 as 801cabf4 links it: the cursor's draw mode (801c8e28), the list
/// cursor (801cab80 over 801c7178), the list element 801ccff4 (the same linker as Buy's, with Sell's buffers filled: 801cd7e4's
/// two panel glyphs, the portraits, 801d05bc's rows, 801cff58's name and price, the gold panel, the chosen counts), the scroll
/// bar (801c8ddc), the first screen's arc dimmed on Sell (801ca444), the windows (slots 2 and 3) and the backdrop.
/// </summary>
public static class MenuShopSellScreen
{
    /// <summary>801cd7e4's two glyphs: bytes 801d2214, x words 801d2228, y words 801d2240.</summary>
    public const uint PanelGlyphs = 0x801d2214, PanelX = 0x801d2228, PanelY = 0x801d2240;
    /// <summary>801d05bc's chosen-count glyph.</summary>
    public const int ChosenGlyph = 0xe5;

    /// <summary>The list (slot 2, with the ornament) and the name / price window (slot 3), as Buy's.</summary>
    public static readonly MenuWindow[] Windows = [MenuShopBuyScreen.Windows[0], MenuShopBuyScreen.Windows[1]];

    public static void Draw(MenuProgram program, MenuShopSellView view, MenuOrderTable table)
    {
        void Add(MenuPacket packet) => table.Add(MenuMainScreen.ElementEntry, packet);
        Add(MenuPacket.DrawMode(5, false, false, 0));
        MenuShopBuyScreen.ListCursor(program, view.Cursor, view.ListTicks, Add);
        List(program, view, Add);
        MenuShopBuyScreen.ScrollBar(program, view.Count, view.Scroll, Add);
        MenuMainScreen.Arc(program, MenuShopScreen.Sell, packet => Add(MenuArcs.Faded(packet, 0x20)), 3, MenuShopScreen.ArcTable);
        MenuWindows.Link(program, table, Windows);
        MenuMainScreen.Backdrop(table);
    }

    /// <summary>
    /// 801ccff4 over Sell's buffers: the wearers' frame pairs, the panel glyphs, the wearers' marks, the portraits, the rows
    /// (801d05bc: the name strip plane 1 at (24h, 32h + row*dh) and the quantity strip plane 2 at (8ch, ..), both bright),
    /// the name (+4430h, texels (0, 4eh) plane 0 at (2ch, 12h)) and the sale price (+44b0h, plane 1 at (98h, 12h)) of the
    /// item under the cursor, the gold panel and the chosen counts.
    /// </summary>
    public static void List(MenuProgram program, MenuShopSellView view, Action<MenuPacket> add)
    {
        MenuShopBuyScreen.Frames(program, view.Shown, add);
        MenuShopBuyScreen.Panel(program, PanelGlyphs, PanelX, PanelY, 2, add);
        MenuShopBuyScreen.Marks(program, view.Shown, add);
        MenuShopBuyScreen.Portraits(program, view.Shown, add);
        for (int row = 0; row < MenuShopBuyScreen.Rows; row++)
        {
            if (view.Rows[row] is not { } item) continue;
            int y = MenuShopBuyScreen.ListTop + row * MenuShopBuyScreen.RowHeight;
            add(MenuItemsScreen.Strip(row, 1, true, item.NameWidth, 0x24, y));
            add(MenuItemsScreen.Strip(row, 2, true, item.QuantityWidth, 0x8c, y));
        }
        if (view.Item != 0)
        {
            add(MenuItemsScreen.Description(view.NameWidth, 0x2c, 0x12));
            add(MenuItemsScreen.Description(view.PriceWidth, 0x98, 0x12, row: 1));
        }
        MenuShopBuyScreen.GoldPanel(program, view.Gold, view.Total, view.After, add);
        MenuShopBuyScreen.Chosen(program, ChosenGlyph, Array.ConvertAll(view.Rows, static row => row?.Chosen ?? 0), add);
    }

    /// <summary>
    /// The view of the one merchant state's Sell page: rows (801d05bc) from the state's compact sale list (the bank's sellable
    /// slots, or the chosen member's accessories), the quantity still unchosen (801d05bc's fifth table: the bank's count, 1 for a
    /// worn accessory, less the count chosen); the price
    /// 801cff58 shows is the item record's +2 halfword >> 1, the catalog's sale price.
    /// </summary>
    public static MenuShopSellView View(XenoDisc disc, ShopState shop, int listTicks)
    {
        var world = shop.Campaign ?? throw new InvalidOperationException("The merchant is not open.");
        if (shop.Page is not (ShopPage.Sell or ShopPage.SellConfirm or ShopPage.SellCancel)) throw new InvalidOperationException($"The merchant is on page {shop.Page}, not Sell.");
        var text = MenuText.For(disc); var rows = new MenuShopSellRow?[MenuShopBuyScreen.Rows];
        for (int row = 0; row < MenuShopBuyScreen.Rows; row++)
        {
            int index = shop.Scroll + row; if (index >= shop.SaleCount) break;
            int item = shop.SaleItems[index], held = shop.SaleRemaining(index);
            rows[row] = new(item, held, text.Width(MenuShopBuyScreen.Name(text, item)), text.Width(text.Price(held)), shop.SaleQuantities[index]);
        }
        int cursor = shop.Scroll + shop.Cursor, under = cursor < shop.SaleCount ? shop.SaleItems[cursor] : 0;
        var shown = MenuShopBuyScreen.Wearers(text, world, under, changes: false);
        uint total = shop.SaleTotal; int price = under == 0 ? 0 : (int)shop.Catalog.Sale(under).Price;
        return new(rows, shop.Cursor, shop.Scroll, shop.SaleCount, listTicks, under, under == 0 ? 0 : text.Width(MenuShopBuyScreen.Name(text, under)),
            price, under == 0 ? 0 : text.Width(text.Price(price)), shown, world.Gold, total, world.Gold + total);
    }

}
