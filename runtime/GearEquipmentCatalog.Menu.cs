using System;

namespace Xeno;

/// <summary>
/// The main menu's own Gear recalculation (801e3ecc). It is not the Gear shop's (801d6150): frame, engine and armour are
/// not recomputed and HP and fuel are not clamped; the accessory routine (801e433c) adds each accessory's byte +0x1b into
/// Gear +0x54 and masks the pilot word with 0xfb6f instead of 0xdb7f; the weapon routine (801e4754) is the shop's. A Gear
/// below 7 then mirrors its accessories (and for 4 and 5 its guns) into its linked record and runs the same routines on it.
/// </summary>
public sealed partial class GearEquipmentCatalog
{
    /// <summary>801e3ecc jump table 801c522c: the record each Gear below 7 mirrors into.</summary>
    public static ReadOnlySpan<byte> LinkedGears => [1,15,10,11,12,13,14];
    /// <summary>801e9808 (byte-equal to the shop's 801d70f4): the character whose ability record a Gear's routines use.</summary>
    public static ReadOnlySpan<byte> PilotMap => [0,0,1,2,3,4,5,7,8,6,1,9,3,4,5,0,9,15,15,15];
    public const int Gears=20,ChuChu=7,PatchedGear=9,PatchedPilot=10;

    /// <summary>
    /// 801e9808 as the program reads it: 801e3c2c rewrites entry 9 to 10 once character record 10 has been overwritten
    /// (u16 save+0x22b6 bit 0x1000). The rewrite lives in the loaded program, so it holds until the menu closes.
    /// </summary>
    public static int Pilot(int gear,bool patched) => gear==PatchedGear && patched?PatchedPilot:PilotMap[gear];

    /// <summary>Recovers Gear +0xf and +0x74 for a record saved before they were typed; neither is written by any routine.</summary>
    public void InitializeMenuFields(GearState gear)
    {
        InitializeEquipment(gear);
        if(gear.SecondGunId<0)gear.SecondGunId=_defaults[gear.Id].SecondGun;
        if(gear.Attribute74<0)gear.Attribute74=_defaults[gear.Id].Attribute74;
    }

    /// <summary>
    /// The record of Gear <paramref name="id"/>: the one a character holds, or the spare record nobody holds (created from
    /// the New Game assignment of that Gear the first time something writes it). Two holders cannot be resolved.
    /// </summary>
    public GearState Record(XenoWorld world,int id)
    {
        GearState? held=null;
        for(int character=0;character<MainMenuCatalog.Characters;character++)
        {
            if(!world.Roster.TryGet(character,out var member) || member.Gear.Id!=id)continue;
            if(held!=null)throw new InvalidOperationException($"Two character records hold Gear {id}; the original has one record per Gear.");
            held=member.Gear;
        }
        if(held!=null)return held;
        if(world.SpareGears[id] is not { } spare)
        {
            spare=new GearState {Id=id};InitializeMenuFields(spare);world.SpareGears[id]=spare;
        }
        return spare;
    }

    /// <summary>801e3ecc(T, gear): the Gear's own accessory and weapon routines, then the mirror into its linked record.</summary>
    public void RecalculateMenu(XenoWorld world,GearState gear,bool patched)
    {
        InitializeMenuFields(gear);
        MenuAccessories(gear,world.Roster.Get(Pilot(gear.Id,patched)));MenuWeapons(gear);
        if((uint)gear.Id>=(uint)LinkedGears.Length)return;
        int id=LinkedGears[gear.Id];var linked=Record(world,id);InitializeMenuFields(linked);
        // 801e3f1c..: the three accessory ids, then 801e433c on the linked record.
        gear.Accessories.CopyTo(linked.Accessories,0);
        MenuAccessories(linked,world.Roster.Get(Pilot(id,patched)));
        if(gear.Id==4){linked.WeaponId=gear.WeaponId;MenuWeapons(linked);}
        else if(gear.Id==5){linked.WeaponId=gear.WeaponId;linked.SecondGunId=gear.SecondGunId;linked.PrimaryWeaponId=gear.PrimaryWeaponId;linked.TertiaryWeaponId=gear.TertiaryWeaponId;MenuWeapons(linked);}
    }

    /// <summary>801e433c: the accessory-derived fields, the weight penalty (801e4928) and the pilot's Special Options bit.</summary>
    private void MenuAccessories(GearState gear,CharacterState pilot)
    {
        gear.ArmourBonus=gear.EtherDefenceBonus=gear.AccessoryWeight=gear.AbilityFlags=0;
        gear.AccuracyBonus=gear.PowerBonus=gear.Attribute4e=gear.SpecialOptions=0;
        gear.AilmentMask=gear.ElementFire=gear.ElementWater=gear.ElementWind=gear.ElementEarth=0;
        gear.Attribute54=gear.Attribute55=gear.Attribute56=gear.Attribute57=gear.Status7e=gear.Status82=0;
        Array.Clear(gear.StatusDurations);gear.Status86&=0xf000;
        // 801e444c: the three bits effects 6, 7 and 8 derive (the shop clears 0x2000|0x400|0x80 instead).
        pilot.Abilities2&=0xfb6f;
        foreach(int id in gear.Accessories)
        {
            var part=Accessories[id];
            gear.ArmourBonus=unchecked((ushort)(gear.ArmourBonus+part.Defence));gear.EtherDefenceBonus=unchecked((ushort)(gear.EtherDefenceBonus+part.EtherDefence));
            gear.AccessoryWeight=unchecked((ushort)(gear.AccessoryWeight+part.Weight));gear.AccuracyBonus=unchecked((byte)(gear.AccuracyBonus+part.Accuracy));gear.PowerBonus=unchecked((byte)(gear.PowerBonus+part.Power));
            // 801e44d8: the shop never adds this byte.
            gear.Attribute54=unchecked((byte)(gear.Attribute54+part.EtherAmp));
            gear.ElementFire=unchecked((byte)(gear.ElementFire+part.Fire));gear.ElementWater=unchecked((byte)(gear.ElementWater+part.Water));
            gear.ElementWind=unchecked((byte)(gear.ElementWind+part.Wind));gear.ElementEarth=unchecked((byte)(gear.ElementEarth+part.Earth));
            switch(part.Effect)
            {
                case 1:gear.Status7e|=part.EffectValue;break;
                case 2:gear.Status82|=part.EffectValue;break;
                case 3:gear.Status86|=part.EffectValue;break;
                case 4:
                    gear.AilmentMask|=part.EffectValue;
                    for(int status=0;status<16;status++)if((part.EffectValue&(0x8000>>status))!=0)gear.StatusDurations[status]=unchecked((byte)(gear.StatusDurations[status]+part.Duration));
                    break;
                case 5:gear.SpecialOptions=unchecked((byte)(gear.SpecialOptions+(byte)part.EffectValue));break;
                case 6:if((pilot.Abilities2&0x1800)==0x1800)pilot.Abilities2|=0x400;break;
                case 7:if((pilot.Abilities2&0x300)==0x300)pilot.Abilities2|=0x80;break;
                case 8:if((pilot.Abilities2&0x60)==0x60)pilot.Abilities2|=0x10;break;
                case 9:gear.AbilityFlags|=part.EffectValue;goto case 10;
                case 10:gear.Attribute56=unchecked((byte)(gear.Attribute56+(byte)part.EffectValue));break;
                case 11:gear.Attribute57=unchecked((byte)(gear.Attribute57+(byte)part.EffectValue));break;
            }
        }
        gear.WeightPenalty=unchecked((byte)Math.Max(0,(gear.AccessoryWeight/120-gear.WeightCapacity)/2));
        // 801e46d0: Special Options set the pilot's bit; only the Gear the pilot holds (+0xa0) may clear it.
        if(gear.SpecialOptions!=0)pilot.GearCommandFlags|=0x8000;else if(pilot.Gear.Id==gear.Id)pilot.GearCommandFlags&=0x7fff;
    }

    /// <summary>801e4754 (byte-equal to the shop's 801d6738): the weapon words; Gears 5 and 13 take three of them.</summary>
    private void MenuWeapons(GearState gear)
    {
        var weapon=Weapons[gear.WeaponId];gear.PowerTrait0=weapon.PowerTrait;gear.WeaponStatusMask0=weapon.StatusMask;gear.WeaponAccuracy0=weapon.Accuracy;gear.WeaponStatusChance0=weapon.StatusChance;
        gear.WeaponFlags0=(byte)weapon.Flags;gear.WeaponFlags1=(byte)(weapon.Flags>>8);gear.WeaponFlags2=(byte)(weapon.Flags>>16);gear.WeaponFlags3=(byte)(weapon.Flags>>24);
        if(weapon.StatusChance==100)gear.Status86=(gear.Status86&0xfff)|weapon.StatusMask;
        if(gear.Id is 5 or 13)
        {
            weapon=Weapons[gear.PrimaryWeaponId];gear.PowerTrait0=weapon.PowerTrait;gear.WeaponStatusMask0=weapon.StatusMask;gear.WeaponAccuracy0=weapon.Accuracy;gear.WeaponStatusChance0=weapon.StatusChance;gear.WeaponFlags1=(byte)(weapon.Flags>>8);
            weapon=Weapons[gear.SecondaryWeaponId];gear.PowerTrait1=weapon.PowerTrait;gear.WeaponStatusMask1=weapon.StatusMask;gear.WeaponAccuracy1=weapon.Accuracy;gear.WeaponStatusChance1=weapon.StatusChance;gear.WeaponFlags2=(byte)(weapon.Flags>>16);
            weapon=Weapons[gear.TertiaryWeaponId];gear.PowerTrait2=weapon.PowerTrait;gear.WeaponStatusMask2=weapon.StatusMask;gear.WeaponAccuracy2=weapon.Accuracy;gear.WeaponStatusChance2=weapon.StatusChance;gear.WeaponFlags3=(byte)(weapon.Flags>>24);
        }
    }
}

/// <summary>The Gear page's values (801e3c2c into T+0x9c..0xb6); the screen shows the six rows 801dfe2c copies to T+0xb8.</summary>
public readonly record struct GearDisplayStats(long Hp,long MaxHp,int Defence,int EtherDefence,int Weight,int Fuel,int MaxFuel,int Attack,int Response,int Agility,int EtherAmp);

public static class GearMenuRules
{
    /// <summary>
    /// 801e3c2c(T, gear): with u16 save+0x22b6 bit 0x1000 the program's pilot table maps Gear 9 to character 10 from now on.
    /// Gear 7 is first rebuilt from character 7 (HP x50, attack, defence x12, ether defence x6, agility). Sums are the
    /// original widths: halfwords for defence, ether defence, weight and attack, bytes for response, agility and EthAmp.
    /// </summary>
    public static GearDisplayStats Display(XenoWorld world,GearState gear,ref bool patched)
    {
        if((world.RecordOverwrites&0x1000)!=0)patched=true;
        if(gear.Id==GearEquipmentCatalog.ChuChu)
        {
            var chuchu=world.Roster.Get(GearEquipmentCatalog.ChuChu);
            gear.Hp=chuchu.Hp*50;gear.MaxHp=chuchu.MaxHp*50;gear.EngineOutput=(chuchu.Attack+chuchu.AttackBonus)&0xff;
            gear.Armour=(chuchu.Defence+chuchu.DefenceBonus)*12&0xffff;gear.EtherDefence=(chuchu.EtherDefence+chuchu.EtherDefenceBonus)*6&0xffff;gear.Agility=(chuchu.Agility+chuchu.AgilityBonus)&0xff;
        }
        var pilot=world.Roster.Get(GearEquipmentCatalog.Pilot(gear.Id,patched));
        int basis=gear.Id is 5 or 13?(gear.PowerTrait0+gear.PowerTrait2)*6/10:gear.PowerTrait0;
        return new(gear.Hp,gear.MaxHp,(gear.Armour+gear.ArmourBonus)&0xffff,(pilot.EtherDefence+pilot.EtherDefenceBonus+gear.EtherDefenceBonus+gear.EtherDefence)&0xffff,
            (gear.Weight+gear.AccessoryWeight)&0xffff,(int)gear.Fuel,(int)gear.MaxFuel,(gear.EngineOutput*(gear.Attribute74+gear.Attribute56)+basis)&0xffff,
            (gear.FrameAttribute9f+gear.PowerBonus)&0xff,(gear.Agility-gear.WeightPenalty)&0xff,(gear.FrameAttribute9e+gear.Attribute54)&0xff);
    }
}
