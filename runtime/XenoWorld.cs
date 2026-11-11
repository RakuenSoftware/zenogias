using System;
using Wol.Engine.Party;
using Xeno.Combat;

namespace Xeno;

/// <summary>The campaign owns character records. Encounters refer to these exact records.</summary>
public sealed partial class XenoWorld
{
    public Roster<int, CharacterState> Roster { get; } = new(3, static character => character.Id);
    public ScriptVariables Variables { get; } = new(0,0x400);
    /// <summary>Game clock set by 94/95/96: the executable's mode word (8004f328; 0xff at boot,
    /// bit 0x80 stopped, bit 0x04 counting down) and field-frame counter (8004f318). Neither is saved.</summary>
    public int ClockMode = 0xff, ClockTicks;
    /// <summary>One field frame of 800a325c: every 31st frame an unstopped clock steps the minutes
    /// (high byte) and seconds (low byte) of script variable 10. Returns whether it wrote the word.</summary>
    public bool StepClock(out int word)
    {
        word=0;
        if (++ClockTicks<0x1f) return false;
        ClockTicks=0;
        if ((ClockMode&0x80)!=0) return false;
        int current=Variables.Read(10,false),seconds=current&0xff,minutes=current>>8&0xff;
        if ((ClockMode&4)==0)
        {
            // Retail compares the incremented seconds with 0x3d, so a minute holds 61 steps.
            if (++seconds>=0x3d) { seconds=0; minutes++; }
        }
        else if (seconds!=0) seconds--;
        else if (minutes!=0) { seconds=0x3b; minutes--; }
        word=(minutes<<8|seconds&0xff)&0xffff; return true;
    }
    /// <summary>The kernel's rotating picture slots (80059194 / 80059196), which every sprite interpreter (field and battle)
    /// takes from and the game keeps for as long as it runs (not saved).</summary>
    public RotatingPictureSlots PictureSlots { get; } = new();
    public uint RandomSeed;
    public uint PartyFrameMask=65535;
    public FieldGeometryRegisters GeometryRegisters;
    public uint Gold;
    public InventoryState Inventory { get; } = new();
    /// <summary>
    /// Save block +0x22b8..0x2317: the loaded-ammunition counters. The Equip screen reads and writes the one of a character
    /// weapon id at +0x2286+id (801df188), so ids 50..99 own the first fifty. The New Game block holds 100 in each.
    /// </summary>
    public int[] AmmunitionCounters { get; } = NewAmmunitionCounters();
    public const int FirstAmmunition=50;
    private static int[] NewAmmunitionCounters() { var counters=new int[96];Array.Fill(counters,100);return counters; }
    public BattleState? Battle { get; private set; }

    public BattleState BeginBattle()
    {
        if (Battle != null) throw new InvalidOperationException("An encounter is already active.");
        Battle = new(this); return Battle;
    }

    /// <summary>The fighter in a battle slot. The battle loader (801e53dc) tests each of the three party slots
    /// against the available word and the party frame word (8006f364 &amp; 8006f366 &amp; 7ff, bit test 80089c9c)
    /// and packs the survivors in slot order, so a masked or unavailable member keeps its party slot but does
    /// not fight. An empty slot and the field guest (identity 11) have no bit.</summary>
    public CharacterState? BattlePartyMember(int slot)
    {
        if((uint)slot>=3)throw new ArgumentOutOfRangeException(nameof(slot));
        int member=0;
        for(int source=0;source<3;source++)
            if(PartyRecord(source) is { Available: true } character && (PartyFrameMask&(1u<<character.Id))!=0 && member++==slot)return character;
        return null;
    }

    public void EndBattle()
    {
        if (Battle == null) throw new InvalidOperationException("No encounter is active.");
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
            if (Battle[slot].Filled) Battle[slot].Character.EndEncounter();
        Battle = null;
    }
}

/// <summary>FE0C's six signed halfwords at their verified US overlay addresses. No rendering meaning is inferred.</summary>
public readonly record struct FieldGeometryRegisters(short At21A0, short At21A2, short At21A4, short At21A6, short At21A8, short At21AA)
{
    public static FieldGeometryRegisters Load(System.Text.Json.JsonElement source)
    {
        if (source.ValueKind!=System.Text.Json.JsonValueKind.Array || source.GetArrayLength()!=6) throw new ArgumentException("The source geometry register write requires six halfwords.");
        return new(source[0].GetInt16(),source[2].GetInt16(),source[1].GetInt16(),source[3].GetInt16(),source[5].GetInt16(),source[4].GetInt16());
    }
}

public sealed partial class CharacterState(int id)
{
    public int Id { get; } = id;
    public long Hp, MaxHp, Ep, MaxEp;
    public int Attack, Defence, Armour, Hit, Evade, SpecialAccuracy, Agility, Ether, EtherDefence;
    public int WeaponId, WeightBase, WeightExtra;
    /// <summary>Record bytes +0x28..0x2c, +0x2e..0x31: what the equipped accessories add; rebuilt by the menu's recalculation (801e36d4).</summary>
    public int AttackBonus, DefenceBonus, AgilityBonus, EtherBonus, EtherDefenceBonus, HitBonus, EvadeBonus, Bonus30, Bonus31;
    /// <summary>Record +0 (u16), +2, +3 copied from the equipped weapon, and +0x18, +0x1a, +0x1b from the second one (command loadout 4).</summary>
    public int WeaponTrait0, WeaponTrait2, WeaponTrait3, SecondWeaponTrait0, SecondWeaponTrait2, SecondWeaponTrait3;
    /// <summary>Record +0x79: the tenths digit of the body weight (801d78b8).</summary>
    public int WeightTenths;
    /// <summary>Record +0x6f..0x72: the ammunition rows of a gun user.</summary>
    public int[] Ammunition { get; } = new int[4];
    /// <summary>Record +0x6b..0x6e: a gun user's further guns. The Equip screen pairs ammunition rows 1..3 with the first three (801dea08) and never writes them.</summary>
    public int[] ExtraGuns { get; } = new int[4];
    public int PowerTrait0,PowerTrait1,PowerTrait2,PowerTrait3;
    public bool Mounted, Available, PartyLocked;
    public int[] Accessories { get; } = new int[3];
    public int Level, EtherLevel, Abilities0, Abilities1, Abilities2, Abilities3, GearCommandFlags;
    public uint PhysicalExp, EtherExp;
    public int PhysicalExpRemaining, EtherExpRemaining;
    private StatusValue _status32, _status34, _status36, _status38, _status7c, _status7e, _status80, _status82, _status84, _status86, _status88, _status8a, _status8c, _status8e, _commands;
    public bool InEncounter { get; private set; }
    public int Status32 { get => _status32.Current(InEncounter); set => _status32.Set(value, InEncounter); }
    public int Status34 { get => _status34.Current(InEncounter); set => _status34.Set(value, InEncounter); }
    public int Status36 { get => _status36.Current(InEncounter); set => _status36.Set(value, InEncounter); }
    public int Status38 { get => _status38.Current(InEncounter); set => _status38.Set(value, InEncounter); }
    public int Status7c { get => _status7c.Current(InEncounter); set => _status7c.Set(value, InEncounter); }
    public int Status7e { get => _status7e.Current(InEncounter); set => _status7e.Set(value, InEncounter); }
    public int Status80 { get => _status80.Current(InEncounter); set => _status80.Set(value, InEncounter); }
    public int Status82 { get => _status82.Current(InEncounter); set => _status82.Set(value, InEncounter); }
    public int Status84 { get => _status84.Current(InEncounter); set => _status84.Set(value, InEncounter); }
    public int Status86 { get => _status86.Current(InEncounter); set => _status86.Set(value, InEncounter); }
    public int Status88 { get => _status88.Current(InEncounter); set => _status88.Set(value, InEncounter); }
    public int Status8a { get => _status8a.Current(InEncounter); set => _status8a.Set(value, InEncounter); }
    public int Status8c { get => _status8c.Current(InEncounter); set => _status8c.Set(value, InEncounter); }
    public int Status8e { get => _status8e.Current(InEncounter); set => _status8e.Set(value, InEncounter); }
    public int CommandsEnabled { get => _commands.Current(InEncounter); set => _commands.Set(value, InEncounter); }
    public int EntityFlags, CommandLoadout, CommandsDefault, KillTracker, StopTicks;
    public int ApPerTurn, ApStock, LearningRate, LearningModifier;
    public int[] Proficiency { get; } = new int[7];
    public int[] StatusTimers { get; } = new int[13];
    /// <summary>The character's Gear: record +0xa0 names one of the campaign's 20 Gear records (<see cref="XenoWorld.Gears"/>,
    /// the one owner; <see cref="XenoWorld.AssignGear"/> binds it). A character outside a campaign, or with none (0xff),
    /// holds a record of its own.</summary>
    public GearState Gear { get; private set; } = new();
    internal void BindGear(GearState gear) => Gear = gear;

    internal void BeginEncounter() { InEncounter = Gear.InEncounter = true; }
    internal void EndEncounter()
    {
        InEncounter = false;Gear.EndEncounter();
        // Guard lasts until this actor's next turn, or until the encounter retires.
        // It must never protect a party member during the opening of the next battle.
        EntityFlags &= ~1;
        _status32.Retire(); _status34.Retire(); _status36.Retire(); _status38.Retire();
        _status7c.Retire(); _status7e.Retire(); _status80.Retire(); _status82.Retire(); _status84.Retire(); _status86.Retire();
        _status88.Retire(); _status8a.Retire(); _status8c.Retire(); _status8e.Retire(); _commands.Retire();
    }
}

/// <summary>Persistent status plus encounter additions/removals. Entering combat copies no condition state.</summary>
internal struct StatusValue
{
    private int _persistent, _added, _removed;
    public readonly int Current(bool inEncounter) => inEncounter ? (_persistent | _added) & ~_removed : _persistent;
    public void Set(int value, bool inEncounter)
    {
        if (inEncounter) { _added = value & ~_persistent; _removed = _persistent & ~value; }
        else _persistent = value;
    }
    public void Retire() { _added = _removed = 0; }
}

public sealed partial class GearState
{
    public int Id = -1;
    public int FrameId = -1;
    public int EngineId;
    public int PrimaryWeaponId;
    public int SecondaryWeaponId;
    public int TertiaryWeaponId;
    public int ArmourId;
    public int WeaponId;
    public int EngineScale;
    public int EngineResponse;
    public int ArmourBonus;
    public int EtherDefenceBonus;
    public int AccessoryWeight;
    public int AbilityFlags;
    public int WeightPenalty;
    public int AccuracyBonus;
    public int PowerBonus;
    public int Attribute4e;
    public int SpecialOptions;
    public int ElementFire;
    public int ElementWater;
    public int ElementWind;
    public int ElementEarth;
    public int Attribute54;
    public int Attribute55;
    public int Attribute56;
    public int Attribute57;
    public int WeaponFlags0;
    public int WeaponFlags1;
    public int WeaponFlags2;
    public int WeaponFlags3;
    public int Weight;
    public int AilmentMask;
    public int EtherDefence;
    public int WeightCapacity;
    private StatusValue _status7c,_status7e,_status80,_status82,_status84,_status86;
    internal bool InEncounter;
    public int Status7e { get=>_status7e.Current(InEncounter);set=>_status7e.Set(value,InEncounter); }
    /// <summary>Gear byte 9ch: the tenths removed from a grazing Gear hit (retail 8009d21c), before part bonuses.</summary>
    public int FrameAttribute9c;
    public int FrameAttribute9d;
    public int FrameAttribute9e;
    public int FrameAttribute9f;
    public int WeaponStatusMask0;
    public int WeaponAccuracy0;
    public int WeaponStatusChance0;
    public int WeaponStatusMask1;
    public int WeaponAccuracy1;
    public int WeaponStatusChance1;
    public int WeaponStatusMask2;
    public int WeaponAccuracy2;
    public int WeaponStatusChance2;
    public int[] Accessories { get; } = new int[3];
    public int[] StatusDurations { get; } = new int[16];
    /// <summary>Gear +0xf: the second gun of a two-gun Gear (5 and 13). The Gear Equip screen pairs ammunition row 3 with it
    /// (801deb98) and the menu recalculation copies it into the linked record (801e40cc). A record saved before it was typed
    /// reads the kernel block's New Game value (<see cref="GearKernelRecords"/>).</summary>
    public int SecondGunId { get => _secondGunId >= 0 ? _secondGunId : _secondGunId = GearKernelRecords.SecondGun(Id, _secondGunId); set => _secondGunId = value; }
    /// <summary>Gear +0x74: the Gear's own power attribute (801e3c2c: +0x3c * (+0x74 + +0x56); the battle initializer 80098460
    /// makes +3f = +74 + +56). No routine writes it, so a record saved before it was typed reads the kernel block's New Game
    /// value (<see cref="GearKernelRecords"/>).</summary>
    public int Attribute74 { get => _attribute74 >= 0 ? _attribute74 : _attribute74 = GearKernelRecords.Attribute74(Id, _attribute74); set => _attribute74 = value; }
    /// <summary>The saved values (-1: absent from the save).</summary>
    internal int SavedSecondGunId => _secondGunId;
    internal int SavedAttribute74 => _attribute74;
    private int _secondGunId = -1, _attribute74 = -1;

    public long Hp, MaxHp, Fuel, MaxFuel;
    public int Agility;
    public int EngineOutput, PowerScale, Armour, PowerTrait0, PowerTrait1, PowerTrait2;
    public int Status7c { get=>_status7c.Current(InEncounter);set=>_status7c.Set(value,InEncounter); }
    public int Status80 { get=>_status80.Current(InEncounter);set=>_status80.Set(value,InEncounter); }
    public int Status82 { get=>_status82.Current(InEncounter);set=>_status82.Set(value,InEncounter); }
    public int Status84 { get=>_status84.Current(InEncounter);set=>_status84.Set(value,InEncounter); }
    public int Status86 { get=>_status86.Current(InEncounter);set=>_status86.Set(value,InEncounter); }
    internal void EndEncounter()
    {
        InEncounter=false;_status7c.Retire();_status7e.Retire();_status80.Retire();_status82.Retire();_status84.Retire();_status86.Retire();
    }
}

/// <summary>
/// 80059196 / 80059194 (gp+26h / gp+24h with gp 80059170; only 8001f530 writes them; 0 in the executable's image): the next
/// column and row of the rotating picture slots that drawing type 0eh's frames take. Kernel state the game keeps between
/// fields and battles; <see cref="XenoWorld.PictureSlots"/> owns it.
/// </summary>
public sealed class RotatingPictureSlots
{
    public int Column, Row;
    /// <summary>8001f530(width): a frame <paramref name="width"/> words wide takes the next column of the strip (300h + column,
    /// 140h + 40h * row); a strip past 40h words moves to the next row (after the third, the first).</summary>
    public (int X, int Y) Take(int width)
    {
        if ((short)(Column + width) > 0x40) { Column = 0; Row = (short)(Row + 1); if (Row >= 3) Row = 0; }
        var place = ((short)(Column + 0x300), (short)((Row << 6) + 0x140));
        Column = (short)(Column + width);
        return place;
    }
}
