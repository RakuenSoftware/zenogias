using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindCameraWait(JsonElement command)
    {
        var args = command.GetProperty("args"); var scene = _scene; var field = Field;
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("components" or "fit_tolerance" or "clock" or "frame_group" or "period")) throw new ArgumentException("Unbound camera wait argument: " + property.Name);
        if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A camera wait requires a prepared subscription.");
        if (!command.TryGetProperty("await", out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A camera wait needs an owned receipt.");
        var source = args.GetProperty("components"); var components = new CameraPart[source.GetArrayLength()]; int index = 0;
        foreach (var component in source.EnumerateArray()) components[index++] = component.GetString() switch { "eye" => CameraPart.Eye, "target" => CameraPart.Target, "scale" => CameraPart.Scale, "orbit" => CameraPart.Orbit, "pitch" => CameraPart.Pitch, "focal" => CameraPart.Projection, _ => throw new ArgumentException("Invalid camera wait component.") };
        double tolerance = -1;
        if (args.TryGetProperty("fit_tolerance", out var threshold)) { tolerance = threshold.GetDouble(); if (!double.IsFinite(tolerance) || tolerance <= 0 || tolerance > float.MaxValue) throw new ArgumentException("Invalid camera convergence tolerance."); }
        bool actorClock = args.TryGetProperty("clock", out var clock) && clock.GetString() switch { "actors" => true, "presentation" => false, _ => throw new ArgumentException("Invalid camera wait clock.") };
        // Source Gear OP69: wait for the authored shot's tracks carrying this tag, sampled once per camera step.
        int frameGroup = args.TryGetProperty("frame_group", out var tag) ? tag.GetInt32() : -1, period = args.TryGetProperty("period", out var step) ? step.GetInt32() : 1;
        if (frameGroup < -1 || period < 1) throw new ArgumentException("Invalid camera frame wait group or period.");
        scene.PrepareCameraWaits();
        CameraCompletion completed = (in PresentationReceipt receipt, bool _) => field.Events?.Complete(receipt);
        var prepared = new XenoPresentation((XenoWorld _, in PresentationReceipt receipt) => scene.WaitForCamera(components, receipt, completed, tolerance, actorClock, frameGroup, period), OwnsCompletion: true);
        return _ => prepared;
    }

    private Func<XenoWorld, XenoPresentation> BindCameraFraming(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); var scene = _scene;
        if (command.TryGetProperty("await", out var wait) && wait.GetBoolean()) throw new ArgumentException("Camera framing changes are immediate; await camera.wait for convergence.");
        foreach (var property in args.EnumerateObject())
        {
            bool valid = type switch
            {
                "camera.frame" or "camera.restore" or "camera.hold_channels" => false,
                "camera.fit" => property.Name is "enabled" or "actors" or "reference_size" or "reference_distance" or "minimum_distance" or "radius" or "azimuth" or "elevation" or "projection_quantum" or "quantum" or "response" or "visible_only" or "allow_empty" or "snap",
                "camera.bind" => property.Name is "component" or "actor" or "other_actor" or "position" or "height" or "ticks" or "mode" or "period" or "group",
                "camera.channel" => property.Name is "channel" or "start" or "end" or "ticks" or "mode" or "quantum" or "relative_start" or "relative_end" or "shortest" or "basis_actor" or "basis_offset" or "period" or "group", _ => false
            };
            if (!valid) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        bool dynamic = command.TryGetProperty("args_from", out var operands);
        if (dynamic) foreach (var property in operands.EnumerateObject())
        {
            bool valid = type switch { "camera.fit"=>property.Name=="actors", "camera.bind" => property.Name is "position" or "height" or "ticks", "camera.channel" => property.Name is "start" or "end" or "ticks" or "quantum" or "basis_offset", _ => false };
            if (!valid) throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        }
        XenoPresentationAction apply;
        if (type == "camera.frame") apply = (XenoWorld _, in PresentationReceipt _) => { scene.BeginCameraFrame(); return Error.Ok; };
        else if(type=="camera.hold_channels") apply=(XenoWorld _,in PresentationReceipt _) => {scene.CameraFrame.HoldChannelsOnce=true;return Error.Ok;};
        else if (type == "camera.restore") apply = (XenoWorld _, in PresentationReceipt _) => { scene.RestoreCameraFrame(); return Error.Ok; };
        else if (type == "camera.fit")
        {
            if (args.TryGetProperty("enabled", out var enabled) && !enabled.GetBoolean()) apply = (XenoWorld _, in PresentationReceipt _) => scene.FitCamera(null);
            else
            {
                var names = new List<string>();Func<XenoWorld,long>? mask=null;
                if (dynamic && operands.TryGetProperty("actors",out var actorMask))
                {
                    if (!_nativeBattleDrawing) throw new ArgumentException("A dynamic source camera selection requires its native battle binding.");
                    mask=IntegerPath(actorMask);for (int slot=0;slot<11;slot++) names.Add(slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                else
                {
                var actors = args.GetProperty("actors");
                if (actors.ValueKind == JsonValueKind.Array) foreach (var actor in actors.EnumerateArray()) { string name = actor.ValueKind == JsonValueKind.String ? actor.GetString()! : actor.GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture); if (!names.Contains(name)) names.Add(name); }
                else if (actors.ValueKind == JsonValueKind.Object) foreach (var actor in actors.EnumerateObject()) { string name = actor.Value.ValueKind == JsonValueKind.String ? actor.Value.GetString()! : actor.Value.GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture); if (!names.Contains(name)) names.Add(name); }
                else throw new ArgumentException("A camera fit needs prepared actor identities.");
                }
                if (args.TryGetProperty("reference_size", out var dimensions) && dimensions.GetArrayLength() != 2) throw new ArgumentException("Invalid camera reference size.");
                var reference = args.TryGetProperty("reference_size", out var size) ? new Vector2(size[0].GetSingle(), size[1].GetSingle()) : scene.GetViewport().GetVisibleRect().Size;
                bool snap = args.TryGetProperty("snap", out var flag) && flag.GetBoolean();
                var fitting = new CameraFitting { Actors = names.ToArray(), ReferenceSize = reference, ReferenceDistance = args.GetProperty("reference_distance").GetSingle(), MinimumDistance = args.GetProperty("minimum_distance").GetSingle(), Radius = args.GetProperty("radius").GetSingle(),
                    Azimuth = args.TryGetProperty("azimuth", out var value) ? value.GetSingle() : 0, Elevation = args.TryGetProperty("elevation", out value) ? value.GetSingle() : 0,
                    Quantum = args.TryGetProperty("quantum", out value) ? value.GetSingle() : 0, ProjectionQuantum = args.TryGetProperty("projection_quantum", out value) ? value.GetSingle() : 0,
                    Response = args.TryGetProperty("response", out value) ? value.GetSingle() : 1, VisibleOnly = !args.TryGetProperty("visible_only", out flag) || flag.GetBoolean(), AllowEmpty = args.TryGetProperty("allow_empty", out flag) && flag.GetBoolean() };
                apply = (XenoWorld world, in PresentationReceipt _) => { if (mask!=null) { long selected=mask(world);if (selected is <0 or >0x7ff) return Error.InvalidData;fitting.SelectionMask=(ulong)selected; } fitting.Snap = snap; return scene.FitCamera(fitting); };
            }
        }
        else
        {
            CameraCurve curve = args.TryGetProperty("mode", out var mode) ? mode.GetString() switch { "linear" => CameraCurve.Linear, "approach" => CameraCurve.Approach, _ => throw new ArgumentException("Invalid camera curve.") } : CameraCurve.Linear;
            Func<XenoWorld, long> ticks = args.TryGetProperty("ticks", out var value) ? IntegerLiteral(value) : static _ => 1;
            if (dynamic && operands.TryGetProperty("ticks", out var path)) ticks = IntegerPath(path);
            // Ticks per curve step and the group a frame-group camera.wait names (source: 30 Hz camera steps and the wait tag).
            int period = args.TryGetProperty("period", out value) ? value.GetInt32() : 1, group = args.TryGetProperty("group", out value) ? value.GetInt32() : 0;
            if (period < 1 || group < 0) throw new ArgumentException("Invalid camera frame step period or group.");
            if (type == "camera.bind")
            {
                CameraPart part = args.GetProperty("component").GetString() switch { "eye" => CameraPart.Eye, "target" => CameraPart.Target, _ => throw new ArgumentException("Invalid camera binding component.") };
                string? actor = args.TryGetProperty("actor", out value) ? value.GetString() : null, other = args.TryGetProperty("other_actor", out value) ? value.GetString() : null;
                Func<XenoWorld, double> x = static _ => 0, y = static _ => 0, z = static _ => 0, height = args.TryGetProperty("height", out value) ? NumberLiteral(value) : static _ => 0;
                if (args.TryGetProperty("position", out var point)) { x = NumberLiteral(point.GetProperty("x")); y = NumberLiteral(point.GetProperty("y")); z = NumberLiteral(point.GetProperty("z")); }
                if (dynamic && operands.TryGetProperty("position", out path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
                if (dynamic && operands.TryGetProperty("height", out path)) height = NumberPath(path);
                apply = (XenoWorld world, in PresentationReceipt _) => scene.BindCameraFrame(part, new((float)x(world), (float)y(world), (float)z(world)), actor, other, (float)height(world), checked((int)ticks(world)), curve, period, group);
            }
            else
            {
                CameraChannel channel = args.GetProperty("channel").GetString() switch { "heading" => CameraChannel.Heading, "target_heading" => CameraChannel.TargetHeading, "pitch" => CameraChannel.Pitch, "distance" => CameraChannel.Distance, "target_distance" => CameraChannel.TargetDistance, "target_height" => CameraChannel.TargetHeight, "eye_height" => CameraChannel.EyeHeight, _ => throw new ArgumentException("Invalid camera frame channel.") };
                Func<XenoWorld, double> start = args.TryGetProperty("start", out value) ? NumberLiteral(value) : static _ => 0, end = args.TryGetProperty("end", out value) ? NumberLiteral(value) : static _ => 0,
                    quantum = args.TryGetProperty("quantum", out value) ? NumberLiteral(value) : static _ => 0, basis = args.TryGetProperty("basis_offset", out value) ? NumberLiteral(value) : static _ => 0;
                if (!args.TryGetProperty("end", out _) && !(dynamic && operands.TryGetProperty("end", out _))) throw new ArgumentException("A camera channel needs an end value.");
                if (dynamic && operands.TryGetProperty("start", out path)) start = NumberPath(path);
                if (dynamic && operands.TryGetProperty("end", out path)) end = NumberPath(path);
                if (dynamic && operands.TryGetProperty("quantum", out path)) quantum = NumberPath(path);
                if (dynamic && operands.TryGetProperty("basis_offset", out path)) basis = NumberPath(path);
                bool relativeStart = args.TryGetProperty("relative_start", out value) && value.GetBoolean(), relativeEnd = args.TryGetProperty("relative_end", out value) && value.GetBoolean(), shortest = args.TryGetProperty("shortest", out value) && value.GetBoolean();
                string? actor = args.TryGetProperty("basis_actor", out value) ? value.GetString() : null;
                apply = (XenoWorld world, in PresentationReceipt _) => scene.SetCameraFrameChannel(channel, (float)start(world), (float)end(world), checked((int)ticks(world)), curve, (float)quantum(world), relativeStart, relativeEnd, shortest, actor, (float)basis(world), period, group);
            }
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
}
