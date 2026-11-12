using System;

namespace Xeno.Menu;

/// <summary>
/// Menu mode 2 (the title's load screen, 801c58ec): New Game, Continue and Sound on the arc (801e8474(4, 801ea1d4): three
/// (orb, label) pairs, Sound 125h, Continue 124h, New Game 123h), the cursor, over the darkened frame; linked by the mode 2
/// list 801d1be8 (cursor 801ce338, arc 801cec40; no window is open) then the backdrop 801d1258.
/// </summary>
public static class MenuTitleScreen
{
    public const uint ArcTable = 0x801ea1d4;
    public const int Entries = 3;

    public static void Draw(MenuProgram program, int cursor, MenuOrderTable table)
    {
        void Add(MenuPacket packet) => table.Add(MenuMainScreen.ElementEntry, packet);
        MenuMainScreen.Cursor(program, cursor, Add);
        MenuMainScreen.Arc(program, cursor, Add, Entries, ArcTable);
        MenuMainScreen.Backdrop(table);
    }
}
