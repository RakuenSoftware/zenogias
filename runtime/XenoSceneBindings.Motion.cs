using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>Resolve all motion operands at installation; dispatch changes the native integrator directly.</summary>
    private Func<XenoWorld, XenoPresentation> BindActorMotion(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!;
        var args = command.GetProperty("args"); string actor = args.GetProperty("actor").GetString()!; var scene = _scene;
        bool bound = command.TryGetProperty("args_from", out var operands);
        if(type=="actor.motion_steer")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("actor" or "radians" or "position_quantum" or "velocity_quantum" or "angle_quantum"))throw new ArgumentException("Unbound steering argument: "+property.Name);
            if(bound && operands.EnumerateObject().MoveNext())throw new ArgumentException("Steering uses its captured integrator destination.");
            var steering=new ActorMotionUpdate(SteeringRadians:args.GetProperty("radians").GetSingle(),PositionQuantum:args.GetProperty("position_quantum").GetSingle(),SteeringVelocityQuantum:args.GetProperty("velocity_quantum").GetSingle(),SteeringAngleQuantum:args.GetProperty("angle_quantum").GetSingle());
            var turn=new XenoPresentation((XenoWorld _,in PresentationReceipt _)=>scene.SetActorMotion(actor,steering));return _=>turn;
        }
        if (type == "actor.motion_step")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "ticks")) throw new ArgumentException("Unbound motion step argument: " + property.Name);
            Func<XenoWorld,long>? stepTicks=args.TryGetProperty("ticks",out var ticksSource)?IntegerLiteral(ticksSource):null;
            if(bound)foreach(var property in operands.EnumerateObject())if(property.Name=="ticks")stepTicks=IntegerPath(property.Value);else throw new ArgumentException("Unbound motion step operand.");
            if(stepTicks==null)throw new ArgumentException("Motion stepping needs a bound tick count.");
            var step=new XenoPresentation((XenoWorld world,in PresentationReceipt _) => {long ticks=stepTicks(world);return ticks is <0 or >255?Error.InvalidData:scene.AdvanceActorMotion(actor,(int)ticks);});return _=>step;
        }
        if (type == "actor.motion_reset")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name != "actor") throw new ArgumentException("Unbound motion reset argument: " + property.Name);
            if (bound && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Motion reset has no dynamic arguments.");
            var reset = new XenoPresentation((XenoWorld _, in PresentationReceipt _) => scene.ResetActorMotion(actor)); return _ => reset;
        }
        foreach (var property in args.EnumerateObject())
            if (property.Name is not ("actor" or "velocity_scale" or "velocity_delta" or "acceleration_delta" or "velocity" or "acceleration" or "angular_velocity" or "angular_acceleration" or
                "velocity_x" or "velocity_y" or "velocity_z" or "acceleration_x" or "acceleration_y" or "acceleration_z" or
                "angular_velocity_x" or "angular_velocity_y" or "angular_velocity_z" or "angular_acceleration_x" or "angular_acceleration_y" or "angular_acceleration_z" or
                "velocity_from_actor" or "velocity_rotation" or "local" or "integration" or "heading_offset" or "destination" or "destination_from_actor" or
                "destination_y" or "destination_offset_y" or "destination_offset" or "destination_drawing_anchor" or "mirror_destination_x" or "capture_destination" or "speed_toward_destination" or "ticks" or "ballistic" or "ballistic_speed" or "position_quantum" or "ground_destination" or "initial_vertical_step"))
                throw new ArgumentException("Unbound actor motion argument: " + property.Name);
        if (bound) foreach (var property in operands.EnumerateObject())
            if (property.Name is not ("velocity_scale" or "velocity_delta" or "acceleration_delta" or "velocity" or "acceleration" or "angular_velocity" or "angular_acceleration" or
                "velocity_x" or "velocity_y" or "velocity_z" or "acceleration_x" or "acceleration_y" or "acceleration_z" or
                "angular_velocity_x" or "angular_velocity_y" or "angular_velocity_z" or "angular_acceleration_x" or "angular_acceleration_y" or "angular_acceleration_z" or
                "velocity_rotation" or "velocity_from_actor" or "destination_from_actor" or "heading_offset" or "destination" or "destination_y" or "destination_offset_y" or "destination_offset" or "speed_toward_destination" or "ballistic_speed" or "ticks" or "position_quantum" or "destination_side_reference"))
                throw new ArgumentException("Unbound actor motion operand: " + property.Name);
        var vectors = new Func<XenoWorld, MotionComponents>[9]; int vectorSlot = 0;
        foreach (string name in new[] { "velocity", "acceleration", "angular_velocity", "angular_acceleration", "velocity_rotation", "destination", "destination_offset", "velocity_delta", "acceleration_delta" })
        {
            Func<XenoWorld, double>? x = null, y = null, z = null;
            if (args.TryGetProperty(name, out var literal))
            {
                if (name is "destination" or "velocity_rotation")
                {
                    foreach (var property in literal.EnumerateObject()) if (property.Name is not ("x" or "y" or "z")) throw new ArgumentException("Unbound motion vector component: " + property.Name);
                    x = NumberLiteral(literal.GetProperty("x")); y = NumberLiteral(literal.GetProperty("y")); z = NumberLiteral(literal.GetProperty("z"));
                }
                else
                {
                    if (literal.GetArrayLength() != 3) throw new ArgumentException("A motion vector needs three components.");
                    x = NumberLiteral(literal[0]); y = NumberLiteral(literal[1]); z = NumberLiteral(literal[2]);
                }
            }
            if (bound && operands.TryGetProperty(name, out var path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
            if (vectorSlot < 4)
            {
                if (args.TryGetProperty(name + "_x", out var scalar)) x = NumberLiteral(scalar);
                if (args.TryGetProperty(name + "_y", out scalar)) y = NumberLiteral(scalar);
                if (args.TryGetProperty(name + "_z", out scalar)) z = NumberLiteral(scalar);
                if (bound && operands.TryGetProperty(name + "_x", out scalar)) x = NumberPath(scalar);
                if (bound && operands.TryGetProperty(name + "_y", out scalar)) y = NumberPath(scalar);
                if (bound && operands.TryGetProperty(name + "_z", out scalar)) z = NumberPath(scalar);
            }
            if (name=="destination_offset")
            {
                if(args.TryGetProperty("destination_offset_y",out var offsetY))y=NumberLiteral(offsetY);
                if(bound && operands.TryGetProperty("destination_offset_y",out var offsetPath))y=NumberPath(offsetPath);
            }
            if (vectorSlot >= 4 && (x != null || y != null || z != null) && (x == null || y == null || z == null)) throw new ArgumentException("An authored motion point needs all components.");
            vectors[vectorSlot++] = world => new(x == null ? null : (float)x(world), y == null ? null : (float)y(world), z == null ? null : (float)z(world));
        }
        // These are concrete instruction operands, never a live name/value table.
        var velocity = vectors[0]; var acceleration = vectors[1]; var angularVelocity = vectors[2]; var angularAcceleration = vectors[3];
        var rotation = vectors[4]; var destination = vectors[5]; var offset = vectors[6];var velocityDelta=vectors[7];var accelerationDelta=vectors[8];
        Func<XenoWorld, double>? headingOffset = args.TryGetProperty("heading_offset", out var heading) ? NumberLiteral(heading) : null;
        Func<XenoWorld, double>? destinationY = args.TryGetProperty("destination_y", out var height) ? NumberLiteral(height) : null;
        Func<XenoWorld, double> quantum = args.TryGetProperty("position_quantum", out var quantized) ? NumberLiteral(quantized) : static _ => 0;
        Func<XenoWorld, long> ticks = args.TryGetProperty("ticks", out var duration) ? IntegerLiteral(duration) : static _ => 1;
        if (bound)
        {
            if (operands.TryGetProperty("heading_offset", out var path)) headingOffset = NumberPath(path);
            if (operands.TryGetProperty("destination_y", out path)) destinationY = NumberPath(path);
            if (operands.TryGetProperty("position_quantum", out path)) quantum = NumberPath(path);
            if (operands.TryGetProperty("ticks", out path)) ticks = IntegerPath(path);
        }
        Func<XenoWorld,double>? velocityScale=args.TryGetProperty("velocity_scale",out var scaleValue)?NumberLiteral(scaleValue):null;
        if(bound && operands.TryGetProperty("velocity_scale",out var scalePath))velocityScale=NumberPath(scalePath);
        Func<XenoWorld,double>? towardSpeed=args.TryGetProperty("speed_toward_destination",out var speedValue)?NumberLiteral(speedValue):null;
        if(bound && operands.TryGetProperty("speed_toward_destination",out var speedPath))towardSpeed=NumberPath(speedPath);
        Func<XenoWorld,double>? launchSpeed=args.TryGetProperty("ballistic_speed",out var launchValue)?NumberLiteral(launchValue):null;
        if(bound && operands.TryGetProperty("ballistic_speed",out var launchPath))launchSpeed=NumberPath(launchPath);
        string? sourceActor = args.TryGetProperty("velocity_from_actor", out var source) ? source.GetString() : null;
        string? targetActor = args.TryGetProperty("destination_from_actor", out var target) ? target.GetString() : null;
        Func<XenoWorld,string>? dynamicSource=bound && operands.TryGetProperty("velocity_from_actor",out var sourcePath)?TextPath(sourcePath):null;
        Func<XenoWorld,string>? dynamicTarget=bound && operands.TryGetProperty("destination_from_actor",out var targetPath)?TextPath(targetPath):null;
        bool? local = args.TryGetProperty("local", out var localSource) ? localSource.GetBoolean() : null;
        MotionIntegration? integration = args.TryGetProperty("integration", out var integrationSource) ? integrationSource.GetString() switch
        { "explicit" => MotionIntegration.Explicit, "semi_implicit" => MotionIntegration.SemiImplicit, _ => throw new ArgumentException("Invalid motion integration.") } : null;
        bool mirror = args.TryGetProperty("mirror_destination_x", out var flag) && flag.GetBoolean(),
            capture = args.TryGetProperty("capture_destination", out flag) && flag.GetBoolean(),
            ballistic = args.TryGetProperty("ballistic", out flag) && flag.GetBoolean(),
            ground = args.TryGetProperty("ground_destination", out flag) && flag.GetBoolean(),
            initialStep = args.TryGetProperty("initial_vertical_step", out flag) && flag.GetBoolean();
        // Battle sprite ec 61 (800b4070): the X offset's side comes from the target's integer source X (+02) against
        // a reference point's X (its formation home, 800c3eb0 +0e): left of it the authored offset, right of it the
        // negated one, and only on it the mirror rule (mirror_destination_x).
        Func<XenoWorld,double>? sideReference=bound && operands.TryGetProperty("destination_side_reference",out var sidePath)?NumberPath(sidePath,component:"x"):null;
        if(sideReference!=null && (targetActor==null && !(bound && operands.TryGetProperty("destination_from_actor",out _)) || !args.TryGetProperty("destination_offset",out _)))throw new ArgumentException("A destination side reference needs a target actor and an authored offset.");
        // A battle sprite placed on a subgroup of its target's current drawing (kernel 80020620..80020728).
        int drawingAnchor = args.TryGetProperty("destination_drawing_anchor", out var anchorValue) ? anchorValue.GetInt32() : -1;
        if (drawingAnchor is < -1 or > 7 || drawingAnchor >= 0 && targetActor == null && dynamicTarget == null) throw new ArgumentException("A destination drawing anchor needs its target actor.");
        if (scene.PrepareActorMotion(actor) != Error.Ok) throw new ArgumentException("Missing installed motion actor: " + actor);
        var prepared = new XenoPresentation((XenoWorld world, in PresentationReceipt _) =>
        {
            var angles = rotation(world); var point = destination(world); var delta = offset(world);
            if (drawingAnchor >= 0)
            {
                string anchored = dynamicTarget == null ? targetActor! : dynamicTarget(world);
                if (!scene.TryGetDrawingAnchor(anchored, drawingAnchor, out var anchorOffset)) return Error.DoesNotExist;
                delta = new(anchorOffset.X + (delta.X ?? 0), anchorOffset.Y + (delta.Y ?? 0), anchorOffset.Z + (delta.Z ?? 0));
            }
            bool mirrored=mirror;
            if(sideReference!=null && delta.X is { } offsetX)
            {
                string referenced=dynamicTarget==null?targetActor!:dynamicTarget(world);
                if(!scene.Actors.TryGetValue(referenced,out var body))return Error.DoesNotExist;
                // Source units are 1/64; the source compares the integer half of the 16.16 X with the int16 reference.
                double sourceX=Math.Floor(body.Position.X*64+1e-4),referenceX=Math.Round(sideReference(world)*64);
                if(sourceX!=referenceX){mirrored=false;delta=new(sourceX<referenceX?offsetX:-offsetX,delta.Y,delta.Z);}
            }
            var update = new ActorMotionUpdate(velocity(world), acceleration(world), angularVelocity(world), angularAcceleration(world),
                dynamicSource==null?sourceActor:dynamicSource(world), angles.X.HasValue ? new Vector3(angles.X.Value, angles.Y!.Value, angles.Z!.Value) : null,
                local, integration, headingOffset == null ? null : (float)headingOffset(world),
                point.X.HasValue ? new Vector3(point.X.Value, point.Y!.Value, point.Z!.Value) : null, dynamicTarget==null?targetActor:dynamicTarget(world),
                destinationY == null ? null : (float)destinationY(world), delta.X.HasValue ? new Vector3(delta.X.Value, delta.Y!.Value, delta.Z!.Value) : null,
                mirrored, capture, checked((int)ticks(world)), ballistic, (float)quantum(world), ground, initialStep,VelocityDelta:velocityDelta(world),SpeedTowardDestination:towardSpeed==null?null:(float)towardSpeed(world),VelocityScale:velocityScale==null?null:(float)velocityScale(world),AccelerationDelta:accelerationDelta(world),BallisticSpeed:launchSpeed==null?null:(float)launchSpeed(world));
            return scene.SetActorMotion(actor, update);
        });
        return _ => prepared;
    }
}
