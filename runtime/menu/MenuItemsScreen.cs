using System;
using System.Collections.Generic;

namespace Xeno.Menu;

/// <summary>The Items entry's state as its drawing reads it (801dbe54): the list cursor cell (0..15) and scroll row, the scroll
/// limit of 801dbdb4, the list cursor's animation ticks (calls of 801db0a8 since the entry opened), the main cursor and the
/// play-time counter.</summary>
public sealed record MenuItemsView(int Cursor, int Scroll, int Limit, int CursorTicks, int MainCursor, uint PlayTicks);

/// <summary>
/// The Items entry's drawing (801dbe54), linked as the mode-0 frame list 801d1b20 links it: the cursor's draw mode alone
/// (801ce338), the play time (801ce464), the list cursor (801d1aac), the scrollbar (801d1464), the play-time window and the
/// list and description windows (801d0c78), the dimmed arc (801cec40) and the backdrop (801d1258). The list's item rows
/// (801da5bc) and the description (801da9a8) are drawn by their own routines and are not reproduced here: an empty bank
/// draws none.
/// </summary>
public static class MenuItemsScreen
{
    private const int Entry = MenuMainScreen.ElementEntry;

    public static void Draw(MenuProgram program, MenuItemsView view, MenuOrderTable table)
    {
        void Add(MenuPacket packet) => table.Add(Entry, packet);
        Add(MenuPacket.DrawMode(5, false, false, 0));
        MenuMainScreen.PlayTime(program, view.PlayTicks, Add);
        ListCursor(program, view.Cursor, view.CursorTicks, Add);
        // 801dbed4..801dbf18: 801d3344(ch, 12h + scroll*step/100, height), the height and step of 801dbdb4 (801ea724 /
        // 801ea72c): 74h and 0 below sixteen occupied slots, else 4ah and 1068h / limit.
        int height = view.Limit == 0 ? 0x74 : 0x4a, step = view.Limit == 0 ? 0 : 0x1068 / view.Limit;
        MenuEquipScreen.Bar(program, 0xc, 0x12 + view.Scroll * step / 100, height, Add);
        MenuWindows.Link(program, table, Windows);
        MenuArcs.Dimmed(program, view.MainCursor, Add);
        MenuMainScreen.Backdrop(table);
    }

    /// <summary>The play-time window and 801dbf50..801dbf9c's two (screen matrix, entry 4): slot 3 (ch, ah, 124h, 84h) with the
    /// ornament, slot 4 (8, 8fh, 130h, 22h).</summary>
    public static readonly MenuWindow[] Windows =
    [
        new(1, 0xcc, 0xc6, 0x50, 0x10),
        new(3, 0xc, 0xa, 0x124, 0x84, ScreenMatrix: true, Ornament: true),
        new(4, 8, 0x8f, 0x130, 0x22, ScreenMatrix: true),
    ];

    /// <summary>
    /// 801db0a8(cell, scroll, 0, 0): its record (work[444h]) counts calls at +74h; every sixth the phase +70h steps down,
    /// wrapping from -1 to 4, starting at 4. Glyph 15bh + phase at (1ch + (cell&amp;1)*88h, 11h + (cell/2)*10h).
    /// </summary>
    public static void ListCursor(MenuProgram program, int cell, int ticks, Action<MenuPacket> add)
    {
        int phase = ((4 - ticks / 6) % 5 + 5) % 5;
        program.Glyphs.Emit(add, 0x15b + phase, 0x1c + (cell & 1) * 0x88, 0x11 + (cell >> 1) * 0x10);
    }

    public static MenuItemsView View(ItemsScreenState items, int mainCursor, int cursorTicks, uint playTicks) =>
        new(items.Cursor, items.Scroll, items.Limit, cursorTicks, mainCursor, playTicks);
}
