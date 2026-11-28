// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;

namespace Xeno;

/// <summary>
/// The Equip screen of the main menu and of the Status entry. Rows, candidates, preview and exchange live in
/// <see cref="EquipScreenState"/>; this list shows imported names and descriptions, not the original artwork.
/// </summary>
public partial class MainMenu
{
    /// <summary>The Equip screen, when it is the one shown.</summary>
    public EquipScreenState? Equip => _equip;
    private EquipScreenState? _equip;
    private static readonly string[] EquipStats=["Attack","Hit%","Defense","Evade%","Ether","EthDef.","Agility"];
    private readonly Label[] _equipRows=new Label[CharacterEquipRules.Rows],_equipStats=new Label[7],_candidates=new Label[CharacterEquipRules.Visible];
    private Label _equipMember=null!,_equipList=null!;

    /// <summary>801e0f78 from the main menu and 801e2e54 from Status: the same loop on the given party slot.</summary>
    private bool OpenEquip(int member)
    {
        var screen=new EquipScreenState(Catalog!.Equipment);
        if(!screen.Open(State,member))return false;
        _equip=screen;
        // The first frame recalculates the member before any input is read.
        while(screen.Settling)screen.Frame(EquipScreenState.NoInput);
        BuildEquip();RefreshEquip("");return true;
    }
    private void BuildEquip()
    {
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        if(!DrawsRetail){var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);}
        var margin=new MarginContainer {Visible=!DrawsRetail};margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text=Catalog!.Labels[(int)MainMenuEntry.Equip],HorizontalAlignment=HorizontalAlignment.Center});
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",48);layout.AddChild(columns);
        var member=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(member);
        _equipMember=new Label();member.AddChild(_equipMember);member.AddChild(new HSeparator());
        for(int row=0;row<_equipRows.Length;row++){_equipRows[row]=new Label {CustomMinimumSize=new Vector2(0,30)};member.AddChild(_equipRows[row]);}
        member.AddChild(new HSeparator());
        // The original draws these seven rows in this order (801d8644 over T+0xb8).
        for(int stat=0;stat<_equipStats.Length;stat++){_equipStats[stat]=new Label();member.AddChild(_equipStats[stat]);}
        var list=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(list);
        _equipList=new Label();list.AddChild(_equipList);list.AddChild(new HSeparator());
        // The original window shows eight candidates, each with its stack quantity.
        for(int row=0;row<_candidates.Length;row++){_candidates[row]=new Label {CustomMinimumSize=new Vector2(0,30)};list.AddChild(_candidates[row]);}
        _description=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_description);
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Up/Down: row or candidate   Left/Right: ammunition page   Page Up/Down: member   Confirm: list, equip   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void RefreshEquip(string status)
    {
        var screen=_equip!;var world=State.Campaign!;var catalog=Catalog!;var equipment=catalog.Equipment;var member=screen.Character;
        string Name(bool weapon,int id) => Named(weapon?equipment.Weapons[id].Name:equipment.Accessories[id].Name);
        string Described(bool weapon,int id) => weapon?equipment.Weapons[id].Description:equipment.Accessories[id].Description;
        _equipMember.Text=$"{world.Names.Resolve(member.Id,catalog.Names[member.Id])}   Lv {member.Level}{(member.Id==CharacterEquipRules.Gunner?screen.Page!=0?"   Ammunition":"   Weapon and accessories":"")}";
        for(int row=0;row<_equipRows.Length;row++)
        {
            bool cursor=screen.Row==row,weapon=screen.Page!=0 || row==0;
            _equipRows[row].Text=$"{(cursor?"> ":"  ")}{(screen.Page!=0?"Ammunition":row==0?"Weapon":"Accessory")}: {Name(weapon,screen.Equipped(row))}";
            _equipRows[row].Modulate=cursor?new Color(1,.9f,.35f):Colors.White;
        }
        var shown=screen.Shown;var before=screen.Before;
        int[] now=[shown.Attack,shown.Hit,shown.Defence,shown.Evade,shown.Ether,shown.EtherDefence,shown.Agility],old=[before.Attack,before.Hit,before.Defence,before.Evade,before.Ether,before.EtherDefence,before.Agility];
        for(int stat=0;stat<_equipStats.Length;stat++)
        {
            // 801d84b4: while the list is open each value is compared with the snapshot's and coloured by the sign.
            int change=screen.ListOpen?now[stat]-old[stat]:0;
            _equipStats[stat].Text=change==0?$"{EquipStats[stat]} {now[stat]}":$"{EquipStats[stat]} {old[stat]} -> {now[stat]}  ({(change>0?"+":"")}{change})";
            _equipStats[stat].Modulate=change>0?new Color(.45f,.85f,1):change<0?new Color(1,.45f,.4f):Colors.White;
        }
        bool weapons=screen.WeaponRow;
        _equipList.Text=screen.ListOpen?$"{(screen.Page!=0?"Ammunition":weapons?"Weapons":"Accessories")}  {Math.Min(screen.Top+screen.Cursor+1,screen.Count)}/{screen.Count}":"";
        for(int row=0;row<_candidates.Length;row++)
        {
            int index=screen.Top+row,id=screen.ListOpen?screen.Candidate(index):0;bool cursor=screen.ListOpen && screen.Cursor==row;
            // An accessory list starts with the blank row that removes the accessory; rows past the last candidate are blank too.
            string text=!screen.ListOpen?"":id!=0?$"{Name(weapons,id)}  {screen.Quantity(index)}":!weapons && index==0?"(remove)":"";
            _candidates[row].Text=(cursor?"> ":"  ")+text;_candidates[row].Modulate=cursor?new Color(1,.9f,.35f):Colors.White;
        }
        int described=screen.ListOpen?screen.Candidate(screen.Top+screen.Cursor):screen.Equipped(screen.Row);
        _description.Text=described!=0?Described(weapons,described):"";
        _status.Text=status;
        DrawEquip();
    }
    private MainMenuResult PressEquip(string input)
    {
        var screen=_equip!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown Equip input: "+input) };
        bool open=screen.Frame(code);
        // The original shows a change on its next frame, and a new weapon on a gun user opens the ammunition list by itself.
        while(open && screen.Settling)open=screen.Frame(EquipScreenState.NoInput);
        if(open){RefreshEquip("");return MainMenuResult.Moved;}
        _equip=null;
        // 801e2e5c: Status recalculates and shows its member again.
        if(_statusScreen!=null){_statusScreen.Returned();BuildStatus();RefreshStatus("");}
        else{BeginClose();Build();Refresh("");}
        return MainMenuResult.Moved;
    }
}
