using System;
using System.Collections.Generic;
using Xeno.Disc;

namespace Xeno.Menu;

/// <summary>
/// The Equip screen's state as its drawing reads it (801e05d0 with the member's character record): the member slot, the
/// page (0 character equipment, 1 a gunner's ammunition), the row and scroll of the list, the candidate count of 801de5cc,
/// the shown and snapshot stats of 801e3a80, the equipment-name widths (80034eac) and the label-strip widths.
/// </summary>
public sealed record MenuEquipView(MenuStatusView Status, int Page, int Row, int Top, int Count, CharacterDisplayStats Before, int[] StripWidths);

/// <summary>
/// The Equip entry's drawing (801e0f78 -> 801e05d0), linked as the mode-0 frame list 801d1b20 links it: the label strips
/// (801d11f0 -> 801d0f54), the list cursor (801ce3c8), the cursor's draw mode alone (801ce338 with work[33ch]+4 clear), the
/// stat block (801ceb5c), the equipment names (801cebb4), the member's name (801d17c4), the scrollbar (801d1464), the L1/R1
/// markers (801d14b0), the four windows (801d0c78), the dimmed arc (801cec40) and the backdrop (801d1258). Every packet is
/// projected from its vertices with the identity of a settled frame, so the places are the builders' (x, y).
/// </summary>
public static class MenuEquipScreen
{
    private const int Entry = MenuMainScreen.ElementEntry;

    public static void Draw(MenuProgram program, MenuEquipView view, MenuOrderTable table)
    {
        void Add(MenuPacket packet) => table.Add(Entry, packet);
        var status = view.Status;
        LabelStrips(program, view, Add);
        ListCursor(program, view.Page, view.Row, Add);
        Add(MenuPacket.DrawMode(5, false, false, 0));
        // 801e087c: 801d8de4(member, 1, ...) places the block at (80h, 90h) on the Equip screen.
        MenuStatBlock.Draw(program, 0x80, 0x90, 0, status.Shown, view.Before, Add);
        // 801e06ac: 801d8ea4(member, page + 1): four rows at x 28h, rows from 801e9d88[5] (page 0) or [9] (page 1).
        MenuStatusScreen.EquipmentNames(program, status, 0x28, view.Page == 0 ? 5 : 9, 4, Add);
        MemberName(program, status, Add);
        Scrollbar(program, view.Top, view.Count, Add);
        // 801de350: 801d3488(1, member) — index 1 of 801ea16c.
        MenuMarkers.Draw(program, 1, status.ListedMembers, Add);
        MenuWindows.Link(program, table, Windows(view.Page));
        MenuArcs.Dimmed(program, status.MainCursor, Add);
        MenuMainScreen.Backdrop(table);
    }

    /// <summary>
    /// The four windows 801d397c opens (screen matrix, entry 4): 801de474 slot 4 at (10h, ch, 80h, 5ah) on page 0 (72h on
    /// page 1), and in 801e05d0 slot 2 (94h, ah, 94h, 74h) with the ornament, slot 3 (6ch, 87h, c4h, 48h) and slot 5
    /// (8, 8eh, 60h, 40h).
    /// </summary>
    public static IEnumerable<MenuWindow> Windows(int page) =>
    [
        new MenuWindow(2, 0x94, 0xa, 0x94, 0x74, ScreenMatrix: true, Ornament: true),
        new MenuWindow(3, 0x6c, 0x87, 0xc4, 0x48, ScreenMatrix: true),
        new MenuWindow(4, 0x10, 0xc, 0x80, page == 0 ? 0x5a : 0x72, ScreenMatrix: true),
        new MenuWindow(5, 8, 0x8e, 0x60, 0x40, ScreenMatrix: true),
    ];

    /// <summary>
    /// 801de2c8 renders the member's six texts (bytes 801ea558 + member*6) into the strip records work+14e0h + 80h*i; 801de474
    /// places rows 0..1 (page 0) or 2..5 (page 1) through 801e8070 mode 3: (18h, 801e9f30[row]), as wide as the text, and
    /// 801d0f54 links the placed ones (work[33ch]+40h+i). Each is 801e7c50's strip with vbase 4.
    /// </summary>
    public static void LabelStrips(MenuProgram program, MenuEquipView view, Action<MenuPacket> add)
    {
        int first = view.Page == 0 ? 0 : 2, last = view.Page == 0 ? 2 : 6;
        for (int row = first; row < last; row++)
            add(MenuStatusScreen.Strip(row, 4, view.StripWidths[row], 0x18, program.UHalf(0x801e9f30 + (uint)row * 4)));
    }

    /// <summary>The six texts of the member's strips (801ea558 + member*6).</summary>
    public static int Text(MenuProgram program, int member, int row) => program.Byte(0x801ea558 + (uint)(member * 6 + row));

    /// <summary>
    /// The list cursor: 801de33c's 801d22f4(3) builds glyph 108h at half scale at (0,0) into work[428h]; 801e08d4..801e0a30
    /// puts its corners at x 8ch..9ch, y 801e9dbc[page*4 + row] .. +10h; work[428h]+140h set by 801e0b44 links it.
    /// </summary>
    public static void ListCursor(MenuProgram program, int page, int row, Action<MenuPacket> add)
    {
        var built = new List<MenuPacket>();
        program.Glyphs.Emit(built.Add, 0x108, 0, 0, 0x800);
        int y = program.UHalf(0x801e9dbc + (uint)(page * 4 + row) * 4);
        var words = (uint[])built[0].Words.Clone();
        static uint Point(int x, int y) => (uint)(ushort)x | (uint)(ushort)y << 16;
        words[1] = Point(0x8c, y); words[3] = Point(0x9c, y); words[5] = Point(0x8c, y + 0x10); words[7] = Point(0x9c, y + 0x10);
        add(new MenuPacket(words));
    }

    /// <summary>
    /// 801df06c: 801d36e0(work[434h]+800h, member, 0, 0): the member's name from the party name strip (texels
    /// (801ea578[slot]*4, 801ea5c4[slot]), 48h x dh, CLUT of the character's parity) placed by 801c851c at
    /// (801ea17c[0] - 24h, 801ea18c[0]); linked by 801d17c4.
    /// </summary>
    public static void MemberName(MenuProgram program, MenuStatusView status, Action<MenuPacket> add) => MemberName(program, status.Slot, status.Character, 0, add);

    /// <summary>801d36e0(record, slot, 0, place): a character's name strip at (801ea17c[place] - 24h, 801ea18c[place]).</summary>
    public static void MemberName(MenuProgram program, int slot, int character, int place, Action<MenuPacket> add)
    {
        int x = program.Word(0x801ea17c + (uint)place * 4) - 0x24, y = program.UHalf(0x801ea18c + (uint)place * 4);
        add(MenuMainScreen.NameStrip(program, slot, character, x - program.Word(0x801e9b58), y - program.Word(0x801e9b5c)));
    }

    /// <summary>
    /// 801e0740: 801d3344(94h, 12h + top*100/count/2, 32h), or (94h, 12h, 64h) with no candidate: glyph 107h built at the
    /// place, its corners stretched by 801c851c to 8 wide and the given height; linked by 801d1464.
    /// </summary>
    public static void Scrollbar(MenuProgram program, int top, int count, Action<MenuPacket> add)
    {
        int offset = count == 0 ? 0 : top * 100 / count / 2, height = count == 0 ? 0x64 : 0x32;
        Bar(program, 0x94, 0x12 + offset, height, add);
    }

    /// <summary>801d3344(x, y, height): glyph 107h built at (x, y), its corners stretched by 801c851c to 8 wide and
    /// <paramref name="height"/> high.</summary>
    public static void Bar(MenuProgram program, int x, int y, int height, Action<MenuPacket> add)
    {
        var built = new List<MenuPacket>();
        program.Glyphs.Emit(built.Add, 0x107, x, y);
        var words = (uint[])built[0].Words.Clone();
        static uint Point(int x, int y) => (uint)(ushort)x | (uint)(ushort)y << 16;
        words[1] = Point(x, y); words[3] = Point(x + 8, y); words[5] = Point(x, y + height); words[7] = Point(x + 8, y + height);
        add(new MenuPacket(words));
    }

    /// <summary>The Equip view of a screen state after its first frame (the list and the recalculation of 801e06c4 / 801e0788).</summary>
    public static MenuEquipView View(XenoDisc disc, MenuProgram program, EquipScreenState equip, int mainCursor, int listed)
    {
        var record = equip.Character; var text = MenuText.For(disc);
        int[] widths = [text.Weapon(record.WeaponId), text.Accessory(record.Accessories[0]), text.Accessory(record.Accessories[1]), text.Accessory(record.Accessories[2])];
        var strips = new int[6];
        for (int row = 0; row < 6; row++) strips[row] = text.Menu(Text(program, equip.Member, row));
        var status = new MenuStatusView(equip.Member, record.Id, record.Gear.Id, MenuViews.Member(record), record.PhysicalExp, equip.Shown, CharacterEquipmentCatalog.Weight(record),
            widths, [], mainCursor, 0, listed, 0);
        return new(status, equip.Page, equip.Row, equip.Top, equip.Count, equip.Before, strips);
    }
}
