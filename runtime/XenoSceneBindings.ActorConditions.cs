using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindActorCondition(JsonElement command, JsonElement effects)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); var scene = _scene; var field = Field;
        if (!command.TryGetProperty("await", out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("An actor condition requires an owned receipt.");
        string actor = args.GetProperty("actor").GetString()!;
        if (!scene.Actors.ContainsKey(actor)) throw new ArgumentException("No installed actor for a motion condition.");
        foreach (var property in args.EnumerateObject())
            if (!(property.Name == "actor" || type != "actor.turn_wait" && (type == "actor.motion_wait" ? property.Name is "component" or "value" or "comparison" or "layer" or "sample_period" or "outside_surface_contact" : property.Name is "target" or "position" or "motion_destination" or "radius" or "comparison" or "sample_period" or "axes" or "position_quantum" or "or_increasing"))) throw new ArgumentException("Unbound actor condition argument: " + property.Name);
        bool bound = command.TryGetProperty("args_from", out var operands);
        if (bound) foreach (var property in operands.EnumerateObject())
            if (!(type != "actor.turn_wait" && (type == "actor.motion_wait" ? property.Name is "value" or "layer" or "sample_period" : property.Name is "target" or "position" or "radius" or "sample_period" or "position_quantum"))) throw new ArgumentException("Unbound actor condition operand: " + property.Name);
        ThresholdComparison comparison = args.TryGetProperty("comparison", out var relation) ? relation.GetString() switch { "lt" => ThresholdComparison.Less, "lte" => ThresholdComparison.LessOrEqual, "gt" => ThresholdComparison.Greater, "gte" => ThresholdComparison.GreaterOrEqual, _ => throw new ArgumentException("Invalid actor condition comparison.") } : ThresholdComparison.LessOrEqual;
        var result = effects.ValueKind == JsonValueKind.Undefined ? null : BindResultEffects<ActorConditionResult>(effects,
            name => name switch { "value" when type == "actor.motion_wait" => static value => value.Value, "distance" when type == "actor.distance_wait" => static value => value.Value, "actor_tick" => static value => value.ActorTick, _ => throw new ArgumentException("Unknown actor condition number: " + name) },
            static name => name switch { "removed" => static value => value.End == ActorConditionEnd.Removed, "interrupted" => static value => value.End != ActorConditionEnd.Satisfied, _ => throw new ArgumentException("Unknown actor condition flag: " + name) });
        ActorConditionCompletion completed = (in PresentationReceipt receipt, in ActorConditionResult value) =>
        {
            if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return;
            if (result == null) events.Complete(receipt); else events.Complete(receipt, value, result);
        };
        XenoPresentationAction apply;
        if (type == "actor.turn_wait") apply = (XenoWorld _, in PresentationReceipt receipt) => scene.WaitForActorMotion(actor, MotionMeasure.TurnPending, new(0, ThresholdComparison.LessOrEqual), receipt, completed);
        else if (type == "actor.motion_wait")
        {
            MotionMeasure measure = args.GetProperty("component").GetString() switch { "position_x" => MotionMeasure.PositionX, "position_y" => MotionMeasure.PositionY, "position_z" => MotionMeasure.PositionZ, "velocity_x" => MotionMeasure.VelocityX, "velocity_y" => MotionMeasure.VelocityY, "velocity_z" => MotionMeasure.VelocityZ, "ground_clearance" => MotionMeasure.GroundClearance, "turn_pending" => MotionMeasure.TurnPending, _ => throw new ArgumentException("Invalid actor motion measure.") };
            Func<XenoWorld, double>? value = args.TryGetProperty("value", out var literal) ? NumberLiteral(literal) : null;
            Func<XenoWorld, long> layer = args.TryGetProperty("layer", out var index) ? IntegerLiteral(index) : _ => scene.ActorWalkmeshes.GetValueOrDefault(actor);
            Func<XenoWorld,long> period=args.TryGetProperty("sample_period",out var samplePeriod)?IntegerLiteral(samplePeriod):static _=>1;
            if(bound && operands.TryGetProperty("sample_period",out var periodPath))period=IntegerPath(periodPath);
            if (bound && operands.TryGetProperty("value", out var path)) value = NumberPath(path);
            if (bound && operands.TryGetProperty("layer", out path)) layer = IntegerPath(path);
            if (value == null) throw new ArgumentException("A motion condition needs a bound threshold.");
            bool outside=args.TryGetProperty("outside_surface_contact",out var outsideContact) && outsideContact.GetBoolean();
            apply = (XenoWorld world, in PresentationReceipt receipt) => scene.WaitForActorMotion(actor, measure, new((float)value(world), comparison), receipt, completed, checked((int)layer(world)),checked((int)period(world)),outside);
        }
        else
        {
            Func<XenoWorld, double>? radius = args.TryGetProperty("radius", out var literal) ? NumberLiteral(literal) : null;
            Func<XenoWorld, long> period = args.TryGetProperty("sample_period", out var index) ? IntegerLiteral(index) : static _ => 1;
            Func<XenoWorld, double> quantum = args.TryGetProperty("position_quantum", out literal) ? NumberLiteral(literal) : static _ => 0;
            string targetLiteral = args.TryGetProperty("target", out var targetValue) ? targetValue.GetString()! : "";
            Func<XenoWorld, string> target = _ => targetLiteral;
            Func<XenoWorld, double>? x = null, y = null, z = null;
            if (args.TryGetProperty("position", out var point)) { x = NumberLiteral(point.GetProperty("x")); y = NumberLiteral(point.GetProperty("y")); z = NumberLiteral(point.GetProperty("z")); }
            if (bound && operands.TryGetProperty("radius", out var path)) radius = NumberPath(path);
            if (bound && operands.TryGetProperty("sample_period", out path)) period = IntegerPath(path);
            if (bound && operands.TryGetProperty("position_quantum", out path)) quantum = NumberPath(path);
            if (bound && operands.TryGetProperty("target", out path)) target = TextPath(path);
            if (bound && operands.TryGetProperty("position", out path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
            bool motion = args.TryGetProperty("motion_destination", out var flag) && flag.GetBoolean(), increasing = args.TryGetProperty("or_increasing", out flag) && flag.GetBoolean();
            if (radius == null || x == null && targetLiteral == "" && !(bound && operands.TryGetProperty("target", out _)) && !motion) throw new ArgumentException("A distance condition needs a threshold and destination.");
            PositionAxes axes = PositionAxes.Xyz;
            if (args.TryGetProperty("axes", out var projection))
            {
                axes = 0; string names = projection.GetString()!;
                foreach (char axis in names) { var bit = axis switch { 'x' => PositionAxes.X, 'y' => PositionAxes.Y, 'z' => PositionAxes.Z, _ => throw new ArgumentException("Invalid distance projection axis.") }; if ((axes & bit) != 0) throw new ArgumentException("Repeated distance projection axis."); axes |= bit; }
                if (axes == 0) throw new ArgumentException("An empty distance projection has no measure.");
            }
            apply = (XenoWorld world, in PresentationReceipt receipt) => scene.WaitForActorDistance(actor, new(new((float)radius(world), comparison), target(world), x == null ? null : new Vector3((float)x(world), (float)y!(world), (float)z!(world)), motion, checked((int)period(world)), axes, (float)quantum(world), increasing), receipt, completed);
        }
        var prepared = new XenoPresentation(apply, OwnsCompletion: true); return _ => prepared;
    }
}
