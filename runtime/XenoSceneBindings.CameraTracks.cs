using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld, XenoPresentation> BindCameraTrack(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); var scene = _scene; var field = Field;
        bool bound = command.TryGetProperty("args_from", out var operands);
        foreach (var property in args.EnumerateObject())
        {
            bool accepted = type switch
            {
                "camera.scale" => property.Name is "value" or "ticks", "camera.projection" => property.Name is "value" or "ticks", "camera.orbit" => property.Name is "sector" or "ticks",
                "camera.orbit_by" => property.Name is "radians" or "ticks", "camera.pitch" => property.Name is "degrees" or "ticks",
                "camera.interpolate" => property.Name is "component" or "ticks" or "snap_start",
                "camera.radial" => false,
                "camera.snap" => property.Name is "component" or "destination" or "destination_actor",
                "camera.motion" => property.Name is "component" or "destination" or "destination_actor" or "speed" or "max_ticks" or "stop_distance", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        if (bound) foreach (var property in operands.EnumerateObject())
        {
            bool accepted = type switch
            {
                "camera.scale" => property.Name is "value" or "ticks", "camera.projection" => property.Name is "value" or "ticks", "camera.orbit" => property.Name is "sector" or "ticks",
                "camera.orbit_by" => property.Name is "radians" or "ticks", "camera.pitch" => property.Name is "degrees" or "ticks",
                "camera.radial" => property.Name is "rotation" or "distance",
                "camera.interpolate" => property.Name == "ticks", "camera.snap" => property.Name == "destination",
                "camera.motion" => property.Name is "destination" or "destination_actor" or "speed" or "max_ticks" or "stop_distance", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        }
        bool awaited = command.TryGetProperty("await", out var wait) && wait.GetBoolean();
        CameraCompletion? completed = awaited ? (in PresentationReceipt receipt, bool _) => field.Events?.Complete(receipt) : null;
        XenoPresentationAction apply;
        if(type=="camera.radial")
        {
            if(!bound || !operands.TryGetProperty("rotation",out var rotation) || !operands.TryGetProperty("distance",out var distance))throw new ArgumentException("A radial camera needs prepared orientation and distance.");
            var pitch=NumberPath(rotation,component:"x");var yaw=NumberPath(rotation,component:"y");var roll=NumberPath(rotation,component:"z");var radius=NumberPath(distance);
            apply=(XenoWorld world,in PresentationReceipt _) =>
            {
                double x=pitch(world),y=yaw(world),z=roll(world),r=radius(world);
                if(!double.IsFinite(x) || !double.IsFinite(y) || z!=0 || !double.IsFinite(r) || r<=0 || r>32767)return Error.InvalidParameter;
                int sx=(int)Math.Round(Math.Sin(x)*4096),cx=(int)Math.Round(Math.Cos(x)*4096),sy=(int)Math.Round(Math.Sin(y)*4096),cy=(int)Math.Round(Math.Cos(y)*4096),units=(int)r;
                var at=scene.CameraTarget;
                var point=new Vector3(((int)Math.Floor(at.X*64)-((cy*units)>>12))/64f,((int)Math.Ceiling(at.Y*64)+(((sx*sy)>>12)*units>>12))/64f,((int)Math.Floor(at.Z*64)-(((-cx*sy)>>12)*units>>12))/64f);
                return scene.SnapCamera(CameraPart.Eye,point);
            };
        }
        else if (type is "camera.snap" or "camera.motion" or "camera.interpolate")
        {
            CameraPart component = args.GetProperty("component").GetString() switch { "eye" => CameraPart.Eye, "target" => CameraPart.Target, _ => throw new ArgumentException("Invalid camera position component.") };
            if (type == "camera.interpolate")
            {
                Func<XenoWorld, long> ticks = args.TryGetProperty("ticks", out var duration) ? IntegerLiteral(duration) : static _ => 1;
                if (bound && operands.TryGetProperty("ticks", out var path)) ticks = IntegerPath(path);
                bool snap = args.TryGetProperty("snap_start", out var flag) && flag.GetBoolean();
                apply = (XenoWorld world, in PresentationReceipt receipt) => scene.InterpolateCamera(component, checked((int)ticks(world)), snap, receipt, completed);
            }
            else
            {
                Func<XenoWorld, double>? x = null, y = null, z = null;
                if (args.TryGetProperty("destination", out var point)) { x = NumberLiteral(point.GetProperty("x")); y = NumberLiteral(point.GetProperty("y")); z = NumberLiteral(point.GetProperty("z")); }
                if (bound && operands.TryGetProperty("destination", out var path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
                if(type=="camera.snap" && args.TryGetProperty("destination_actor",out var sourceActor))
                {
                    if(x!=null || y!=null || z!=null)throw new ArgumentException("A camera snap needs one destination owner.");
                    if(!scene.Actors.TryGetValue(sourceActor.GetString()!,out var actor))throw new ArgumentException("A camera snap needs an installed drawing actor.");
                    x=_=>actor.Position.X;y=_=>actor.Position.Y;z=_=>actor.Position.Z;
                }
                if(type=="camera.motion" && (args.TryGetProperty("destination_actor",out var goalActor) || bound && operands.TryGetProperty("destination_actor",out goalActor)))
                {
                    // A goal captured from an actor's current position when the move starts (battle BC C0/C1).
                    if(x!=null || y!=null || z!=null)throw new ArgumentException("A camera move needs one destination owner.");
                    Func<XenoWorld,Node3D?> owner;
                    if(goalActor.ValueKind==JsonValueKind.String)
                    {
                        if(!scene.Actors.TryGetValue(goalActor.GetString()!,out var fixedActor))throw new ArgumentException("A camera move needs an installed actor.");
                        owner=_=>fixedActor;
                    }
                    else { var selected=TextPath(goalActor); owner=world=>scene.Actors.TryGetValue(selected(world),out var found)?found:null; }
                    x=world=>owner(world)?.Position.X??double.NaN;y=world=>owner(world)?.Position.Y??double.NaN;z=world=>owner(world)?.Position.Z??double.NaN;
                }
                if (x == null || y == null || z == null) throw new ArgumentException("A camera move needs bound coordinates.");
                if (type == "camera.snap") apply = (XenoWorld world, in PresentationReceipt _) => scene.SnapCamera(component, new((float)x(world), (float)y(world), (float)z(world)));
                else
                {
                    Func<XenoWorld, double>? speed = args.TryGetProperty("speed", out var scalar) ? NumberLiteral(scalar) : null;
                    Func<XenoWorld, double> stop = args.TryGetProperty("stop_distance", out scalar) ? NumberLiteral(scalar) : static _ => 0;
                    Func<XenoWorld, long>? ticks = args.TryGetProperty("max_ticks", out var duration) ? IntegerLiteral(duration) : null;
                    if (bound && operands.TryGetProperty("speed", out path)) speed = NumberPath(path);
                    if (bound && operands.TryGetProperty("stop_distance", out path)) stop = NumberPath(path);
                    if (bound && operands.TryGetProperty("max_ticks", out path)) ticks = IntegerPath(path);
                    if (speed == null || ticks == null) throw new ArgumentException("A camera move needs a speed and source timeout.");
                    apply = (XenoWorld world, in PresentationReceipt receipt) => scene.MoveCamera(component, new((float)x(world), (float)y(world), (float)z(world)), (float)speed(world), checked((int)ticks(world)), (float)stop(world), receipt, completed);
                }
            }
        }
        else
        {
            string name = type switch { "camera.scale" or "camera.projection" => "value", "camera.orbit" => "sector", "camera.orbit_by" => "radians", _ => "degrees" };
            Func<XenoWorld, double>? value = args.TryGetProperty(name, out var literal) ? NumberLiteral(literal) : null;
            Func<XenoWorld, long> ticks = args.TryGetProperty("ticks", out var duration) ? IntegerLiteral(duration) : static _ => 1;
            if (bound && operands.TryGetProperty(name, out var path)) value = NumberPath(path);
            if (bound && operands.TryGetProperty("ticks", out path)) ticks = IntegerPath(path);
            if (value == null) throw new ArgumentException("A camera transition needs a bound value.");
            CameraPart component = type switch { "camera.scale" => CameraPart.Scale, "camera.pitch" => CameraPart.Pitch, "camera.projection" => CameraPart.Projection, _ => CameraPart.Orbit };
            double scale = type == "camera.orbit" ? Math.PI / 4 : type == "camera.pitch" ? Math.PI / 180 : 1; bool relative = type == "camera.orbit_by";
            apply = (XenoWorld world, in PresentationReceipt receipt) =>
            {
                float scalar=(float)(value(world)*scale);
                // Original zooms can start at focal zero. Godot requires a
                // finite perspective; the nearest source pixel focal is one.
                if(component==CameraPart.Projection)scalar=Math.Max(1/112f,scalar);
                return scene.SetCameraScalar(component,scalar,checked((int)ticks(world)),relative,receipt,completed);
            };
        }
        var prepared = new XenoPresentation(apply, OwnsCompletion: awaited && type != "camera.snap"); return _ => prepared;
    }
}
