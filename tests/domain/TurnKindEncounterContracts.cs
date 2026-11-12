using System;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;
namespace Xeno.Tests.Domain;

/// <summary>
/// The turn kinds played through a whole encounter (the --encounters fixture's mixed battle): Citan on foot with entity
/// +80h bit 2000h plays automatic turns (80080c94) the player never commands, each one input to a random combatant and
/// home again (80080b64); Fei in Weltall, named as the next actor (800d2dc0) while +80h bit 1000h is set, has her turns
/// skipped (800720f8). 8005941c counts the automatic turns that did not fall back to the guard and no skipped turn.
/// </summary>
internal static class TurnKindEncounterContracts
{
    public static void Run(JsonElement fixture,Xeno.Disc.XenoDisc disc)
    {
        if(!fixture.TryGetProperty("mixed_encounter",out var reference))return;
        var world=new XenoWorld();var characters=fixture.GetProperty("mixed_characters");
        var fei=CharacterState.ReadDisc(0,characters.GetProperty("0"));fei.Mounted=true;fei.Gear.Id=0;
        var citan=CharacterState.ReadDisc(2,characters.GetProperty("2"));citan.Gear.Id=3;
        world.Roster.AddInactive(fei);world.Roster.AddInactive(citan);world.Roster.SetActive(new[]{0,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;
        foreach(var member in world.Roster.Active){member.Hp=member.MaxHp=9999;member.Gear.Hp=member.Gear.MaxHp=99999;}
        var encounter=DiscEncounterFixture.Load(world,disc,reference,new(new XenogearsCombatRules()),out var document);using var owned=document;var state=encounter.State;
        // No Gear call and no Ether: the automatic turn either attacks or (never for Citan's loadout 2) guards.
        citan.CommandsEnabled|=0x120;fei.Status80|=0x1000;
        long turn=-1;int automatic=0,skipped=0,counted=0,attacks=0,returns=0,allies=0,forced=0;bool previousAutomatic=false;long playback=0;
        for(int tick=0;tick<40000 && state.Cycle.Stage!=TurnStage.Finished;tick++)
        {
            citan.Status80|=0x2000;fei.Status80|=0x1000;
            if(state.Cycle.Stage==TurnStage.Time && forced<3 && state.Timing.ForcedActor==0){fei.Status80|=0x1000;state.Timing.ForcedActor=1;forced++;}
            if(encounter.PlayerCanAct)throw new Exception($"The player was offered slot {state.Cycle.Slot}'s turn of kind {state.Cycle.Kind}.");
            var advanced=encounter.AdvanceTick();if(!advanced.Succeeded)throw new Exception(advanced.Error);
            if(state.Cycle.Requested!=turn && state.Cycle.Requested>0)
            {
                if(previousAutomatic && !state.Controls.Automatic.Guarded)counted++;
                turn=state.Cycle.Requested;previousAutomatic=false;
                if(state.Cycle.Slot==1){if(state.Cycle.Kind!=TurnKind.Automatic)throw new Exception("Citan's turn was not automatic.");automatic++;previousAutomatic=true;}
                if(state.Cycle.Slot==0){if(state.Cycle.Kind!=TurnKind.Skipped)throw new Exception("Fei's forced turn was not skipped.");skipped++;}
            }
            var drawing=state.Queue.Playback;
            if(drawing.AwaitingPlayback)
            {
                if(drawing.Requested==playback)throw new Exception("A drawing receipt was reused.");playback=drawing.Requested;
                if(state.Queue.Actor!.Slot==1)
                {
                    if(drawing.Current.Kind==BattleActionKind.Attack){attacks++;if(drawing.Current.Target<3)allies++;}
                    if(drawing.Current.Kind==BattleActionKind.Return)returns++;
                }
                if(state.Queue.Actor.Slot==0)throw new Exception("A skipped turn played an action.");
                if(!encounter.CompletePlayback(drawing.Requested))throw new Exception("The queue rejected its own receipt.");
            }
            if(automatic>=6 && skipped>=3 && state.Queue.Requested==state.Queue.Completed && state.Cycle.Completed==state.Cycle.Requested && state.Cycle.Slot!=1)break;
        }
        if(previousAutomatic && state.Cycle.Completed==state.Cycle.Requested && !state.Controls.Automatic.Guarded)counted++;
        if(automatic<3 || skipped<3 || attacks==0 || returns==0)throw new Exception($"Too few turn kinds were played: automatic={automatic} skipped={skipped} attacks={attacks} returns={returns}.");
        if(world.BattleCounter!=counted)throw new Exception($"8005941c is {world.BattleCounter}; {counted} automatic turns played and {skipped} were skipped.");
        world.EndBattle();
        Console.WriteLine($"XENO_TURN_KIND_ENCOUNTER_PASS automatic_turns={automatic} skipped_turns={skipped} attacks={attacks} ally_targets={allies} returns={returns} battle_counter={counted} player_offered=0");
    }
}
