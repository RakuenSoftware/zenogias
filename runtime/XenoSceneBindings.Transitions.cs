using System;
using System.Globalization;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindWorldMapTransition(JsonElement command)
    {
        if (!command.TryGetProperty("await", out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A world-map handoff requires an owned terminal receipt.");
        var args = command.GetProperty("args");
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("return_field" or "position" or "yaw" or "mode")) throw new ArgumentException("Unbound world-map handoff argument: " + property.Name);
        Func<XenoWorld, long>? target = args.TryGetProperty("return_field", out var value) ? IntegerLiteral(value) : null,
            position = args.TryGetProperty("position", out value) ? IntegerLiteral(value) : null,
            yaw = args.TryGetProperty("yaw", out value) ? IntegerLiteral(value) : null,
            mode = args.TryGetProperty("mode", out value) ? IntegerLiteral(value) : null;
        if (command.TryGetProperty("args_from", out var operands)) foreach (var property in operands.EnumerateObject())
            switch (property.Name)
            {
                case "return_field": target = IntegerPath(property.Value); break;
                case "position": position = IntegerPath(property.Value); break;
                case "yaw": yaw = IntegerPath(property.Value); break;
                case "mode": mode = IntegerPath(property.Value); break;
                default: throw new ArgumentException("Unbound world-map handoff operand: " + property.Name);
            }
        if (target == null || position == null || yaw == null || mode == null) throw new ArgumentException("A world-map handoff requires a field, entry, yaw and travel mode.");
        var scene = _scene; var field = Field;
        var prepared = new XenoPresentation((XenoWorld world, in PresentationReceipt receipt) =>
        {
            long destination = target(world), entry = position(world), direction = yaw(world), travel = mode(world);
            if (destination is < -32768 or > 65535 || entry is < -32768 or > 65535 || direction is < -32768 or > 65535 || travel is < -32768 or > 65535) return Error.InvalidParameter;
            int cameraYaw = (ushort)direction == 0xffff ? Mathf.RoundToInt(scene.OrbitHeading * 4096 / Mathf.Tau) & 0xfff : ((int)direction + 0x800) & 0xfff;
            var arrival = new FieldDestination(unchecked((ushort)destination), unchecked((ushort)entry), WorldMap: new(cameraYaw, unchecked((ushort)travel)));
            if (!field.Transition.Request(arrival, receipt, approach: false)) return Error.Busy;
            field.EncountersEnabled = false; return Error.Ok;
        }, OwnsCompletion: true);
        return _ => prepared;
    }

    /// <summary>Retail 80092894 mode 1: steer the controlled actor toward a source (x,z) point as with held input.</summary>
    private Func<XenoWorld, XenoPresentation> BindPlayerApproach(JsonElement command)
    {
        if (!command.TryGetProperty("await", out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A player approach requires an owned receipt.");
        var args = command.GetProperty("args"); Func<XenoWorld, long>? x = null, z = null;
        foreach (var property in args.EnumerateObject())
            switch (property.Name) { case "x": x = IntegerLiteral(property.Value); break; case "z": z = IntegerLiteral(property.Value); break; default: throw new ArgumentException("Unbound player approach argument: " + property.Name); }
        if (command.TryGetProperty("args_from", out var operands)) foreach (var property in operands.EnumerateObject())
            switch (property.Name) { case "x": x = IntegerPath(property.Value); break; case "z": z = IntegerPath(property.Value); break; default: throw new ArgumentException("Unbound player approach operand: " + property.Name); }
        if (x == null || z == null) throw new ArgumentException("A player approach requires both source coordinates.");
        var scene = _scene; var field = Field;
        foreach (var actor in scene.Actors.Keys)
            if (scene.PrepareActorTravel(actor) != Error.Ok) throw new ArgumentException("Cannot prepare the approach actor: " + actor);
        string steered = ""; ScriptEntityState? steeredBody = null;
        // Mode 1 clears the steered body's flags4 0x38 (and so its unrestricted walkmesh layers) on either ending.
        ActorTravelCompletion arrived = (in PresentationReceipt receipt, ActorTravelEnd _) =>
        {
            if (steered != "") ApproachLayerPolicy.End(scene, steered);
            if (steeredBody != null) steeredBody.Flags4 &= ~0x38u;
            steered = ""; steeredBody = null; field.Events?.Complete(receipt);
        };
        var prepared = new XenoPresentation((XenoWorld world, in PresentationReceipt receipt) =>
        {
            if (!scene.Actors.TryGetValue(scene.PlayerId, out var player)) return Error.DoesNotExist;
            if (!int.TryParse(scene.PlayerId, NumberStyles.None, CultureInfo.InvariantCulture, out int controlled) || (uint)controlled >= field.Entities.Length) return Error.DoesNotExist;
            long sourceX = x(world), sourceZ = z(world);
            if (sourceX is < -32768 or > 32767 || sourceZ is < -32768 or > 32767) return Error.InvalidParameter;
            var layers = ApproachLayerPolicy.Begin(scene, scene.PlayerId); if (layers != Error.Ok) return layers;
            steered = scene.PlayerId; steeredBody = field.Entities[controlled]; steeredBody.Flags4 |= 0x38;
            // The same speed, 16-unit arrival radius and 65 blocked ticks as the exit approach.
            return scene.ApproachActor(scene.PlayerId, new(sourceX / 64f, player.Position.Y, sourceZ / 64f), 8f / 64 * (float)scene.PresentationHz, 16f / 64, 65, 1f / 64, receipt, arrived);
        }, OwnsCompletion: true);
        return _ => prepared;
    }

    private Func<XenoWorld, XenoPresentation> BindFieldTransition(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; bool approach = type == "field.exit";
        if (!command.TryGetProperty("await", out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A terminal field handoff requires an owned receipt.");
        var args = command.GetProperty("args");
        foreach (var property in args.EnumerateObject())
            if (!(property.Name is "field" or "entry" || !approach && property.Name is "mode" or "ticks" || approach && property.Name == "actor")) throw new ArgumentException("Unbound field handoff argument: " + property.Name);
        Func<XenoWorld, long>? target = args.TryGetProperty("field", out var value) ? IntegerLiteral(value) : null,
            entry = args.TryGetProperty("entry", out value) ? IntegerLiteral(value) : null;
        // Only opcode 12 writes the transition registers 800b0048 / 800afd14; every other change serves the values the
        // field program stores on entry and after each change (80070868, 800a63c0): mode 2 over 0x20 frames.
        Func<XenoWorld, long> mode = args.TryGetProperty("mode", out value) ? IntegerLiteral(value) : static _ => 2,
            ticks = args.TryGetProperty("ticks", out value) ? IntegerLiteral(value) : static _ => 0x20;
        if (command.TryGetProperty("args_from", out var operands)) foreach (var property in operands.EnumerateObject())
            switch (property.Name)
            {
                case "field": target = IntegerPath(property.Value); break;
                case "entry": entry = IntegerPath(property.Value); break;
                case "mode" when !approach: mode = IntegerPath(property.Value); break;
                case "ticks" when !approach: ticks = IntegerPath(property.Value); break;
                default: throw new ArgumentException("Unbound field handoff operand: " + property.Name);
            }
        if (target == null || entry == null) throw new ArgumentException("A field handoff requires a destination and entry.");
        var scene = _scene; var field = Field;
        string exit = approach ? args.GetProperty("actor").GetString()! : "";
        if (approach)
        {
            if (!scene.Actors.ContainsKey(exit)) throw new ArgumentException("The exit has no installed actor: " + exit);
            // Any party member can become the controlled actor. Prepare native jobs at load, never on exit dispatch.
            foreach (var actor in scene.Actors.Keys)
                if (scene.PrepareActorTravel(actor) != Error.Ok) throw new ArgumentException("Cannot prepare the exit approach actor: " + actor);
        }
        ActorTravelCompletion arrived = (in PresentationReceipt receipt, ActorTravelEnd ending) =>
        {
            if (ending is ActorTravelEnd.Arrived or ActorTravelEnd.Blocked) field.Transition.Arrive(receipt);
            else field.Transition.Cancel(receipt);
        };
        var prepared = new XenoPresentation((XenoWorld world, in PresentationReceipt receipt) =>
        {
            long destination = target(world), spawn = entry(world), transitionMode = mode(world), fadeTicks = ticks(world);
            if (destination is < 0 or > 65535 || spawn is < 0 or > 65535 || transitionMode is < 0 or > 65535 || fadeTicks is < 0 or > 65535) return Error.InvalidParameter;
            if (field.Transition.Phase != FieldTransitionPhase.Idle) return Error.Busy;
            int direction = scene.TryGetActorFacing(scene.PlayerId, out var facing) ? facing.Sector : 0;
            var camera = scene.CameraTarget - scene.CameraEye;
            int cameraTan = (Mathf.RoundToInt(Mathf.Atan2(camera.Z, camera.X) * 4096 / Mathf.Tau) - 0x400) & 0xfff;
            int cameraDirection = (7 - ((cameraTan - 0x100) >> 9)) & 7;
            ScriptEntityState? body = null;
            if (approach)
            {
                if (!int.TryParse(scene.PlayerId, NumberStyles.None, CultureInfo.InvariantCulture, out int controlled) || (uint)controlled >= field.Entities.Length ||
                    !scene.TryGetActorModelRotation(exit, out var rotation)) return Error.DoesNotExist;
                float angle = rotation.Y - Mathf.Tau * 0x20 / 4096;
                var position = scene.Actors[exit].Position + scene.ActorInteractionOffsets.GetValueOrDefault(exit);
                position = (position * 64).Floor() / 64;
                position.X += (Mathf.RoundToInt(Mathf.Sin(angle) * 4096) * 40 >> 12) / 64f;
                position.Z += (Mathf.RoundToInt(Mathf.Cos(angle) * 4096) * -40 >> 12) / 64f;
                var error = scene.ApproachActor(scene.PlayerId, position, 8f / 64 * (float)scene.PresentationHz, 16f / 64, 65, 1f / 64, receipt, arrived);
                if (error != Error.Ok) return error;
                body = field.Entities[controlled];
            }
            return field.RequestTransition(world, new((int)destination, (int)spawn, (int)transitionMode, (int)fadeTicks), receipt, direction, cameraDirection, approach, body) ? Error.Ok : Error.Busy;
        }, OwnsCompletion: true);
        return _ => prepared;
    }
}
