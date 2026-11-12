using System;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;
namespace Xeno.Tests.Domain;

internal static class MixedEncounterContracts
{
    public static void Run(JsonElement fixture)
    {
        if(!fixture.TryGetProperty("mixed_encounter",out var source))return;
        var world=new XenoWorld();var characters=fixture.GetProperty("mixed_characters");
        var fei=CharacterState.ReadDisc(0,characters.GetProperty("0"));fei.Mounted=true;fei.Gear.Id=0;
        var citan=CharacterState.ReadDisc(2,characters.GetProperty("2"));citan.Gear.Id=3;
        world.Roster.AddInactive(fei);world.Roster.AddInactive(citan);world.Roster.SetActive(new[]{0,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;
        world.BattleCounter=0x1234;
        var encounter=new BattleEncounter(world,source,new(new XenogearsCombatRules()));var state=encounter.State;
        // 801e4048: the battle setup clears 8005941c; 800720c8 then counts each party command phase but a Defend / Charge.
        if(world.BattleCounter!=0)throw new Exception("The battle setup kept 8005941c (801e4048 clears it).");
        long partyTurn=-1;int partyTurns=0;
        if(!ReferenceEquals(state[0].Character,fei) || !ReferenceEquals(state[1].Character,citan) || !state[0].Mounted || state[1].Mounted || state[3].Mounted || !state[4].Mounted || state[4].Row!=7)throw new Exception("Mixed entry lost individual forms, high Gear row or canonical records.");
        if(state[4].CurrentTarget!=1)throw new Exception("A high-row Gear excluded a valid on-foot target from common priority.");
        long pilotHp=fei.Hp,unusedGearHp=citan.Gear.Hp;int party=0,enemies=0,approaches=0,returns=0;bool defended=false;long playback=0;int checkedInputs=0;
        for(int tick=0;tick<12000;tick++)
        {
            if(encounter.PlayerCanAct && state.Cycle.Requested!=partyTurn)
            {
                if(world.BattleCounter!=partyTurns-(defended?1:0))throw new Exception($"8005941c is {world.BattleCounter} after {partyTurns} party turns (defended {defended}).");
                partyTurn=state.Cycle.Requested;partyTurns++;
            }
            if(encounter.PlayerCanAct)
            {
                int slot=state.Cycle.Slot,target=slot==0 && encounter.IsPlayerTarget(3)?3:4;var actor=state[slot];
                if(!encounter.IsPlayerTarget(target))throw new Exception("Mixed player cannot target the other form.");
                if(slot==0 && !defended)
                {
                    defended=true;if(!encounter.Defend() || (fei.EntityFlags&1)==0 || state.Cycle.Completed!=state.Cycle.Requested)throw new Exception("Shared defend rejected a mounted actor.");
                }
                else
                {
                    if(state.Controls.AttackPage && (checkedInputs&(1<<slot))==0)
                    {
                        int ap=state.RemainingAp;long requested=state.Queue.Requested,fuel=actor.Character.Gear.Fuel;int disabled=actor.Character.CommandsEnabled;
                        actor.Character.CommandsEnabled|=0x2000;
                        if(encounter.Attack(3,target) || state.Queue.Requested!=requested || state.RemainingAp!=ap || actor.Character.Gear.Fuel!=fuel)throw new Exception("Disabled mixed input mutated costs or queue.");
                        actor.Character.CommandsEnabled=disabled;
                        if(slot==0)
                        {
                            actor.Character.Gear.Fuel=0;
                            if(encounter.Attack(3,target) || state.Queue.Requested!=requested || state.RemainingAp!=ap)throw new Exception("Insufficient fuel bypassed common validation.");
                            actor.Character.Gear.Fuel=fuel;
                        }
                        checkedInputs|=1<<slot;
                    }
                    state.SelectedTarget=target;encounter.SetButtons(0);encounter.SetButtons(0x20);
                }
            }
            var advanced=encounter.AdvanceTick();if(!advanced.Succeeded)throw new Exception(advanced.Error);
            var queue=state.Queue;var drawing=queue.Playback;
            if(drawing.AwaitingPlayback)
            {
                if(drawing.Requested==playback)throw new Exception("A drawing receipt was reused.");playback=drawing.Requested;
                int owner=queue.Actor!.Slot;
                if(drawing.Current.Kind==BattleActionKind.Attack)
                {
                    if(owner<3)party|=1<<owner;else enemies|=1<<owner;
                    if(owner==0 && drawing.Current.Target!=3 && party!=3 && state[3].Hp>0)throw new Exception("Mounted input selected another target.");
                }
                if(drawing.Current.Kind==BattleActionKind.Approach)approaches|=1<<owner;
                if(drawing.Current.Kind==BattleActionKind.Return)returns|=1<<owner;
                long completed=drawing.Completed;
                if(encounter.CompletePlayback(drawing.Requested+1) || drawing.Completed!=completed)throw new Exception("Mixed playback accepted a foreign receipt.");
                if(!encounter.CompletePlayback(drawing.Requested))throw new Exception("Shared queue rejected its own receipt.");
            }
            if(party==3 && (enemies&(1<<4))!=0 && (returns&3)==3 && state.Queue.Requested==state.Queue.Completed)break;
        }
        if(party!=3 || (enemies&(1<<4))==0 || (approaches&3)!=3 || (returns&3)!=3 || checkedInputs!=3 || !defended)throw new Exception($"Mixed actors did not share the complete lifecycle: party={party} enemies={enemies} approaches={approaches} returns={returns} inputs={checkedInputs}.");
        if(fei.Hp!=pilotHp || citan.Gear.Hp!=unusedGearHp || !ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(2),citan))throw new Exception("Mixed combat copied or damaged an inactive body.");
        using var definitions=JsonDocument.Parse("""{"catalog":[{},{},{}],"battle_clips":[{"actor":0,"character":0,"gear":0,"kind":"attack","animation":32,"damage":0,"target":3,"starter":0},{"actor":1,"character":2,"kind":"attack","animation":2,"damage":0,"starter":1},{"actor":0,"character":0,"kind":"attack","animation":2,"damage":0,"starter":2}]}""");
        var drawings=new BattleDrawings(definitions.RootElement,state);
        if(drawings.Entries.Length!=3 || drawings.Find(BattleDrawingKind.Attack,0,32,0,3)!=0 || drawings.Find(BattleDrawingKind.Attack,1,2,0,4)!=1 || drawings.Find(BattleDrawingKind.Attack,0,2,0,3)>=0)throw new Exception("Mixed drawing selection used an encounter-wide form.");
        // A casting enemy drawing (effect op c3 2f) is linked once per prepared ability; the loaded ability selects it.
        using(var casting=JsonDocument.Parse("""{"catalog":[{},{},{}],"battle_clips":[{"actor":3,"kind":"attack","animation":32,"damage":0,"ability":237,"starter":0},{"actor":3,"kind":"attack","animation":32,"damage":0,"ability":248,"starter":1},{"actor":3,"kind":"attack","animation":30,"damage":0,"starter":2}]}"""))
        {
            var selectors=new BattleDrawings(casting.RootElement,state);
            if(selectors.Find(BattleDrawingKind.Attack,3,32,0,0,237)!=0 || selectors.Find(BattleDrawingKind.Attack,3,32,0,0,248)!=1 || selectors.Find(BattleDrawingKind.Attack,3,32,0,0,-1)>=0 || selectors.Find(BattleDrawingKind.Attack,3,32,0,0,6)>=0 || selectors.Find(BattleDrawingKind.Attack,3,30,0,0,248)!=2)throw new Exception("A casting drawing ignored the prepared ability.");
        }
        foreach(string duplicate in new[]{"""{"actor":3,"kind":"attack","animation":32,"damage":0,"ability":237,"starter":1}""","""{"actor":3,"kind":"attack","animation":32,"damage":0,"starter":1}""","""{"actor":3,"kind":"pose","animation":17,"damage":0,"ability":237,"starter":1}"""})
        {
            using var invalid=JsonDocument.Parse("""{"catalog":[{},{}],"battle_clips":[{"actor":3,"kind":"attack","animation":32,"damage":0,"ability":237,"starter":0},"""+duplicate+"]}");
            bool rejected=false;try{_=new BattleDrawings(invalid.RootElement,state);}catch(ArgumentException){rejected=true;}
            if(!rejected)throw new Exception("An ambiguous or misplaced prepared ability selector was accepted.");
        }
        fei.Mounted=false;state[0].SetBody(false);
        if(drawings.Find(BattleDrawingKind.Attack,0,32,0,3)>=0 || drawings.Find(BattleDrawingKind.Attack,0,2,0,3)!=2 || !ReferenceEquals(state[0].Character,fei))throw new Exception("A live form change did not select the same participant's on-foot drawings.");
        fei.Mounted=true;state[0].SetBody(true);
        if(drawings.Find(BattleDrawingKind.Attack,0,32,0,3)!=0)throw new Exception("A restored Gear form lost its retained native drawing.");
        // A party slot the player fills carries one body per Gear: clips and drawing heights of the other pilots' Gears stay out.
        using(var bodies=JsonDocument.Parse($$$"""{"catalog":[{},{}],"battle_clips":[{"actor":0,"character":0,"gear":{{{fei.Gear.Id}}},"kind":"attack","animation":32,"damage":0,"target":3,"starter":0},{"actor":0,"character":5,"gear":{{{fei.Gear.Id+6}}},"kind":"attack","animation":32,"damage":0,"target":3,"starter":1}],"battle_heights":[[0,100,{{{fei.Gear.Id}}},"a"],[0,200,{{{fei.Gear.Id+6}}},"b"]]}"""))
        {
            var perGear=new BattleDrawings(bodies.RootElement,state);
            if(perGear.Entries.Length!=1 || perGear.Find(BattleDrawingKind.Attack,0,32,0,3)!=0 || perGear.Heights[0]!=100)throw new Exception("A per-Gear party body selected another pilot's drawing or height.");
        }
        // Exercise admission after changing the canonical body's form inside
        // this same encounter. Source light inputs cost one AP on foot, the
        // whole turn plus ten fuel in Weltall, and choose different drawings.
        // A Gear's basic attack without an open Deathblow tier ends the command phase (80083948), whatever AP remained.
        state.Phase=BattlePhase.Player;state.Cycle.Stage=TurnStage.Active;state.Cycle.Slot=0;state.Cycle.Requested=state.Cycle.Completed+1;state[4].Character.Gear.Hp=100;
        foreach(bool mounted in new[]{false,true})
        {
            state.PlayerPlan.Clear();state.Queue.Completed=state.Queue.Requested;state.RemainingAp=4;state.Chain=0;state.FormationCommitted=false;
            // Turn start (80085e78/8008024c, 8009a2d4) clears the Gear input state and latches the attack level.
            state.GearStep=0;state.GearTier=-1;state.GearTurnLevel=state[0].AttackLevel;
            long hp=fei.Hp,gearHp=fei.Gear.Hp;var changed=state.SetMounted(0,mounted);
            if(!changed.Succeeded || !ReferenceEquals(state[0].Character,fei) || fei.Hp!=hp || fei.Gear.Hp!=gearHp || state[0].Home!=(mounted?state.GearPositions[state[0].Row,0]:state.RowPositions[state[0].Row][state[0].Member]))throw new Exception("A body change detached resources or lost its formation: "+changed.Error);
            long fuel=fei.Gear.Fuel;
            bool admitted=encounter.Attack(1,4);if(!admitted || state.PlayerPlan[^1].Animation!=(mounted?32:0) || state.RemainingAp!=(mounted?0:3) || fei.Gear.Fuel!=fuel-(mounted?10:0))throw new Exception($"A live form change retained the entry-time attack inputs or costs: mounted={mounted} admitted={admitted} animation={(state.PlayerPlan.Count>0?state.PlayerPlan[^1].Animation:-1)} ap={state.RemainingAp} per_turn={fei.ApPerTurn} fuel={fei.Gear.Fuel}/{fuel}");
            if(state.SetMounted(0,!mounted).Succeeded || fei.Mounted!=mounted)throw new Exception("An unfinished action admitted a body change.");
        }
        world.EndBattle();if(fei.InEncounter || citan.InEncounter)throw new Exception("Mixed retirement left a participant live.");
        Console.WriteLine("XENO_MIXED_ENCOUNTER_PASS shared_input=1 shared_turns=1 shared_queue=1 shared_return=1 cross_form_targets=2 mounted_defend=1 battle_counter="+world.BattleCounter+" party_turns="+partyTurns+" rejected_costs_unchanged=1 canonical_records=2 drawing_selector=1 live_form_inputs=2 live_form_drawings=2");
    }
}
