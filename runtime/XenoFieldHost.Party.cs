using System;
using Godot;
using Xeno.Field;

namespace Xeno;

/// <summary>The party staging words of the field host (fe 18 / fe c6 / fe 1a / fe 19): the party is XenoWorld's one roster
/// and guest; the slot drawings (8006fabc) are the field state's.</summary>
public sealed partial class XenoFieldHost
{
    /// <summary>8008a790's slot is the party's next one: <see cref="XenoWorld.JoinParty"/> fills it (its Gear seat cleared).</summary>
    public void JoinParty(int slot, int character)
    {
        World.JoinParty(character);
        if (World.PartyIdentity(slot) != character) throw new InvalidOperationException($"fe 18: character {character} joined party slot {World.PartySlot(character)}, retail's empty slot is {slot}.");
    }
    /// <summary>The roster closes up behind the slot (each record keeps its Gear seat); the drawings move with it.</summary>
    public void LeaveParty(int slot)
    {
        if (!World.LeaveParty(World.PartyIdentity(slot))) throw new InvalidOperationException($"fe 19: party slot {slot} has no member to leave.");
        var drawings = Field.PartyDrawings;
        for (int index = slot; index < 2; index++) drawings[index] = drawings[index + 1];
        drawings[2] = 0xff;
    }
    /// <summary>Campaign +0x1d30: the roster record's Available (bit 11 the field guest).</summary>
    public void SetRecruited(int character, bool recruited)
    {
        if (character == XenoWorld.FieldGuest) { World.GuestRecruited = recruited; return; }
        if (character > XenoWorld.FieldGuest) throw new InvalidOperationException($"Campaign +0x1d30 bit {character} has no character (records 0..10, guest 11).");
        World.Roster.Get(character).Available = recruited;
    }
    /// <summary>Campaign +0x30c + 0xa4*character: the roster record's Gear (0xff none).</summary>
    public void SetCharacterGear(int character, int gear)
    {
        if ((uint)character >= XenoWorld.FieldGuest) throw new InvalidOperationException($"fe a1: character {character} has no record (campaign +0x30c + 0xa4*{character}).");
        World.Roster.Get(character).Gear.Id = (gear & 0xff) == 0xff ? -1 : gear & 0xff;
    }
    /// <summary>fe 4e: the actor's file (fe 4a / fe 4b) is dropped.</summary>
    public void FreeActorFile(int actor) { _actorFiles.Remove(actor); BoundActorFiles.Remove(actor); }
    /// <summary>800adbf4 (archive section 8).</summary>
    public byte[] TriggerQuads { get; init; } = [];
    public int CharacterGear(int character) => character == XenoWorld.FieldGuest
        ? throw new InvalidOperationException("8001acf0: the field guest has no character record (campaign +0x30c + 0xa4*11).")
        : World.Roster.Get(character).Gear.Id & 0xff;
    /// <summary>The disc reads synchronously; the slot's drawing (8006fabc) is the file the sprite owner draws it from.</summary>
    public void ReadPartyDrawing(int slot, int drawing) => Field.PartyDrawings[slot] = drawing;
    public void BindPartyDrawing(int slot) { }
    /// <summary>The re-created actor stands at its object's placement on walk layer 0.</summary>
    public void RecreateActor(int actor)
    {
        SetActorLayer(actor, 0);
        var data = SceneData;
        if (data == null || actor >= data.Objects.Count) return;
        var at = data.Objects[actor].Position;
        PlaceActor(actor, (int)Math.Round(at[0] * 64), (int)Math.Round(at[2] * 64));
    }
    /// <summary>8008d380: the actor stands where the leader stands, on its layer.</summary>
    public void PlaceAtActor(int actor, int leader)
    {
        if (!Scene.Actors.TryGetValue(leader.ToString(System.Globalization.CultureInfo.InvariantCulture), out var node)) return;
        SetActorLayer(actor, ActorLayer(leader));
        var placed = Scene.SetActorPosition(actor.ToString(System.Globalization.CultureInfo.InvariantCulture), node.Position);
        if (placed != Error.Ok) throw new InvalidOperationException($"8008d380: field actor {actor} cannot stand at actor {leader}: {placed}.");
    }
}
