using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindSceneQuery(JsonElement command, JsonElement effects)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); var scene = _scene; var field = Field;
        foreach (var property in args.EnumerateObject())
            if (!(type switch { "actor.surface_probe" => property.Name is "actor" or "target", "actor.surface_material" => property.Name=="actor", "actor.in_view" => property.Name is "actor" or "rectangle" or "viewport", "surface.sample" => property.Name is "position" or "layer" or "actor", "actor.facing" => property.Name is "actor" or "position", "rig.bone_point" => property.Name is "actor" or "anchor" or "point", _ => false })) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        bool dynamic = command.TryGetProperty("args_from", out var operands);
        if (dynamic) foreach (var property in operands.EnumerateObject())
            if (!(type is "surface.sample" or "actor.facing" && property.Name == "position" || type == "surface.sample" && property.Name == "layer" || type == "rig.bone_point" && property.Name is "x" or "y" or "z")) throw new ArgumentException("Unbound scene query operand: " + property.Name);
        bool hasResult = effects.ValueKind != JsonValueKind.Undefined; XenoPresentationAction apply;
        if(type=="actor.surface_material")
        {
            string actor=args.GetProperty("actor").GetString()!;
            var result=hasResult?BindResultEffects<int>(effects,static name=>name=="material"?static value=>value:throw new ArgumentException("Unknown surface material result: "+name)):null;
            apply=(XenoWorld _,in PresentationReceipt receipt)=>
            {
                int material=-1,layer=scene.ActorWalkmeshes.GetValueOrDefault(actor);
                if(scene.Actors.TryGetValue(actor,out var body) && (uint)layer<(uint)scene.WalkmeshLayers.Length)
                {
                    var hit=scene.SurfacePosition(body.Position,layer:scene.WalkmeshLayers[layer]);
                    if(hit.Ok)material=scene.WalkmeshLayers[layer].Triangles[hit.Triangle].MaterialIndex;
                }
                if(field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events)return Error.Unconfigured;
                return (result==null?events.Complete(receipt):events.Complete(receipt,material,result))?Error.Ok:Error.InvalidData;
            };
        }
        else if (type == "rig.bone_point")
        {
            // fe af: the local point is in source units inside the bone's frame; the result is the
            // world point in source units (Y down), as retail RotTrans leaves it in the script words.
            string actor = args.GetProperty("actor").GetString()!, name = args.GetProperty("anchor").GetString()!; var local = args.GetProperty("point");
            if (local.GetArrayLength() != 3) throw new ArgumentException("A bone point needs three source coordinates.");
            if (scene.BindAttachmentAnchor(actor, name, out var anchor) != Error.Ok || anchor == null) throw new ArgumentException("No installed rig bone: " + actor + "/" + name);
            Func<XenoWorld, double> x = NumberLiteral(local[0]), y = NumberLiteral(local[1]), z = NumberLiteral(local[2]);
            if (dynamic && operands.TryGetProperty("x", out var path)) x = NumberPath(path);
            if (dynamic && operands.TryGetProperty("y", out path)) y = NumberPath(path);
            if (dynamic && operands.TryGetProperty("z", out path)) z = NumberPath(path);
            var result = hasResult ? BindResultEffects<Vector3>(effects, static component => component switch
            { "x" => static value => value.X, "y" => static value => value.Y, "z" => static value => value.Z, _ => throw new ArgumentException("Unknown bone point result: " + component) }) : null;
            apply = (XenoWorld world, in PresentationReceipt receipt) =>
            {
                if (!GodotObject.IsInstanceValid(anchor) || !anchor.IsInsideTree()) return Error.DoesNotExist;
                var point = anchor.GlobalTransform * new Vector3((float)x(world) / 64, -(float)y(world) / 64, (float)z(world) / 64);
                var source = new Vector3(MathF.Round(point.X * 64), MathF.Round(-point.Y * 64), MathF.Round(point.Z * 64));
                if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return Error.Unconfigured;
                return (result == null ? events.Complete(receipt) : events.Complete(receipt, source, result)) ? Error.Ok : Error.InvalidData;
            };
        }
        else if (type == "actor.surface_probe")
        {
            string actor = args.GetProperty("actor").GetString()!, target = args.GetProperty("target").GetString()!;
            if (scene.PrepareSurfaceProbe(actor) != Error.Ok || !scene.Actors.ContainsKey(target)) throw new ArgumentException("A surface probe has no installed actor.");
            var result = hasResult ? BindResultEffects<SurfaceContact>(effects,
                static name => name == "height" ? static value => value.Height : throw new ArgumentException("Unknown surface contact number: " + name),
                static name => name == "intersects" ? static value => value.Intersects : throw new ArgumentException("Unknown surface contact flag: " + name)) : null;
            apply = (XenoWorld _, in PresentationReceipt receipt) =>
            {
                var error = scene.ProbeActorSurface(actor, target, out var contact); if (error != Error.Ok) return error;
                if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return Error.Unconfigured;
                return (result == null ? events.Complete(receipt) : events.Complete(receipt, contact, result)) ? Error.Ok : Error.InvalidData;
            };
        }
        else if (type == "actor.in_view")
        {
            string actor = args.GetProperty("actor").GetString()!; var size = args.GetProperty("viewport"); var rect = args.GetProperty("rectangle");
            if (size.GetArrayLength() != 2 || rect.GetArrayLength() != 4) throw new ArgumentException("Invalid actor visibility bounds.");
            var viewport = new Vector2(size[0].GetSingle(), size[1].GetSingle()); var rectangle = new Rect2(rect[0].GetSingle(), rect[1].GetSingle(), rect[2].GetSingle(), rect[3].GetSingle());
            var result = hasResult ? BindResultEffects<ActorVisibility>(effects,
                static name => throw new ArgumentException("Unknown visibility number: " + name),
                static name => name == "visible" ? static value => value.Visible : throw new ArgumentException("Unknown visibility flag: " + name)) : null;
            apply = (XenoWorld _, in PresentationReceipt receipt) =>
            {
                var error = scene.QueryActorVisibility(actor, viewport, rectangle, out var visibility); if (error != Error.Ok) return error;
                if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return Error.Unconfigured;
                return (result == null ? events.Complete(receipt) : events.Complete(receipt, visibility, result)) ? Error.Ok : Error.InvalidData;
            };
        }
        else if (type is "surface.sample" or "actor.facing")
        {
            string actor = args.TryGetProperty("actor", out var actorValue) ? actorValue.GetString()! : "";
            Func<XenoWorld, double>? x = null, y = null, z = null;
            if (args.TryGetProperty("position", out var point)) { x = NumberLiteral(point.GetProperty("x")); y = NumberLiteral(point.GetProperty("y")); z = NumberLiteral(point.GetProperty("z")); }
            if (dynamic && operands.TryGetProperty("position", out var path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
            if (x == null || y == null || z == null) throw new ArgumentException("A position query requires bound coordinates.");
            if (type == "surface.sample")
            {
                Func<XenoWorld, long> layer = args.TryGetProperty("layer", out var index) ? IntegerLiteral(index) : _ => scene.ActorWalkmeshes.GetValueOrDefault(actor);
                if (dynamic && operands.TryGetProperty("layer", out path)) layer = IntegerPath(path);
                var result = !hasResult?null:field.Cinematic!=null
                    ? BindRecordResultEffects<SurfaceHit,System.Numerics.Vector3>(effects,static name=>name=="position"?static hit=>new(hit.Position.X,hit.Position.Y,hit.Position.Z):throw new ArgumentException("Unknown surface sample result: "+name))
                    : BindRecordResultEffects<SurfaceHit, Vector3>(effects, static name => name == "position" ? static hit => hit.Position : throw new ArgumentException("Unknown surface sample result: " + name));
                apply = (XenoWorld world, in PresentationReceipt receipt) =>
                {
                    var error = scene.SampleSurface(new((float)x(world), (float)y(world), (float)z(world)), checked((int)layer(world)), out var hit); if (error != Error.Ok) return error;
                    if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return Error.Unconfigured;
                    return (result == null ? events.Complete(receipt) : events.Complete(receipt, hit, result)) ? Error.Ok : Error.InvalidData;
                };
            }
            else
            {
                if (!scene.Actors.ContainsKey(actor)) throw new ArgumentException("No installed actor for an alignment query.");
                var result = hasResult ? BindResultEffects<ActorAlignment>(effects, static name => throw new ArgumentException("Unknown alignment number: " + name), static name => name == "facing" ? static value => value.Facing : throw new ArgumentException("Unknown alignment flag: " + name)) : null;
                apply = (XenoWorld world, in PresentationReceipt receipt) =>
                {
                    var error = scene.QueryActorAlignment(actor, new((float)x(world), (float)y(world), (float)z(world)), out var alignment); if (error != Error.Ok) return error;
                    if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return Error.Unconfigured;
                    return (result == null ? events.Complete(receipt) : events.Complete(receipt, alignment, result)) ? Error.Ok : Error.InvalidData;
                };
            }
        }
        else
        {
            var result = hasResult ? BindResultEffects<CameraOrbit>(effects, static name => name switch
            { "heading" => static value => value.Heading, "pitch" => static value => value.Pitch, "distance" => static value => value.Distance, _ => throw new ArgumentException("Unknown camera orbit result: " + name) }) : null;
            apply = (XenoWorld _, in PresentationReceipt receipt) =>
            {
                if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return Error.Unconfigured; var orbit = scene.MeasureCameraOrbit();
                return (result == null ? events.Complete(receipt) : events.Complete(receipt, orbit, result)) ? Error.Ok : Error.InvalidData;
            };
        }
        var prepared = new XenoPresentation(apply, OwnsCompletion: true); return _ => prepared;
    }
}
