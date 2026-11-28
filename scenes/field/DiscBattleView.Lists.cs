// SPDX-License-Identifier: AGPL-3.0-only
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

    /// <summary>The list is hidden for its target choice (8008bc40(1) / 8008b108 / 8008cccc, work2 + c6h set, 80085084).</summary>
    private bool _listTargeting;

    private void PresentLists(BattleHudFrame frame, int mode)
    {
        var lists = frame.Lists; var state = Encounter.State; var selection = state.Selection;
        bool open = selection.Stage == BattleSelectionStage.List;
        bool targeting = selection.Stage == BattleSelectionStage.Targeting && _listStep >= 0 && selection.Kind == _listKind;
        int windows = _listKind switch { BattleSelectionKind.Techniques => 4, BattleSelectionKind.SpecialOptions => 3, _ => 2 };
        if (targeting)
        {
            // 8008bd50 / 8008b3c4 / 8008cf08: the list's pools, windows and kind hidden (its block and VRAM kept), the arrows on;
            // 80085084 shows each direction in which another candidate lies (80085278).
            if (!_listTargeting) { lists.Hide(windows); frame.Arrows.Enable(true); _listTargeting = true; }
            Arrows(frame, state.AbilityTargets.Order, selection.Target, state.AbilityTargets.Mask);
            PresentAttackPage(frame, mode);
            return;
        }
        if (_listTargeting && open && selection.Kind == _listKind)
        {
            // The choice cancelled: work2 + c6h cleared and 8008bc98 / 8008b168 / 8008cd28: the list back as it was left.
            _listTargeting = false; frame.Arrows.Enable(false);
            lists.Reshow(windows, _listKind switch { BattleSelectionKind.Techniques => 1, BattleSelectionKind.SpecialOptions => 4, BattleSelectionKind.Combo=>3, _ => 2 });
        }
        if (_listStep >= 0 && (!open || selection.Kind != _listKind))
        {
            // The list's end (8008c300..: 8008bc40 / 8008b108 / 8008cccc, 80077980 the arrows off, then 8008fa60 for each window
            // the list built).
            if (!_listTargeting) lists.Hide(windows);
            for (int window = 0; window < windows; window++) lists.Close(window);
            frame.Arrows.Enable(false); _listStep = -1; _listTargeting = false;
        }
        if (!open) { PresentAttackPage(frame, mode); return; }
        _listKind = selection.Kind; _listStep++;
        switch (selection.Kind)
        {
            case BattleSelectionKind.Items: PresentItems(lists, mode, frame); break;
            case BattleSelectionKind.Techniques: PresentTechniques(lists, mode, frame); break;
            case BattleSelectionKind.Combo: PresentCombo(lists,mode,frame);break;
            default: PresentOptions(lists, mode, frame); break;
        }
    }

    private long _comboRevision=-1;
    /// <summary>8008c988: two native windows, then92784's learned list and92b74's local-budget updates.</summary>
    private void PresentCombo(BattleHudLists lists,int mode,BattleHudFrame frame)
    {
        var state=Encounter.State;var selection=state.Selection;
        switch(_listStep)
        {
            case 0:lists.Window(0,0x16,0x5c,0x122,0x4c,mode);return;
            case 1:lists.Window(1,0x10,0x2c,0xe8,0x2c,mode);return;
            case 2:
                frame.Arrows.Build(frame.Buffer);lists.Allocate();lists.Labels();lists.Combo(state[state.Cycle.Slot].Character.Id,state.ComboSelection);
                _comboRevision=selection.Revision;_hudPresenter.Invalidate();break;
        }
        if(_comboRevision!=selection.Revision){lists.ComboBudget(state.ComboSelection);_comboRevision=selection.Revision;}
        lists.Cursor(0x1e+0x8c*(selection.Cursor&1),0x64+0x10*(selection.Cursor>>1),selection.Pointer);
    }

    /// <summary>The arrows' flags (+e6h + direction): 80084854(target, direction) reaches another candidate of the mask.</summary>
    private void Arrows(BattleHudFrame frame, int[] order, int target, int mask)
    {
        var state = Encounter.State;
        for (int direction = 0; direction < 4; direction++)
        {
            int next = (uint)target < BattleState.SlotCount ? XenogearsCombatRules.Navigate(state, order, target, direction) : target;
            frame.Arrows.Show(direction, next >= 0 && next != target && (mask & 1 << next) != 0);
        }
    }

    /// <summary>The attack page before its first input (80081b58 -> 8008189c while [800c3eac] + 2e9h is clear): each frame the
    /// arrows toward the other targets (80077698 built them as the page opened, 800811d0 / 80082a6c) and, for character 4
    /// unless 800d2c34 is 4, the ammunition (80093b08 once while no list is linked; its window yields a frame before kind 5).
    /// The first input (800819a4) turns the arrows off (80077980) and hides the ammunition (8009413c(slot, 0)); leaving the
    /// page by cancel (80081c54 / 80083a9c) does both, closing the ammunition's window (8009413c(slot, 1)).</summary>
    private int _attackStep = -1;
    private void PresentAttackPage(BattleHudFrame frame, int mode)
    {
        var state = Encounter.State; var controls = state.Controls; var lists = frame.Lists;
        bool page = Encounter.PlayerCanAct && controls.AttackPage && state.Selection.Stage == BattleSelectionStage.Idle && (uint)state.Cycle.Slot < 3;
        bool input = page && (state.FormationCommitted || state.GearStep != 0 || state.InputCount != 0);
        if (!page || input)
        {
            if (_attackStep >= 0)
            {
                frame.Arrows.Enable(false);
                if (lists.Kind == 5 || lists.AmmunitionShown) lists.HideAmmunition(!page);
                _attackStep = -1;
            }
            return;
        }
        var actor = state[state.Cycle.Slot];
        if (_attackStep < 0) { frame.Arrows.Build(frame.Buffer); _attackStep = 0; }
        Arrows(frame, state.Navigation.Order, state.SelectedTarget, -1);
        if (actor.Character.Id != 4 || state.GearTurnLevel == 4) return;
        if (_attackStep == 1) { lists.ShowAmmunition(); _attackStep = 2; }
        else if (_attackStep == 0 && lists.Kind == 0)
        {
            var c = actor.Character; int bank = actor.Mounted ? 0x22b6 : 0x2286;
            int first = (actor.Mounted ? c.Gear.PrimaryWeaponId : c.Ammunition[0]) & 0xff, third = (actor.Mounted ? c.Gear.TertiaryWeaponId : c.Ammunition[3]) & 0xff;
            lists.Allocate(); lists.Labels();
            lists.Ammunition(first, Encounter.World.AmmunitionByte(bank + first), third, Encounter.World.AmmunitionByte(bank + third), mode);
            _attackStep = 1; _hudPresenter.Invalidate();
        }
    }

    private void PresentItems(BattleHudLists lists, int mode, BattleHudFrame frame)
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
                // 8008bfac: the arrows (80077698), then 8008fe18.
                frame.Arrows.Build(frame.Buffer);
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
    private void PresentTechniques(BattleHudLists lists, int mode, BattleHudFrame frame)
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
                frame.Arrows.Build(frame.Buffer);   // 8008b580
                lists.Allocate(); lists.Labels(); lists.Bar(0x20, 0x30, 0x98, 0x38, 12);
                lists.Techniques(new BattleHudTechniques(character.Id, mounted, mounted ? character.Abilities3 : character.Abilities1,
                    mounted ? _bank.GearAttacks(character.Gear.Id) : _bank.CharacterAttacks(character.Id), character.CommandLoadout, character.Gear.Id,
                    (int)character.Ep, (int)character.CombatMaxEp, character.CombatEther, _disc!.DirectoryFile(35, mounted ? 0 : -1)));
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
    private void PresentOptions(BattleHudLists lists, int mode, BattleHudFrame frame)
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
                frame.Arrows.Build(frame.Buffer);   // 8008d1c4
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
