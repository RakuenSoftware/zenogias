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
        _program = MenuProgram.Load(disc); _font = XenoFont.Load(disc); _drawingDisc = disc;
    }
    public bool DrawsRetail => _program != null;

    /// <summary>The menu program's start (801c65f4, 801c6e0c, 801e8da8 per listed member): the VRAM as it fills it.</summary>
    private void LoadMenuVram()
    {
        if (_program == null || State.Campaign is not { } world) return;
        var vram = new MenuVram(_program, _font!, _drawingDisc); var installed = Catalog!.Names;
        for (int slot = 0; slot < MainMenuState.PartySlots; slot++)
        {
            int character = State.Party[slot]; if (character < 0) continue;
            vram.Portrait(slot, character); vram.NameStrip(slot, character, id => world.Names.Resolve(id, installed[id]));
        }
        _menuVram = vram; _presenter.Invalidate(); _presenter.Vram = vram.Vram;
    }

    private ScreenPolygonCanvas Canvas()
    {
        if (_canvas != null && IsInstanceValid(_canvas) && _canvas.GetParent() == _root) return _canvas;
        _canvas = new ScreenPolygonCanvas(); _canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); _root!.AddChild(_canvas);
        return _canvas;
    }

    private void Show(MenuOrderTable table)
    {
        DrawnFrame = table;
        var shown = Canvas().Show(_presenter.Polygons(table.Drawn()), MenuFramePresenter.Frame);
        if (shown != Error.Ok) throw new InvalidOperationException($"The menu frame was refused by the canvas: {shown}.");
    }

    /// <summary>The top level (mode 0): 801d1b20's elements over the darkened frame.</summary>
    private void DrawTop()
    {
        if (_program == null || State.Campaign is not { } world) return;
        if (_menuVram == null) LoadMenuVram();
        var table = new MenuOrderTable(); _drawnTime = world.PlayTime / 60;
        MenuMainScreen.Draw(_program, MenuViews.Main(world, State.Party, State.Cursor, world.PlayTime), table);
        Show(table);
    }

    /// <summary>801d2968 redraws the play-time digits every frame; the frame changes when a second passes.</summary>
    private void RedrawTime()
    {
        if (_program == null || _canvas == null || !IsInstanceValid(_canvas) || State.Campaign is not { } world || world.PlayTime / 60 == _drawnTime) return;
        if (_file == null && _gearEquip == null && _gearAbilities == null && _gearScreen == null && _equip == null && _abilities == null && _skills == null && _items == null && _statusScreen == null) DrawTop();
    }
}
