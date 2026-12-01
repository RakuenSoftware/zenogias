// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Display;
using Wol.Engine.Flow;
using Wol.Engine.Imaging;

namespace Xeno.Ui;

/// <summary>Backend-free name entry menu (menu mode 3) rendered via <see cref="IScreenOverlay"/>.</summary>
public sealed class PortableNameEntryMenu : IDisposable
{
    private const string Glyphs = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    private readonly IScreenOverlay _overlay;
    private NameEntryState? _state;
    private Action? _closed;
    private int _cursor;
    public bool IsOpen => _state != null;
    public NameEntryState? State => _state;
    public string Status { get; private set; } = "";

    public PortableNameEntryMenu(IScreenOverlay overlay) => _overlay = overlay;

    public bool OpenDisc(NameEntryState state, PresentationReceipt receipt, Action closed) =>
        Present(state, () => { state.Finish(receipt); closed(); });

    public bool Present(NameEntryState state, Action closed)
    {
        if (IsOpen || !state.IsOpen) return false;
        _state = state;
        _closed = closed;
        _cursor = Glyphs.Length; // default on End
        Refresh("");
        return true;
    }

    private void Refresh(string status)
    {
        Status = status;
        var state = _state;
        if (state == null) { _overlay.ClearLayer("name_entry"); return; }
        var layer = new OverlayLayer { VirtualWidth = 320, VirtualHeight = 224, Order = 65 };
        layer.Pin(OverlayPin.Center);
        layer.Rect(0, 0, 320, 224, new Rgba32(4, 6, 18, 250));
        layer.Rect(24, 24, 272, 176, new Rgba32(16, 26, 64, 240));
        _overlay.SetLayer("name_entry", layer);
    }

    public NameEntryResult Type(char glyph)
    {
        if (_state is not { } state) return NameEntryResult.None;
        var result = state.Type(glyph);
        Refresh(result == NameEntryResult.Full ? "The name is full." : result == NameEntryResult.Invalid ? "That glyph is not available." : "");
        return result;
    }

    public NameEntryResult Erase()
    {
        if (_state is not { } state) return NameEntryResult.None;
        var result = state.Erase();
        Refresh("");
        return result;
    }

    public NameEntryResult Reset()
    {
        if (_state is not { } state) return NameEntryResult.None;
        var result = state.Reset();
        Refresh("");
        return result;
    }

    public NameEntryResult End()
    {
        if (_state is not { } state) return NameEntryResult.None;
        var result = state.Enter();
        if (result != NameEntryResult.Entered) { Refresh("Enter a name first."); return result; }
        var closed = _closed;
        _state = null;
        _closed = null;
        _overlay.ClearLayer("name_entry");
        closed?.Invoke();
        return result;
    }

    public bool HandleInputAction(string action)
    {
        if (!IsOpen) return false;
        switch (action)
        {
            case "ui_cancel": Erase(); return true;
            case "ui_accept":
                if (_cursor >= Glyphs.Length) End();
                else Type(Glyphs[_cursor]);
                return true;
            case "ui_left": _cursor = (_cursor + Glyphs.Length) % (Glyphs.Length + 1); Refresh(""); return true;
            case "ui_right": _cursor = (_cursor + 1) % (Glyphs.Length + 1); Refresh(""); return true;
            default: return false;
        }
    }

    public void Dispose() => _overlay.ClearLayer("name_entry");
}
