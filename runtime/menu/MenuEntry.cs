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
}
