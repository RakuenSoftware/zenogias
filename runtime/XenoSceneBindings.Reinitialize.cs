using Godot;
using System;
using System.Globalization;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>
    /// A party member who joins after field load (fe 1a, original 8008b978). The converter lowers the script
    /// side to ordinary flow effects: default flags, a new script generation, and the cleared initialization
    /// word that restarts the actor's own initializer. These instructions own the scene side.
    /// </summary>
    private Func<XenoWorld,XenoPresentation> BindPartyReinitialization(JsonElement command)
    {
        string type=command.GetProperty("type").GetString()!; var args=command.GetProperty("args");
        if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Party reinitialization addresses installed actors.");
        if (command.TryGetProperty("await",out var wait) && wait.GetBoolean()) throw new ArgumentException("Party reinitialization completes within its source instruction.");
        var scene=_scene;
        if (type=="party.regroup")
        {
            if (args.EnumerateObject().MoveNext()) throw new ArgumentException("Regrouping the party has no operands.");
            var actors=_partyActors??throw new ArgumentException("Regrouping the party needs the character actor index.");
            // Original 80077268: every bound party actor outside the first slot takes the leader's position.
            // The leader's walkmesh layer comes with it; the original instead re-resolves the follower's surface.
            var regroup=new XenoPresentation((XenoWorld world,in PresentationReceipt _) =>
            {
                if (!scene.Actors.TryGetValue(scene.PlayerId,out var leader)) return Error.Ok;
                var party=world.Roster.Active; var position=leader.Position; bool layered=scene.ActorWalkmeshes.TryGetValue(scene.PlayerId,out int layer);
                for (int slot=1;slot<party.Count;slot++)
                {
                    if (!actors.TryGetValue(party[slot].Id,out string? follower) || follower==scene.PlayerId || !scene.Actors.ContainsKey(follower)) continue;
                    var moved=scene.SetActorPosition(follower,position); if (moved!=Error.Ok) return moved;
                    if (layered) scene.ActorWalkmeshes[follower]=layer;
                }
                return Error.Ok;
            });
            return _=>regroup;
        }
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "leader")) throw new ArgumentException("Unbound actor reinitialization argument: "+property.Name);
        string actor=args.GetProperty("actor").GetString()!; bool placed=args.GetProperty("leader").GetBoolean();
        if (!int.TryParse(actor,NumberStyles.None,CultureInfo.InvariantCulture,out int index) || (uint)index>=Field.Entities.Length || !scene.Actors.ContainsKey(actor)) throw new ArgumentException("Missing source actor to reinitialize: "+actor);
        var entity=Field.Entities[index];
        var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt _) =>
        {
            // Original 80080a74 leaves no motion, script slot or party identity on the record.
            var stopped=scene.StopActor(actor); if (stopped!=Error.Ok) return stopped;
            entity.ResetScriptRegisters();
            // Original 8008d380 copies the leader's position and walkmesh layer before the initializer runs.
            if (!placed || scene.PlayerId==actor || !scene.Actors.TryGetValue(scene.PlayerId,out var leader)) return Error.Ok;
            var moved=scene.SetActorPosition(actor,leader.Position); if (moved!=Error.Ok) return moved;
            if (scene.ActorWalkmeshes.TryGetValue(scene.PlayerId,out int layer)) scene.ActorWalkmeshes[actor]=layer;
            return Error.Ok;
        });
        return _=>prepared;
    }
}
