using System;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

/// <summary>Keyboard/controller name entry over the campaign's name slots; the original length and ending rules live in <see cref="NameEntryState"/>.</summary>
public partial class NameEntryMenu : CanvasLayer
{
    private const string Glyphs="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    private NameEntryState? _state;
    private Action? _closed;
    private Func<bool>? _restore;
    private Control? _root;
    private Label _name=null!,_status=null!;
    private Button _end=null!;
    public bool IsOpen => _state!=null;
    public NameEntryState? State => _state;
    public string Status => _status.Text;

    public Error Open(FieldView owner)
    {
        if(IsOpen || owner.ScriptState?.NameEntry is not { Receipt:{ } receipt,Campaign:not null } state)return Error.InvalidParameter;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");bool processing=owner.Field.IsPhysicsProcessing();
        loop.Paused=true;owner.Field.SetPhysicsProcess(false);
        _restore=()=>{if(owner.ScriptEvents!=null)owner.Field.SetPhysicsProcess(processing);return true;};
        return Present(state,()=>loop.FieldNameEntryFinished(owner,receipt));
    }
    /// <summary>A disc field's name entry (menu request 3): <paramref name="state"/> already holds the request; the screen ends it and
    /// <paramref name="closed"/> runs (the menu service's tail).</summary>
    public Error OpenDisc(NameEntryState state,PresentationReceipt receipt,Action closed)
    {
        _restore=null;
        return Present(state,()=>{state.Finish(receipt);closed();});
    }
    /// <summary>Presents an accepted invocation; <paramref name="closed"/> completes it once a name is entered.</summary>
    public Error Present(NameEntryState state,Action closed)
    {
        if(IsOpen || !state.IsOpen)return Error.InvalidParameter;
        _state=state;_closed=closed;Build();Refresh("");return Error.Ok;
    }
    public void Cancel(FieldView owner,in PresentationReceipt receipt)
    {
        if(!IsOpen || owner.ScriptState?.NameEntry!=_state)return;
        Clear();_state=null;_closed=null;_restore?.Invoke();_restore=null;
    }
    private void Clear()
    {
        if(_root!=null){RemoveChild(_root);_root.QueueFree();_root=null;}
    }
    private void Build()
    {
        var state=_state!;Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);
        var margin=new MarginContainer();margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text=state.Target.Index<11?"Name entry":"Gear name entry",HorizontalAlignment=HorizontalAlignment.Center});
        _name=new Label {HorizontalAlignment=HorizontalAlignment.Center,CustomMinimumSize=new Vector2(0,44)};_name.AddThemeFontSizeOverride("font_size",28);layout.AddChild(_name);
        var grid=new GridContainer {Columns=13,SizeFlagsHorizontal=Control.SizeFlags.ShrinkCenter,SizeFlagsVertical=Control.SizeFlags.ExpandFill};layout.AddChild(grid);
        foreach(char glyph in Glyphs)
        {
            char typed=glyph;var key=new Button {Text=glyph.ToString(),Name="Glyph"+(int)glyph,FocusMode=Control.FocusModeEnum.All,CustomMinimumSize=new Vector2(44,34)};
            key.Pressed+=()=>Type(typed);grid.AddChild(key);
        }
        var commands=new HBoxContainer {Alignment=BoxContainer.AlignmentMode.Center};commands.AddThemeConstantOverride("separation",16);layout.AddChild(commands);
        foreach(var (text,pressed) in new (string,Action)[]{("Space",()=>Type(' ')),("Erase",()=>Erase()),("Default",()=>Reset())})
        {
            var command=new Button {Text=text,Name=text,FocusMode=Control.FocusModeEnum.All,CustomMinimumSize=new Vector2(110,34)};command.Pressed+=pressed;commands.AddChild(command);
        }
        _end=new Button {Text="End",Name="End",FocusMode=Control.FocusModeEnum.All,CustomMinimumSize=new Vector2(110,34)};_end.Pressed+=()=>End();commands.AddChild(_end);
        _status=new Label {HorizontalAlignment=HorizontalAlignment.Center};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Type or choose glyphs   Cancel/Backspace: erase   End: keep this name",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
        _end.GrabFocus();
    }
    private void Refresh(string status)
    {
        var state=_state!;
        _name.Text=state.Text.ToString()+(state.Length<state.Target.MaxLength?"_":"")+$"   ({state.Length}/{state.Target.MaxLength})";
        _status.Text=status;
    }
    public NameEntryResult Type(char glyph)
    {
        if(_state is not { } state)return NameEntryResult.None;
        var result=state.Type(glyph);Refresh(result==NameEntryResult.Full?"The name is full.":result==NameEntryResult.Invalid?"That glyph is not available.":"");return result;
    }
    public NameEntryResult Erase()
    {
        if(_state is not { } state)return NameEntryResult.None;
        var result=state.Erase();Refresh("");return result;
    }
    public NameEntryResult Reset()
    {
        if(_state is not { } state)return NameEntryResult.None;
        var result=state.Reset();Refresh("");return result;
    }
    public NameEntryResult End()
    {
        if(_state is not { } state)return NameEntryResult.None;
        var result=state.Enter();
        if(result!=NameEntryResult.Entered){Refresh("Enter a name first.");return result;}
        var closed=_closed;Clear();_state=null;_closed=null;_restore?.Invoke();_restore=null;closed?.Invoke();return result;
    }
    public override void _Input(InputEvent @event)
    {
        if(!IsOpen)return;
        if(@event is InputEventKey { Pressed:true } key)
        {
            if(key.Keycode==Key.Backspace){GetViewport().SetInputAsHandled();Erase();return;}
            if(key.Unicode is >0 and <128 && (char)key.Unicode!=' ' && NameEntryState.Glyph((char)key.Unicode)){GetViewport().SetInputAsHandled();Type((char)key.Unicode);return;}
        }
        if(@event.IsActionPressed("ui_cancel")){GetViewport().SetInputAsHandled();Erase();}
    }
}
