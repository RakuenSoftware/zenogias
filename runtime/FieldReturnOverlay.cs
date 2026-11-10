using System;
using Godot;

namespace Xeno;

/// <summary>The field program's start after a battle (80078d44). 800a5884 reads the frame the battle last showed back
/// from the display as five 64-pixel strips (800a5774, stored at 2c0,100 with the mask bit set) and 800a663c makes
/// them five textured quads over the whole screen. In the usual return (800a5884(1,1), semi-transparent, rate 1) the
/// field fades in from black over 0x20 frames (80071e58) while those quads, added on top, lose 4 of their shade 80
/// per frame (800a5600) and grow by 0x20/0x1000 per frame about the screen centre (800c2684, 800a6408): the battle's
/// last frame dissolves into the field. With the battle event's OP49 return byte set (8005942c) the quads are opaque
/// (800a5884(0,0)), do not grow, and fade alone over the same 0x20 frames (80078fb0) before the field's own fade-in
/// starts. A field frame is 1/30 s.</summary>
public sealed partial class FieldReturnOverlay : CanvasLayer
{
    public const int Frames=0x20, SourceHz=30;
    public BattleReturnMode Mode { get; }
    public int Frame { get; private set; }
    public float Level=>Math.Max(0,0x80-4*Frame)/128f;
    public float Scale=>Mode==BattleReturnMode.Reveal?(0x1000+0x20*Frame)/4096f:1;
    public bool Finished=>Frame>=Frames;
    public event Action? Completed;
    private readonly TextureRect _screen=new() { ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.Scale,MouseFilter=Control.MouseFilterEnum.Ignore };
    private double _elapsed;

    public FieldReturnOverlay(BattleReturnMode mode, ImageTexture screen)
    {
        Mode=mode; Layer=129; ProcessMode=ProcessModeEnum.Always;
        _screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); _screen.Texture=screen;
        _screen.Material=new CanvasItemMaterial { BlendMode=mode==BattleReturnMode.Reveal?CanvasItemMaterial.BlendModeEnum.Add:CanvasItemMaterial.BlendModeEnum.Mix };
        AddChild(_screen); Apply();
    }
    private void Apply()
    {
        float level=Level; _screen.Modulate=new(level,level,level,1);
        var size=_screen.Size; _screen.PivotOffset=size/2; _screen.Scale=new(Scale,Scale);
    }
    public override void _Process(double delta)
    {
        if (Finished) return;
        // Real time, like the entry routine; a stalled frame counts as one source frame.
        const double frame=1.0/SourceHz, stall=.25;
        _elapsed+=delta>stall?frame:delta;
        while (_elapsed>=frame-1e-9 && !Finished) { _elapsed-=frame; Frame++; }
        Apply();
        if (Finished) { Completed?.Invoke(); QueueFree(); }
    }
}
