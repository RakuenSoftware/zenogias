using System;

namespace Xeno.Menu;

/// <summary>
/// Menu mode 2 (the title's load screen, 801c58ec): New Game, Continue and Sound on the arc (801e8474(4, 801ea1d4): three
/// (orb, label) pairs, Sound 125h, Continue 124h, New Game 123h), the cursor, over the darkened frame; linked by the mode 2
/// list 801d1be8 (cursor 801ce338, arc 801cec40; no window is open) then the backdrop 801d1258.
/// <para>
/// The port adds one entry, Settings (the project owner's decision of 2026-11-12: audiovisual packs, their order and the
/// volume). It is drawn by the same routines as a fourth arc entry after New Game: its orb is the arc's next place (the orb
/// glyph of the top level's arc entry 3, 10ch, selected +dh), its cursor the cursor table's index 3, and its label the
/// word in the menu bundle's 8 x 8 alphabet (glyphs 10..35 'A'..'Z', 36..61 'a'..'z', the cells the gold's 'G' 10h and the
/// figures' digits 0..9 come from), one glyph per letter 8 apart as the figure draw places digits, at the third entry's
/// label offset from its orb. The retail three are drawn exactly as retail; the Settings packets are linked after each of
/// the arc's two lists.
/// </para>
/// </summary>
public static class MenuTitleScreen
{
    public const uint ArcTable = 0x801ea1d4;
    public const int Entries = 3;
    /// <summary>The arc entries: 0 Sound, 1 Continue, 2 New Game (retail), 3 Settings (the port's).</summary>
    public const int Sound = 0, Continue = 1, NewGame = 2, Settings = 3;
    public const string SettingsWord = "Settings";

    /// <summary>The retail load screen (three entries).</summary>
    public static void Draw(MenuProgram program, int cursor, MenuOrderTable table) => Draw(program, cursor, table, settings: false);

    public static void Draw(MenuProgram program, int cursor, MenuOrderTable table, bool settings)
    {
        if (cursor is < 0 or > Settings || cursor == Settings && !settings) throw new ArgumentOutOfRangeException(nameof(cursor));
        void Add(MenuPacket packet) => table.Add(MenuMainScreen.ElementEntry, packet);
        MenuMainScreen.Cursor(program, cursor, Add);
        MenuMainScreen.Arc(program, cursor, Add, Entries, ArcTable, settings ? (Labels: add => SettingsLabel(program, add), Orb: (add, selected) => SettingsOrb(program, add, selected)) : null);
        MenuMainScreen.Backdrop(table);
    }

    /// <summary>The arc's fourth place: the top level's entry 3 orb glyph (10ch; its selected form +dh).</summary>
    public static int SettingsOrbGlyph(MenuProgram program) => program.Word(MenuMainScreen.ArcTable + Settings * 8);

    public static void SettingsOrb(MenuProgram program, Action<MenuPacket> add, bool selected) =>
        program.Glyphs.Emit(add, SettingsOrbGlyph(program) + (selected ? 0xd : 0), 0xa0, 0x96);

    /// <summary>The label's place: the fourth orb's quad origin plus the third entry's label offset from its orb.</summary>
    public static (int X, int Y) SettingsLabelOrigin(MenuProgram program)
    {
        var thirdOrb = program.Glyphs[program.Word(ArcTable + NewGame * 8)][0];
        var thirdLabel = program.Glyphs[program.Word(ArcTable + NewGame * 8 + 4)][0];
        var orb = program.Glyphs[SettingsOrbGlyph(program)][0];
        return (0xa0 + orb.X + thirdLabel.X - thirdOrb.X, 0x96 + orb.Y + thirdLabel.Y - thirdOrb.Y);
    }

    /// <summary>The menu alphabet's glyph of a letter (glyphs 10..35 'A'..'Z', 36..61 'a'..'z').</summary>
    public static int Letter(char c) => c is >= 'A' and <= 'Z' ? 10 + c - 'A' : c is >= 'a' and <= 'z' ? 36 + c - 'a' : throw new ArgumentException($"The menu alphabet has no glyph for '{c}'.", nameof(c));

    /// <summary>The screen rectangle an entry's orb and label cover (for pointing at it).</summary>
    public static (int X, int Y, int Width, int Height) EntryBounds(MenuProgram program, int entry)
    {
        var orb = program.Glyphs[entry == Settings ? SettingsOrbGlyph(program) : program.Word(ArcTable + (uint)entry * 8)][0];
        int left = 0xa0 + orb.X, top = 0x96 + orb.Y, right = left + orb.Width, bottom = top + orb.Height;
        if (entry == Settings) { var (x, y) = SettingsLabelOrigin(program); right = Math.Max(right, x + 8 * SettingsWord.Length); bottom = Math.Max(bottom, y + 8); }
        else foreach (var piece in program.Glyphs[program.Word(ArcTable + (uint)entry * 8 + 4)]) { right = Math.Max(right, 0xa0 + piece.X + piece.Width); bottom = Math.Max(bottom, 0x96 + piece.Y + piece.Height); }
        return (left, top, right - left, bottom - top);
    }

    public static void SettingsLabel(MenuProgram program, Action<MenuPacket> add)
    {
        var (x, y) = SettingsLabelOrigin(program);
        for (int i = 0; i < SettingsWord.Length; i++) program.Glyphs.Emit(add, Letter(SettingsWord[i]), x + 8 * i, y);
    }
}
