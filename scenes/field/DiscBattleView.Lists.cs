using Xeno.Combat;

namespace Xeno;

/// <summary>
/// The battle's lists on the HUD frame (<see cref="BattleHudLists"/>), driven by the encounter's selection as the list
/// handlers run their routines frame by frame. The Item list (8008bed8): window 0 (20h, 58h, 118h, 78h) and window 1 (10h, 2ch,
/// 128h, 28h), one frame each (8008f8f4 yields after each); then 80077698 and 8008fe18 (the block, the labels, the scroll bar
/// 8008fc1c(20h, 5ch, cch, 60h, 14 steps) and the strips; it yields); then the list shown and, every frame, 8009080c when the
/// selection moved, 8009023c / 8009093c when the scroll moved (800d3288 = dh * scroll) and the cursor 80090b90 at (2ah + 82h
/// * (cursor &amp; 1), 63h + dh * (cursor / 2)). Leaving the list: 8008bc40, then 8008fa60 for windows 0 and 1.
/// </summary>
public partial class DiscBattleView
{
    /// <summary>Frames since the open list began (-1: none), the selection and scroll its routines last drew.</summary>
    private int _listStep = -1, _listCursor = -1, _listScroll = -1;
    private readonly int[] _listPlaces = new int[BattleHudLists.Places], _listCounts = new int[BattleHudLists.Places];

    private void PresentLists(BattleHudFrame frame, int mode)
    {
        var lists = frame.Lists; var state = Encounter.State; var selection = state.Selection;
        bool open = selection.Stage == BattleSelectionStage.List && selection.Kind == BattleSelectionKind.Items;
        if (!open)
        {
            if (_listStep >= 0) { lists.Hide(); lists.Close(0); lists.Close(1); _listStep = -1; }
            return;
        }
        switch (++_listStep)
        {
            case 0: lists.Window(0, 0x20, 0x58, 0x118, 0x78, mode); return;
            case 1: lists.Window(1, 0x10, 0x2c, 0x128, 0x28, mode); return;
            case 2:
                // 801e4cd0's list (the places' Items) and their counts.
                for (int place = 0; place < BattleHudLists.Places; place++)
                {
                    int item = state.Items.Order[place];
                    _listPlaces[place] = item; _listCounts[place] = item != 0 ? Encounter.World.Inventory.Quantity(item) : 0;
                }
                lists.Allocate(); lists.Labels(); lists.Bar(0x20, 0x5c, 0xcc, 0x60, 14); lists.Strips(_listPlaces, _listCounts);
                _hudPresenter.Invalidate();
                return;
            case 3: lists.Show(); _listCursor = _listScroll = -1; break;
        }
        if (selection.Cursor != _listCursor || selection.Scroll != _listScroll)
        {
            lists.Select(selection.Cursor, selection.Scroll, _listPlaces);
            _hudPresenter.Invalidate();
        }
        if (selection.Scroll != _listScroll) { lists.Dots(2 * selection.Scroll); lists.Scroll(0xd * selection.Scroll); }
        _listCursor = selection.Cursor; _listScroll = selection.Scroll;
        lists.Cursor(0x2a + 0x82 * (selection.Cursor & 1), 0x63 + 0xd * (selection.Cursor >> 1), selection.Pointer);
    }
}
