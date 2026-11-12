using System;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.Ui;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno;

/// <summary>
/// Party organisation (menu mode 1) over the campaign roster: the original screen's cursor rules live in
/// <see cref="PartyOrganizationState"/>, the screen is drawn by the party order program's routines (kernel directory 16 file 4,
/// <see cref="MenuPartyScreen"/> over <see cref="MenuVram"/>) through the engine's polygon canvas over the 320 x 224 frame.
/// </summary>
public partial class PartyOrganizationMenu : CanvasLayer
{
    private PartyOrganizationState? _state;
    private Action? _closed;
    private Func<bool>? _restore;
    private MenuProgram? _program;
    private MenuVram? _vram;
    private XenoDisc? _disc;
    private CanvasLayer? _retailLayer;
    private ScreenPolygonCanvas? _retailCanvas;
    private readonly MenuFramePresenter _presenter=new();
    public bool IsOpen => _state!=null;
    public PartyOrganizationState? State => _state;
    /// <summary>What the last press did, in words (the program draws nothing for it: a refused exchange only sounds).</summary>
    public string Status { get; private set; }="";
    /// <summary>The packets of the frame shown last.</summary>
    public MenuOrderTable? DrawnFrame { get; private set; }

    public Error Open(FieldView owner)
    {
        if(IsOpen || owner.ScriptState?.PartyOrganization is not { Receipt:{ } receipt,Campaign:not null } state)return Error.InvalidParameter;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");bool processing=owner.Field.IsPhysicsProcessing();
        loop.Paused=true;owner.Field.SetPhysicsProcess(false);
        _restore=()=>{if(owner.ScriptEvents!=null)owner.Field.SetPhysicsProcess(processing);return true;};
        return Present(state,()=>loop.FieldPartyOrganizationFinished(owner,receipt));
    }
    /// <summary>A disc field's party organisation (menu request 1): <paramref name="state"/> already holds the request; the screen ends it and
    /// <paramref name="closed"/> runs (the menu service's tail).</summary>
    public Error OpenDisc(PartyOrganizationState state,PresentationReceipt receipt,Action closed)
    {
        _restore=null;
        return Present(state,()=>{state.Finish(receipt);closed();});
    }
    /// <summary>Presents an accepted invocation; <paramref name="closed"/> completes it once the player leaves.</summary>
    public Error Present(PartyOrganizationState state,Action closed)
    {
        if(IsOpen || !state.IsOpen)return Error.InvalidParameter;
        _state=state;_closed=closed;Status="";Prepare();Draw();return Error.Ok;
    }
    public void Cancel(FieldView owner,in PresentationReceipt receipt)
    {
        if(!IsOpen || owner.ScriptState?.PartyOrganization!=_state)return;
        Hide();_state=null;_closed=null;_restore?.Invoke();_restore=null;
    }
    private void Close()
    {
        var closed=_closed;Hide();_state=null;_closed=null;_restore?.Invoke();_restore=null;closed?.Invoke();
    }

    /// <summary>The program, its bundle and the font from the disc (once), and the VRAM its start fills: the bundle images
    /// with the small portraits, the text palette and every character pair's name strip (801c99d4..801c99ec).</summary>
    private void Prepare()
    {
        var disc=DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
        if(_program==null || _disc!=disc){_program=MenuProgram.Load(disc,4);_vram=new MenuVram(_program,XenoFont.Load(disc),disc);_disc=disc;_presenter.Vram=_vram.Vram;}
        var installed=XenoNames.Load(disc);var world=_state!.Campaign!;
        _vram!.PartyOrderNames(id=>world.Names.Resolve(id,installed[id]));
        if(_retailLayer==null || !IsInstanceValid(_retailLayer))
        {
            // Above the field's scene and dialogue layers, as the main menu.
            _retailLayer=new CanvasLayer {Layer=60,Visible=false};AddChild(_retailLayer);
            _retailCanvas=new ScreenPolygonCanvas();_retailCanvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_retailLayer.AddChild(_retailCanvas);
        }
    }
    private void Draw()
    {
        var state=_state!;var table=new MenuOrderTable();
        MenuPartyScreen.Draw(_program!,MenuPartyScreen.View(state.Campaign!,state,0),table);
        _presenter.Invalidate();
        var shown=_retailCanvas!.Show(_presenter.Polygons(table.Drawn()),MenuFramePresenter.Frame);
        if(shown!=Error.Ok)throw new InvalidOperationException($"The party order frame was refused by the canvas: {shown}.");
        DrawnFrame=table;_retailLayer!.Visible=true;
    }
    private void Hide()
    {
        DrawnFrame=null;
        if(_retailLayer!=null && IsInstanceValid(_retailLayer))_retailLayer.Visible=false;
    }
    /// <summary>One original pad input: up, down, left, right, accept or cancel.</summary>
    public PartyOrganizationResult Press(string input)
    {
        if(_state is not { } state)return PartyOrganizationResult.None;
        var result=PartyOrganizationResult.None;
        switch(input)
        {
            case "up":state.Move(-1);break;
            case "down":state.Move(1);break;
            case "left":state.Select(PartySide.Party);break;
            case "right":state.Select(PartySide.Reserve);break;
            case "accept":result=state.Confirm();break;
            case "cancel":result=state.Back();break;
            default:throw new ArgumentException("Unknown party organisation input: "+input);
        }
        if(result==PartyOrganizationResult.Leave){Close();return result;}
        Status=result switch
        {
            PartyOrganizationResult.Picked=>"Choose who to exchange with.",
            PartyOrganizationResult.Swapped=>"Exchanged.",
            PartyOrganizationResult.Refused=>"That exchange is not possible.",
            _=>state.Picked?"Choose who to exchange with.":"Choose a member to exchange."
        };
        Draw();return result;
    }
    public override void _Input(InputEvent @event)
    {
        if(!IsOpen)return;
        foreach(var (action,input) in new[]{("ui_up","up"),("ui_down","down"),("ui_left","left"),("ui_right","right"),("ui_accept","accept"),("ui_cancel","cancel")})
            if(@event.IsActionPressed(action,true)){GetViewport().SetInputAsHandled();Press(input);return;}
    }
}
