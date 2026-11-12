using System;

namespace Xeno.Menu;

/// <summary>
/// What the File entry (801d9f98) shows before an option is chosen: the option cursor (work+338h) over the options
/// (work+33ah: Copy and Delete, Save added at a save point, 80059171 != 0), the cards the scan (801d9c84) found
/// (work[32ch]+4fe4h + port: a formatted card in the port) and each card's files in the order the scan lists them
/// (firstfile / nextfile), each as its first 200h bytes (the header 801e78c8 reads: +2 the icon type, +3 the block count,
/// +60h the icon's 16 colours, +80h.. its three 16 x 16 4-bit frames), and the icon animation step (work+4cch, 0..5,
/// advanced every 15th frame by 801d01d0).
/// </summary>
public sealed record MenuFileView(int MainCursor, int OptionCursor, int Options, bool[] Cards, byte[][][] Files, int IconStep = 0)
{
    /// <summary>The port's cards: its one store of fifteen files is the card in port 1 (bu00:); port 2 is empty.</summary>
    public static readonly bool[] PortCards = [true, false];
    /// <summary>The File entry over the port's card: <paramref name="files"/> are the store's files in slot order (the
    /// order a card written slot by slot lists them).</summary>
    public static MenuFileView Of(MainMenuState menu, FileScreenState file, byte[][] files, int iconStep = 0) =>
        new(menu.Cursor, file.Cursor, file.Count, PortCards, [files, []], iconStep);
}

/// <summary>
/// The File entry's frame, in the link order of its mode list: the cursor (801ce338 at index 7 + option), the cards
/// (801d01d0), the dimmed arc (801cec40) and the File options (801cf308), then the backdrop (801d1258).
/// <para>
/// 801d01d0 links 801cf37c (the chosen block's highlight, block-choice mode work+4d8h = 2 only), 801cf5e4 (the used blocks'
/// icons, card 1 then card 2), 801cfb48 (the block outlines), 801cf8d8 (each present card's orb and label) and 801cff64
/// (the choice window, [work+33ch]+52h). The highlight and the window belong to the block choice and are not drawn here.
/// </para>
/// </summary>
public static class MenuFileScreen
{
    /// <summary>The File entry's options row variant (801e8b4c(0) at the main cursor's row of 801ea1ec).</summary>
    public const int OptionsVariant = 0;
    public const int Blocks = 32, BlocksPerCard = 16;

    public static void Draw(MenuProgram program, MenuFileView view, MenuOrderTable table)
    {
        void Add(MenuPacket packet) => table.Add(MenuMainScreen.ElementEntry, packet);
        MenuMainScreen.Cursor(program, 7 + view.OptionCursor, Add);
        for (int card = 0; card < 2; card++) Icons(view, card, Add, program);
        BlockOutlines(program, view.Cards, Add);
        CardLabels(program, view.Cards, Add);
        MenuArcs.Dimmed(program, view.MainCursor, Add);
        MenuArcs.Options(program, OptionsVariant, view.MainCursor, view.OptionCursor, view.Options, Add);
        MenuMainScreen.Backdrop(table);
    }

    /// <summary>
    /// The icon's v for animation step <paramref name="step"/> (801e78c8's table at work[32ch] + file*5ch): frame 0 at
    /// 80h + card*10h, frame 1 at +20h, frame 2 at +40h; icon type 11h shows frame 0 at every step, 12h frames 0, 1, 0, 1,
    /// 0, 1 and 13h 0, 1, 2, 0, 1, 2.
    /// </summary>
    public static int IconV(int card, int type, int step)
    {
        int frames = type switch { 0x11 => 1, 0x12 => 2, 0x13 => 3, _ => throw new System.IO.InvalidDataException($"Card icon type {type:x2} is none of 11h..13h.") };
        return 0x80 + card * 0x10 + step % frames * 0x20;
    }

    /// <summary>
    /// 801cf5e4(first file, first block, end) for one card: each listed file's blocks (header +3) take the card's blocks in
    /// order, each drawn as the block object's POLY_FT4 (colour 80h, opaque, texture page 5) over the block's quad (the
    /// outline's corners through the same settled projection), texels (file*10h, v) to (+10h, v + 10h), CLUT
    /// GetClut(file*10h, 1c1h + card); linked by 801ce198 in block order.
    /// </summary>
    public static void Icons(MenuFileView view, int card, Action<MenuPacket> add, MenuProgram? program = null)
    {
        int block = card * BlocksPerCard;
        var files = view.Files[card];
        for (int i = 0; i < files.Length; i++)
        {
            int file = card * BlocksPerCard + i, u = file * 0x10 & 0xff, v = IconV(card, files[i][2], view.IconStep);
            for (int n = 0; n < files[i][3]; n++, block++)
            {
                var (x, y) = BlockOrigin(program ?? throw new ArgumentNullException(nameof(program)), block);
                add(MenuPacket.TexturedQuad([(x, y), (x + 16, y), (x, y + 16), (x + 16, y + 16)], [(u, v), (u + 16, v), (u, v + 16), (u + 16, v + 16)],
                    MenuPacket.Clut(file * 0x10, 0x1c1 + card), MenuPacket.Page(0, 0, 0x140, 0), 0x808080, semi: false, raw: false));
            }
        }
    }

    /// <summary>A block's place: 801e5924 builds block b's outline at (801e9894[b], 801e9914[b]), 16 x 16.</summary>
    public static (int X, int Y) BlockOrigin(MenuProgram program, int block) => (program.Half(0x801e9894 + (uint)block * 4), program.Half(0x801e9914 + (uint)block * 4));

    /// <summary>
    /// 801cfb48: for every block of a present card but its last (the card's 16th, b &amp; 15 = 15), its outline as two flat
    /// poly-lines (SetLineF3: top-left, top-right, bottom-right; then top-left, bottom-left, bottom-right) in green (0, ffh,
    /// 0), their corners 801e5924's model vertices (the block's place less (a0h, 70h)) through the frame's perspective
    /// (RotTransPers3 8004a67c; settled: no rotation, distance 200h = the projection's 200h, so each vertex is its place).
    /// </summary>
    public static void BlockOutlines(MenuProgram program, ReadOnlySpan<bool> cards, Action<MenuPacket> add)
    {
        for (int block = 0; block < Blocks; block++)
        {
            if (!cards[block / BlocksPerCard] || block % BlocksPerCard == BlocksPerCard - 1) continue;
            var (x, y) = BlockOrigin(program, block);
            add(MenuPacket.PolyLine([(x, y), (x + 16, y), (x + 16, y + 16)], 0x00ff00, semi: false));
            add(MenuPacket.PolyLine([(x, y), (x, y + 16), (x + 16, y + 16)], 0x00ff00, semi: false));
        }
    }

    /// <summary>801cf8d8: for each present card, its label glyph 162h + port at (1bh + 90h*port, 36h) then its orb glyph
    /// 115h at (1eh + 90h*port, 36h), linked label first.</summary>
    public static void CardLabels(MenuProgram program, ReadOnlySpan<bool> cards, Action<MenuPacket> add)
    {
        for (int port = 0; port < 2; port++)
        {
            if (!cards[port]) continue;
            program.Glyphs.Emit(add, 0x162 + port, 0x1b + 0x90 * port, 0x36);
            program.Glyphs.Emit(add, 0x115, 0x1e + 0x90 * port, 0x36);
        }
    }
}
