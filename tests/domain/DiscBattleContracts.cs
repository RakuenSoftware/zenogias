using System;
using System.Globalization;
using System.Linq;
using Wol.Engine.Combat;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// A battle built from the disc at load time (--disc-battle=F.B[:JOIN] with --battle-image=disc1.bin): the campaign is
/// New Game from the kernel block, optionally with the field party instructions a launching field runs (JOIN: fe 18
/// joins as character ids, -id leaves like fe 19, an 'm' suffix mounts the member like fe 41, e.g. 70.15:-2+0m+3m), the encounter is
/// <see cref="BattleEncounter.FromDisc"/>, and it runs with player inputs (the basic attack on the first enemy, renderer
/// receipts acknowledged as the drawing would; enemies decide through the enemy AI interpreter) until the battle ends or stops.
/// </summary>
internal static class DiscBattleContracts
{
    public static void Run(string spec, string image, bool drawn = false, bool menu = false)
    {
        var parts = spec.Split(':'); int field = int.Parse(parts[0].Split('.')[0], CultureInfo.InvariantCulture), formation = int.Parse(parts[0].Split('.')[1], CultureInfo.InvariantCulture);
        using var disc = XenoDisc.OpenImage(image);
        var world = XenoNewGame.Create(disc);
        string newGame = string.Join('+', Enumerable.Range(0, 3).Select(slot => world.PartyIdentity(slot)).Where(id => id != XenoWorld.EmptyPartySlot));
        if (parts.Length > 1)
            foreach (string join in parts[1].Split('+'))
            {
                if (join.StartsWith('-')) { world.LeaveParty(int.Parse(join[1..], CultureInfo.InvariantCulture)); continue; }
                int id = int.Parse(join.TrimEnd('m'), CultureInfo.InvariantCulture); world.JoinParty(id); world.Roster.Get(id).Available = true;
                if (join.EndsWith('m')) world.Roster.Get(id).Mounted = true;
            }
        var arena = BattleArenaSource.Load(disc, BattleArenaSource.Formation(FieldArchive.Load(disc, field).Encounters, formation));
        var encounter = BattleEncounter.FromDisc(world, disc, field, formation); var state = encounter.State;
        Console.WriteLine($"DISC_BATTLE battle={field}.{formation} new_game_party={newGame} arena_models={arena.Models.Count} arena_objects={arena.Objects.Count}");
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            var actor = state[slot]; if (!actor.Filled) continue;
            bool live = slot < 3 && ReferenceEquals(actor.Character, world.Roster.Get(actor.Character.Id));
            Console.WriteLine($"  slot={slot} {(slot < 3 ? "character=" + actor.Character.Id + (live ? " (live roster record)" : " (copy)") : "enemy_type=" + actor.EnemyType)} mounted={actor.Mounted} hp={actor.Hp}/{actor.MaxHp} attack={actor.Character.Attack} defence={actor.Character.Defence} agility={actor.Character.Agility} row={actor.Row} home=({actor.Home.X:0.###},{actor.Home.Z:0.###})" + (slot >= 3 ? $" exp={actor.ExpReward} gold={actor.GoldReward}" : ""));
            if (slot < 3 && !live && !actor.Guest) throw new Exception("A party slot does not hold the live roster record.");
        }
        int ticks = 0, attacks = 0, receipts = 0; string stop = "";
        // --disc-battle-drawn: every action plays its drawing on the battle effect interpreter instead of being
        // acknowledged at once; the run stops at the first opcode or state the interpreter does not have.
        var drawing = drawn ? new Xeno.Battle.BattlePlayback(encounter, disc, new BattleFormation(BattleArenaSource.Formation(FieldArchive.Load(disc, field).Encounters, formation)).EnemySet, arena.Configuration, world.NextRandom) : null;
        for (; ticks < 36000; ticks++)
        {
            if (menu)
            {
                // --disc-battle-menu: the player confirms the command ring (circle, 0x20) as the Godot view does: pressed on
                // one tick, released on the next, while the party may act.
                encounter.SetButtons(encounter.PlayerCanAct && ticks % 2 == 0 ? 0x20 : 0);
                if (encounter.PlayerCanAct && ticks % 2 == 0) attacks++;
            }
            else if (encounter.PlayerCanAct)
            {
                int target = state.Cycle.Enemies.First(slot => state[slot].Hp > 0);
                if (encounter.Attack(1, target)) attacks++; else if (!encounter.EndAttack()) { stop = "the player has no accepted input"; break; }
            }
            var result = encounter.AdvanceTick();
            if (!result.Succeeded) { stop = result.Error ?? ""; break; }
            var playback = state.Queue.Playback;
            if (drawing != null)
            {
                long before = playback.Completed;
                try { drawing.Frame(); } catch (Xeno.Battle.BattleEffectException error) { stop = error.Message; break; }
                if (playback.Completed != before) receipts++;
            }
            else if (playback.AwaitingPlayback && encounter.CompletePlayback(playback.Requested)) receipts++;
            if (state.Cycle.Stage == TurnStage.Finished) { stop = "finished " + state.Phase; break; }
        }
        if (drawing != null && stop == "" && state.Queue.Playback.AwaitingPlayback)
            stop = $"tick budget: waiting on {state.Queue.Playback.Current.Kind} of slot {state.Queue.Actor?.Slot}; " + drawing.Describe();
        Console.WriteLine($"DISC_BATTLE_RUN battle={field}.{formation}{(drawn ? $" drawn drawings={drawing!.Drawings} frames={drawing.Frames}" : "")} ticks={ticks} player_attacks={attacks} receipts={receipts} stop=\"{stop}\"");
        world.EndBattle();
    }
}
