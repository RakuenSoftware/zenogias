// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;

namespace Xeno;

/// <summary>Draws a battle entry routine over the scene change: the routine's clear colour, then its triangles of the
/// captured screen, far first, as affine screen triangles like the console's. Retail steps the routine while the disc
/// loads the battle and waits for both (800b7bd0); here the load blocks the frame, so the captured screen is held
/// until the battle scene is ready and the routine then runs its own frame count at the source rate.</summary>
public sealed partial class BattleEntryOverlay : CanvasLayer
{
    private sealed partial class Surface : Node2D
    {
        public BattleEntryOverlay Owner=null!;
        public override void _Draw()=>Owner.Draw(this);
    }
    public BattleEntryTransition Transition { get; }
    /// <summary>Set once the battle scene is ready; the routine starts on the next frame.</summary>
    public bool Loaded;
    public event Action? Completed;
    private readonly ImageTexture _screen;
    private readonly ColorRect _clear=new() { MouseFilter=Control.MouseFilterEnum.Ignore };
    private readonly TextureRect _still=new() { ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.Scale,MouseFilter=Control.MouseFilterEnum.Ignore };
    private readonly Surface _surface=new();
    private readonly int[] _order;
    private readonly long[] _keys;
    private double _elapsed;
    private bool _completed;

    public BattleEntryOverlay(BattleEntryTransition transition, ImageTexture screen)
    {
        Transition=transition; _screen=screen; _order=new int[transition.TriangleCount]; _keys=new long[transition.TriangleCount];
        // Above the scene manager's cover (128), which is opaque while the battle scene loads.
        Layer=129; ProcessMode=ProcessModeEnum.Always;
        _clear.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); _still.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); _still.Texture=screen;
        string blend=transition.Blend==BattleEntryBlend.Add?"blend_add":"blend_mix";
        // A shade of 80 leaves the texel unchanged, ff doubles it, and the result saturates like the console's.
        _surface.Material=new ShaderMaterial { Shader=new Shader { Code="shader_type canvas_item;\nrender_mode unshaded,"+blend+";\nvarying vec4 shade;\nvoid vertex(){shade=COLOR;}\nvoid fragment(){COLOR=vec4(min(texture(TEXTURE,UV).rgb*shade.rgb*(255.0/128.0),vec3(1.0)),shade.a);}\n" } };
        _surface.Owner=this; _surface.Visible=false; _clear.Visible=false;
        AddChild(_clear); AddChild(_surface); AddChild(_still);
    }
    public override void _Process(double delta)
    {
        if (_completed || !Loaded) return;
        // The routine runs in real time; a stalled frame counts as one source frame instead of skipping ahead.
        const double frame=1.0/BattleEntryTransition.SourceHz, stall=.25;
        _elapsed+=delta>stall?frame:delta; bool stepped=false;
        while (_elapsed>=frame-1e-9 && !Transition.Finished) { _elapsed-=frame; Transition.Advance(); stepped=true; }
        if (stepped)
        {
            _still.Visible=false; _clear.Visible=true; _surface.Visible=true;
            float level=Transition.Clear/255f; _clear.Color=new(level,level,level);
            _surface.QueueRedraw();
        }
        if (Transition.Finished) { _completed=true; Completed?.Invoke(); QueueFree(); }
    }
    private void Draw(Surface surface)
    {
        var transition=Transition; int count=0;
        for (int index=0;index<transition.TriangleCount;index++)
            if (transition.Drawn[index]) { _order[count]=index; _keys[count]=-((long)transition.Depth[index]<<16)+index; count++; }
        if (count==0) return;
        // The ordering table draws far primitives first; equal depths keep the routine's own order.
        if (transition.Blend!=BattleEntryBlend.Add) Array.Sort(_keys,_order,0,count);
        var size=GetViewport().GetVisibleRect().Size; var scale=new Vector2(size.X/BattleEntryTransition.Width,size.Y/BattleEntryTransition.Height);
        var points=new Vector2[count*3]; var colors=new Color[count*3]; var uvs=new Vector2[count*3]; var indices=new int[count*3];
        float alpha=transition.Blend==BattleEntryBlend.Average?.5f:1;
        for (int slot=0;slot<count;slot++)
            for (int corner=0;corner<3;corner++)
            {
                int source=_order[slot]*3+corner, target=slot*3+corner; float shade=transition.Shade[source]/255f;
                points[target]=new Vector2(transition.X[source],transition.Y[source])*scale; colors[target]=new(shade,shade,shade,alpha);
                uvs[target]=new(transition.U[source]/BattleEntryTransition.Width,transition.V[source]/BattleEntryTransition.Height); indices[target]=target;
            }
        RenderingServer.CanvasItemAddTriangleArray(surface.GetCanvasItem(),indices,points,colors,uvs,texture:_screen.GetRid());
    }
}
