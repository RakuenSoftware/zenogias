using System;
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

    private BattleSelectionKind _listKind;
    /// <summary>800d3288 of the technique list: its scroll in pixels (16 a row), moved 1 a frame tick toward the scroll
    /// (8008a274; two ticks a frame) while 800d39d4 is set.</summary>
    private int _listPosition;
    private Xeno.Disc.BattleBank? _bank;

    private void PresentLists(BattleHudFrame frame, int mode)
    {
        var lists = frame.Lists; var state = Encounter.State; var selection = state.Selection;
        bool open = selection.Stage == BattleSelectionStage.List;
        if (_listStep >= 0 && (!open || selection.Kind != _listKind))
        {
            // 8008bc40 / 8008b108 / 8008cccc, then 8008fa60 for each window the list built.
            int windows = _listKind switch { BattleSelectionKind.Techniques => 4, BattleSelectionKind.SpecialOptions => 3, _ => 2 };
            lists.Hide(windows); for (int window = 0; window < windows; window++) lists.Close(window);
            _listStep = -1;
        }
        if (!open) return;
        _listKind = selection.Kind; _listStep++;
        switch (selection.Kind)
        {
            case BattleSelectionKind.Items: PresentItems(lists, mode); break;
            case BattleSelectionKind.Techniques: PresentTechniques(lists, mode); break;
            default: PresentOptions(lists, mode); break;
        }
    }

    private void PresentItems(BattleHudLists lists, int mode)
    {
        var state = Encounter.State; var selection = state.Selection;
        switch (_listStep)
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

    /// <summary>8008b478: windows 0 (1ch, a0h, ach, 38h), 1 (20h, 2ch, 118h, 70h), 2 (d0h, a4h, 50h, 18h), 3 (e6h, c0h, 4ch, 18h)
    /// a frame each; 80091064 (the block, labels, scroll bar 8008fc1c(20h, 30h, 98h, 38h, 12), the strips; it yields); then
    /// the list shown and each frame 80091d38 when the selection moved, 80091604 / 80091ec4 while 800d3288 moves, the cursor
    /// at (2ah + 84h * (cursor &amp; 1), 38h + 10h * (cursor / 2)).</summary>
    private void PresentTechniques(BattleHudLists lists, int mode)
    {
        var state = Encounter.State; var selection = state.Selection;
        switch (_listStep)
        {
            case 0: lists.Window(0, 0x1c, 0xa0, 0xac, 0x38, mode); return;
            case 1: lists.Window(1, 0x20, 0x2c, 0x118, 0x70, mode); return;
            case 2: lists.Window(2, 0xd0, 0xa4, 0x50, 0x18, mode); return;
            case 3: lists.Window(3, 0xe6, 0xc0, 0x4c, 0x18, mode); return;
            case 4:
            {
                var actor = state[state.Cycle.Slot]; var character = actor.Character; bool mounted = actor.Mounted;
                _bank ??= new Xeno.Disc.BattleBank(_disc!);
                lists.Allocate(); lists.Labels(); lists.Bar(0x20, 0x30, 0x98, 0x38, 12);
                lists.Techniques(new BattleHudTechniques(character.Id, mounted, mounted ? character.Abilities3 : character.Abilities1,
                    mounted ? _bank.GearAttacks(character.Gear.Id) : _bank.CharacterAttacks(character.Id), character.CommandLoadout, character.Gear.Id,
                    (int)character.Ep, (int)character.MaxEp, character.Ether, _disc!.DirectoryFile(35, mounted ? 0 : -1)));
                _hudPresenter.Invalidate();
                return;
            }
            case 5: lists.ShowTechniques(); _listCursor = _listScroll = -1; _listPosition = 0; break;
        }
        // The scroll moves 2 pixels a frame; the selection follows once it arrives (8008b7dc..8008b884).
        int goal = 0x10 * selection.Scroll; bool moved = _listCursor < 0;
        if (_listPosition != goal) { _listPosition += Math.Sign(goal - _listPosition) * Math.Min(2, Math.Abs(goal - _listPosition)); moved = true; }
        if (_listPosition == goal && (selection.Cursor != _listCursor || selection.Scroll != _listScroll))
        {
            lists.SelectTechnique(selection.Cursor, selection.Scroll);
            _listCursor = selection.Cursor; _listScroll = selection.Scroll; _hudPresenter.Invalidate();
        }
        if (moved) { lists.TechniqueDots(_listPosition); lists.TechniqueRows(_listPosition); }
        int cursor = _listCursor < 0 ? 0 : _listCursor;
        lists.Cursor(0x2a + 0x84 * (cursor & 1), 0x38 + 0x10 * (cursor >> 1), selection.Pointer);
    }

    /// <summary>8008cfb8: windows 0 (74h, a0h, ach, 38h), 1 (84h, 4ch, 9ch, 50h), 2 (1ch, a0h, 50h, 18h) a frame each; then
    /// 800930ac and, each frame, 800939cc when the cursor moved and the cursor at (8ch, 58h + 10h * cursor).</summary>
    private void PresentOptions(BattleHudLists lists, int mode)
    {
        var state = Encounter.State; var selection = state.Selection;
        switch (_listStep)
        {
            case 0: lists.Window(0, 0x74, 0xa0, 0xac, 0x38, mode); return;
            case 1: lists.Window(1, 0x84, 0x4c, 0x9c, 0x50, mode); return;
            case 2: lists.Window(2, 0x1c, 0xa0, 0x50, 0x18, mode); return;
            case 3:
            {
                var actor = state[state.Cycle.Slot]; var character = actor.Character;
                _bank ??= new Xeno.Disc.BattleBank(_disc!);
                lists.Allocate(); lists.Labels();
                lists.Options(new BattleHudOptions(character.GearCommandFlags, character.CommandsEnabled, character.Gear.Id, _bank.GearAttacks(character.Gear.Id), _disc!.DirectoryFile(35, 1)));
                _listCursor = -1; _hudPresenter.Invalidate();
                break;
            }
        }
        if (selection.Cursor != _listCursor) { lists.SelectOption(selection.Cursor); _listCursor = selection.Cursor; _hudPresenter.Invalidate(); }
        lists.Cursor(0x8c, 0x58 + 0x10 * selection.Cursor, selection.Pointer);
    }
}
