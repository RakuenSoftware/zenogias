// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno.Tests;

public static partial class GearPlayer
{
    /// <summary>
    /// --gear-tactics: the Gear turn as a player plans it over a long fight from what the screen has shown so far.
    /// <list type="bullet">
    /// <item>Deathblow tier: each tier with a learned record is tried once; afterwards the pilot aims at the tier whose
    /// displayed results give the most damage per turn spent on it ((Deathblow + the basics that built its levels) /
    /// (tier + 1) turns: a tier-t Deathblow leaves the latched level minus t, 8009c4b4), building levels with basic attacks
    /// until the latched level reaches it, instead of spending every level as soon as it exists.</item>
    /// <item>Bank (--gear-bank only): a pilot whose level ceiling is above the aimed tier opens it only at twice the tier (at most the ceiling),
    /// so one Deathblow stays ready at the same Deathblow-every-other-turn rate; once the enemies have shown recovery numbers
    /// before each of the pilot's last two turns (they heal every round: the window to finish them) the bank is spent.</item>
    /// <item>Fuel: a level is built only while the tank also holds the aimed Deathblow's opening and record fuel and the
    /// Booster's fee for the turns until then; otherwise the strongest tier the latched level already opens is spent, and a
    /// tank that cannot pay the next Deathblow Charges (80082d84) with the Booster stopped.</item>
    /// <item>Booster stays off below <see cref="BoosterReserve"/> of the tank, so the fee (a fiftieth of the tank after each
    /// boosted turn, 8009aeb4) never eats the fuel the Deathblows need.</item>
    /// </list>
    /// Nothing is read that the screen does not show: the damage and heal numbers (BattleDamageDisplays), the fuel gauge,
    /// the attack level and the ring's commands.</summary>
    public static bool Tactics;
    /// <summary>--gear-bank (with --gear-tactics): keep the aimed tier's levels banked (see Tactics). Off by default: in the
    /// 495.1 rehearsals it helped Elly-40/45 parties and cost one of eight Elly-55 seeds, so it is not a proven gain.</summary>
    public static bool Bank;
    /// <summary>The share of the tank under which --gear-tactics no longer turns the Booster on (default 0.4).</summary>
    public static double BoosterReserve = 0.4;

    public sealed partial class Feedback
    {
        // Per party slot and damage record: the sum of the numbers shown and the actions that showed them.
        private readonly long[,] _dealt = new long[3, 64];
        private readonly int[,] _actions = new int[3, 64];
        private readonly long[] _lastAction = new long[3];
        /// <summary>The largest single number an enemy action has shown on a party Gear this encounter.</summary>
        public int MaxPartyHit { get; private set; }
        /// <summary>Displayed damage and recovery numbers on the enemies, this encounter.</summary>
        public long EnemyDamage { get; private set; }
        public long EnemyRecovered { get; private set; }
        /// <summary>The most recent displayed self-damage an enemy dealt to itself, and the largest hit a party member dealt.</summary>
        public int LastEnemySelfHit { get; private set; }
        public int MaxPlayerHit { get; private set; }
        /// <summary>True when a foe has both damaged itself and recovered more than our hits dealt, until its last self-damage
        /// drops within one seen party hit (so Charge waits out self-halving instead of feeding counter-heals).</summary>
        public bool HoldForSelfDrain => LastEnemySelfHit > 0 && EnemyRecovered >= 10000 && EnemyRecovered > EnemyDamage && (MaxPlayerHit <= 0 || LastEnemySelfHit > MaxPlayerHit);

        // Per party slot: the enemies' shown recovery total at the start of its last two turns, and whether the enemies showed
        // recovery in both of the intervals before this turn (a sustained heal: the burst window).
        private readonly long[] _recoveredAt = new long[3], _recoveredBefore = new long[3], _turnSeen = new long[3];
        private readonly bool[] _burst = new bool[3];
        /// <summary>True while the enemies have shown recovery numbers before each of this pilot's last two turns: the enemy is
        /// healing every round, so a banked attack level is spent at once instead of being kept.</summary>
        public bool Burst(int slot) => (uint)slot < 3 && _burst[slot];

        private void TrackTurn(BattleState state)
        {
            int slot = state.Cycle.Slot;
            if ((uint)slot >= 3 || state.Cycle.Requested == _turnSeen[slot] || state.Cycle.Requested == state.Cycle.Completed) return;
            _turnSeen[slot] = state.Cycle.Requested;
            _burst[slot] = EnemyRecovered > _recoveredAt[slot] && _recoveredAt[slot] > _recoveredBefore[slot];
            _recoveredBefore[slot] = _recoveredAt[slot]; _recoveredAt[slot] = EnemyRecovered;
        }

        private readonly int[] _selfRepair = new int[3];
        /// <summary>The largest recovery a party Gear's own action has shown on itself this encounter (0 = none seen).</summary>
        public int SelfRepair(int slot) => (uint)slot < 3 ? _selfRepair[slot] : 0;

        private void ResetTally()
        {
            Array.Clear(_recoveredAt); Array.Clear(_recoveredBefore); Array.Fill(_turnSeen, -1); Array.Clear(_burst);
            Array.Clear(_selfRepair); Array.Clear(_dealt); Array.Clear(_actions); Array.Fill(_lastAction, -1); MaxPartyHit = 0; EnemyDamage = EnemyRecovered = 0; LastEnemySelfHit = MaxPlayerHit = 0;
        }

        private void Tally(BattleState state, int slot, int kind, int amount)
        {
            var queue = state.Queue; var actor = queue.Actor;
            if (actor == null) return;
            if (slot < 3)
            {
                // An enemy action's number on a party Gear (kind 0 = damage); a party Gear's own recovery number (kind 2).
                if (actor.Slot >= 3 && kind == 0 && state[slot].Mounted) MaxPartyHit = Math.Max(MaxPartyHit, amount);
                if (actor.Slot == slot && kind == 2 && state[slot].Mounted) _selfRepair[slot] = Math.Max(_selfRepair[slot], amount);
                return;
            }
            if (kind == 0)
            {
                if (actor.Slot >= 3) { if (amount > 0) LastEnemySelfHit = amount; }
                else { EnemyDamage += amount; if (amount > MaxPlayerHit) MaxPlayerHit = amount; }
            }
            else if (kind == 2) EnemyRecovered += amount;
            if (actor.Slot >= 3 || !actor.Mounted || kind != 0 || queue.Program != BattleProgram.PlayerAttack || queue.Playback.Phase != Wol.Engine.Combat.SequencePhase.Playing) return;
            var current = queue.Playback.Current;
            if (current.Kind != BattleActionKind.Attack || (uint)current.DamageRecord >= 64) return;
            int record = current.DamageRecord; long action = queue.Requested * 64 + queue.Playback.Index;
            _dealt[actor.Slot, record] += amount;
            if (_lastAction[actor.Slot] != action) { _lastAction[actor.Slot] = action; _actions[actor.Slot, record]++; }
        }

        /// <summary>The mean number one action of this damage record has shown, or -1 when it has not been seen.</summary>
        public double Dealt(int slot, int damageRecord) =>
            (uint)slot < 3 && (uint)damageRecord < 64 && _actions[slot, damageRecord] > 0 ? _dealt[slot, damageRecord] / (double)_actions[slot, damageRecord] : -1;
    }

    /// <summary>The strongest learned, installed record of a Deathblow tier (1..3) the tank can open now, else -1.</summary>
    private static int TierRecord(ReadOnlySpan<BattleGearAttack> table, int learned, long fuel, int tier)
    {
        if (table.Length != 15 || tier is < 1 or > 3) return -1;
        for (int strength = 3; strength >= 1; strength--)
        {
            int record = 3 + (tier - 1) * 3 + strength - 1;
            if ((learned & (0x8000 >> record)) != 0 && table[record].Installed && fuel >= table[tier - 1].Fuel + table[record].Fuel) return record;
        }
        return -1;
    }

    /// <summary>The learned record a tier would use whatever the fuel (for the plan), else -1.</summary>
    private static int TierRecord(ReadOnlySpan<BattleGearAttack> table, int learned, int tier) => TierRecord(table, learned, long.MaxValue / 2, tier);

    /// <summary>
    /// The tier a --gear-tactics pilot builds towards: an untried learned tier first (lowest first, so each is seen once),
    /// then the tier with the best displayed damage per turn. 0 when the pilot has no learned Deathblow.
    /// </summary>
    public static int AimTier(BattleEncounter encounter, BattleParticipant actor, Feedback? feedback)
    {
        var table = encounter.GearAttacks; int learned = actor.Character.Abilities2;
        if (table.Length != 15) return 0;
        double basic = 0;
        if (feedback != null) for (int record = 0; record < 3; record++) basic = Math.Max(basic, feedback.Dealt(actor.Slot, table[record].DamageRecord));
        int aim = 0; double best = -1;
        for (int tier = 1; tier <= Math.Min(3, actor.MaxAttackLevel); tier++)
        {
            int record = TierRecord(table, learned, tier); if (record < 0) continue;
            double seen = feedback?.Dealt(actor.Slot, table[record].DamageRecord) ?? -1;
            if (seen < 0) return tier;
            double rate = (seen + tier * Math.Max(0, basic)) / (tier + 1);
            if (rate > best) { best = rate; aim = tier; }
        }
        return aim;
    }

    /// <summary>The fuel a pilot needs from now to the aimed Deathblow at <paramref name="target"/> levels: the basics that build
    /// the missing levels, the opening and the record, and the Booster's fee for each of those turns while it runs.</summary>
    private static long FuelToDeathblow(BattleEncounter encounter, BattleParticipant actor, int aim, int level, int target)
    {
        var table = encounter.GearAttacks; var gear = actor.Character.Gear;
        int record = TierRecord(table, actor.Character.Abilities2, aim); if (record < 0) return 0;
        int builds = Math.Max(0, target - level);
        long fee = (gear.Status80 & 0x8000) != 0 ? gear.MaxFuel / 50 : 0;
        return builds * (table[0].Fuel + fee) + table[aim - 1].Fuel + table[record].Fuel + fee;
    }

    /// <summary>The attack-page opening a --gear-tactics pilot presses (a tier 1..3), 0 for a basic attack, -1 for Charge.</summary>
    private static int TacticalOpening(BattleEncounter encounter, BattleParticipant actor, Feedback? feedback, long fuel)
    {
        if (feedback?.HoldForSelfDrain == true) return -1;
        var state = encounter.State; var table = encounter.GearAttacks; int learned = actor.Character.Abilities2;
        int level = Math.Min(state.GearTurnLevel, 3), aim = AimTier(encounter, actor, feedback);
        // No learned Deathblow: the basic attacks run until the tank no longer holds a weak attack and the first Deathblow's fuel.
        if (aim == 0) return table.Length == 15 && fuel < table[0].Fuel + table[3].Fuel ? -1 : 0;
        // A pilot whose ceiling is above the aimed tier keeps that tier's levels banked (opens only at aim + aim, at most the
        // ceiling): the same Deathblow every other turn, with one more ready for the enemy's healing phase, when it is spent.
        int open = !Bank || feedback?.Burst(actor.Slot) == true ? aim : Math.Max(aim, Math.Min(actor.MaxAttackLevel, 2 * aim));
        bool affordable = TierRecord(table, learned, fuel, aim) >= 0;
        if (level >= open && affordable) return aim;
        // Not there yet: build a level while the tank also covers the Deathblow it is for; a tank that cannot pay for the bank
        // spends what the aimed tier already has.
        if (level < open && fuel >= FuelToDeathblow(encounter, actor, aim, level, open)) return 0;
        if (level >= aim && affordable) return aim;
        // The aimed tier is out of reach: spend what the latched level opens now, else Charge.
        for (int tier = Math.Min(level, 3); tier >= 1; tier--) if (TierRecord(table, learned, fuel, tier) >= 0) return tier;
        return -1;
    }
}
