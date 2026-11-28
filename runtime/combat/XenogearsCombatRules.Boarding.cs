// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

/// <summary>The battle command that calls a party member's Gear (800826cc), up to its drawing.</summary>
public sealed partial class XenogearsCombatRules
{
    /// <summary>
    /// 800826cc(slot) before the drawing 800baf48: 80088490 places the Gear on a party Gear row
    /// (<see cref="BattleState.PlaceGear"/>), then 8009aefc(slot): the last attack's record 800d2caah (block +5fc2h) = 0;
    /// the pilot's entity +7ch, +84h, +88h and +8ch are cleared and +80h keeps only bit 2000h; for command loadout 7
    /// 8009b104 makes the Gear's HP (+104h) and maximum HP (+108h) fifty times the pilot's +4ch / +4eh, both capped at 99999
    /// only when the maximum exceeds it;
    /// for loadout 3 bit 20h of +80h is cleared on the entities of slots 3..10.
    /// </summary>
    private static CommandResult PrepareBoarding(BattleState battle, BattleParticipant? actor)
    {
        if (actor == null || (uint)actor.Slot >= 3 || !ReferenceEquals(battle[actor.Slot], actor) || !actor.Filled || actor.Mounted)
            return new(false, "800826cc: the Gear is called for a party member on foot.");
        if (actor.Character.Gear.Id < 0) return new(false, $"800826cc: character {actor.Character.Id} has no Gear (entity +a0h = ffh) to call.");
        var placed = battle.PlaceGear(actor.Slot); if (!placed.Succeeded) return placed;
        var entity = actor.Character;
        battle.LastAttack = battle.LastAttack with { Record = 0 };
        entity.Status7c = 0; entity.Status84 = 0; entity.Status88 = 0; entity.Status8c = 0; entity.Status80 &= 0x2000;
        if (entity.CommandLoadout == 7)
        {
            long hp = (entity.Hp & 0xffff) * 50, maximum = (entity.CombatMaxHp & 0xffff) * 50;
            // 8009b14c: only a maximum above 99999 caps both; otherwise the HP is taken uncapped.
            if (maximum > 99999) { entity.Gear.Hp = Math.Min(99999, hp); entity.Gear.MaxHp = 99999; }
            else { entity.Gear.Hp = hp; entity.Gear.MaxHp = maximum; }
        }
        if (entity.CommandLoadout == 3)
            for (int slot = 3; slot < BattleState.SlotCount; slot++) if (battle[slot].Filled) battle[slot].Character.Status80 &= 0xffdf;
        return CommandResult.Success;
    }

    /// <summary>
    /// Battle setup 80097d5c, per party slot (800986cc..800987b8), after the part fold 8009824c..800982d0: an entity of command
    /// loadout 7 (800c3e00 +56h) has its Gear (800d2d6c = entity +a4h) rebuilt from the entity, on foot or mounted: HP (+60h)
    /// and maximum HP (+64h) fifty times +4ch / +4eh (no cap), engine output (+3ch) the attack byte +58h, armour (+70h) twelve
    /// times the defence byte +59h, ether defence (+72h) six times +5ch, agility (+98h) the byte +5ah, and +7eh |= 3c4h
    /// (13c4h when the entity's +82h has 2000h). The overwrite replaces the folded +70h / +72h / +98h (<see cref="FoldsGearParts"/>).
    /// </summary>
    internal static void RebuildLoadoutSevenGear(CharacterState entity)
    {
        var gear = entity.Gear;
        gear.Hp = (entity.Hp & 0xffff) * 50; gear.MaxHp = (entity.CombatMaxHp & 0xffff) * 50;
        gear.EngineOutput = entity.CombatAttack & 0xff;
        gear.Armour = (entity.CombatDefence & 0xff) * 12 & 0xffff; gear.EtherDefence = (entity.CombatEtherDefence & 0xff) * 6 & 0xffff;
        gear.Agility = entity.CombatAgility & 0xff;
        gear.Status7e |= (entity.Status82 & 0x2000) != 0 ? 0x13c4 : 0x3c4;
    }

    /// <summary>
    /// The return handlers 8009be0c (8009bea4..8009beec) and 801e2888 (801e2914..801e2968): a command-loadout-7 fighter whose
    /// entity +15ah has 80h (mounted) takes its Gear's HP back as ((+104h) + 1) / 50 into +4ch, 1 when that is 0, before the
    /// record clamps. Gear 7 itself is never written back (8009bf94..8009bfb8).
    /// </summary>
    internal static void ReturnLoadoutSevenHp(BattleParticipant participant)
    {
        var entity = participant.Character;
        if (entity.CommandLoadout != 7 || !participant.Mounted) return;
        long hp = (unchecked((uint)entity.Gear.Hp + 1u) / 50) & 0xffff;
        entity.Hp = hp == 0 ? 1 : hp;
    }

    /// <summary>
    /// 800802c0..800804e8 (the command phase 80080160): the slot's command table (<see cref="BattleParticipant.CommandTable"/>),
    /// entry i = 800c3234[i] (8000h &gt;&gt; i) &amp; entity +7ah, then by the battle's character byte (800d2d24[slot]):
    /// character 7 mounted (800d32a1) has entries 4 (800c323c) and 13 (800c324e) set; character 4 has entry 0 set when the
    /// loaded-ammunition byte of its first weapon is 0 and entry 2 when that of its third is (<see cref="XenoWorld.AmmunitionByte"/>):
    /// on foot the record's +6fh / +72h (8006db9f / 8006dba2, <see cref="CharacterState.Ammunition"/> 0 and 3) at save
    /// +0x2286 + id (8006f8ba), mounted the Gear's +4 / +7 (8006dfb0 / 8006dfb3 + Gear * a4h by the record's +a0h) at save
    /// +0x22b6 + id (8006f8ea).
    /// </summary>
    public static int CommandTable(XenoWorld world, BattleParticipant participant)
    {
        var c = participant.Character; int table = c.CommandsEnabled & 0xffff;
        if (c.Id == 7 && participant.Mounted) table |= 0x8000 >> 4 | 0x8000 >> 13;
        if (c.Id == 4)
        {
            int bank = participant.Mounted ? 0x22b6 : 0x2286;
            int first = participant.Mounted ? c.Gear.PrimaryWeaponId : c.Ammunition[0], third = participant.Mounted ? c.Gear.TertiaryWeaponId : c.Ammunition[3];
            if (world.AmmunitionByte(bank + (first & 0xff)) == 0) table |= 0x8000;
            if (world.AmmunitionByte(bank + (third & 0xff)) == 0) table |= 0x8000 >> 2;
        }
        return table;
    }
}
