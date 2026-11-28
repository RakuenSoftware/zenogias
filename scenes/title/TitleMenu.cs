// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using Wol.Engine.Ui;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// The title's load screen as the menu program draws it (<see cref="MenuTitleScreen"/>, mode 2: the arc's orbs and labels, the
/// cursor, the darkened frame) with the port's Settings as the arc's fourth entry, shown through the engine's polygon canvas
/// over the 320 x 224 frame. The buttons (New Game, Continue, Sound, Settings) carry focus and pointing; the focused one is the
/// cursor's entry. Needs the copied discs (the menu program, its bundle and the font are read from disc 1).
/// </summary>
public partial class TitleMenu : Control
{
    /// <summary>Arc entry of each button (child order New Game, Continue, Sound, Settings).</summary>
    public static readonly int[] Entries = { MenuTitleScreen.NewGame, MenuTitleScreen.Continue, MenuTitleScreen.Sound, MenuTitleScreen.Settings };
    public int Selected = 1;
    private MenuProgram? _program;
    private MenuVram? _vram;
    private ScreenPolygonCanvas? _canvas;
    private readonly MenuFramePresenter _presenter = new();
    /// <summary>The packets of the frame shown last (for validators).</summary>
    public MenuOrderTable? DrawnFrame { get; private set; }
    public bool DrawsRetail => _program != null;

    public override void _Ready()
    {
        if (XenogearsAssets.CopiedDiscsInstalled)
        {
            var disc = GetNode<TitleLoop>("/root/TitleLoop").Disc;
            _program = MenuProgram.Load(disc); _vram = new MenuVram(_program, Xeno.Disc.XenoFont.Load(disc), disc); _presenter.Vram = _vram.Vram;
            _canvas = new ScreenPolygonCanvas(); _canvas.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); AddChild(_canvas, false, InternalMode.Front);
        }
        else GD.PushWarning("The title menu is drawn from the copied discs; none are installed.");
        Resized += LayoutButtons; VisibilityChanged += Redraw;
        for (int index = 0; index < GetChildCount(); index++) { int selection = index; var button = GetChild<Button>(index); button.FocusEntered += () => { Selected = selection; Redraw(); }; button.MouseEntered += button.GrabFocus; }
        LayoutButtons();
    }

    /// <summary>Each button over its entry's orb and label.</summary>
    private void LayoutButtons()
    {
        if (_program == null) return; var factor = Size / MenuFramePresenter.Frame;
        for (int index = 0; index < GetChildCount(); index++)
        {
            var (x, y, width, height) = MenuTitleScreen.EntryBounds(_program, _vram!, Entries[index]); var button = GetChild<Button>(index);
            button.Position = new Vector2(x, y) * factor; button.Size = new Vector2(width, height) * factor;
        }
        Redraw();
    }

    public void Redraw()
    {
        if (_program == null || _canvas == null || !IsVisibleInTree()) return;
        var table = new MenuOrderTable(); MenuTitleScreen.Draw(_program, Entries[Selected], table, _vram); DrawnFrame = table;
        var shown = _canvas.Show(_presenter.Polygons(table.Drawn()), MenuFramePresenter.Frame);
        if (shown != Error.Ok) throw new System.InvalidOperationException($"The title menu frame was refused by the canvas: {shown}.");
    }

    public override void _ExitTree() => _presenter.Dispose();
}
