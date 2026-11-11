using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Xeno.Combat;

public enum BattleDrawingKind : byte { Attack,Movement,Death,Approach,Return,ItemPrepare,ItemCast,Item,Pose,Opening }
/// <summary>Ability is the prepared ability word a casting drawing (effect op c3 2f) was linked with, or -1 when any.</summary>
public readonly record struct BattleDrawing(BattleDrawingKind Kind,int Actor,int Animation,int Damage,int Target,int Program,int Gear=-2,int Ability=-1);
/// <summary>Party sprite animations the battle program sets outside an action (800b853c): on a victory and on an
/// escape, with the frames an escape runs under its fader.</summary>
public readonly record struct BattlePartyPoses(int Victory,int Escape,int EscapeFrames);

/// <summary>Installed drawing definitions for the encounter's individual participants, independent of the turn executor.</summary>
public sealed class BattleDrawings
{
    private readonly BattleState _state;
    public BattleDrawing[] Entries { get; }
    public int[] Controllers { get; }
    public int[] Items { get; }
    public int[] Heights { get; }=new int[BattleState.SlotCount];
    /// <summary>The installed party end poses; null for an installation that predates them.</summary>
    public BattlePartyPoses? PartyPoses { get; }
    /// <summary>The party sprite animation entry mode 0 starts when the battle loads (2615 801e6c28).</summary>
    public const int OpeningAnimation=0x17;
    /// <summary>The drawing program of each party slot's opening animation (2615 801e6bdc), or -1.</summary>
    public int[] OpeningPrograms { get; }=[-1,-1,-1];
    private readonly bool[] _embeddedDeaths=new bool[BattleState.SlotCount];
    public BattleDrawings(JsonElement source,BattleState state)
    {
        _state=state;
        Items=source.TryGetProperty("battle_items",out var itemSource)?itemSource.Deserialize<int[]>()!:[];
        foreach(int item in Items)if(item is <1 or >47)throw new ArgumentException("Invalid item drawing identity.");
        int count=source.GetProperty("catalog").GetArrayLength();var entries=new List<BattleDrawing>();
        foreach(var clip in source.GetProperty("battle_clips").EnumerateArray())
        {
            int actor=clip.GetProperty("actor").GetInt32();
            if((uint)actor>=BattleState.SlotCount)throw new ArgumentException("Invalid drawing owner.");
            if(!MatchesProfile(clip,state,includeMountForms:true))continue;
            var kind=clip.GetProperty("kind").GetString() switch {"attack"=>BattleDrawingKind.Attack,"movement"=>BattleDrawingKind.Movement,"death"=>BattleDrawingKind.Death,"approach"=>BattleDrawingKind.Approach,"return"=>BattleDrawingKind.Return,"item_prepare"=>BattleDrawingKind.ItemPrepare,"item_cast"=>BattleDrawingKind.ItemCast,"item"=>BattleDrawingKind.Item,"pose"=>BattleDrawingKind.Pose,"opening"=>BattleDrawingKind.Opening,_=>throw new ArgumentException("Unknown drawing purpose.")};
            int animation=clip.GetProperty("animation").GetInt32(),damage=clip.GetProperty("damage").GetInt32(),program=clip.GetProperty("starter").GetInt32(),target=clip.TryGetProperty("target",out var recipient)?recipient.GetInt32():-1;
            if(animation<0 || damage is <-1 or >7 || (uint)program>=count || target is <-1 or >10)throw new ArgumentException("Invalid drawing selector.");
            int gear=clip.TryGetProperty("character",out var character) && character.GetInt32()>=0?(clip.TryGetProperty("gear",out var form)?form.GetInt32():-1):-2;
            int ability=clip.TryGetProperty("ability",out var prepared)?prepared.GetInt32():-1;
            if(ability is < -1 or > 0x7fff || ability>=0 && kind!=BattleDrawingKind.Attack)throw new ArgumentException("Invalid prepared ability drawing selector.");
            foreach(var existing in entries)if(existing.Kind==kind && existing.Actor==actor && existing.Animation==animation && existing.Damage==damage && existing.Target==target && existing.Gear==gear && (existing.Ability<0 || ability<0 || existing.Ability==ability))throw new ArgumentException("Duplicate drawing selector.");
            entries.Add(new(kind,actor,animation,damage,target,program,gear,ability));
            if(kind==BattleDrawingKind.Opening)
            {
                int running=clip.GetProperty("program").GetInt32();
                if((uint)actor>=3 || (uint)running>=count || OpeningPrograms[actor]>=0)throw new ArgumentException("Invalid party opening drawing.");
                OpeningPrograms[actor]=running;
            }
        }
        Entries=entries.ToArray();
        if(source.TryGetProperty("battle_heights",out var heights))foreach(var entry in heights.EnumerateArray())
        {
            int actor=entry[0].GetInt32(),height=entry[1].GetInt32();if((uint)actor>=BattleState.SlotCount || (uint)height>65535)throw new ArgumentException("Invalid combatant drawing height.");
            // A slot with one body per Gear lists [slot, height, Gear, rig]: the live pilot's Gear applies.
            if(entry.GetArrayLength()>2 && !(state[actor].Filled && state[actor].Mounted && state[actor].Character.Gear.Id==entry[2].GetInt32()))continue;
            Heights[actor]=height;
        }

        if(source.TryGetProperty("party_poses",out var poses))
        {
            int victory=poses.GetProperty("victory").GetInt32(),escape=poses.GetProperty("escape").GetInt32(),frames=poses.GetProperty("escape_frames").GetInt32();
            if(victory is <0 or >63 || escape is <0 or >63 || frames is <1 or >255)throw new ArgumentException("Invalid party end poses.");
            PartyPoses=new(victory,escape,frames);
        }
        if(source.TryGetProperty("embedded_deaths",out var embedded))foreach(var slot in embedded.EnumerateArray())
        {int actor=slot.GetInt32();if((uint)actor>=BattleState.SlotCount)throw new ArgumentException("Invalid embedded death owner.");_embeddedDeaths[actor]=true;}
        if(source.TryGetProperty("battle_controllers",out var controllers))
        {
            Controllers=new int[controllers.GetArrayLength()];int next=0;
            foreach(var controller in controllers.EnumerateArray()) {int program=controller.GetInt32();if((uint)program>=count)throw new ArgumentException("Invalid drawing controller.");Controllers[next++]=program;}
        }
        else Controllers=[];
    }
    public static bool MatchesProfile(JsonElement entry,BattleState state,bool includeMountForms=false)
    {
        int actor=entry.GetProperty("actor").GetInt32();if((uint)actor>=BattleState.SlotCount)throw new ArgumentException("Invalid drawing owner.");
        var participant=state[actor];if(!participant.Filled)return false;
        int character=entry.TryGetProperty("character",out var profile)?profile.GetInt32():-1;
        if(character<0)return true;
        int gear=entry.TryGetProperty("gear",out var mounted)?mounted.GetInt32():-1;
        return participant.Character.Id==character && (includeMountForms?(gear<0 || gear==participant.Character.Gear.Id):gear==(participant.Mounted?participant.Character.Gear.Id:-1));
    }
    /// <summary>The drawing program of a selector; <paramref name="ability"/> is the ability word the action last prepared
    /// (-1 for none), which selects among a casting animation's drawings.</summary>
    public int Find(BattleDrawingKind kind,int actor,int animation,int damage=0,int target=-1,int ability=-1)
    {
        int fallback=-1;
        foreach(var clip in Entries)if(clip.Kind==kind && clip.Actor==actor && clip.Animation==animation && clip.Damage==damage && (clip.Ability<0 || clip.Ability==ability) && (clip.Gear==-2 || clip.Gear==(_state[actor].Mounted?_state[actor].Character.Gear.Id:-1)))
        {if(clip.Target==target)return clip.Program;if(clip.Target<0)fallback=clip.Program;}
        return fallback;
    }
    /// <summary>True when the install carries attack drawings for the body that currently stands in this slot.</summary>
    public bool Covers(int actor)
    {
        foreach(var clip in Entries)if(clip.Kind==BattleDrawingKind.Attack && clip.Actor==actor && (clip.Gear==-2 || clip.Gear==(_state[actor].Mounted?_state[actor].Character.Gear.Id:-1)))return true;
        return false;
    }
    public bool DeathInAttack(int actor)=>_embeddedDeaths[actor];
    public void Remap(ReadOnlySpan<int> addresses)
    {
        for(int index=0;index<Entries.Length;index++)Entries[index]=Entries[index] with {Program=addresses[Entries[index].Program]};
        for(int slot=0;slot<OpeningPrograms.Length;slot++)if(OpeningPrograms[slot]>=0)OpeningPrograms[slot]=addresses[OpeningPrograms[slot]];
    }
}
