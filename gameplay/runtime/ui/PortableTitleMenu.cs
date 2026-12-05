// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Display;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Ui;

/// <summary>Backend-free title/load menu rendered via <see cref="PortableMenuFramePresenter"/>.</summary>
public sealed class PortableTitleMenu : IDisposable
{
    private readonly PortableMenuFramePresenter _presenter;
    private MenuProgram? _program;
    private XenoFont? _font;
    private MenuVram? _vram;
    public static readonly int[] Entries = { MenuTitleScreen.NewGame, MenuTitleScreen.Continue, MenuTitleScreen.Sound, MenuTitleScreen.Settings };
    private int _selection;
    private bool _visible;

    public bool Visible => _visible;
    public int Selection => _selection;
    public bool DrawsRetail => _program != null;
    public event Action? NewGameRequested;
    public event Action? ContinueRequested;
    public event Action? SettingsRequested;

    public PortableTitleMenu(IScreenOverlay overlay) =>
        _presenter = new PortableMenuFramePresenter(overlay, "title_menu", order: 55);

    public void Prepare(XenoDisc disc)
    {
        if (_program != null) return;
        _program = MenuProgram.Load(disc);
        _font = XenoFont.Load(disc);
        _vram = new MenuVram(_program, _font, disc);
        _presenter.Vram = _vram.Vram;
    }

    public void Show(int initialSelection = 0)
    {
        _visible = true;
        _selection = Math.Clamp(initialSelection, 0, Entries.Length - 1);
        Draw();
    }

    public void Hide()
    {
        _visible = false;
        _presenter.Clear();
    }

    public bool HandleInputAction(string action)
    {
        if (!_visible) return false;
        switch (action)
        {
            case "ui_up": _selection = (_selection + Entries.Length - 1) % Entries.Length; Draw(); return true;
            case "ui_down": _selection = (_selection + 1) % Entries.Length; Draw(); return true;
            case "ui_accept":
                if (_selection == 0) NewGameRequested?.Invoke();
                else if (_selection == 1) ContinueRequested?.Invoke();
                else if (_selection == 3) SettingsRequested?.Invoke();
                return true;
            default: return false;
        }
    }

    private void Draw()
    {
        if (!_visible || _program == null || _font == null) return;
        var table = new MenuOrderTable();
        MenuTitleScreen.Draw(_program, Entries[_selection], table, _vram);
        _presenter.Invalidate();
        _presenter.Present(table.Drawn());
    }

    public void Dispose() => _presenter.Dispose();
}
