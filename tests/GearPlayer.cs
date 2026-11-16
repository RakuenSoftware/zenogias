using System;

namespace Xeno.Tests;

/// <summary>A player's Gear turn, as controller buttons (PSX masks: 0x20 circle, 0x10 triangle, 0x80 square, 0x40 cross,
/// 0x1000 up, 0x2000 right, 0x8000 left), chosen only from what the battle screen shows. Used by the rendered route
/// (ValidateTransport, ValidateGearEncounter) and the Godot-free disc battle checks.</summary>
public static class GearPlayer
{
    /// <summary>A player's remembered visible zeroes, scoped to one encounter and target. Miss popups are distinct.</summary>
    public sealed class Feedback
    {
        private Xeno.Combat.BattleEncounter? _encounter;
        private readonly long[] _serial=new long[Xeno.Combat.BattleState.SlotCount];
        public int ZeroTargets { get; private set; }
        public bool Resisted(int target)=>(uint)target<Xeno.Combat.BattleState.SlotCount && (ZeroTargets&(1<<target))!=0;
        public void Observe(Xeno.Combat.BattleEncounter encounter)
        {
            if(!ReferenceEquals(_encounter,encounter)){_encounter=encounter;Array.Clear(_serial);ZeroTargets=0;}
            var state=encounter.State;var queue=state.Queue;
            bool basic=queue.Actor is { Slot:<3,Mounted:true } actor && actor.Character.Id==0 && queue.Program==Xeno.Combat.BattleProgram.PlayerAttack && queue.Playback.Phase==Wol.Engine.Combat.SequencePhase.Playing && queue.Playback.Current.Kind==Xeno.Combat.BattleActionKind.Attack && queue.Playback.Current.DamageRecord is >=0 and <3;
            for(int slot=3;slot<Xeno.Combat.BattleState.SlotCount;slot++)
            {
                ref readonly var popup=ref state.Displays[slot];
                if(popup.Serial<=_serial[slot])continue;
                _serial[slot]=popup.Serial;
                if(basic && popup.Kind==0 && popup.Amount==0 && (queue.Playback.Current.TargetMask&(1<<slot))!=0)ZeroTargets|=1<<slot;
            }
        }
    }

    /// <summary>Gear commands a player would choose from visible state: Bart keeps Wild Smile on the enemy Gear, each pilot
    /// builds one attack level with a basic attack, spends it on the strongest learned Deathblow, and Charges when fuel runs short.
    /// Fei with no learned Gear Deathblow switches to Guided Shot against a target whose basic hit displayed zero.
    /// With <paramref name="booster"/> a pilot
    /// whose Gear is not boosting (Gear +80h bit 8000h), whose tank is at least half full and whose ring offers Booster turns
    /// the ring right to it (page 15h, 800829f4) and confirms it before other attack commands.</summary>
    public static int Command(Xeno.Combat.BattleEncounter encounter,bool booster=false,Feedback? feedback=null)
    {
        feedback?.Observe(encounter);
        var state=encounter.State;var selection=state.Selection;var actor=state[state.Cycle.Slot];var pilot=actor.Character;long fuel=pilot.Gear.Fuel;var table=encounter.GearAttacks;
        if(selection.Stage is Xeno.Combat.BattleSelectionStage.Targeting or Xeno.Combat.BattleSelectionStage.List)return 0x20;
        var controls=state.Controls;
        // A visible zero from a basic hit prompts Fei without a Gear Deathblow to try affordable Guided Shot.
        // It spends EP through the ordinary list/target input path; the learned Deathblow policy remains unchanged.
        if(pilot.Id==0 && actor.MaxAttackLevel==0 && feedback?.Resisted(state.SelectedTarget)==true && (actor.CommandTable&0x20)==0 && encounter.TechniqueAvailable(0))
            return controls.TechniqueCommand?0x20:controls.AttackPage?0x40:controls.AttackCommand?0x1000:0x2000;
        int opening=0;
        for(int tier=Math.Min(state.GearTurnLevel,3);tier>=1 && opening==0 && table.Length==15;tier--)
            for(int strength=3;strength>=1;strength--)
            {
                int record=3+(tier-1)*3+strength-1;
                if((pilot.Abilities2&(0x8000>>record))!=0 && table[record].Installed && fuel>=table[tier-1].Fuel+table[record].Fuel){opening=tier;break;}
            }
        if(controls.AttackPage)
        {
            if(state.GearStep!=0)
            {
                for(int strength=3;strength>=1;strength--){int record=encounter.GearRecord(strength);if(record>=0 && fuel>=table[record].Fuel)return strength==3?0x20:strength==2?0x10:0x80;}
                return 0x40;
            }
            if(opening!=0)return opening==3?0x20:opening==2?0x10:0x80;
            return fuel>=table[2].Fuel?0x20:fuel>=table[1].Fuel?0x10:fuel>=table[0].Fuel?0x80:0x40;
        }
        // Booster only when the ring offers it (a Gear whose command table disables it shows it greyed: right goes nowhere).
        if(booster && (pilot.Gear.Status80&0x8000)==0 && fuel*2>=pilot.Gear.MaxFuel && (controls.BoosterCommand || controls.AttackCommand && encounter.RingTarget(0)==0x15))return controls.BoosterCommand?0x20:0x2000;
        Xeno.Combat.BattleParticipant? enemy=null;for(int slot=3;slot<Xeno.Combat.BattleState.SlotCount;slot++)if(state[slot].Filled && state[slot].Hp>0 && state[slot].Mounted){enemy=state[slot];break;}
        if(pilot.Id==3 && enemy!=null && (enemy.Character.Gear.Status7c&0x10)==0 && encounter.TechniqueAvailable(0))return controls.TechniqueCommand?0x20:controls.AttackCommand?0x1000:0x2000;
        if(fuel<table[0].Fuel+table[3].Fuel && (controls.GuardCommand || !controls.AttackCommand || encounter.RingTarget(2)==0x12))
        {
            // Stop an offered, active Booster before Charge: its turn-end fee can consume the whole refill.
            // Follow the visible ring, retaining Charge when Booster is greyed or right cannot leave this page.
            if((pilot.Gear.Status80&0x8000)!=0 && (controls.BoosterCommand || (actor.CommandTable&4)==0 && encounter.RingTarget(0)!=controls.Menu))return controls.BoosterCommand?0x20:0x2000;
            return controls.GuardCommand?0x20:controls.AttackCommand?0x8000:0x2000;
        }
        return controls.AttackCommand?0x20:0x2000;
    }
}
