// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;
using Wol.Engine.Ui;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// The menu drawn as the retail menu program draws it (<see cref="MenuMainScreen"/> and the other <c>Xeno.Menu</c> screens over
/// <see cref="MenuVram"/>), shown through the engine's polygon canvas over the 320 x 224 frame. Screens with a retail drawing
/// use it; the rest still show their text panels.
/// </summary>
public partial class MainMenu
{
    private MenuProgram? _program;
    private XenoFont? _font;
    private XenoDisc? _drawingDisc;
    private string[] _installedNames = [];
    private MenuVram? _menuVram;
    private ScreenPolygonCanvas? _canvas;
    private readonly MenuFramePresenter _presenter = new();
    private uint _drawnTime = uint.MaxValue;
    /// <summary>The packets of the frame shown last (for validators: the canonical lines of each GPU command).</summary>
    public MenuOrderTable? DrawnFrame { get; private set; }

    /// <summary>Loads the menu program, its bundle and the dialogue font from the disc (once).</summary>
    public void PrepareDrawing(XenoDisc disc)
    {
        if (_program != null) return;
        _program = MenuProgram.Load(disc); _font = XenoFont.Load(disc); _drawingDisc = disc; _installedNames = XenoNames.Load(disc);
    }
    public bool DrawsRetail => _program != null;

    /// <summary>The menu program's start (801c65f4, 801c6e0c, 801e8da8 per listed member): the VRAM as it fills it.</summary>
    private void LoadMenuVram()
    {
        if (_program == null || State.Campaign is not { } world) return;
        var vram = new MenuVram(_program, _font!, _drawingDisc); var installed = _installedNames;
        for (int slot = 0; slot < MainMenuState.PartySlots; slot++)
        {
            int character = State.Party[slot]; if (character < 0) continue;
            vram.Portrait(slot, character); vram.PartyStrips(slot, character, world.Roster.Get(character).Gear.Id, id => world.Names.Resolve(id, installed[id]));
        }
        _menuVram = vram; _presenter.Invalidate(); _presenter.Vram = vram.Vram;
    }

    private ScreenPolygonCanvas Canvas()
    {
        if (_canvas != null && IsInstanceValid(_canvas) && _canvas.GetParent() == _root) return _canvas;
        _canvas = MenuFramePresenter.Canvas(); _root!.AddChild(_canvas);
        return _canvas;
    }

    private void Show(MenuOrderTable table)
    {
        DrawnFrame = table;
        var shown = Canvas().Show(_presenter.Polygons(table.Drawn()), MenuFramePresenter.Frame);
        if (shown != Error.Ok) throw new InvalidOperationException($"The menu frame was refused by the canvas: {shown}.");
    }

    /// <summary>The frame of the top level's opening on show (<see cref="MenuMainScreen.Opening"/>), -1 once the loop runs.</summary>
    private int _openingFrame = -1;
    /// <summary>The opening's frames are on show: the arc unfolds, the panels slide in, the windows open; presses are lost.</summary>
    public bool Opening => _openingFrame >= 0 && _program != null;

    /// <summary>The frame of an entry's opening on show (<see cref="MenuEntry"/>), -1 once its loop runs; the top level it
    /// opened over.</summary>
    private int _entryFrame = -1;
    private MainMenuView? _entryTop;
    /// <summary>An entry's opening frames are on show: presses are lost.</summary>
    public bool Entering => (_entryFrame >= 0 || _optionFrame >= 0) && _program != null;

    /// <summary>The opening frame of an option chosen on Status (0 while on show, -1 none) and Status as it was then.</summary>
    private int _optionFrame = -1;
    private MenuStatusView? _optionFrom;
    private void BeginOption(StatusScreenState screen)
    {
        if (_program == null || _drawingDisc == null || State.Campaign is not { } world) return;
        _optionFrom = MenuStatusScreen.View(_drawingDisc, screen, State.Cursor, State.Members, world.PlayTime); _optionFrame = 0;
    }

    /// <summary>The option's opening frame instead of its screen (true while it is on show).</summary>
    private bool OptionOpening(MenuOrderTable table, bool abilities)
    {
        if (_optionFrame != 0 || _optionFrom is not { } from || _program == null) return false;
        MenuStatusScreen.OptionOpening(_program, from, abilities, 1, table); return true;
    }
    /// <summary>The entry opening's frame on show (-1: none), the closing's.</summary>
    public int EntryFrame => _entryFrame;
    public int CloseFrame => _closeFrame;

    /// <summary>The frame of an entry's closing on show (Cancel in its loop: the zoom out, the panels sliding back), -1 when
    /// none; the closing of the screen last drawn; the arc as a close leaves it (undimmed in place until the cursor moves).</summary>
    private int _closeFrame = -1;
    private Func<MainMenuView, int, MenuOrderTable, Action<MenuOrderTable>, bool>? _lastClose;
    private bool _arcUndimmed;
    /// <summary>An entry's closing frames are on show: presses are lost (801d29a8's slide loop reads none).</summary>
    public bool Closing => _closeFrame >= 0 && _program != null;

    /// <summary>The entry on show closes to the top level: its closing plays from its first frame.</summary>
    private void BeginClose() { if (_lastClose != null && _program != null) { _closeFrame = 0; _sinceClose = 0; } }

    private void BeginEntry(MainMenuView? top) { if (top != null && _program != null) { _entryTop = top; _entryFrame = 0; _entryMatrix = _sinceClose < 0 ? null : MenuEntry.AfterClose(_sinceClose); } }

    /// <summary>The top level's frames drawn since the last close started (-1: none since the menu opened): the screen matrix
    /// (work+1d8h / +1e0h) is never reset between entries, so an entry opens from the matrix the close left (801d1d40 keeps
    /// stepping its zoom out), the launcher's far one before any close (<see cref="MenuEntry.AfterClose"/>).</summary>
    private int _sinceClose = -1;
    private MenuScreenMatrix? _entryMatrix;

    /// <summary>The entry's frame: its opening while it lasts (the loop's frame after), the opening done once it says so.</summary>
    private void DrawEntry(Func<MainMenuView, int, bool> opening, Action settled, MenuOrderTable table)
    {
        if (_entryFrame >= 0 && _entryTop is { } top) { if (opening(top, _entryFrame)) _entryFrame = -1; }
        else settled();
    }

    /// <summary>The top level (mode 0): 801d1b20's elements over the darkened frame; while opening, the opening's frame.</summary>
    private void DrawTop()
    {
        _entryFrame = -1;
        if (_program == null || State.Campaign is not { } world) return;
        if (_menuVram == null) LoadMenuVram();
        var table = new MenuOrderTable(); _drawnTime = world.PlayTime / 60;
        var view = MenuViews.Main(world, State.Party, State.Cursor, world.PlayTime);
        if (_openingFrame >= 0) { if (MenuMainScreen.Opening(_program, view, _openingFrame, table)) _openingFrame = -1; }
        else if (_closeFrame >= 0 && _lastClose != null)
        {
            if (_lastClose(view, _closeFrame, table, t => MenuMainScreen.Draw(_program, view, t, undimmed: true))) { _closeFrame = -1; _arcUndimmed = true; }
        }
        else MenuMainScreen.Draw(_program, view, table, _arcUndimmed);
        Show(table);
        if (_sinceClose >= 0 && _sinceClose < 0x100) _sinceClose++;
    }

    /// <summary>Status (801e2be4) on its member: the page's strips into the menu VRAM, then its elements.</summary>
    private void DrawStatus()
    {
        if (_program == null || _statusScreen is not { } screen || State.Campaign is not { } world) return;
        if (_menuVram == null) LoadMenuVram();
        var record = screen.Character; _menuVram!.StatusPage(record.WeaponId, record.Accessories); _presenter.Invalidate();
        var table = new MenuOrderTable(); _drawnTime = world.PlayTime / 60;
        var view = MenuStatusScreen.View(_drawingDisc!, screen, State.Cursor, State.Members, world.PlayTime);
        DrawEntry((top, frame) => MenuStatusScreen.Entering(_program, top, view, frame, table, _entryMatrix), () => MenuStatusScreen.Draw(_program, view, table), table);
        _lastClose = (top, frame, t, drawTop) => MenuStatusScreen.Closing(_program, top, view, frame, t, drawTop);
        Show(table);
    }

    /// <summary>Equip (801e0f78 -> 801e05d0) on its member: the page's strips, then its elements (no play-time window).</summary>
    private void DrawEquip()
    {
        if (_program == null || _equip is not { } equip || State.Campaign is null) return;
        if (_menuVram == null) LoadMenuVram();
        var view = MenuEquipScreen.View(_drawingDisc!, _program, equip, State.Cursor, State.Members, _equipListTicks);
        _menuVram!.EquipPage(equip.Named, equip.Page); _menuVram.EquipList(view, MenuText.For(_drawingDisc!)); _presenter.Invalidate();
        var table = new MenuOrderTable();
        if (!OptionOpening(table, false)) DrawEntry((top, frame) => MenuEquipScreen.Entering(_program, top, view, frame, table, _entryMatrix), () => MenuEquipScreen.Draw(_program, view, table), table);
        _lastClose = (top, frame, t, drawTop) => MenuEquipScreen.Closing(_program, top, view, frame, t, drawTop);
        Show(table);
    }

    /// <summary>Calls of the list cursor 801db0a8 while an Equip list is open (one per shown frame; 801e0de4 / 801e0e7c add
    /// one as the list closes).</summary>
    private int _equipListTicks;

    /// <summary>The Gear entry (801e23cc) on the member's Gear: the page's strips, then its elements.</summary>
    private void DrawGear()
    {
        if (_program == null || _gearScreen is not { } screen || State.Campaign is not { } world) return;
        if (_menuVram == null) LoadMenuVram();
        var gear = screen.Gear; _menuVram!.GearPage(screen.Mounted, gear.WeaponId, gear.SecondGunId, gear.Accessories); _presenter.Invalidate();
        var table = new MenuOrderTable(); _drawnTime = world.PlayTime / 60;
        var view = MenuGearScreen.View(_drawingDisc!, _program, screen, State, world.PlayTime);
        DrawEntry((top, frame) => MenuGearScreen.Entering(_program, top, view, frame, table, _entryMatrix), () => MenuGearScreen.Draw(_program, view, table), table);
        _lastClose = (top, frame, t, drawTop) => MenuGearScreen.Closing(_program, top, view, frame, t, drawTop);
        Show(table);
    }

    /// <summary>Calls of the list cursor 801db0a8 since the Items entry opened (one per shown frame).</summary>
    private int _itemListTicks;

    /// <summary>Items (801dbe54): the labels, rows and description into the menu VRAM, then its elements. The use window
    /// (801db920) has no retail drawing yet: while it is open the text panel shows instead.</summary>
    private void DrawItems()
    {
        if (_program == null || _items is not { } items || State.Campaign is not { } world) return;
        if (_menuVram == null) LoadMenuVram();
        bool targeting = items.Targeting;
        if (_itemsPanel != null && IsInstanceValid(_itemsPanel)) _itemsPanel.Visible = targeting;
        Canvas().Visible = !targeting;
        if (targeting) return;
        var view = MenuItemsScreen.View(_drawingDisc!, _program, items, State.Cursor, _itemListTicks, world.PlayTime);
        var text = MenuText.For(_drawingDisc!);
        _menuVram!.ItemsPage(view, text.ItemName, text.ItemDescription, text.Quantity); _presenter.Invalidate();
        var table = new MenuOrderTable(); _drawnTime = world.PlayTime / 60;
        DrawEntry((top, frame) => MenuItemsScreen.Entering(_program, top, view, frame, table, _entryMatrix), () => MenuItemsScreen.Draw(_program, view, table), table);
        _lastClose = (top, frame, t, drawTop) => MenuItemsScreen.Closing(_program, top, view, frame, t, drawTop);
        Show(table);
    }

    /// <summary>Calls of the list cursor 801db0a8 since the Abilities entry opened.</summary>
    private int _abilityListTicks;

    /// <summary>The Abilities entry (801ddf24, mode 0): its labels, rows and description into the menu VRAM, then its elements.</summary>
    private void DrawAbilities()
    {
        if (_program == null || _abilities is not { } screen || State.Campaign is null) return;
        if (_menuVram == null) LoadMenuVram();
        bool targeting = screen.Targeting;
        if (_abilitiesPanel != null && IsInstanceValid(_abilitiesPanel)) _abilitiesPanel.Visible = targeting;
        Canvas().Visible = !targeting;
        if (targeting) return;
        var view = MenuAbilitiesScreen.View(_drawingDisc!, _program, screen, State.Cursor, State.Members, _abilityListTicks);
        var text = MenuText.For(_drawingDisc!);
        _menuVram!.AbilitiesPage(view, text.EtherName, text.EtherDescription, text.Quantity); _presenter.Invalidate();
        var table = new MenuOrderTable();
        if (!OptionOpening(table, true)) DrawEntry((top, frame) => MenuAbilitiesScreen.Entering(_program, top, view, frame, table, _entryMatrix), () => MenuAbilitiesScreen.Draw(_program, view, table, fromStatus: State.Cursor == (int)MainMenuEntry.Status), table);
        _lastClose = (top, frame, t, drawTop) => MenuAbilitiesScreen.Closing(_program, top, view, frame, t, drawTop);
        Show(table);
    }

    /// <summary>The File entry's option choice (801d9f98): the port's card (its slots' memory-card files in slot order) with
    /// their icons in the menu VRAM, then the File elements. The slot choice after an option shows the native slot list.</summary>
    private void DrawFile()
    {
        if (_program == null || _file is not { } file || (FileOperation != null && _save == null) || SaveSlots == null || State.Campaign is null) return;
        if (_menuVram == null) LoadMenuVram();
        byte[][] files = _saveFiles;
        if (_save == null)
        {
            var listed = new System.Collections.Generic.List<byte[]>();
            for (int slot = 0; slot < SaveSlots.Count; slot++) if (SaveSlots.CardFile(slot) is { } card) listed.Add(card);
            files = [.. listed];
        }
        var view = MenuFileView.Of(State, file, files, _menuTicks, _save);
        _menuVram!.CardIcons(view);
        // The opening's card check (801d9c84: 801d2f4c(20h)) or the save's message.
        if (_save?.Message is >= 0 and var message) _menuVram.MessageLines(message);
        else if (_entryFrame >= 0) _menuVram.MessageLines(MenuFileScreen.ScanMessage);
        _presenter.Invalidate();
        var table = new MenuOrderTable();
        DrawEntry((top, frame) => MenuFileScreen.Entering(_program, top, view, frame, table, _font!, _entryMatrix), () => MenuFileScreen.Draw(_program, view, table, _font), table);
        // Cancel on File's options closes it as retail does (MenuFileScreen.Closing); a save's end leaves it without.
        _lastClose = _save == null ? (top, frame, t, drawTop) => MenuFileScreen.Closing(_program, top, view, frame, t, _font!, drawTop) : null;
        Show(table);
    }

    /// <summary>Calls of 801d01d0 since the menu opened: one a frame (the highlight's level and the icons' step).</summary>
    private int _menuTicks = 1;

    /// <summary>801d2968 redraws the play-time digits every frame; the frame changes when a second passes.</summary>
    private void RedrawTime()
    {
        if (_program == null || _canvas == null || !IsInstanceValid(_canvas) || State.Campaign is not { } world) return;
        _menuTicks++;
        if (_openingFrame >= 0) { _openingFrame++; DrawTop(); return; }
        if (_closeFrame >= 0) { _closeFrame++; DrawTop(); return; }
        if (_optionFrame >= 0)
        {
            _optionFrame = -1; _optionFrom = null;
            if (_equip != null) DrawEquip(); else if (_abilities != null) DrawAbilities();
            return;
        }
        if (_entryFrame >= 0)
        {
            _entryFrame++;
            if (_gearScreen != null) DrawGear(); else if (_equip != null) DrawEquip(); else if (_items != null) DrawItems();
            else if (_abilities != null) DrawAbilities(); else if (_statusScreen != null) DrawStatus(); else if (_file != null) DrawFile(); else _entryFrame = -1;
            return;
        }
        if (_save != null) { FileFrame(); return; }
        // The Items list cursor steps its glyph every sixth call (801db0a8): redraw when the step changes.
        if (_items != null && _file == null && !_items.Targeting && ++_itemListTicks % 6 == 0) { DrawItems(); return; }
        if (_abilities != null && DrawsAbilities && !_abilities.Targeting) { if (++_abilityListTicks % 6 == 0) DrawAbilities(); return; }
        if (_equip is { ListOpen: true } && _gearEquip == null) { if (++_equipListTicks % 6 == 0) DrawEquip(); return; }
        if (world.PlayTime / 60 == _drawnTime) return;
        if (_items != null) { if (_file == null && !_items.Targeting) DrawItems(); return; }
        if (_file == null && _gearEquip == null && _gearAbilities == null && _equip == null && _abilities == null && _skills == null)
        {
            if (_gearScreen != null) DrawGear(); else if (_statusScreen == null) DrawTop(); else DrawStatus();
        }
    }
}
