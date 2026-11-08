using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindActorCue(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); string actor = args.GetProperty("actor").GetString()!; var scene = _scene;
        if (scene.PrepareActorPresentation(actor) != Error.Ok) throw new ArgumentException("No installed presentation actor: " + actor);
        foreach (var property in args.EnumerateObject())
            if (!(property.Name == "actor" || type switch { "actor.offset" => property.Name is "offset" or "mirror_x", "actor.owner" => property.Name == "owner", "actor.protect" => property.Name == "ticks", "actor.transform_track" => property.Name is "track" or "heading_actor" or "rate_actor", _ => false })) throw new ArgumentException("Unbound actor cue argument: " + property.Name);
        bool bound = command.TryGetProperty("args_from", out var operands);
        if (bound) foreach (var property in operands.EnumerateObject())
            if (!(type switch { "actor.offset" => property.Name == "offset", "actor.owner" => property.Name == "owner", "actor.protect" => property.Name == "ticks", "actor.transform_track" => property.Name is "track" or "heading_actor" or "rate_actor", _ => false })) throw new ArgumentException("Unbound actor cue operand: " + property.Name);
        XenoPresentationAction apply;
        if (type == "actor.offset")
        {
            Func<XenoWorld, double>? x = null, y = null, z = null;
            if (args.TryGetProperty("offset", out var point)) { x = NumberLiteral(point.GetProperty("x")); y = NumberLiteral(point.GetProperty("y")); z = NumberLiteral(point.GetProperty("z")); }
            if (bound && operands.TryGetProperty("offset", out var path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
            if (x == null || y == null || z == null) throw new ArgumentException("An actor offset needs bound coordinates.");
            bool mirror = args.TryGetProperty("mirror_x", out var flag) && flag.GetBoolean();
            apply = (XenoWorld world, in PresentationReceipt _) => scene.ApplyCharacterCue(new() { Kind = CharacterCueKind.Offset, Actor = actor, Offset = new((float)x(world), (float)y(world), (float)z(world)), Flag = mirror });
        }
        else if (type == "actor.protect")
        {
            Func<XenoWorld, double>? ticks = args.TryGetProperty("ticks", out var duration) ? NumberLiteral(duration) : null;
            if (bound && operands.TryGetProperty("ticks", out var path)) ticks = NumberPath(path);
            if (ticks == null) throw new ArgumentException("Actor protection needs a bound duration.");
            apply = (XenoWorld world, in PresentationReceipt _) => scene.ApplyCharacterCue(new() { Kind = CharacterCueKind.Protect, Actor = actor, Ticks = ticks(world) });
        }
        else if (type is "actor.clear_owned" or "actor.retire")
        {
            var cue = new CharacterCue { Kind = type=="actor.retire"?CharacterCueKind.Retire:CharacterCueKind.ClearOwned, Actor = actor }; apply = (XenoWorld _, in PresentationReceipt _) => scene.ApplyCharacterCue(cue);
        }
        else
        {
            string name = type == "actor.owner" ? "owner" : "track";
            Func<XenoWorld, string>? target = null;
            if (args.TryGetProperty(name, out var value)) { string literal = value.GetString() ?? throw new ArgumentException("A cue target is null."); target = _ => literal; }
            if (bound && operands.TryGetProperty(name, out var path)) target = TextPath(path);
            if (target == null) throw new ArgumentException("An actor cue needs a bound target.");
            if (type == "actor.owner") apply = (XenoWorld world, in PresentationReceipt _) => scene.ApplyCharacterCue(new() { Kind = CharacterCueKind.Owner, Actor = actor, Target = target(world) });
            else
            {
                string initialHeading = args.TryGetProperty("heading_actor", out value) ? value.GetString()! : "";
                string? initialRate = args.TryGetProperty("rate_actor", out value) ? value.GetString() : null;
                Func<XenoWorld, string> heading = _ => initialHeading; Func<XenoWorld, string?> rate = _ => initialRate;
                if (bound && operands.TryGetProperty("heading_actor", out path)) heading = TextPath(path);
                if (bound && operands.TryGetProperty("rate_actor", out path)) rate = TextPath(path);
                apply = (XenoWorld world, in PresentationReceipt _) => scene.ApplyCharacterCue(new() { Kind = CharacterCueKind.TransformTrack, Actor = actor, Target = target(world), HeadingActor = heading(world), RateActor = rate(world) });
            }
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
}
