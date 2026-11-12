using System;

namespace Xeno.Menu;

/// <summary>
/// What every main-menu entry does as it opens over the top level (Status 801e2be4, Equip, Items, Abilities, Gear): the
/// screen's pieces are built over a few frames while the top level stays, the screen matrix zooms in (801d1e80, then
/// <see cref="MenuScreenMatrix"/> once a frame), the party panels slide out (801d29a8(0, 0)), the gold window closes
/// (801d2cb4) and the entry's options unfold beside the dimmed arc (801e86c8).
/// </summary>
public static class MenuEntry
{
    /// <summary>
    /// 801d29a8(0, 0): the panels' paths reversed (801c81e0 from the settled origin back to the slide-in's start), speed 8;
    /// the loop builds the panels at their places (801d5a50), shows a frame (801c7bf4 at 801d2b48), steps every listed slot
    /// (801c8324) and stops once one has passed its end. Returns the frames it shows.
    /// </summary>
    public static int SlideOutFrames(MainMenuView view)
    {
        for (int calls = 1; calls < 1000; calls++)
            for (int slot = 0; slot < 3; slot++)
                if (view.Party[slot] != null && MenuMainScreen.Slide(Out(slot), 8, calls).Done) return calls;
        throw new InvalidOperationException("The party panels never finish sliding out.");
    }

    /// <summary>Slot <paramref name="slot"/>'s slide-out path (the slide-in's, reversed).</summary>
    public static (int X0, int Y0, int X1, int Y1) Out(int slot) { var (x0, y0, x1, y1) = MenuMainScreen.SlideOf(slot); return (x1, y1, x0, y0); }

    /// <summary>The listed panels <paramref name="calls"/> steps into their slide-out (801d5a50 at each slot's place).</summary>
    public static void Panels(MenuProgram program, MainMenuView view, int calls, Action<MenuPacket> add)
    {
        for (int slot = 0; slot < 3; slot++)
            if (view.Party[slot] is { } member) MenuMainScreen.PartySlotAt(program, slot, member, MenuMainScreen.Slide(Out(slot), 8, calls).Place, add);
    }

    /// <summary>The screen matrix <paramref name="frame"/> frames into an entry whose zoom starts (801d1e80) on frame
    /// <paramref name="zoomFrom"/>: one step a frame from the top level's far matrix.</summary>
    public static MenuScreenMatrix Matrix(int frame, int zoomFrom)
    {
        var matrix = new MenuScreenMatrix();
        for (int f = 0; f <= frame; f++) { if (f == zoomFrom) matrix.ZoomIn(); matrix.Step(); }
        return matrix;
    }

    /// <summary>
    /// The pieces of an entry built like Status's (801d2ec0's page): the strips (801d11f0) and the markers (801d14b0) from
    /// their first frames, the page (801ce660) a frame after the first, the stat block (801ceb5c) the next, the names / parts
    /// (801cebb4) with the zoom; each drawn through the screen matrix. <see cref="Settled"/> draws the loop's frame.
    /// </summary>
    public sealed record PagePieces(Action<Action<MenuPacket>> Strips, int StripsFrom, Action<Action<MenuPacket>> Page, Action<Action<MenuPacket>> Stats,
        Action<Action<MenuPacket>> Names, Action<Action<MenuPacket>> Markers, uint PlayTicks, int MainCursor, int Options, Action<MenuOrderTable> Settled);

    /// <summary>The frames a page entry builds before its zoom starts (801d1e80) and the panels slide out.</summary>
    public const int PageBuild = 3;

    /// <summary>
    /// An entry built like Status (Status 801e2be4, Gear 801e23cc), frame by frame from its first frame: the top level still
    /// shown with the arc dimmed, the pieces built (<see cref="PageBuild"/> frames), then 801d1e80 and 801d29a8(0, 0): the
    /// panels' slide-out while the screen matrix zooms in; a frame without panels or the gold window (801d2cb4); the options'
    /// unfold 801e86c8(0) (<see cref="MenuArcs.OptionsUnfold"/>); then the loop. Returns false while the opening lasts.
    /// </summary>
    public static bool PageOpening(MenuProgram program, MainMenuView main, PagePieces pieces, int frame, MenuOrderTable table)
    {
        int slide = SlideOutFrames(main), unfold = PageBuild + slide;
        if (frame > unfold + MenuArcs.OptionFrames(pieces.Options)) { pieces.Settled(table); return true; }
        void Add(MenuPacket packet) => table.Add(MenuMainScreen.ElementEntry, packet);
        var through = Matrix(frame, PageBuild).Through(Add);
        if (frame >= pieces.StripsFrom) pieces.Strips(through);
        Add(MenuPacket.DrawMode(5, false, false, 0));
        bool top = frame < unfold;
        if (top) Panels(program, main, Math.Max(0, frame - PageBuild), Add);
        if (frame >= 1) pieces.Page(through);
        if (frame >= 2) pieces.Stats(through);
        if (frame >= PageBuild) pieces.Names(through);
        if (top) MenuMainScreen.Money(program, main.Gold, Add);
        MenuMainScreen.PlayTime(program, pieces.PlayTicks, Add);
        pieces.Markers(through);
        MenuWindows.Link(program, table, top ? MenuMainScreen.Windows : [MenuMainScreen.Windows[1]]);
        MenuArcs.Dimmed(program, pieces.MainCursor, Add);
        MenuArcs.OptionsUnfold(program, 0x801ea1ec + (uint)(pieces.MainCursor * 32), frame - unfold, Add);
        MenuMainScreen.Backdrop(table);
        return false;
    }
}
