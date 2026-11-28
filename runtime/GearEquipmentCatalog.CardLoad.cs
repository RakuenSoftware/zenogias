// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

/// <summary>
/// The card load's own Gear step (801e4d10, menu program 801c5000, from 801cb294). After copying a Gear record's kept bytes
/// (+0x00..+0x28 and +0x5c) it runs, for every one of the 20 records in order: the frame routine 801e41c0 (HP and max HP
/// = the frame's +4, agility +0x98 = frame byte 0x14, +0x9e / +0x9d / +0x9f = bytes 0x15 / 0x16 / 0x17; the frame's
/// weight is not written), the armour routine 801e4258 (+0x70 / +0x72 = the armour's +8 / +0xa), the engine routine
/// 801e42ac (+0x3a max fuel = engine +6, +0x3c / +0x3d = bytes 0xc / 0xd, +0x3e and +0x3f = byte 0xe, fuel clamped) and
/// the main menu's accessory routine 801e433c (<see cref="MenuAccessories"/>: the accessory sums including the Ether
/// amplifier byte +0x1b into +0x54 at 801e44d8, the pilot of 801e9808 as the freshly loaded program holds it, the weight
/// penalty 801e4928 from the +0x75 the record held before the load). The weapon routine is not run: the weapon words lie in
/// the kept bytes. Then the card's +0x38 (fuel), +0x60 (HP), +0x99, +0x74 and +0x75 are stored (801e4ebc..801e4ef4).
/// It is not the Gear shop's recalculation (801d6150, <see cref="Recalculate"/>), which drops the Ether amplifier, rewrites
/// the frame's weight and the weapon words, masks the pilot's word with 0xdb7f and recalculates held Gears only.
/// </summary>
public sealed partial class GearEquipmentCatalog
{
    /// <summary>801e4d10's routines on Gear record <paramref name="id"/> of the campaign loaded from a card, with
    /// <paramref name="pilot"/> the character 801e9808 names (its ability word +4 and command word +0x1a change) and
    /// <paramref name="capacityBefore"/> the +0x75 the record held before the card's bytes were stored.</summary>
    public void RecalculateCardLoad(XenoWorld world,int id,CharacterState pilot,int capacityBefore)
    {
        var gear=world.GearRecord(id,InitializeMenuFields);InitializeMenuFields(gear);
        long hp=gear.Hp,fuel=gear.Fuel;int capacity=gear.WeightCapacity;
        // 801e41c0.
        var frame=Frames[gear.FrameId];gear.Hp=gear.MaxHp=frame.MaxHp;gear.Agility=frame.Agility;
        gear.FrameAttribute9e=frame.Attribute9e;gear.FrameAttribute9d=frame.Attribute9d;gear.FrameAttribute9f=frame.Attribute9f;
        // 801e4258.
        var armour=Armour[gear.ArmourId];gear.Armour=armour.Defence;gear.EtherDefence=armour.EtherDefence;
        // 801e42ac.
        var engine=Engines[gear.EngineId];gear.MaxFuel=engine.MaxFuel;gear.EngineOutput=engine.Output;gear.EngineScale=engine.Scale;
        gear.EngineResponse=gear.PowerScale=engine.Response;
        // 801e433c, its weight penalty (801e4928) reading the +0x75 the card has not yet stored.
        gear.WeightCapacity=capacityBefore;
        MenuAccessories(gear,pilot);
        // 801e4ebc..801e4ef4: the card's fuel, HP and capacity (+0x74 and +0x99 are not touched by the routines).
        gear.Fuel=fuel;gear.Hp=hp;gear.WeightCapacity=capacity;
    }
}
