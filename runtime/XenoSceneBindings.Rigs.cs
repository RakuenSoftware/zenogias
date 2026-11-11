using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindRigPresentation(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); string actor = args.GetProperty("actor").GetString()!;
        var scene = _scene; var field = Field;
        bool dynamic=command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext();
        if (dynamic) foreach (var property in operands.EnumerateObject())
            if (type!="rig.wait" || property.Name!="mode") throw new ArgumentException("Rig instructions require installed clip resources.");
        bool awaited = command.TryGetProperty("await",out var wait) && wait.GetBoolean();
        RigCompletion? completed = awaited ? (in PresentationReceipt receipt,RigAnimationEnd _) => field.Events?.Complete(receipt) : null;
        XenoPresentationAction apply;
        if (type == "rig.copy_pose")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "source")) throw new ArgumentException("Unbound rig pose copy argument: " + property.Name);
            if (awaited) throw new ArgumentException("A rig pose copy owns no blocking receipt.");
            string source = args.GetProperty("source").GetString()!;
            if (scene.PrepareActorPresentation(source) != Error.Ok) throw new ArgumentException("Missing installed rig pose source: " + source);
            apply = (XenoWorld _, in PresentationReceipt _) => scene.CopyRigPose(actor, source);
        }
        else if (type == "rig.track")
        {
            // Source Gear OP1D: a scripted transform track on one bone, stepped on the rig's pose clock.
            foreach (var property in args.EnumerateObject())
                if (property.Name is not ("actor" or "node" or "channel" or "curve" or "start" or "end" or "steps" or "period" or "relative_start" or "relative_end" or "continue" or "rotation_order" or "quantum")) throw new ArgumentException("Unbound rig track argument: " + property.Name);
            if (awaited) throw new ArgumentException("A rig node track owns no blocking receipt.");
            static Vector3 Triple(JsonElement value) => value.GetArrayLength() == 3 ? new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle()) : throw new ArgumentException("A rig track value needs three components.");
            string node = args.GetProperty("node").GetString()!;
            if (scene.BindAttachmentAnchor(actor, node, out var anchor) != Error.Ok || anchor == null) throw new ArgumentException("No installed rig track node: " + node);
            var request = new RigNodeTrackRequest(node,
                args.GetProperty("channel").GetString() switch { "rotation" => RigNodeChannel.Rotation, "position" => RigNodeChannel.Position, "scale" => RigNodeChannel.Scale, _ => throw new ArgumentException("Invalid rig track channel.") },
                args.GetProperty("curve").GetString() switch { "linear" => RigNodeCurve.Linear, "approach" => RigNodeCurve.Approach, "accelerate" => RigNodeCurve.Accelerate, _ => throw new ArgumentException("Invalid rig track curve.") },
                Triple(args.GetProperty("start")), Triple(args.GetProperty("end")), args.GetProperty("steps").GetInt32(), args.TryGetProperty("period", out var period) ? period.GetInt32() : 1,
                args.TryGetProperty("relative_start", out var flag) && flag.GetBoolean(), args.TryGetProperty("relative_end", out flag) && flag.GetBoolean(), args.TryGetProperty("continue", out flag) && flag.GetBoolean(),
                !args.TryGetProperty("rotation_order", out var order) ? EulerOrder.Xyz : order.GetString() switch { "xyz" => EulerOrder.Xyz, "yxz" => EulerOrder.Yxz, _ => throw new ArgumentException("Invalid rig track Euler order.") },
                args.TryGetProperty("quantum", out var quantum) ? quantum.GetSingle() : 0);
            if (request.Steps < 1 || request.Period < 1 || !float.IsFinite(request.Quantum) || request.Quantum < 0) throw new ArgumentException("Invalid rig track length, clock or unit.");
            apply = (XenoWorld _, in PresentationReceipt _) => scene.StartRigNodeTrack(actor, request);
        }
        else if (type is "actor.rig_visible" or "rig.part_visible")
        {
            foreach (var property in args.EnumerateObject()) if (!(property.Name is "actor" or "visible" || type == "rig.part_visible" && property.Name == "part")) throw new ArgumentException("Unbound rig visibility argument: " + property.Name);
            bool visible = args.GetProperty("visible").GetBoolean();
            if (type == "actor.rig_visible") apply = (XenoWorld _,in PresentationReceipt _) => scene.SetRigVisibility(actor,visible);
            else
            {
                string part=args.GetProperty("part").GetString()!;
                if (scene.BindAttachmentAnchor(actor,part,out var anchor) != Error.Ok || anchor is not GeometryInstance3D) throw new ArgumentException("No installed rig geometry part.");
                apply = (XenoWorld _,in PresentationReceipt _) => scene.SetRigPartVisibility(actor,part,visible);
            }
        }
        else if (type == "rig.ribbon")
        {
            if (awaited) throw new ArgumentException("A ribbon emitter does not own a blocking receipt.");
            foreach (var property in args.EnumerateObject())
                if (property.Name is not ("actor" or "slot" or "enabled" or "anchor" or "start" or "end" or "initial_color" or "end_color" or "interval" or "lifetime" or "period" or "fade_period" or "color_fraction_bits" or "screen_space")) throw new ArgumentException("Unbound ribbon argument: " + property.Name);
            int slot = args.GetProperty("slot").GetInt32(); bool enabled = args.GetProperty("enabled").GetBoolean();
            int lifetime = enabled ? args.GetProperty("lifetime").GetInt32() : 1;
            int period = enabled ? args.GetProperty("period").GetInt32() : 1;
            int fadePeriod = enabled && args.TryGetProperty("fade_period", out var fade) ? fade.GetInt32() : period;
            if (period < 1 || fadePeriod < 1) throw new ArgumentException("Invalid ribbon sample or fade clock.");
            int capacity = checked(1 + (int)(((long)lifetime * fadePeriod + period - 1) / period));
            if (lifetime is < 1 or > 255 || scene.PrepareRigRibbon(actor, slot, capacity, out var ribbon) != Error.Ok || ribbon == null) throw new ArgumentException("No prepared rig ribbon storage.");
            if (!enabled) apply = (XenoWorld _, in PresentationReceipt _) => { ribbon.Stop(); return Error.Ok; };
            else
            {
                string name = args.GetProperty("anchor").GetString()!;
                if (scene.BindAttachmentAnchor(actor, name, out var anchor) != Error.Ok || anchor == null) throw new ArgumentException("No installed ribbon anchor.");
                static Vector3 Point(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
                static Color Tint(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle(), 1);
                var start = Point(args.GetProperty("start")); var end = Point(args.GetProperty("end"));
                var initialColor = Tint(args.GetProperty("initial_color")); var endColor = Tint(args.GetProperty("end_color"));
                int interval = args.GetProperty("interval").GetInt32();
                int colorFractionBits = args.TryGetProperty("color_fraction_bits", out var precision) ? precision.GetInt32() : -1;
                // Gear timed record type 3 (retail 800a0368): samples keep their projected screen positions.
                bool screenSpace = args.TryGetProperty("screen_space", out var screen) && screen.GetBoolean();
                apply = (XenoWorld _, in PresentationReceipt _) => ribbon.Start(anchor, start, end, initialColor, endColor, interval, lifetime, period, colorFractionBits, fadePeriod, screenSpace);
            }
        }
        else if(type=="rig.heading")
        {
            if(awaited)throw new ArgumentException("A heading ownership change does not own a wait.");
            foreach(var property in args.EnumerateObject())if(property.Name is not ("actor" or "anchor" or "offset" or "enabled"))throw new ArgumentException("Unbound rig heading argument: "+property.Name);
            string anchor=args.GetProperty("anchor").GetString()!;float offset=args.GetProperty("offset").GetSingle();bool enabled=args.GetProperty("enabled").GetBoolean();
            if(scene.BindAttachmentAnchor(actor,anchor,out _)!=Error.Ok)throw new ArgumentException("Missing installed rig heading root.");
            apply=(XenoWorld _,in PresentationReceipt _)=>scene.SetRigHeadingFromAnimation(actor,anchor,offset,enabled);
        }
        else if(type=="rig.terrain_follow")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("actor" or "enabled"))throw new ArgumentException("Unbound rig altitude argument: "+property.Name);
            bool enabled=args.GetProperty("enabled").GetBoolean();
            apply=(XenoWorld _,in PresentationReceipt _)=>scene.SetRigTerrainFollowing(actor,enabled);
        }
        else if (type == "rig.wait")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "mode")) throw new ArgumentException("Unbound rig wait argument: " + property.Name);
            if (!awaited) throw new ArgumentException("A rig wait requires an owned receipt.");
            Func<XenoWorld,string> mode;
            if (dynamic && operands.TryGetProperty("mode",out var path)) mode=TextPath(path);
            else { string literal=args.TryGetProperty("mode",out var value)?value.GetString()!:"clip"; if (literal is not ("clip" or "blend")) throw new ArgumentException("Invalid rig wait mode."); mode=_=>literal; }
            apply = (XenoWorld world,in PresentationReceipt receipt) => mode(world) switch
            {
                "clip"=>scene.WaitForRig(actor,RigWaitMode.Clip,receipt,completed!),
                "blend"=>scene.WaitForRig(actor,RigWaitMode.Blend,receipt,completed!),
                _=>Error.InvalidParameter
            };
        }
        else if (type == "rig.root_stop")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name != "actor") throw new ArgumentException("Unbound rig root-stop argument: " + property.Name);
            apply = (XenoWorld _,in PresentationReceipt _) => scene.StopRigRootMotion(actor);
        }
        else
        {
            var request = RigAnimation.Load(args,type == "rig.stop");
            // A party slot the player fills holds one bank per Gear it can hold; a Gear's linked variants name that Gear's
            // clips and run only while its bank is active, so the clip is prepared on every bank of the actor that has it.
            bool bound=scene.PrepareRigAnimation(actor,request)==Error.Ok;
            foreach (var bank in scene.RigBanks) if (bank.Key.Actor==actor && scene.PrepareRigAnimation(actor,request,bank.Key.Bank)==Error.Ok) bound=true;
            if (!bound) throw new ArgumentException("Cannot bind installed rig animation for actor " + actor);
            if (awaited && request.Loop && !request.Stop) throw new ArgumentException("A looping rig clip cannot complete a receipt.");
            apply = (XenoWorld _,in PresentationReceipt receipt) => scene.PlayRigAnimation(actor,request,receipt,completed);
        }
        var prepared = new XenoPresentation(apply,OwnsCompletion: awaited && type is "rig.animation" or "rig.stop" or "rig.wait"); return _ => prepared;
    }
}
