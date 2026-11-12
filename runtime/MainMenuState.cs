using System;
using System.Text.Json;

namespace Xeno;

/// <summary>The seven entries of the original main menu in cursor order (dispatch table 801c5000, labels 801ea19c).</summary>
public enum MainMenuEntry : byte { Exit,File,Gear,Abilities,Items,Equip,Status }
/// <summary>The menu's input codes (801c7d78, work+0x325): directions repeat, Accept and Cancel are press edges.</summary>
public enum MainMenuInput : byte { Right=0,Down=1,Left=2,Up=3,Accept=4,Cancel=5 }
public enum MainMenuResult : byte { None,Moved,Refused,Entered,Closed }

/// <summary>The installed catalogue of the original main menu (asset main_menu.catalog).</summary>
public sealed class MainMenuCatalog
{
    public const int Characters=11;
    public string[] Names { get; }
    public string[] Labels { get; }
    public string[] StatusOptions { get; }
    public FieldItem[] Items { get; }
    public CharacterEquipmentCatalog Equipment { get; }
    /// <summary>The ether and deathblow tables; a catalogue installed before the Abilities screens has none.</summary>
    public AbilityCatalog? Abilities { get; }
    /// <summary>The Gear entry's tables; a catalogue installed before the Gear screens has none.</summary>
    public GearMenuCatalog? Gear { get; }
    public MainMenuCatalog(JsonElement source)
    {
        if(source.GetProperty("Schema").GetInt32()!=1)throw new ArgumentException("Unsupported main-menu catalogue.");
        Names=source.GetProperty("Names").Deserialize<string[]>()!;
        if(Names.Length!=Characters)throw new ArgumentException("The main menu names the eleven original characters.");
        StatusOptions=source.GetProperty("StatusOptions").Deserialize<string[]>()!;
        if(StatusOptions.Length!=StatusScreenState.Options)throw new ArgumentException("The original Status entry has three options.");
        Items=FieldItemRules.Load(source.GetProperty("Items"));
        Equipment=new(source.GetProperty("Weapons"),source.GetProperty("Accessories"));
        if(source.TryGetProperty("Ethers",out var ethers))Abilities=new(ethers,source.GetProperty("EtherUsable"),source.GetProperty("Deathblows"),source.TryGetProperty("DeathblowButtons",out var buttons)?buttons:null);
        if(source.TryGetProperty("GearEquipment",out var gear))Gear=new(gear,source.GetProperty("GearEthers"),source.GetProperty("GearOptionRows"),source.GetProperty("GearOptions"),source.GetProperty("Boarding"));
        var entries=source.GetProperty("Entries");
        if(entries.GetArrayLength()!=MainMenuState.Entries)throw new ArgumentException("The original main menu has seven entries.");
        Labels=new string[MainMenuState.Entries];int index=0;
        foreach(var entry in entries.EnumerateArray())
        {
            if(!Enum.TryParse<MainMenuEntry>(entry.GetProperty("Id").GetString(),true,out var id) || (int)id!=index)throw new ArgumentException("The main-menu entries are out of their original order.");
            Labels[index++]=entry.GetProperty("Label").GetString()!;
        }
    }
}

/// <summary>
/// Menu request 0x80 (the menu button; program 2597 entered at 801c62a8). The top level lists the party and
/// moves one cursor over seven entries (801c55a0); the confirmed entry is dispatched by 801c531c.
/// The roster records are read in place: this state holds cursors and membership only.
/// </summary>
public sealed class MainMenuState
{
    public const int Entries=7,PartySlots=3;
    private readonly int[] _party=new int[PartySlots];
    private readonly bool[] _gear=new bool[PartySlots];
    /// <summary>800594cc: the cursor the menu last closed on. It is a process global, neither saved nor reset by a load.</summary>
    public int RememberedCursor { get; private set; }
    public XenoWorld? Campaign { get; private set; }
    public bool IsOpen => Campaign!=null;
    /// <summary>work+0x336.</summary>
    public int Cursor { get; private set; }
    public MainMenuEntry Entry => (MainMenuEntry)Cursor;
    /// <summary>Character ids by party slot (work+0x33c+0x30); -1 is an empty slot.</summary>
    public ReadOnlySpan<int> Party => _party;
    /// <summary>work+0x33c+0x60: the slot's member has an assigned Gear.</summary>
    public ReadOnlySpan<bool> HasGear => _gear;
    /// <summary>work+0x32b / work+0x33b: listed members, and those with an assigned Gear.</summary>
    public int Members { get; private set; }
    public int GearMembers { get; private set; }
    /// <summary>work+0x4dc: the first listed slot.</summary>
    public int Member { get; private set; }
    /// <summary>80059179 (800798bc): the controlled body is a Gear, or fe b7 overrides it.</summary>
    public int Variant0179 { get; private set; }
    public bool GearVariant => Variant0179!=0;
    /// <summary>80059171: the field's fe 99 word (800b236c) copied when the button is accepted (80078a98).</summary>
    public int RequestMode { get; private set; }
    /// <summary>The loaded program's pilot table maps Gear 9 to character 10 (801e3c2c); it is reloaded with every opening.</summary>
    public bool GearPilotPatched { get; set; }

    /// <summary>
    /// 80078a40: the menu button's press edge (pad bit 0x10) requests the menu unless fe 50 disabled it (800b21d0),
    /// another menu request is pending (800adb64), or the controlled body's update did not own this frame (800adb68).
    /// </summary>
    public static bool Requested(int pressed,bool disabled,bool pending,bool controlTick) => (pressed&0x10)!=0 && !disabled && !pending && controlTick;
    public static bool Requested(XenoFieldState field) => Requested(field.Input.Pressed,field.MenuDisabled,field.MainMenuRequested || field.MenuOpen,field.PlayerControlTick);

    /// <summary>
    /// 8009f5f4 (opcode a7 on the controlled body): the frame is the player's, and the pad moves the body, only while all
    /// four dialogue windows are free and the control-lock word 800b2176 is zero.
    /// </summary>
    public static bool OwnsFrame(bool dialogueOpen,bool locked) => !dialogueOpen && !locked;

    /// <summary>800789b8: a pending request is served once the controlled body is neither jumping nor falling (flags 0x1800).</summary>
    public static bool Dispatchable(bool requested,uint bodyFlags0) => requested && (bodyFlags0&0x1800)==0;
    public static bool Dispatchable(XenoFieldState field) =>
        (uint)field.ControlledEntity<(uint)field.Entities.Length && Dispatchable(field.MainMenuRequested,field.Entities[field.ControlledEntity].Flags0);

    /// <summary>
    /// 800798bc, the byte 80059179 the menu program reads (Gear variant 1, on foot 0): in a field without party Gear graphics
    /// (800b2268 = 0, fe 1e) 1; otherwise the controlled actor's (800b226c) script entity (800afb10 + 5ch*actor, +4ch) material
    /// word +14h (80080968's surface word, <see cref="Xeno.Field.FieldActor.Material"/>): bits c0h set 1, clear 0. Then the override
    /// 800b234c (fe b7), when not ffh, replaces it.
    /// </summary>
    public static int Variant(int menuOverride,bool partyGearGraphics,int material) =>
        (short)menuOverride!=0xff?menuOverride&0xff:!partyGearGraphics?1:(material&0xc0)!=0?1:0;
    /// <summary>800798bc over a disc field's host: its party-Gear-graphics flag and the controlled actor's material word.</summary>
    public static int Variant(int menuOverride,Xeno.Field.IFieldHost host)
    {
        if(!host.PartyGearGraphics)return Variant(menuOverride,false,0);
        if(host.ControlledActor<0)throw new InvalidOperationException("800798bc: a field with party Gear graphics has no controlled actor (800b226c) whose material word to read.");
        return Variant(menuOverride,true,host.Actor(host.ControlledActor).Material);
    }
    /// <summary>
    /// The world map's menu body variant (TitleLoop's map menu; DiscMenuContracts' New Game field). NOT 800798bc: the map's
    /// loop (80071890..80071978) calls the kernel menu without it, so 80059179 is whatever the last field's 800798bc left;
    /// unproven, kept as it was (the override, else the controlled body's Flags4 bits c0h) for the world-map lane to trace.
    /// </summary>
    public static int Variant(XenoFieldState field)
    {
        bool controlled=(uint)field.ControlledEntity<(uint)field.Entities.Length;
        return (short)field.MenuOverride!=0xff?field.MenuOverride&0xff:controlled && (field.Entities[field.ControlledEntity].Flags4&0xc0)==0?0:1;
    }

    /// <summary>801c6aa0: list the party, count its Gears and place the cursor.</summary>
    public bool Open(XenoWorld world,int variant,int requestMode)
    {
        if(IsOpen || world.Battle!=null)return false;
        Members=GearMembers=0;int first=-1;
        for(int slot=0;slot<PartySlots;slot++)
        {
            _party[slot]=-1;_gear[slot]=false;
            if(slot>=world.Roster.Active.Count)continue;
            var member=world.Roster.Active[slot];
            // 801c6b54: recruited ([8005a39c]+0x1d30) and inside the party frame mask (+0x1d32).
            if(!PartyOrganizationState.Selectable(world,member))continue;
            _party[slot]=member.Id;Members++;if(first<0)first=slot;
            // 801c6c8c: character record +0xa0 names the assigned Gear, 0xff none.
            if(member.Gear.Id>=0){_gear[slot]=true;GearMembers++;}
        }
        // The original would run with an empty list; the campaign always has a leader.
        if(first<0)return false;
        Member=first;Variant0179=variant;RequestMode=requestMode;GearPilotPatched=false;
        // 801c6ab8: the remembered cursor applies only while the fe 99 word is clear; otherwise File is preselected.
        Cursor=requestMode==0?RememberedCursor:(int)MainMenuEntry.File;
        Campaign=world;return true;
    }

    /// <summary>801c55a0: Down steps toward Exit and Up toward Status, both wrapping; Accept dispatches; Cancel leaves.</summary>
    public MainMenuResult Press(MainMenuInput input)
    {
        if(!IsOpen)return MainMenuResult.None;
        switch(input)
        {
            case MainMenuInput.Down:Cursor=Cursor==0?Entries-1:Cursor-1;return MainMenuResult.Moved;
            case MainMenuInput.Up:Cursor=Cursor+1>=Entries?0:Cursor+1;return MainMenuResult.Moved;
            case MainMenuInput.Cancel:Close();return MainMenuResult.Closed;
            case MainMenuInput.Accept:
                // 801c5614: the Gear entry buzzes while no listed member has a Gear.
                if(Entry==MainMenuEntry.Gear && GearMembers==0)return MainMenuResult.Refused;
                if(Entry==MainMenuEntry.Exit){Close();return MainMenuResult.Closed;}
                return MainMenuResult.Entered;
            default:return MainMenuResult.None;
        }
    }

    /// <summary>801c5fe4: leaving stores the cursor for the next opening unless the fe 99 word was set.</summary>
    public void Close()
    {
        if(!IsOpen)return;
        if(RequestMode==0)RememberedCursor=Cursor;
        Campaign=null;
    }
}
