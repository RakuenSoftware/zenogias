// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;

namespace Xeno;

/// <summary>
/// The Abilities list of the main menu and of the Status entry, and the Status entry's deathblow list. Cells, flags, use
/// and learning percentages live in <see cref="AbilitiesScreenState"/>, <see cref="SkillsScreenState"/> and
/// <see cref="AbilityRules"/>; these lists show imported names and descriptions, not the original artwork.
/// </summary>
public partial class MainMenu
{
    /// <summary>The Abilities screen, when it is the one shown.</summary>
    public AbilitiesScreenState? Abilities => _abilities;
    /// <summary>The deathblow list, when it is the one shown.</summary>
    public SkillsScreenState? Skills => _skills;
    private AbilitiesScreenState? _abilities;
    private SkillsScreenState? _skills;
    private const string NoAbilityTables="This installation predates the ability lists; install the disc again.";
    private readonly Label[] _etherCells=new Label[AbilityCatalog.Cells],_skillRows=new Label[AbilityCatalog.Deathblows];
    private Label _abilityMember=null!;

    /// <summary>801de29c from the main menu and 801e2da4 from Status: the same loop (801ddf24, mode 0) on the given party slot.</summary>
    private bool OpenAbilities(int member)
    {
        if(Catalog!.Abilities is not { } tables)return false;
        var screen=new AbilitiesScreenState(tables);
        if(!screen.Open(State,member))return false;
        _abilities=screen;BuildAbilities();RefreshAbilities("");return true;
    }
    private MarginContainer? _abilitiesPanel;
    /// <summary>The list opened from the main menu is drawn as the menu program draws it; opened from Status (its arc state
    /// unproven) it keeps the text panel.</summary>
    private bool DrawsAbilities => DrawsRetail && _statusScreen==null;
    private void BuildAbilities()
    {
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        if(!DrawsAbilities){var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);}
        // The use window (801dd790) has no retail drawing yet: the text panel shows while it is open.
        var margin=_abilitiesPanel=new MarginContainer {Visible=!DrawsAbilities};_abilityListTicks=0;margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text=Catalog!.Labels[(int)MainMenuEntry.Abilities],HorizontalAlignment=HorizontalAlignment.Center});
        var columns=new HBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};columns.AddThemeConstantOverride("separation",36);layout.AddChild(columns);
        var list=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,SizeFlagsStretchRatio=2};columns.AddChild(list);
        _abilityMember=new Label();list.AddChild(_abilityMember);list.AddChild(new HSeparator());
        // The original list is twelve cells, two to a row, each with its EP cost.
        var grid=new GridContainer {Columns=AbilitiesScreenState.Columns};grid.AddThemeConstantOverride("h_separation",24);list.AddChild(grid);
        for(int cell=0;cell<_etherCells.Length;cell++){_etherCells[cell]=new Label {CustomMinimumSize=new Vector2(0,30),SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};grid.AddChild(_etherCells[cell]);}
        var party=new VBoxContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};columns.AddChild(party);
        party.AddChild(new Label {Text="Party"});party.AddChild(new HSeparator());
        for(int slot=0;slot<_targets.Length;slot++){_targets[slot]=new Label {CustomMinimumSize=new Vector2(0,64)};party.AddChild(_targets[slot]);}
        _description=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_description);
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Arrows: move   Page Up/Down: member   Confirm: use, then choose a target   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void RefreshAbilities(string status)
    {
        var screen=_abilities!;var world=State.Campaign!;var catalog=Catalog!;var member=screen.Character;
        // 801dc3d8 draws the member's EP and maximum EP beside the cells.
        _abilityMember.Text=$"{world.Names.Resolve(member.Id,catalog.Names[member.Id])}   EP {member.Ep}/{member.MaxEp}";
        for(int cell=0;cell<_etherCells.Length;cell++)
        {
            int flag=screen.Flag(cell);var ether=screen.Ether(cell);bool cursor=screen.Cursor==cell;
            _etherCells[cell].Text=(cursor?"> ":"  ")+(flag==0?"":$"{ether.Name}  {ether.Cost}");
            _etherCells[cell].Modulate=cursor?new Color(1,.9f,.35f):(flag&AbilityRules.Enabled)!=0?Colors.White:new Color(1,1,1,.45f);
        }
        for(int slot=0;slot<_targets.Length;slot++)
        {
            int id=State.Party[slot];bool target=screen.Targeting && (screen.TargetMask&(1<<slot))!=0;
            if(id<0){_targets[slot].Text="-";_targets[slot].Modulate=new Color(1,1,1,.4f);continue;}
            var listed=world.Roster.Get(id);
            _targets[slot].Text=$"{(target?"> ":"  ")}{world.Names.Resolve(id,catalog.Names[id])}\n  HP {listed.Hp}/{listed.MaxHp}   EP {listed.Ep}/{listed.MaxEp}";
            _targets[slot].Modulate=target?new Color(1,.9f,.35f):Colors.White;
        }
        _description.Text=screen.Targeting?$"Use {screen.Using.Name} on whom?":screen.Flag(screen.Cursor)!=0?screen.Using.Description:"";
        _status.Text=status;
        if(DrawsAbilities)DrawAbilities();
    }
    private MainMenuResult PressAbilities(string input)
    {
        var screen=_abilities!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown Abilities input: "+input) };
        bool open=screen.Frame(code);var sound=screen.Sound;string used=open?screen.Using.Name:"";
        // The original spends idle frames closing the use window, also when the EP no longer covers another use.
        while(open && screen.Settling)open=screen.Frame(AbilitiesScreenState.NoInput);
        if(open){RefreshAbilities(sound switch { AbilitiesScreenSound.Used=>$"Used {used}.",AbilitiesScreenSound.Buzz=>"It would have no effect.",_=>"" });return MainMenuResult.Moved;}
        _abilities=null;
        // 801e2e5c: Status recalculates and shows its member again.
        if(_statusScreen!=null){_statusScreen.Returned();BuildStatus();RefreshStatus("");}
        else{BeginClose();Build();Refresh("");}
        return MainMenuResult.Moved;
    }

    /// <summary>801e20c8 from the Status entry's Skills option, on the member on show.</summary>
    private bool OpenSkills(int member)
    {
        if(Catalog!.Abilities is not { } tables)return false;
        var screen=new SkillsScreenState(tables);
        if(!screen.Open(State,member))return false;
        _skills=screen;BuildSkills();RefreshSkills();return true;
    }
    private void BuildSkills()
    {
        Clear();_root=new Control();_root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);AddChild(_root);
        var backdrop=new ColorRect {Color=new Color(0.015f,0.025f,0.07f,.98f)};backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_root.AddChild(backdrop);
        var margin=new MarginContainer();margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);foreach(string side in new[]{"margin_left","margin_right","margin_top","margin_bottom"})margin.AddThemeConstantOverride(side,28);_root.AddChild(margin);
        var layout=new VBoxContainer();margin.AddChild(layout);
        layout.AddChild(new Label {Text=Catalog!.StatusOptions[(int)StatusOption.Skills],HorizontalAlignment=HorizontalAlignment.Center});
        _abilityMember=new Label();layout.AddChild(_abilityMember);layout.AddChild(new HSeparator());
        // The original list is thirteen rows: a learned deathblow with its AP cost, one being learned with its percentage.
        var list=new VBoxContainer {SizeFlagsVertical=Control.SizeFlags.ExpandFill};layout.AddChild(list);
        for(int row=0;row<_skillRows.Length;row++){_skillRows[row]=new Label {CustomMinimumSize=new Vector2(0,26)};list.AddChild(_skillRows[row]);}
        _status=new Label {AutowrapMode=TextServer.AutowrapMode.WordSmart};layout.AddChild(_status);
        layout.AddChild(new Label {Text="Page Up/Down: member   Cancel: back",HorizontalAlignment=HorizontalAlignment.Center,Modulate=new Color(1,1,1,.6f)});
    }
    private void RefreshSkills()
    {
        var screen=_skills!;var world=State.Campaign!;var member=screen.Character;
        _abilityMember.Text=world.Names.Resolve(member.Id,Catalog!.Names[member.Id]);
        for(int row=0;row<_skillRows.Length;row++)
        {
            var shown=screen.Row(row);
            _skillRows[row].Text=shown.State switch
            {
                DeathblowRowState.Learned=>(shown.Ap>=0?$"{shown.Name}   AP {shown.Ap}":shown.Name)+$"   {AbilityRules.Buttons(Catalog!.Abilities!,row)}",
                DeathblowRowState.Learning=>$"{shown.Name}   {shown.Percent}%",
                _=>""
            };
            _skillRows[row].Modulate=shown.State==DeathblowRowState.Learning?new Color(1,1,1,.6f):Colors.White;
        }
        // 801e1544 draws each learned row's buttons (table 801e97ac).
        _status.Text=Catalog!.Abilities!.Buttons==null?"This installation predates the deathblow buttons; install the disc again.":"";
    }
    private MainMenuResult PressSkills(string input)
    {
        var screen=_skills!;
        int code=input switch { "right"=>0,"down"=>1,"left"=>2,"up"=>3,"accept"=>4,"cancel"=>5,"next"=>9,"previous"=>10,_=>throw new ArgumentException("Unknown Skills input: "+input) };
        if(screen.Frame(code)){RefreshSkills();return MainMenuResult.Moved;}
        _skills=null;
        // 801e2e5c: Status recalculates and shows its member again.
        _statusScreen!.Returned();BuildStatus();RefreshStatus("");
        return MainMenuResult.Moved;
    }
}
