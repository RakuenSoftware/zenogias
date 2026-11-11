using System;
using Godot;
using Wol.Engine.Flow;

namespace Xeno;

/// <summary>Keyboard/controller party organisation over the campaign roster; the original screen's cursor rules live in <see cref="PartyOrganizationState"/>.</summary>
public partial class PartyOrganizationMenu : CanvasLayer
{
    private PartyOrganizationState? _state;
    private Action? _closed;
    private Func<bool>? _restore;
    private Control? _root;
    private readonly Label[] _party=new Label[PartyOrganizationState.PartySlots],_reserve=new Label[PartyOrganizationState.ReserveRows];
    private Label _status=null!;
    public bool IsOpen => _state!=null;
    public PartyOrganizationState? State => _state;
    public string Status => _status.Text;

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
        _state=state;_closed=closed;Build();Refresh("Choose a member to exchange.");return Error.Ok;
    }
    public void Cancel(FieldView owner,in PresentationReceipt receipt)
    {
        if(!IsOpen || owner.ScriptState?.PartyOrganization!=_state)return;
        Clear();_state=null;_closed=null;_restore?.Invoke();_restore=null;
    }
    private void Close()
    {
        var closed=_closed;Clear();_state=null;_closed=null;_restore?.Invoke();_restore=null;closed?.Invoke();
    }
    private void Clear()
    {
        if(_root!=null){RemoveChild(_root);_root.QueueFree();_root=null;}
    }
    private void Build()
    {
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);
        var margin=new MarginContainer();margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text="Party organisation",HorizontalAlignment=HorizontalAlignment.Center});
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",48);layout.AddChild(columns);
        foreach(var (title,rows) in new[]{("Party",_party),("Reserve",_reserve)})
        {
            var column=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(column);
            column.AddChild(new Label {Text=title});column.AddChild(new HSeparator());
            for(int row=0;row<rows.Length;row++){rows[row]=new Label {CustomMinimumSize=new Vector2(0,30)};column.AddChild(rows[row]);}
        }
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Up/Down: move   Left/Right: party or reserve   Confirm: pick, then exchange   Cancel: release or leave",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private string Describe(int character)
    {
        if(character<0)return "-";
        var world=_state!.Campaign!;var member=world.Roster.Get(character);
        return $"{_state.Name(character)}   Lv {member.Level}   HP {member.Hp}/{member.MaxHp}{(member.PartyLocked?"   (must stay)":"")}";
    }
    private void Refresh(string status)
    {
        var state=_state!;
        for(int side=0;side<2;side++)
        {
            var rows=side==0?_party:_reserve;var entries=side==0?state.Party:state.Reserve;var column=side==0?PartySide.Party:PartySide.Reserve;
            for(int row=0;row<rows.Length;row++)
            {
                bool cursor=state.Side==column && state.Row==row,picked=state.Picked && state.PickedSide==column && state.PickedRow==row;
                rows[row].Text=(cursor?"> ":picked?"* ":"  ")+Describe(entries[row]);
                rows[row].Modulate=cursor?new Color(1,.9f,.35f):picked?new Color(.45f,.85f,1):entries[row]<0?new Color(1,1,1,.4f):Colors.White;
            }
        }
        _status.Text=status;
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
        Refresh(result switch
        {
            PartyOrganizationResult.Picked=>"Choose who to exchange with.",
            PartyOrganizationResult.Swapped=>"Exchanged.",
            PartyOrganizationResult.Refused=>"That exchange is not possible.",
            _=>state.Picked?"Choose who to exchange with.":"Choose a member to exchange."
        });
        return result;
    }
    public override void _Input(InputEvent @event)
    {
        if(!IsOpen)return;
        foreach(var (action,input) in new[]{("ui_up","up"),("ui_down","down"),("ui_left","left"),("ui_right","right"),("ui_accept","accept"),("ui_cancel","cancel")})
            if(@event.IsActionPressed(action,true)){GetViewport().SetInputAsHandled();Press(input);return;}
    }
}
