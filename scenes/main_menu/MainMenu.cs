using System;
using Godot;

namespace Xeno;

/// <summary>
/// Keyboard/controller main menu over the campaign roster. The original cursor and gating rules live in
/// <see cref="MainMenuState"/>; this screen uses imported names and labels, not the original artwork.
/// </summary>
public partial class MainMenu : CanvasLayer
{
    private Action? _closed;
    private Control? _root;
    private readonly Label[] _party=new Label[MainMenuState.PartySlots],_entries=new Label[MainMenuState.Entries];
    private Label _status=null!,_gold=null!;
    /// <summary>One state for the process: the original keeps the last cursor in a global (800594cc).</summary>
    public MainMenuState State { get; } = new();
    public MainMenuCatalog? Catalog { get; private set; }
    public bool IsOpen => State.IsOpen;
    public string Status => _status.Text;

    /// <summary>Loads the installed catalogue once; an installation made before the main menu was converted has none.</summary>
    public bool Prepare(XenogearsAssets assets)
    {
        if(Catalog!=null)return true;
        if(!assets.ResolvedAssets.TryGetValue("main_menu.catalog",out string? path))return false;
        using var document=System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsBytes(path));
        Catalog=new(document.RootElement);return true;
    }
    public void Prepare(MainMenuCatalog catalog) => Catalog=catalog;

    /// <summary>Presents the menu over an accepted request; <paramref name="closed"/> runs once the player leaves.</summary>
    public Error Present(XenoWorld world,int variant,int requestMode,Action closed)
    {
        if(Catalog==null || IsOpen || !State.Open(world,variant,requestMode))return Error.InvalidParameter;
        _closed=closed;Build();Refresh("");return Error.Ok;
    }
    private void Close()
    {
        var closed=_closed;Clear();_closed=null;closed?.Invoke();
    }
    /// <summary>Drops the screen without its completion, when its field retires underneath it.</summary>
    public void Abandon()
    {
        if(!IsOpen)return;State.Close();Clear();_closed=null;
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
        layout.AddChild(new Label {Text="Menu",HorizontalAlignment=HorizontalAlignment.Center});
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",48);layout.AddChild(columns);
        var party=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsStretchRatio=2};columns.AddChild(party);
        party.AddChild(new Label {Text="Party"});party.AddChild(new HSeparator());
        for(int slot=0;slot<_party.Length;slot++){_party[slot]=new Label {CustomMinimumSize=new Vector2(0,64)};party.AddChild(_party[slot]);}
        _gold=new Label();party.AddChild(_gold);
        var entries=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(entries);
        entries.AddChild(new Label {Text=State.GearVariant?"In Gear":"On foot"});entries.AddChild(new HSeparator());
        // The original arc runs from Status at the top to Exit at the bottom (orb glyphs 271..265).
        for(int entry=MainMenuState.Entries-1;entry>=0;entry--){_entries[entry]=new Label {CustomMinimumSize=new Vector2(0,30)};entries.AddChild(_entries[entry]);}
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Up/Down: move   Confirm: choose   Cancel: leave",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void Refresh(string status)
    {
        var state=State;var world=state.Campaign!;var catalog=Catalog!;
        for(int slot=0;slot<_party.Length;slot++)
        {
            int id=state.Party[slot];
            if(id<0){_party[slot].Text="-";_party[slot].Modulate=new Color(1,1,1,.4f);continue;}
            var member=world.Roster.Get(id);
            _party[slot].Text=$"{world.Names.Resolve(id,catalog.Names[id])}   Lv {member.Level}\nHP {member.Hp}/{member.MaxHp}   EP {member.Ep}/{member.MaxEp}";
            _party[slot].Modulate=Colors.White;
        }
        _gold.Text=$"G {world.Gold}";
        for(int entry=0;entry<_entries.Length;entry++)
        {
            bool cursor=state.Cursor==entry,disabled=entry==(int)MainMenuEntry.Gear && state.GearMembers==0;
            _entries[entry].Text=(cursor?"> ":"  ")+catalog.Labels[entry];
            _entries[entry].Modulate=cursor?new Color(1,.9f,.35f):disabled?new Color(1,1,1,.4f):Colors.White;
        }
        _status.Text=status;
    }
    /// <summary>One original pad input: up, down, left, right, accept or cancel.</summary>
    public MainMenuResult Press(string input)
    {
        if(!IsOpen)return MainMenuResult.None;
        var result=State.Press(input switch
        {
            "up"=>MainMenuInput.Up,"down"=>MainMenuInput.Down,"left"=>MainMenuInput.Left,"right"=>MainMenuInput.Right,
            "accept"=>MainMenuInput.Accept,"cancel"=>MainMenuInput.Cancel,
            _=>throw new ArgumentException("Unknown main-menu input: "+input)
        });
        if(result==MainMenuResult.Closed){Close();return result;}
        Refresh(result switch
        {
            MainMenuResult.Refused=>"No party member has a Gear.",
            MainMenuResult.Entered=>Catalog!.Labels[State.Cursor]+" is not converted yet.",
            _=>""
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
