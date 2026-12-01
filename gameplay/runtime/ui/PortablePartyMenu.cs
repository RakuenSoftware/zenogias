// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Display;
using Wol.Engine.Flow;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Ui;

/// <summary>Backend-free party organisation menu (menu mode 1) rendered via <see cref="PortableMenuFramePresenter"/>.</summary>
public sealed class PortablePartyMenu : IDisposable
{
    private readonly Func<XenoDisc> _getDisc;
    private readonly PortableMenuFramePresenter _presenter;
    private PartyOrganizationState? _state;
    private Action? _closed;
    private MenuProgram? _program;
    private MenuVram? _vram;
    private XenoDisc? _disc;

    public bool IsOpen => _state != null;
    public PartyOrganizationState? State => _state;
    public string Status { get; private set; } = "";
    public MenuOrderTable? DrawnFrame { get; private set; }

    public PortablePartyMenu(IScreenOverlay overlay, Func<XenoDisc> getDisc)
    {
        _getDisc = getDisc;
        _presenter = new PortableMenuFramePresenter(overlay, "party_menu", order: 60);
    }

    public bool OpenDisc(PartyOrganizationState state, PresentationReceipt receipt, Action closed) =>
        Present(state, () => { state.Finish(receipt); closed(); });

    public bool Present(PartyOrganizationState state, Action closed)
    {
        if (IsOpen || !state.IsOpen) return false;
        _state = state;
        _closed = closed;
        Status = "";
        Prepare();
        Draw();
        return true;
    }

    public void Close()
    {
        var closed = _closed;
        Hide();
        _state = null;
        _closed = null;
        closed?.Invoke();
    }

    private void Prepare()
    {
        var disc = _getDisc();
        if (_program == null || _disc != disc)
        {
            _program = MenuProgram.Load(disc, 4);
            _vram = new MenuVram(_program, XenoFont.Load(disc), disc);
            _disc = disc;
            _presenter.Vram = _vram.Vram;
        }
        var installed = XenoNames.Load(disc);
        var world = _state!.Campaign!;
        _vram!.PartyOrderNames(id => world.Names.Resolve(id, installed[id]));
    }

    private void Draw()
    {
        var state = _state!;
        var table = new MenuOrderTable();
        MenuPartyScreen.Draw(_program!, MenuPartyScreen.View(state.Campaign!, state, 0), table);
        _presenter.Invalidate();
        _presenter.Present(table.Drawn());
        DrawnFrame = table;
    }

    private void Hide()
    {
        DrawnFrame = null;
        _presenter.Clear();
    }

    public PartyOrganizationResult Press(string input)
    {
        if (_state is not { } state) return PartyOrganizationResult.None;
        var result = PartyOrganizationResult.None;
        switch (input)
        {
            case "up": state.Move(-1); break;
            case "down": state.Move(1); break;
            case "left": state.Select(PartySide.Party); break;
            case "right": state.Select(PartySide.Reserve); break;
            case "accept": result = state.Confirm(); break;
            case "cancel": result = state.Back(); break;
            default: throw new ArgumentException("Unknown party organisation input: " + input);
        }
        if (result == PartyOrganizationResult.Leave) { Close(); return result; }
        Status = result switch
        {
            PartyOrganizationResult.Picked => "Choose who to exchange with.",
            PartyOrganizationResult.Swapped => "Exchanged.",
            PartyOrganizationResult.Refused => "That exchange is not possible.",
            _ => state.Picked ? "Choose who to exchange with." : "Choose a member to exchange.",
        };
        Draw();
        return result;
    }

    public bool HandleInputAction(string action)
    {
        if (!IsOpen) return false;
        string? mapped = action switch
        {
            "ui_up" => "up",
            "ui_down" => "down",
            "ui_left" => "left",
            "ui_right" => "right",
            "ui_accept" => "accept",
            "ui_cancel" => "cancel",
            _ => null,
        };
        if (mapped == null) return false;
        Press(mapped);
        return true;
    }

    public void Dispose() => _presenter.Dispose();
}
