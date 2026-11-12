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
        _closed=closed;_menuVram=null;_menuTicks=1;_openingFrame=0;_entryFrame=-1;_closeFrame=-1;_sinceClose=-1;_entryMatrix=null;_lastClose=null;_arcUndimmed=false;Build();Refresh("");return Error.Ok;
    }
    private void Close()
    {
        var closed=_closed;Clear();_closed=null;closed?.Invoke();
    }
    /// <summary>Drops the screen without its completion, when its field retires underneath it.</summary>
    public void Abandon()
    {
        if(!IsOpen)return;_file=null;FileOperation=null;_save=null;_gearEquip?.Abandon();_gearEquip=null;_gearAbilities?.Abandon();_gearAbilities=null;_gearScreen?.Abandon();_gearScreen=null;_equip?.Abandon();_equip=null;_abilities?.Abandon();_abilities=null;_skills?.Abandon();_skills=null;_items?.Abandon();_items=null;_statusScreen?.Abandon();_statusScreen=null;State.Close();Clear();_closed=null;
    }
    private void Clear()
    {
        if(_root!=null){RemoveChild(_root);_root.QueueFree();_root=null;}
    }
    private void Build()
    {
        // The menu module owns the whole screen while it runs (the field or map loop that called it draws nothing):
        // above the scene's screen and dialogue layers and the map's minimap.
        Layer=60;
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        // With the menu program's drawing (DrawTop) the text panel below is kept for validators only and not shown.
        if(!DrawsRetail){var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);}
        var margin=new MarginContainer {Visible=!DrawsRetail};margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text="Menu",HorizontalAlignment=HorizontalAlignment.Center});
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",48);layout.AddChild(columns);
        var party=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsStretchRatio=2};columns.AddChild(party);
        party.AddChild(new Label {Text="Party"});party.AddChild(new HSeparator());
        for(int slot=0;slot<_party.Length;slot++){_party[slot]=new Label {CustomMinimumSize=new Vector2(0,84)};party.AddChild(_party[slot]);}
        _gold=new Label();party.AddChild(_gold);_time=new Label();party.AddChild(_time);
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
            // 801d5a50: name, HP, EP, the experience to the next level and ether level (801d55b4) and both levels.
            var (next,ether)=MainMenuPanel.ExperienceToNext(member);
            _party[slot].Text=$"{world.Names.Resolve(id,catalog.Names[id])}   Lv {member.Level}\nHP {member.Hp}/{member.MaxHp}   EP {member.Ep}/{member.MaxEp}\nNext {next} / {ether}";
            _party[slot].Modulate=Colors.White;
        }
        _gold.Text=$"G {world.Gold}";RefreshTime();
        for(int entry=0;entry<_entries.Length;entry++)
        {
            bool cursor=state.Cursor==entry,disabled=entry==(int)MainMenuEntry.Gear && state.GearMembers==0;
            _entries[entry].Text=(cursor?"> ":"  ")+catalog.Labels[entry];
            _entries[entry].Modulate=cursor?new Color(1,.9f,.35f):disabled?new Color(1,1,1,.4f):Colors.White;
        }
        _status.Text=status;
        DrawTop();
    }
    /// <summary>One original pad input: up, down, left, right, accept or cancel.</summary>
    public MainMenuResult Press(string input)
    {
        if(!IsOpen)return MainMenuResult.None;
        // The opening (801d2dxx) reads the pad every frame (801c7bf4) but acts on none of it: a press is lost.
        if(Opening)return MainMenuResult.None;
        // An entry's opening (the build, the panels' slide-out 801d29a8, the zoom, the options' unfold) reads the pad in its
        // own loops and acts on none of it.
        if(Entering || Closing)return MainMenuResult.None;
        if(_file!=null)return PressFile(input);
        if(_gearEquip!=null)return PressGearEquip(input);
        if(_gearAbilities!=null)return PressGearAbilities(input);
        if(_gearScreen!=null)return PressGear(input);
        if(_equip!=null)return PressEquip(input);
        if(_abilities!=null)return PressAbilities(input);
        if(_skills!=null)return PressSkills(input);
        if(_items!=null)return PressItems(input);
        if(_statusScreen!=null)return PressStatus(input);
        var top=State.Campaign is { } campaign?Xeno.Menu.MenuViews.Main(campaign,State.Party,State.Cursor,campaign.PlayTime):null;
        var result=State.Press(input switch
        {
            "up"=>MainMenuInput.Up,"down"=>MainMenuInput.Down,"left"=>MainMenuInput.Left,"right"=>MainMenuInput.Right,
            "accept"=>MainMenuInput.Accept,"cancel"=>MainMenuInput.Cancel,
            _=>throw new ArgumentException("Unknown main-menu input: "+input)
        });
        if(result==MainMenuResult.Closed){Close();return result;}
        // A cursor move builds the arc again (801e8978): the undimmed packets a close left are gone.
        if(result==MainMenuResult.Moved)_arcUndimmed=false;
        // Status, Equip, Items, Abilities, Gear and File open over the top level frame by frame (MenuEntry, File's card scan);
        // a refusal redraws it.
        if(result==MainMenuResult.Entered && State.Entry is MainMenuEntry.Status or MainMenuEntry.Equip or MainMenuEntry.Items or MainMenuEntry.Abilities or MainMenuEntry.Gear or MainMenuEntry.File)BeginEntry(top);
        if(result==MainMenuResult.Entered && State.Entry==MainMenuEntry.Items)
        {
            _items=new ItemsScreenState(Catalog!.Items);
            if(_items.Open(State)){BuildItems();RefreshItems("");return result;}
            _items=null;
        }
        // 801c53e0: Abilities opens the Ether/Chi list of the menu's member (work+0x4dc).
        if(result==MainMenuResult.Entered && State.Entry==MainMenuEntry.Abilities)
        {
            if(OpenAbilities(State.Member))return result;
            Refresh(NoAbilityTables);return result;
        }
        // 801c53b8: File (801d9f98) works on the native save slots.
        if(result==MainMenuResult.Entered && State.Entry==MainMenuEntry.File && SaveSlots!=null && OpenFile())return result;
        // 801c53d0: the Gear entry.
        if(result==MainMenuResult.Entered && State.Entry==MainMenuEntry.Gear)
        {
            if(OpenGear(out string refusal))return result;
            Refresh(refusal);return result;
        }
        // 801c5410: Equip opens on the menu's member (work+0x4dc).
        if(result==MainMenuResult.Entered && State.Entry==MainMenuEntry.Equip && OpenEquip(State.Member))return result;
        if(result==MainMenuResult.Entered && State.Entry==MainMenuEntry.Status)
        {
            _statusScreen=new StatusScreenState(Catalog!.Equipment);
            if(_statusScreen.Open(State)){BuildStatus();RefreshStatus("");return result;}
            _statusScreen=null;
        }
        Refresh(result switch
        {
            MainMenuResult.Refused=>"No party member has a Gear.",
            MainMenuResult.Entered=>Catalog!.Labels[State.Cursor]+" is not converted yet.",
            _=>""
        });
        return result;
    }
    /// <summary>The Status screen, when it is the one shown.</summary>
    public StatusScreenState? StatusScreen => _statusScreen;
    private StatusScreenState? _statusScreen;
    private Label _page=null!;
    private readonly Label[] _options=new Label[StatusScreenState.Options];
    private void BuildStatus()
    {
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        if(!DrawsRetail){var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);}
        var margin=new MarginContainer {Visible=!DrawsRetail};margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text=Catalog!.Labels[(int)MainMenuEntry.Status],HorizontalAlignment=HorizontalAlignment.Center});
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",48);layout.AddChild(columns);
        _page=new Label {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsStretchRatio=3};columns.AddChild(_page);
        var options=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(options);
        // The original stacks the options like the main arc: Skills (cursor 2) at the top, Equip (0) at the bottom.
        for(int option=StatusScreenState.Options-1;option>=0;option--){_options[option]=new Label {CustomMinimumSize=new Vector2(0,30)};options.AddChild(_options[option]);}
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Up/Down: option   Page Up/Down: member   Confirm: choose   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void RefreshStatus(string status)
    {
        var screen=_statusScreen!;var world=State.Campaign!;var catalog=Catalog!;var member=screen.Character;var shown=screen.Shown;var weight=CharacterEquipmentCatalog.Weight(member);
        var equipment=catalog.Equipment;
        // Fields of the original character page (801d2ec0, page 0), in its order.
        string text=$"{world.Names.Resolve(member.Id,catalog.Names[member.Id])}{(member.Mounted?"   (in Gear)":"")}\n"
            +$"HP {member.Hp}/{member.MaxHp}   EP {member.Ep}/{member.MaxEp}\n"
            +$"Level {member.Level}   Ether level {member.EtherLevel}\n"
            +$"Exp {member.PhysicalExp} / {member.EtherExp}   Next {member.PhysicalExpRemaining} / {member.EtherExpRemaining}\n"
            +$"Weight {weight.Whole}.{weight.Tenth} lbs.\n\n"
            +$"Attack {shown.Attack}\nHit% {shown.Hit}\nDefense {shown.Defence}\nEvade% {shown.Evade}\nEther {shown.Ether}\nEthDef. {shown.EtherDefence}\nAgility {shown.Agility}\n\n"
            +$"Weapon: {Named(equipment.Weapons[member.WeaponId].Name)}\n";
        // 801d8ea4: a gun user's page lists the ammunition rows as well.
        if(member.CommandLoadout==4)text+=$"Ammunition: {Named(equipment.Weapons[member.Ammunition[0]].Name)}, {Named(equipment.Weapons[member.Ammunition[1]].Name)}, {Named(equipment.Weapons[member.Ammunition[2]].Name)}, {Named(equipment.Weapons[member.Ammunition[3]].Name)}\n";
        foreach(int accessory in member.Accessories)text+=$"Accessory: {Named(equipment.Accessories[accessory].Name)}\n";
        _page.Text=text;
        for(int option=0;option<_options.Length;option++)
        {
            bool cursor=screen.Cursor==option;
            _options[option].Text=(cursor?"> ":"  ")+catalog.StatusOptions[option];_options[option].Modulate=cursor?new Color(1,.9f,.35f):Colors.White;
        }
        _status.Text=status;
        DrawStatus();
    }
    private static string Named(string name) => name.Length==0?"-":name;
    private MainMenuResult PressStatus(string input)
    {
        var screen=_statusScreen!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown Status input: "+input) };
        var result=screen.Press(code);
        if(result==StatusScreenResult.Closed){_statusScreen=null;BeginClose();Build();Refresh("");return MainMenuResult.Moved;}
        // 801e2e54: the Equip option runs the Equip loop on the member on show.
        // Equip and Abilities open on one frame of their own first (MenuStatusScreen.OptionOpening).
        if(result==StatusScreenResult.Entered && screen.Option is StatusOption.Equip or StatusOption.Abilities)BeginOption(screen);
        if(result==StatusScreenResult.Entered && screen.Option==StatusOption.Equip && OpenEquip(screen.Member))return MainMenuResult.Moved;
        // 801e2da4: Abilities runs the Ether/Chi list and Skills the deathblow list, both on the member on show.
        if(result==StatusScreenResult.Entered && screen.Option==StatusOption.Abilities && OpenAbilities(screen.Member))return MainMenuResult.Moved;
        if(result==StatusScreenResult.Entered && screen.Option==StatusOption.Skills && OpenSkills(screen.Member))return MainMenuResult.Moved;
        _optionFrame=-1;
        RefreshStatus(result switch
        {
            StatusScreenResult.Refused=>"This character has no deathblows.",
            StatusScreenResult.Entered=>screen.Option==StatusOption.Equip?OptionLabel(screen)+" is not converted yet.":NoAbilityTables,
            _=>""
        });
        return MainMenuResult.Moved;
    }
    private string OptionLabel(StatusScreenState screen) => Catalog!.StatusOptions[screen.Cursor];
    /// <summary>The Items screen, when it is the one shown.</summary>
    public ItemsScreenState? Items => _items;
    private ItemsScreenState? _items;
    private readonly Label[] _cells=new Label[ItemsScreenState.Visible],_targets=new Label[MainMenuState.PartySlots];
    private Label _description=null!;
    private MarginContainer? _itemsPanel;
    private void BuildItems()
    {
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        if(!DrawsRetail){var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);}
        // The list is drawn as the menu program draws it; the text panel stays for the use window (801db920), not drawn yet.
        var margin=_itemsPanel=new MarginContainer {Visible=!DrawsRetail};_itemListTicks=0;margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text=Catalog!.Labels[(int)MainMenuEntry.Items],HorizontalAlignment=HorizontalAlignment.Center});
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",36);layout.AddChild(columns);
        // The original window shows sixteen raw slots, two to a row.
        var grid=new GridContainer {Columns=2,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsStretchRatio=2};grid.AddThemeConstantOverride("h_separation",24);columns.AddChild(grid);
        for(int cell=0;cell<_cells.Length;cell++){_cells[cell]=new Label {CustomMinimumSize=new Vector2(0,30),SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};grid.AddChild(_cells[cell]);}
        var party=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(party);
        party.AddChild(new Label {Text="Party"});party.AddChild(new HSeparator());
        for(int slot=0;slot<_targets.Length;slot++){_targets[slot]=new Label {CustomMinimumSize=new Vector2(0,64)};party.AddChild(_targets[slot]);}
        _description=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_description);
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Arrows: move   Page Up/Down: scroll   Confirm: mark, again to use, another cell to swap   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void RefreshItems(string status)
    {
        var items=_items!;var world=State.Campaign!;var catalog=Catalog!;
        for(int cell=0;cell<_cells.Length;cell++)
        {
            int index=items.Scroll*2+cell;var stack=items.Stack(index);bool cursor=!items.Targeting && items.Cursor==cell,marked=items.Mark==index;
            _cells[cell].Text=(cursor?"> ":marked?"* ":"  ")+(stack.Item==0?"":$"{catalog.Items[stack.Item].Name}  {stack.Quantity}");
            _cells[cell].Modulate=cursor?new Color(1,.9f,.35f):marked?new Color(.45f,.85f,1):items.Usable(index)?Colors.White:new Color(1,1,1,.45f);
        }
        for(int slot=0;slot<_targets.Length;slot++)
        {
            int id=State.Party[slot];bool target=items.Targeting && (items.TargetMask&(1<<slot))!=0;
            if(id<0){_targets[slot].Text="-";_targets[slot].Modulate=new Color(1,1,1,.4f);continue;}
            var member=world.Roster.Get(id);
            _targets[slot].Text=$"{(target?"> ":"  ")}{world.Names.Resolve(id,catalog.Names[id])}\n  HP {member.Hp}/{member.MaxHp}   EP {member.Ep}/{member.MaxEp}";
            _targets[slot].Modulate=target?new Color(1,.9f,.35f):Colors.White;
        }
        int item=items.Targeting?-1:items.Stack(items.Index).Item;
        _description.Text=items.Targeting?$"Use {items.Using.Name} on whom?":item>0?catalog.Items[item].Description:"";
        _status.Text=status;
        DrawItems();
    }
    private MainMenuResult PressItems(string input)
    {
        var items=_items!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown Items input: "+input) };
        bool open=items.Frame(code);var sound=items.Sound;string used=items.Using.Name;
        // The original spends idle frames closing the use window; they carry no input here.
        while(open && items.Settling)open=items.Frame(ItemsScreenState.NoInput);
        if(!open){_items=null;BeginClose();Build();Refresh("");return MainMenuResult.Moved;}
        RefreshItems(sound switch { ItemsScreenSound.Used=>$"Used {used}.",ItemsScreenSound.Buzz=>"It would have no effect.",_=>"" });
        return MainMenuResult.Moved;
    }
    public override void _Input(InputEvent @event)
    {
        if(!IsOpen)return;
        foreach(var (action,input) in new[]{("ui_up","up"),("ui_down","down"),("ui_left","left"),("ui_right","right"),("ui_accept","accept"),("ui_cancel","cancel"),("ui_page_down","next"),("ui_page_up","previous")})
            if(@event.IsActionPressed(action,true))
            {
                GetViewport().SetInputAsHandled();
                // The shoulder codes (9 and 10) page the Items list and change the Status, Equip, Abilities or Skills member.
                if(input is "next" or "previous" && _items==null && _statusScreen==null && _equip==null && _abilities==null && _gearScreen==null)return;
                Press(input);return;
            }
    }
}
