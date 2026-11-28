// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;

namespace Xeno;

/// <summary>
/// The Gear entry: the Gear page and its four options, the Gear Equip screen and the Gear Abilities / Gear Option lists.
/// Recalculation, page values, exchange and use live in <see cref="GearScreenState"/>, <see cref="GearEquipScreenState"/>
/// and <see cref="GearAbilitiesScreenState"/>; these lists show imported names, not the original artwork.
/// </summary>
public partial class MainMenu
{
    public GearScreenState? GearScreen => _gearScreen;
    public GearEquipScreenState? GearEquip => _gearEquip;
    public GearAbilitiesScreenState? GearAbilities => _gearAbilities;
    private GearScreenState? _gearScreen;
    private GearEquipScreenState? _gearEquip;
    private GearAbilitiesScreenState? _gearAbilities;
    private static readonly string[] GearStats=["Attack","Defense","EthDef.","Response","Agility","EthAmp"];
    private readonly Label[] _gearOptions=new Label[GearMenuCatalog.Options],_gearRows=new Label[GearEquipRules.Rows],_gearStats=new Label[6],_gearCandidates=new Label[GearEquipRules.Visible];
    private Label _gearPage=null!,_gearList=null!;
    private const string NoGearTables="This installation predates the Gear entry; install the disc again.";

    private static int[] Rows(GearDisplayStats shown) => [shown.Attack,shown.Defence,shown.EtherDefence,shown.Response,shown.Agility,shown.EtherAmp];
    private string Pilot(CharacterState member) => State.Campaign!.Names.Resolve(member.Id,Catalog!.Names[member.Id]);

    /// <summary>801c53d0: the Gear entry (801e23cc).</summary>
    private bool OpenGear(out string refusal)
    {
        refusal="";
        if(Catalog!.Gear is not { } tables){refusal=NoGearTables;return false;}
        var screen=new GearScreenState(tables);
        if(!screen.Open(State)){refusal="Gears 17 to 19 are not converted: their pilot table entry names no character record.";return false;}
        _gearScreen=screen;BuildGear();RefreshGear("");return true;
    }
    /// <param name="retail">The screen has the menu program's drawing: the text panel is kept for validators only.</param>
    private VBoxContainer Frame(string title,bool retail=false)
    {
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        retail&=DrawsRetail;
        if(!retail){var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);}
        var margin=new MarginContainer {Visible=!retail};margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text=title,HorizontalAlignment=HorizontalAlignment.Center});
        return layout;
    }
    private void BuildGear()
    {
        var layout=Frame(Catalog!.Labels[(int)MainMenuEntry.Gear],retail:true);
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",48);layout.AddChild(columns);
        _gearPage=new Label {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsStretchRatio=3};columns.AddChild(_gearPage);
        var options=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(options);
        // Option 0 is drawn at the bottom (y table 801e9a2c), Get ON - OFF (3) at the top.
        for(int option=GearMenuCatalog.Options-1;option>=0;option--){_gearOptions[option]=new Label {CustomMinimumSize=new Vector2(0,30)};options.AddChild(_gearOptions[option]);}
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Up/Down: option   Page Up/Down: member   Confirm: choose   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    /// <summary>801d2ec0 page 1: the Gear's resources and weight, the pilot's levels and experience, the six rows, its equipment.</summary>
    private string GearPage(CharacterState member,GearDisplayStats shown,GearState gear)
    {
        var equipment=Catalog!.Gear!.Equipment;string Weapon(int id) => Named(equipment.Weapons[id].Name);
        string text=$"{Pilot(member)}{(member.Mounted?"   (on board)":"")}\n"
            +$"HP {shown.Hp}/{shown.MaxHp}   FL {shown.Fuel}/{shown.MaxFuel}\n"
            +$"Level {member.Level}   Ether level {member.EtherLevel}\n"
            +$"Exp {member.PhysicalExp} / {member.EtherExp}   Next {member.PhysicalExpRemaining} / {member.EtherExpRemaining}\n"
            +$"Weight {gear.Weight}\n\n";
        int[] rows=Rows(shown);for(int row=0;row<rows.Length;row++)text+=$"{GearStats[row]} {rows[row]}\n";
        text+=$"\nWeapon: {Weapon(gear.WeaponId)}\n";
        if(member.Id==GearEquipRules.Gunner)text+=$"Ammunition: {Weapon(gear.PrimaryWeaponId)}, {Weapon(gear.TertiaryWeaponId)}\n";
        foreach(int accessory in gear.Accessories)text+=$"Accessory: {Named(equipment.Accessories[accessory].Name)}\n";
        return text;
    }
    private void RefreshGear(string status)
    {
        var screen=_gearScreen!;var tables=Catalog!.Gear!;
        _gearPage.Text=GearPage(screen.Character,screen.Shown,screen.Gear);
        for(int option=0;option<_gearOptions.Length;option++)
        {
            bool cursor=screen.Cursor==option;
            // 801e2324: the last option reads Get on, or Get off while the slot's member is on board.
            string label=option==(int)GearOption.Boarding?tables.Boarding[screen.Mounted?1:0]:tables.Labels[option];
            _gearOptions[option].Text=(cursor?"> ":"  ")+label;_gearOptions[option].Modulate=cursor?new Color(1,.9f,.35f):Colors.White;
        }
        _status.Text=status;
        DrawGear();
    }
    private MainMenuResult PressGear(string input)
    {
        var screen=_gearScreen!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown Gear input: "+input) };
        var result=screen.Press(code);
        if(result==GearScreenResult.Closed){_gearScreen=null;BeginClose();Build();Refresh("");return MainMenuResult.Moved;}
        if(result==GearScreenResult.Entered)
        {
            var tables=Catalog!.Gear!;
            if(screen.Option==GearOption.Equip)
            {
                var equip=new GearEquipScreenState(tables.Equipment);
                if(equip.Open(State,screen.Member,screen.Shown))
                {
                    _gearEquip=equip;while(equip.Settling)equip.Frame(GearEquipScreenState.NoInput);
                    BuildGearEquip();RefreshGearEquip("");return MainMenuResult.Moved;
                }
            }
            else
            {
                var list=new GearAbilitiesScreenState(tables,screen.Option==GearOption.Abilities?1:2);
                if(list.Open(State,screen.Member)){_gearAbilities=list;BuildGearAbilities();RefreshGearAbilities("");return MainMenuResult.Moved;}
            }
        }
        RefreshGear(result switch
        {
            GearScreenResult.Refused=>screen.Option==GearOption.Boarding?"The party cannot change Gears while in a Gear.":"This Gear has no such option.",
            GearScreenResult.Boarded=>screen.Mounted?"On board.":"Off board.",
            _=>""
        });
        return MainMenuResult.Moved;
    }
    private void ReturnToGear()
    {
        _gearScreen!.Returned();BuildGear();RefreshGear("");
    }

    private void BuildGearEquip()
    {
        var layout=Frame(Catalog!.Gear!.Labels[(int)GearOption.Equip]);
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",48);layout.AddChild(columns);
        var member=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(member);
        _equipMember=new Label();member.AddChild(_equipMember);member.AddChild(new HSeparator());
        for(int row=0;row<_gearRows.Length;row++){_gearRows[row]=new Label {CustomMinimumSize=new Vector2(0,30)};member.AddChild(_gearRows[row]);}
        member.AddChild(new HSeparator());
        for(int stat=0;stat<_gearStats.Length;stat++){_gearStats[stat]=new Label();member.AddChild(_gearStats[stat]);}
        var list=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(list);
        _gearList=new Label();list.AddChild(_gearList);list.AddChild(new HSeparator());
        for(int row=0;row<_gearCandidates.Length;row++){_gearCandidates[row]=new Label {CustomMinimumSize=new Vector2(0,30)};list.AddChild(_gearCandidates[row]);}
        _description=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_description);
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Up/Down: row or candidate   Left/Right: ammunition page   Page Up/Down: member   Confirm: list, equip   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void RefreshGearEquip(string status)
    {
        var screen=_gearEquip!;var equipment=Catalog!.Gear!.Equipment;var member=screen.Character;
        string Name(bool weapon,int id) => Named(weapon?equipment.Weapons[id].Name:equipment.Accessories[id].Name);
        string Described(bool weapon,int id) => weapon?equipment.Weapons[id].Description:equipment.Accessories[id].Description;
        _equipMember.Text=$"{Pilot(member)}'s Gear{(member.Id==GearEquipRules.Gunner?screen.Page!=0?"   Ammunition":"   Weapon and accessories":"")}";
        for(int row=0;row<_gearRows.Length;row++)
        {
            bool cursor=screen.Row==row,weapon=screen.Page!=0 || row==0,hidden=screen.Page!=0 && row is 1 or 2;
            _gearRows[row].Text=hidden?"":$"{(cursor?"> ":"  ")}{(screen.Page!=0?"Ammunition":row==0?"Weapon":"Accessory")}: {Name(weapon,screen.Equipped(row))}";
            _gearRows[row].Modulate=cursor?new Color(1,.9f,.35f):Colors.White;
        }
        int[] now=Rows(screen.Shown),old=Rows(screen.Before);
        for(int stat=0;stat<_gearStats.Length;stat++)
        {
            int change=screen.ListOpen?now[stat]-old[stat]:0;
            _gearStats[stat].Text=change==0?$"{GearStats[stat]} {now[stat]}":$"{GearStats[stat]} {old[stat]} -> {now[stat]}  ({(change>0?"+":"")}{change})";
            _gearStats[stat].Modulate=change>0?new Color(.45f,.85f,1):change<0?new Color(1,.45f,.4f):Colors.White;
        }
        bool weapons=screen.WeaponRow;
        _gearList.Text=screen.ListOpen?$"{(screen.Page!=0?"Ammunition":weapons?"Weapons":"Accessories")}  {Math.Min(screen.Top+screen.Cursor+1,screen.Count)}/{screen.Count}":"";
        for(int row=0;row<_gearCandidates.Length;row++)
        {
            int index=screen.Top+row,id=screen.ListOpen?screen.Candidate(index):0;bool cursor=screen.ListOpen && screen.Cursor==row;
            string text=!screen.ListOpen?"":id!=0?$"{Name(weapons,id)}  {screen.Quantity(index)}":!weapons && index==0?"(remove)":"";
            _gearCandidates[row].Text=(cursor?"> ":"  ")+text;_gearCandidates[row].Modulate=cursor?new Color(1,.9f,.35f):Colors.White;
        }
        int described=screen.ListOpen?screen.Candidate(screen.Top+screen.Cursor):screen.Equipped(screen.Row);
        _description.Text=described!=0?Described(weapons,described):"";
        _status.Text=status;
    }
    private MainMenuResult PressGearEquip(string input)
    {
        var screen=_gearEquip!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown Gear Equip input: "+input) };
        bool open=screen.Frame(code);
        while(open && screen.Settling)open=screen.Frame(GearEquipScreenState.NoInput);
        if(open){RefreshGearEquip("");return MainMenuResult.Moved;}
        _gearEquip=null;ReturnToGear();return MainMenuResult.Moved;
    }

    private void BuildGearAbilities()
    {
        var screen=_gearAbilities!;var tables=Catalog!.Gear!;
        var layout=Frame(tables.Labels[screen.Mode==1?(int)GearOption.Abilities:(int)GearOption.GearOption]);
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",36);layout.AddChild(columns);
        var list=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsStretchRatio=2};columns.AddChild(list);
        _abilityMember=new Label();list.AddChild(_abilityMember);list.AddChild(new HSeparator());
        var grid=new GridContainer {Columns=GearAbilitiesScreenState.Columns};grid.AddThemeConstantOverride("h_separation",24);list.AddChild(grid);
        for(int cell=0;cell<_etherCells.Length;cell++){_etherCells[cell]=new Label {CustomMinimumSize=new Vector2(0,30),SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};grid.AddChild(_etherCells[cell]);}
        _description=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_description);
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Arrows: move   Page Up/Down: member   Confirm: use   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void RefreshGearAbilities(string status)
    {
        var screen=_gearAbilities!;var member=screen.Character;var gear=screen.Gear;
        // 801dc3d8: mode 1 shows the pilot's EP, mode 2 the Gear's fuel (cell 12).
        _abilityMember.Text=screen.Mode==1?$"{Pilot(member)}'s Gear   EP {member.Ep}/{member.MaxEp}":$"{Pilot(member)}'s Gear   Fuel {gear.Fuel}   HP {gear.Hp}/{gear.MaxHp}";
        for(int cell=0;cell<_etherCells.Length;cell++)
        {
            int flag=screen.Flag(cell);var entry=screen.Entry(cell);bool cursor=screen.Cursor==cell;
            _etherCells[cell].Text=(cursor?"> ":"  ")+(flag==0?"":screen.Cost(cell)<0?entry.Name:$"{entry.Name}  {screen.Cost(cell)}");
            _etherCells[cell].Modulate=cursor?new Color(1,.9f,.35f):(flag&AbilityRules.Enabled)!=0?Colors.White:new Color(1,1,1,.45f);
        }
        _description.Text=screen.Targeting?$"Use {screen.Entry(screen.Cursor).Name}?":screen.Flag(screen.Cursor)!=0?screen.Entry(screen.Cursor).Description:"";
        _status.Text=status;
    }
    private MainMenuResult PressGearAbilities(string input)
    {
        var screen=_gearAbilities!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown Gear list input: "+input) };
        string used=screen.Entry(screen.Cursor).Name;bool open=screen.Frame(code);var sound=screen.Sound;
        while(open && screen.Settling)open=screen.Frame(GearAbilitiesScreenState.NoInput);
        if(open){RefreshGearAbilities(sound switch { AbilitiesScreenSound.Used=>$"Used {used}.",AbilitiesScreenSound.Buzz=>"It would have no effect.",_=>"" });return MainMenuResult.Moved;}
        _gearAbilities=null;ReturnToGear();return MainMenuResult.Moved;
    }
}
