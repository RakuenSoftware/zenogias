// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Display;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Ui;

/// <summary>Backend-free main menu driving <see cref="MainMenuState"/> and retail <c>Xeno.Menu</c> screens via <see cref="PortableMenuFramePresenter"/>.</summary>
public sealed class PortableMainMenu : IDisposable
{
    private readonly PortableMenuFramePresenter _presenter;
    private Action? _closed;
    private MenuProgram? _program;
    private XenoFont? _font;
    private XenoDisc? _disc;
    private string[] _installedNames = [];
    private MenuVram? _menuVram;
    private int _menuTicks;
    private double _accumulator;

    public MainMenuState State { get; } = new();
    public MainMenuCatalog? Catalog { get; private set; }
    public bool IsOpen => State.IsOpen;
    public MenuOrderTable? DrawnFrame { get; private set; }

    public PortableMainMenu(IScreenOverlay overlay) =>
        _presenter = new PortableMenuFramePresenter(overlay, "main_menu", order: 60);

    public void Prepare(MainMenuCatalog catalog, XenoDisc disc)
    {
        Catalog = catalog;
        if (_program != null && _disc == disc) return;
        _program = MenuProgram.Load(disc);
        _font = XenoFont.Load(disc);
        _disc = disc;
        _installedNames = XenoNames.Load(disc);
    }

    public bool Present(XenoWorld world, int requestMode, Action closed)
    {
        if (Catalog == null || IsOpen || !State.Open(world, requestMode)) return false;
        _closed = closed;
        _menuTicks = 1;
        _accumulator = 0;
        LoadMenuVram();
        Draw();
        return true;
    }

    public void Abandon()
    {
        if (!IsOpen) return;
        State.Close();
        _closed = null;
        DrawnFrame = null;
        _presenter.Clear();
    }

    public void Close()
    {
        var closed = _closed;
        State.Close();
        _closed = null;
        DrawnFrame = null;
        _presenter.Clear();
        closed?.Invoke();
    }

    public void PhysicsProcess(double delta)
    {
        if (!IsOpen) return;
        _accumulator += delta * 60;
        bool step = false;
        while (_accumulator >= 1 - 1e-6) { _accumulator -= 1; _menuTicks++; step = true; }
        if (step && (_menuTicks % 6) == 0) Draw();
    }

    public bool HandleInputAction(string action)
    {
        if (!IsOpen) return false;
        MainMenuInput? input = action switch
        {
            "ui_right" => MainMenuInput.Right,
            "ui_down" => MainMenuInput.Down,
            "ui_left" => MainMenuInput.Left,
            "ui_up" => MainMenuInput.Up,
            "ui_accept" => MainMenuInput.Accept,
            "ui_cancel" => MainMenuInput.Cancel,
            _ => null,
        };
        if (input is not { } inp) return false;
        var res = State.Press(inp);
        if (res == MainMenuResult.Closed) { Close(); return true; }
        Draw();
        return true;
    }

    private void LoadMenuVram()
    {
        if (_program == null || _font == null || State.Campaign is not { } world) return;
        var vram = new MenuVram(_program, _font, _disc);
        for (int slot = 0; slot < MainMenuState.PartySlots; slot++)
        {
            int character = State.Party[slot];
            if (character < 0) continue;
            vram.Portrait(slot, character);
            vram.PartyStrips(slot, character, world.Roster.Get(character).Gear.Id, id => world.Names.Resolve(id, _installedNames[id]));
        }
        _menuVram = vram;
        _presenter.Invalidate();
        _presenter.Vram = vram.Vram;
    }

    private void Draw()
    {
        if (!IsOpen || _program == null || _font == null || _menuVram == null || State.Campaign is not { } world) return;
        var table = new MenuOrderTable();
        var view = MenuViews.Main(world, State.Party, State.Cursor, world.PlayTime);
        MenuMainScreen.Draw(_program, view, table);
        _presenter.Invalidate();
        _presenter.Present(table.Drawn());
        DrawnFrame = table;
    }

    public void Dispose() => _presenter.Dispose();
}
