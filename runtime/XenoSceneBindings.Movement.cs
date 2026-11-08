using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindActorMovement(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args");
        string actor = args.GetProperty("actor").GetString()!; var scene = _scene;
        bool bound = command.TryGetProperty("args_from", out var operands);
        foreach (var property in args.EnumerateObject())
        {
            if (property.Name == "actor") continue;
            bool accepted = type switch
            {
                "actor.physics" => property.Name is "ground" or "elevation" or "walkmesh" or "collision" or "movement_class" or "restitution",
                "actor.speed" => property.Name == "value", "actor.turn_rate" => property.Name == "radians_per_tick",
                "actor.interaction_offset" => property.Name is "distance" or "direction",
                "actor.steer" => property.Name is "period" or "turn_radians" or "turn_probability" or "stop_when_straight",
                "actor.movement_zone" => property.Name == "polygon", "actor.walkmesh" => property.Name == "layer", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        if (bound) foreach (var property in operands.EnumerateObject())
        {
            bool accepted = type switch
            {
                "actor.physics" => property.Name is "movement_class" or "restitution",
                "actor.speed" => property.Name == "value", "actor.turn_rate" => property.Name == "radians_per_tick",
                "actor.interaction_offset" => property.Name is "distance" or "direction",
                "actor.steer" => property.Name is "period" or "turn_radians" or "turn_probability", "actor.walkmesh" => property.Name == "layer", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        }
        if (scene.PrepareActorMovement(actor) != Error.Ok) throw new ArgumentException("Missing installed movement actor: " + actor);
        XenoPresentationAction apply;
        if (type == "actor.walkmesh")
        {
            Func<XenoWorld, long>? layer = args.TryGetProperty("layer", out var literal) ? IntegerLiteral(literal) : null;
            if (bound && operands.TryGetProperty("layer", out var path)) layer = IntegerPath(path);
            if (layer == null) throw new ArgumentException("A walkmesh selection needs a bound layer.");
            apply = (XenoWorld world, in PresentationReceipt _) => scene.SetActorWalkmesh(actor, checked((int)layer(world)),requireSurface:false);
        }
        else if (type == "actor.physics")
        {
            bool? ground = args.TryGetProperty("ground", out var flag) ? flag.GetBoolean() : null,
                elevation = args.TryGetProperty("elevation", out flag) ? flag.GetBoolean() : null,
                walkmesh = args.TryGetProperty("walkmesh", out flag) ? flag.GetBoolean() : null,
                collision = args.TryGetProperty("collision", out flag) ? flag.GetBoolean() : null;
            Func<XenoWorld, long>? movementClass = args.TryGetProperty("movement_class", out var integer) ? IntegerLiteral(integer) : null;
            Func<XenoWorld, double>? restitution = args.TryGetProperty("restitution", out var number) ? NumberLiteral(number) : null;
            if (bound && operands.TryGetProperty("movement_class", out var path)) movementClass = IntegerPath(path);
            if (bound && operands.TryGetProperty("restitution", out path)) restitution = NumberPath(path);
            apply = (XenoWorld world, in PresentationReceipt _) => scene.SetActorPhysics(actor, ground, elevation, walkmesh, collision,
                movementClass == null ? null : checked((int)movementClass(world)), restitution == null ? null : (float)restitution(world));
        }
        else if (type == "actor.movement_zone")
        {
            var source = args.GetProperty("polygon"); var polygon = new Vector2[source.GetArrayLength()]; int index = 0;
            if (polygon.Length < 3) throw new ArgumentException("An actor movement zone needs at least three vertices.");
            foreach (var point in source.EnumerateArray())
            {
                if (point.GetArrayLength() != 2) throw new ArgumentException("A movement-zone vertex needs two coordinates.");
                polygon[index] = new(point[0].GetSingle(), point[1].GetSingle());
                if (!polygon[index++].IsFinite()) throw new ArgumentException("A movement zone must be finite.");
            }
            var region = new PolygonRegion(polygon);
            apply = (XenoWorld _, in PresentationReceipt _) => scene.SetActorMovementZone(actor, region);
        }
        else if (type == "actor.steer")
        {
            Func<XenoWorld, long> period = IntegerLiteral(args.GetProperty("period"));
            Func<XenoWorld, double> radians = NumberLiteral(args.GetProperty("turn_radians")), probability = NumberLiteral(args.GetProperty("turn_probability"));
            bool stop = args.TryGetProperty("stop_when_straight", out var flag) && flag.GetBoolean();
            if (bound && operands.TryGetProperty("period", out var path)) period = IntegerPath(path);
            if (bound && operands.TryGetProperty("turn_radians", out path)) radians = NumberPath(path);
            if (bound && operands.TryGetProperty("turn_probability", out path)) probability = NumberPath(path);
            apply = (XenoWorld world, in PresentationReceipt _) => scene.SteerActor(actor, checked((int)period(world)), (float)radians(world), (float)probability(world), stop);
        }
        else if (type == "actor.interaction_offset")
        {
            Func<XenoWorld, double> distance = args.TryGetProperty("distance", out var literal) ? NumberLiteral(literal) : static _ => 0;
            Func<XenoWorld, double> x = static _ => 0, y = static _ => 0, z = static _ => -1;
            if (args.TryGetProperty("direction", out var vector))
            {
                if (vector.GetArrayLength() != 3) throw new ArgumentException("An interaction direction needs three components.");
                x = NumberLiteral(vector[0]); y = NumberLiteral(vector[1]); z = NumberLiteral(vector[2]);
            }
            if (bound && operands.TryGetProperty("distance", out var path)) distance = NumberPath(path);
            if (bound && operands.TryGetProperty("direction", out path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
            apply = (XenoWorld world, in PresentationReceipt _) => scene.SetActorInteractionOffset(actor, new((float)x(world), (float)y(world), (float)z(world)), (float)distance(world));
        }
        else
        {
            string name = type == "actor.speed" ? "value" : "radians_per_tick";
            Func<XenoWorld, double>? scalar = args.TryGetProperty(name, out var literal) ? NumberLiteral(literal) : null;
            if (bound && operands.TryGetProperty(name, out var path)) scalar = NumberPath(path);
            if (scalar == null) throw new ArgumentException("Missing " + type + " operand.");
            apply = type == "actor.speed"
                ? (XenoWorld world, in PresentationReceipt _) => scene.SetActorSpeed(actor, (float)scalar(world))
                : (XenoWorld world, in PresentationReceipt _) => scene.SetActorTurnRate(actor, (float)scalar(world));
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
}
