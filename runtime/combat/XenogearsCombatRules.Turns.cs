using System;
using Wol.Engine.Combat;

namespace Xeno.Combat;

/// <summary>The turn kinds of the battle loop's turn routine 80071b94: skipped turns, the automatic turn and the guard.</summary>
public sealed partial class XenogearsCombatRules
{
    /// <summary>
    /// 80071b94, after the status expiry 80099890: the combatant's entity (800ccce8 + slot*170h) decides how its turn
    /// plays. Entity +7ch &amp; 2080h or +80h &amp; 1000h: no turn (party 80072058..80072084 -> 800720f8, enemy
    /// 80071db0..80071de8 -> 80071e0c); otherwise a party member with +80h &amp; 2000h has the automatic turn 80080c94
    /// (80072084..800720a0), any other its command phase 80080160. The enemy's routine 800799c8 still decides first
    /// (80071ca8) and only its plan's playback 80079778 is skipped.
    /// </summary>
    public static TurnKind TurnKindOf(BattleParticipant participant)
    {
        var entity = participant.Character;
        if ((entity.Status7c & 0x2080) != 0 || (entity.Status80 & 0x1000) != 0) return TurnKind.Skipped;
        return participant.Slot < 3 && (entity.Status80 & 0x2000) != 0 ? TurnKind.Automatic : TurnKind.Command;
    }

    /// <summary>
    /// The guard 8009aa44(slot): the last attack's record index 800d2caah (block +5fc2h) = 0; entity +15ah |= 1 (the
    /// defending bit the hit rolls read); a mounted fighter whose Gear has passive bit 10h (+126h) sheds Gear +7ch bits
    /// 1b0h (+120h &amp;= fe4fh) and the pilot's +7ch bit 1000h; at Gear level 4 (800d2c34) the message byte 800d2cafh
    /// becomes 3dh. Defend (80081538), the Charge (80082d84) and the automatic turn's fallback (800810bc) call it.
    /// </summary>
    internal static void Guard(BattleState battle, BattleParticipant actor)
    {
        var entity = actor.Character;
        battle.LastAttack = battle.LastAttack with { Record = 0 };
        entity.EntityFlags = (entity.EntityFlags | 1) & 255;
        if (actor.Mounted && (entity.Gear.Status82 & 0x10) != 0) { entity.Gear.Status7c &= 0xfe4f; entity.Status7c &= 0xefff; }
        if (battle.GearTurnLevel == 4) battle.ConditionMessage = 0x3d;
    }

    /// <summary>800810bc..800810e4: the automatic turn found nothing to do; it guards, the phase no longer counts (+2eah = 0)
    /// and closes (+2deh = 1).</summary>
    private static void AutomaticGuard(BattleState battle, BattleParticipant actor)
    {
        Guard(battle, actor);
        battle.Controls.CommandCounts = false; battle.Controls.Automatic.Guarded = true; battle.Cycle.Completed = battle.Cycle.Requested;
    }

    /// <summary>
    /// The Ether 8009bac4 may pick, by the fighter's command loadout (entity +56h; jump table 800704a0, cases
    /// 8009bbc4..8009bc0c): the mask of ability bits it allows and the count its roll draws from.
    /// </summary>
    private static readonly (int Mask, int Count)[] AutomaticEthers =
    [
        (0xc000, 2), (0xf000, 4), (0xbfe0, 11), (0xc3c0, 10), (0xdf80, 10), (0x1000, 4), (0xf000, 4), (0xe000, 3), (0xc000, 2), (0xbfe0, 11), (0xf000, 4),
    ];

    /// <summary>
    /// 80080c94 up to its command switch (80080e1c): +2eah = 1 (80080ce8), the defending bit cleared (8009ab00), the command
    /// chosen (8009bac4), for an attack or an Ether a random target (80080d38..80080db0), and that target becomes the
    /// current one (+3ch, 80080de8) for every command. A guard (command 0 or any other the switch does not name) closes
    /// the phase at once; an attack waits for the encounter's plan, an Ether for <see cref="PayAutomaticEther"/>.
    /// </summary>
    private CommandResult ChooseAutomaticCommand(XenoWorld world, BattleState battle, BattleParticipant? actor)
    {
        if (actor == null || (uint)actor.Slot >= 3 || !ReferenceEquals(battle[actor.Slot], actor) || !actor.Filled) return new(false, "80080c94: the automatic turn has no party fighter.");
        var choice = battle.Controls.Automatic; var entity = actor.Character;
        battle.Controls.CommandCounts = true; choice.Guarded = false;
        entity.EntityFlags &= 0xfe;
        var chosen = ChooseAutomatic(world, battle, actor); if (!chosen.Succeeded) return chosen;
        if (choice.Kind is 1 or 2)
        {
            Span<int> targets = stackalloc int[BattleState.SlotCount]; targets.Fill(0xff); int count = 0;
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var eligible = AutomaticTargetEligible(battle, actor, slot); if (eligible < 0) return new(false, $"80083ff4: the row table [800d3364] + 140h has no entry for rows {actor.Row} / {battle[slot].Row}.");
                if (eligible != 0) targets[count++] = slot;
            }
            // 80080d78..80080dac: index 8001bd40(0, 10) of the list until it names a combatant other than the actor; the
            // byte 800c3e2c takes every draw. Retail loops for ever when no one else qualifies.
            for (int draws = 0; ; draws++)
            {
                if (draws >= 4096) return new(false, "80080d78: the automatic turn's target loop has no eligible combatant besides the actor (retail loops for ever).");
                int target = targets[world.RandomRange(0, 10)];
                if (target == 0xff || target == actor.Slot) continue;
                battle.SelectedTarget = target; break;
            }
        }
        choice.Target = battle.SelectedTarget; actor.CurrentTarget = battle.SelectedTarget;
        battle.Controls.CameraActor = actor.Slot; battle.Controls.CameraTarget = battle.SelectedTarget; battle.Controls.TargetMask = 0;
        if (choice.Kind is not (1 or 2 or 4)) AutomaticGuard(battle, actor);
        return CommandResult.Success;
    }

    /// <summary>
    /// 8009bac4(slot, out, [800c3eac] + slot*40h + 2ah). A Gear always attacks. On foot: 10% the Gear (when command bit
    /// 100h is enabled and the slot's halfword is 0), then 25% an Ether (command bit 20h enabled): a random bit of the
    /// loadout's mask, taken when the character has learned it (ability word 1, 8006ecf6 + loadout*20h); loadout 8 then
    /// guards; any other attacks with strength 0 (48%), 1 (32%) or 2 (20%).
    /// </summary>
    private static CommandResult ChooseAutomatic(XenoWorld world, BattleState battle, BattleParticipant actor)
    {
        var choice = battle.Controls.Automatic; var entity = actor.Character; choice.Ability = 0;
        if (!actor.Mounted)
        {
            if (world.NextRandom() % 100 < 10 && (entity.CommandsEnabled & 0x100) == 0)
                return new(false, "8009bb80: the automatic turn rolled the Gear (command 4, 800826cc) with the Gear command enabled; the slot's halfword [800c3eac] + slot*40h + 2ah that allows it and the boarding command are not modelled.");
            int loadout = entity.CommandLoadout;
            if (world.NextRandom() % 100 < 25 && (entity.CommandsEnabled & 0x20) == 0)
            {
                if ((uint)loadout >= AutomaticEthers.Length) return new(false, $"8009bba0: command loadout {loadout} is outside the Ether table 800704a0 (retail divides by an unset register).");
                var (mask, count) = AutomaticEthers[loadout];
                choice.Kind = 2; int bit = world.NextRandom() % count;
                if (!world.Roster.TryGet(loadout, out var record)) return new(false, $"8009bc94: character {loadout}'s ability record (8006ecf4 + {loadout}*20h) is not in the roster.");
                if ((record.Abilities1 & (0x8000 >> bit) & mask) != 0) { choice.Ability = bit; return CommandResult.Success; }
            }
            if (loadout == 8) { choice.Kind = 0; return CommandResult.Success; }
        }
        choice.Kind = 1;
        choice.Ability = world.NextRandom() % 100 < 80 ? (world.NextRandom() % 100 < 60 ? 0 : 1) : 2;
        return CommandResult.Success;
    }

    /// <summary>
    /// 80083ff4(actor, slot): filled (800d2dcc), placement byte 0 (800c3eb7), and a mounted slot's Gear +7ch (+120h), an
    /// on-foot slot's route from the actor's row open ([800d3364] + 140h + actor row*40h + row*8 = 0) and entity +7ch,
    /// without bits c001h. 1 eligible, 0 not, -1 for a row outside the four on-foot rows the table holds.
    /// </summary>
    private static int AutomaticTargetEligible(BattleState battle, BattleParticipant actor, int slot)
    {
        var target = battle[slot];
        if (!target.Filled || target.HiddenState != 0) return 0;
        if (target.Mounted) return (target.Character.Gear.Status7c & 0xc001) == 0 ? 1 : 0;
        if ((uint)actor.Row >= 4 || (uint)target.Row >= 4) return -1;
        if (!battle.AccessibleRows[actor.Row, target.Row]) return 0;
        return (target.Character.Status7c & 0xc001) == 0 ? 1 : 0;
    }

    /// <summary>
    /// 80081004..80081094: the Ether chosen (ability n is record 16h + n of the slot's bank) costs the record's byte 13h
    /// (<paramref name="arguments"/>.Power). With less EP (entity +50h) than that the turn guards; otherwise the EP is
    /// spent, +2e6h = n and 8008add0 casts it (the encounter queues it).
    /// </summary>
    private static CommandResult PayAutomaticEther(BattleState battle, in CombatCommand arguments)
    {
        var actor = arguments.Attacker; var choice = battle.Controls.Automatic;
        if (actor == null || (uint)actor.Slot >= 3 || !ReferenceEquals(battle[actor.Slot], actor) || !actor.Filled || choice.Kind != 2 || choice.Guarded || (uint)arguments.Power > 255)
            return new(false, "80081004: no automatic Ether is waiting for its cost.");
        var entity = actor.Character; int ep = unchecked((ushort)entity.Ep);
        if (ep < arguments.Power) { AutomaticGuard(battle, actor); return CommandResult.Success; }
        entity.Ep = (ep - arguments.Power) & 0xffff;
        return CommandResult.Success;
    }
}
