using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindActorAttachment(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); var scene = _scene;
        string actor = args.GetProperty("actor").GetString()!;
        if (scene.PrepareActorPresentation(actor) != Error.Ok) throw new ArgumentException("Missing installed attachment actor: " + actor);
        foreach (var property in args.EnumerateObject())
            if (!(property.Name == "actor" || type=="actor.parent" && property.Name is "target" or "node" || type=="actor.camera_space" && property.Name=="enabled" || type == "actor.attach" && property.Name is "target" or "position_actor" or "node" or "offset" or "offset_x" or "offset_y" or "offset_z" or "axes" or "follow" or "inherit_heading" or "position_quantum" or "position_rounding" or "target_drawing_anchor" or "subject_drawing_anchor")) throw new ArgumentException("Unbound attachment argument: " + property.Name);
        bool bound = command.TryGetProperty("args_from", out var operands);
        if (bound) foreach (var property in operands.EnumerateObject())
            if (type != "actor.attach" || property.Name is not ("target" or "offset" or "offset_x" or "offset_y" or "offset_z")) throw new ArgumentException("Unbound attachment operand: " + property.Name);
        XenoPresentationAction apply;
        if (type == "actor.detach") apply = (XenoWorld _, in PresentationReceipt _) => scene.DetachActor(actor);
        else if (type == "actor.remove") apply = (XenoWorld _, in PresentationReceipt _) => scene.RemoveActor(actor);
        else if(type=="actor.camera_space")
        {
            bool enabled=args.GetProperty("enabled").GetBoolean();
            apply=(XenoWorld _,in PresentationReceipt _)=>scene.SetActorCameraSpace(actor,enabled);
        }
        else if(type=="actor.parent")
        {
            string parent=args.GetProperty("target").GetString()!;
            string node=args.TryGetProperty("node",out var parentNode)?parentNode.GetString()!:"";
            if(node!="" && scene.BindAttachmentAnchor(parent,node,out _)!=Error.Ok)throw new ArgumentException("Missing installed parent anchor: "+node);
            apply=(XenoWorld _,in PresentationReceipt _)=>scene.ParentActor(actor,parent,node);
        }
        else
        {
            Func<XenoWorld, string>? target = null;
            string? literalTarget = args.TryGetProperty("target", out var source) ? source.GetString() : null;
            if (literalTarget != null) target = _ => literalTarget;
            if (bound && operands.TryGetProperty("target", out var path)) { target = TextPath(path); literalTarget = null; }
            if (target == null) throw new ArgumentException("An attachment needs a bound target.");
            string positionActor=args.TryGetProperty("position_actor",out var positionSource)?positionSource.GetString()!:"";
            string node = args.TryGetProperty("node", out source) ? source.GetString()! : ""; Node3D? anchor = null;
            if (node != "" && (literalTarget == null || scene.BindAttachmentAnchor(literalTarget, node, out anchor) != Error.Ok)) throw new ArgumentException("Missing installed attachment anchor: " + node);
            bool follow = !args.TryGetProperty("follow", out source) || source.GetBoolean(), inherit = args.TryGetProperty("inherit_heading", out source) && source.GetBoolean();
            float quantum = args.TryGetProperty("position_quantum", out source) ? source.GetSingle() : 0;
            if (!float.IsFinite(quantum) || quantum < 0 || quantum > 0 && follow) throw new ArgumentException("Invalid attachment quantization.");
            PositionAxes axes = PositionAxes.Xyz;
            if (args.TryGetProperty("axes", out source))
            {
                axes = 0; foreach (var item in source.EnumerateArray()) axes |= item.GetString() switch { "x" => PositionAxes.X, "y" => PositionAxes.Y, "z" => PositionAxes.Z, _ => throw new ArgumentException("Invalid attachment axis.") };
            }
            int targetDrawingAnchor=args.TryGetProperty("target_drawing_anchor",out var targetAnchor)?targetAnchor.GetInt32():-1,subjectDrawingAnchor=args.TryGetProperty("subject_drawing_anchor",out var subjectAnchor)?subjectAnchor.GetInt32():-1;
            var rounding = default(AttachmentRounding);
            if (args.TryGetProperty("position_rounding", out source))
            {
                if (source.GetArrayLength() != 3) throw new ArgumentException("Attachment rounding needs three axes.");
                Span<PositionRounding> modes = stackalloc PositionRounding[3];
                for (int axis = 0; axis < 3; axis++) modes[axis] = source[axis].GetString() switch { "floor" => PositionRounding.Floor, "ceil" => PositionRounding.Ceiling, "nearest" => PositionRounding.Nearest, _ => throw new ArgumentException("Invalid attachment rounding.") };
                rounding = new(modes[0], modes[1], modes[2]);
            }
            Func<XenoWorld, double> x = static _ => 0, y = static _ => 0, z = static _ => 0;
            if (args.TryGetProperty("offset", out source))
            {
                if (source.GetArrayLength() != 3) throw new ArgumentException("An attachment offset needs three coordinates.");
                x = NumberLiteral(source[0]); y = NumberLiteral(source[1]); z = NumberLiteral(source[2]);
            }
            if (bound && operands.TryGetProperty("offset", out path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
            if (args.TryGetProperty("offset_x", out source)) x = NumberLiteral(source);
            if (args.TryGetProperty("offset_y", out source)) y = NumberLiteral(source);
            if (args.TryGetProperty("offset_z", out source)) z = NumberLiteral(source);
            if (bound && operands.TryGetProperty("offset_x", out path)) x = NumberPath(path);
            if (bound && operands.TryGetProperty("offset_y", out path)) y = NumberPath(path);
            if (bound && operands.TryGetProperty("offset_z", out path)) z = NumberPath(path);
            apply = (XenoWorld world, in PresentationReceipt _) => scene.AttachActor(actor, target(world), new((float)x(world), (float)y(world), (float)z(world)), axes, follow, inherit, quantum, rounding, anchor, node,targetDrawingAnchor,subjectDrawingAnchor,positionActor);
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
}
