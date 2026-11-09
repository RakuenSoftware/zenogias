using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Action<XenoWorld, Vector3> _writeCameraEyeStart = null!, _writeCameraTargetStart = null!;
    private void RegisterCameraState(JsonElement program)
    {
        var scene = _scene; var orbit=Field.CameraOrbit;
        ReadOnlyInteger("presentation/camera/live/projection",_=>checked((int)Math.Round(112*scene.Camera.GetCameraProjection().Y.Y)));
        ReadOnlyInteger("presentation/camera/live/distance",_=>
        {
            var delta=scene.CameraTarget-scene.CameraEye;long x=(long)Math.Floor(delta.X*64),y=(long)Math.Floor(-delta.Y*64),z=(long)Math.Floor(delta.Z*64);
            return (long)Math.Sqrt(x*x+y*y+z*z);
        });
        ReadOnlyInteger("presentation/camera/live/ratio",_=>
        {
            var delta=scene.CameraTarget-scene.CameraEye;long x=(long)Math.Floor(delta.X*64),y=(long)Math.Floor(-delta.Y*64),z=(long)Math.Floor(delta.Z*64),distance=(long)Math.Sqrt(x*x+y*y+z*z);
            if(distance==0)throw new InvalidOperationException("A radial camera needs a nonzero view distance.");
            long projection=(long)Math.Round(112*scene.Camera.GetCameraProjection().Y.Y);return unchecked((short)((projection<<12)/distance));
        });
        for(int index=0;index<3;index++)
        {
            int axis=index;string address="presentation/camera/live/rotation/"+"xyz"[axis];
            Number(address,_=>
            {
                var delta=scene.CameraTarget-scene.CameraEye;double x=Math.Floor(delta.X*64),y=Math.Floor(-delta.Y*64),z=Math.Floor(delta.Z*64);
                return axis==0?-Math.Atan2(y,Math.Sqrt(x*x+z*z)):axis==1?-Math.Atan2(z,x):0;
            },(_,_)=>throw new InvalidOperationException("The live camera orientation is read-only."));ReadDependency(address,"_event_clock");
        }
        Number("presentation/orbit/heading",_=>orbit.Heading,(_,value)=>orbit.Heading=value);
        Number("presentation/orbit/pitch",_=>orbit.Pitch,(_,value)=>orbit.Pitch=value);
        Number("presentation/orbit/distance",_=>orbit.Distance,(_,value)=>orbit.Distance=value);
        for (int index=0;index<3;index++)
        {
            int axis=index;
            Number("presentation/orbit/point/"+"xyz"[index],_=>orbit.Point[axis],(_,value)=>orbit.Point[axis]=(float)value);
            foreach(var component in new[]{CameraPart.Eye,CameraPart.Target})
            {
                string address="presentation/camera/"+(component==CameraPart.Eye?"eye":"target")+"/current/"+"xyz"[index];
                Number(address,_=>(component==CameraPart.Eye?scene.CameraEye:scene.CameraTarget)[axis],(_,_)=>throw new InvalidOperationException("The current camera position is read-only."));ReadDependency(address,"_event_clock");
            }
        }
        Record("presentation/orbit/point",_=>new Vector3(orbit.Point.X,orbit.Point.Y,orbit.Point.Z),(_,point)=>orbit.Point=new(point.X,point.Y,point.Z),
            static literal=>
            {
                var point=new Vector3(literal.GetProperty("x").GetSingle(),literal.GetProperty("y").GetSingle(),literal.GetProperty("z").GetSingle());
                if (!point.IsFinite()) throw new ArgumentException("A source orbit point must be finite."); return point;
            },"presentation/orbit/point/x","presentation/orbit/point/y","presentation/orbit/point/z");
        foreach (var component in new[] { CameraPart.Eye, CameraPart.Target })
            foreach (bool end in new[] { false, true })
            {
                string partName = component == CameraPart.Eye ? "eye" : "target", roleName = end ? "end" : "start";
                string prefix = "presentation/camera/" + partName + "/" + roleName;
                for (int index = 0; index < 3; index++)
                {
                    int axis = index;
                    Number(prefix + "/" + "xyz"[index], _ => (end ? scene.CameraPoints[(int)component].End : scene.CameraPoints[(int)component].Start)[axis],
                        (_, value) =>
                        {
                            var point = end ? scene.CameraPoints[(int)component].End : scene.CameraPoints[(int)component].Start; point[axis] = (float)value;
                            if (scene.SetCameraPoint(component, end, point) != Error.Ok) throw new InvalidOperationException("A camera point component is not finite.");
                        });
                }
                var write = Record(prefix, _ => end ? scene.CameraPoints[(int)component].End : scene.CameraPoints[(int)component].Start,
                    (_, point) => { if (scene.SetCameraPoint(component, end, point) != Error.Ok) throw new InvalidOperationException("A camera point is not finite."); },
                    static literal =>
                    {
                        foreach (var property in literal.EnumerateObject()) if (property.Name is not ("x" or "y" or "z")) throw new ArgumentException("Unknown camera point component: " + property.Name);
                        var point = new Vector3(literal.GetProperty("x").GetSingle(), literal.GetProperty("y").GetSingle(), literal.GetProperty("z").GetSingle());
                        if (!point.IsFinite()) throw new ArgumentException("A camera point must be finite."); return point;
                    }, prefix + "/x", prefix + "/y", prefix + "/z");
                if (!end) { if (component == CameraPart.Eye) _writeCameraEyeStart = write; else _writeCameraTargetStart = write; }
                if (program.GetProperty("world").TryGetProperty("presentation", out var presentation) && presentation.TryGetProperty("camera", out var camera) && camera.TryGetProperty(partName, out var points) && points.TryGetProperty(roleName, out var initial))
                {
                    var point = new Vector3(initial.GetProperty("x").GetSingle(), initial.GetProperty("y").GetSingle(), initial.GetProperty("z").GetSingle());
                    if (scene.SetCameraPoint(component, end, point) != Error.Ok) throw new ArgumentException("Invalid installed camera endpoint.");
                }
            }
    }

    private Func<XenoWorld, XenoPresentation> BindCameraCapture(JsonElement command, JsonElement completionEffects)
    {
        var args = command.GetProperty("args");
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("target" or "position")) throw new ArgumentException("Unbound camera capture argument: " + property.Name);
        bool target = args.TryGetProperty("target", out var flag) && flag.GetBoolean(), position = args.TryGetProperty("position", out flag) && flag.GetBoolean();
        var apply = completionEffects.ValueKind == JsonValueKind.Undefined ? null : BindRecordResultEffects<CameraCapture, Vector3>(completionEffects, static name => name switch
        {
            "eye" => static capture => capture.Eye, "target" => static capture => capture.Target,
            _ => throw new ArgumentException("Unbound camera capture result: " + name)
        });
        var scene = _scene; var field = Field; var writeEye = _writeCameraEyeStart; var writeTarget = _writeCameraTargetStart;
        FlowResultEffect<XenoWorld, CameraCapture> captureResult = (XenoWorld world, in CameraCapture capture) =>
        {
            if (target) writeTarget(world, capture.Target);
            if (position) writeEye(world, capture.Eye);
            apply?.Invoke(world, capture);
        };
        var prepared = new XenoPresentation((XenoWorld _, in PresentationReceipt receipt) =>
        {
            if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return Error.InvalidData;
            var capture = new CameraCapture(scene.CameraEye, scene.CameraTarget);
            return events.Complete(receipt, capture, captureResult) ? Error.Ok : Error.InvalidData;
        }, OwnsCompletion: true);
        return _ => prepared;
    }

    private Func<XenoWorld, XenoPresentation> BindCameraOrbitControl(JsonElement command)
    {
        var args = command.GetProperty("args"); string type = command.GetProperty("type").GetString()!; var scene = _scene;
        foreach (var property in args.EnumerateObject())
            if (!(type == "camera.orbit_stops" ? property.Name == "mask" : property.Name is "enabled" or "step_radians" or "ticks")) throw new ArgumentException("Unbound camera orbit control argument: " + property.Name);
        XenoPresentationAction apply;
        if (type == "camera.orbit_control")
        {
            if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Camera orbit controls need an installed policy.");
            bool enabled = args.GetProperty("enabled").GetBoolean(); float step = args.TryGetProperty("step_radians", out var value) ? value.GetSingle() : Mathf.Pi / 4;
            int ticks = args.TryGetProperty("ticks", out value) ? value.GetInt32() : 8;
            if (!float.IsFinite(step) || step <= 0 || step > Mathf.Pi || ticks < 1) throw new ArgumentException("Invalid camera orbit input policy.");
            apply = (XenoWorld _, in PresentationReceipt _) => scene.SetCameraOrbitControl(enabled, step, ticks);
        }
        else
        {
            Func<XenoWorld, long>? mask = args.TryGetProperty("mask", out var value) ? IntegerLiteral(value) : null;
            if (command.TryGetProperty("args_from", out var operands)) foreach (var property in operands.EnumerateObject())
                if (property.Name == "mask") mask = IntegerPath(property.Value); else throw new ArgumentException("Unbound camera orbit stop operand: " + property.Name);
            if (mask == null) throw new ArgumentException("Camera stops need a bound mask.");
            apply = (XenoWorld world, in PresentationReceipt _) => { scene.SetCameraOrbitStops(unchecked((byte)mask(world))); return Error.Ok; };
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }

    private Func<XenoWorld, XenoPresentation> BindCameraResponse(JsonElement command)
    {
        var args = command.GetProperty("args");
        foreach (var property in args.EnumerateObject()) if (property.Name is not ("eye" or "target" or "quantum" or "fraction_bits" or "invert_y")) throw new ArgumentException("Unbound camera response argument: " + property.Name);
        Func<XenoWorld, long>? eye = args.TryGetProperty("eye", out var value) ? IntegerLiteral(value) : null,
            target = args.TryGetProperty("target", out value) ? IntegerLiteral(value) : null;
        if (command.TryGetProperty("args_from", out var operands)) foreach (var property in operands.EnumerateObject())
            if (property.Name == "eye") eye = IntegerPath(property.Value); else if (property.Name == "target") target = IntegerPath(property.Value); else throw new ArgumentException("Unbound camera response operand: " + property.Name);
        double quantum = args.GetProperty("quantum").GetDouble(); int bits = args.TryGetProperty("fraction_bits", out value) ? value.GetInt32() : 16;
        bool invert = args.TryGetProperty("invert_y", out value) && value.GetBoolean();
        if (eye == null || target == null || !double.IsFinite(quantum) || quantum <= 0 || bits is < 0 or > 24) throw new ArgumentException("Invalid installed camera response.");
        var scene = _scene;
        var prepared = new XenoPresentation((XenoWorld world, in PresentationReceipt _) =>
        {
            int eyeRate = checked((int)eye(world)), targetRate = checked((int)target(world));
            return scene.SetCameraResponse(eyeRate == 0 ? 1 : eyeRate, targetRate == 0 ? 1 : targetRate, quantum, bits, invert);
        });
        return _ => prepared;
    }

    private Func<XenoWorld, XenoPresentation> BindCamera(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); var scene = _scene;
        bool bound = command.TryGetProperty("args_from", out var operands);
        foreach (var property in args.EnumerateObject())
        {
            bool accepted = type switch
            {
                "camera.point" => property.Name is "component" or "role" or "position",
                "camera.view_rotation" => property.Name is "x" or "y" or "z",
                "camera.capture" => property.Name is "target" or "position", "camera.script" => property.Name == "enabled",
                "camera.frustum_offset"=>property.Name=="offset",
                "camera.hold"=>property.Name=="component",
                "camera.follow" => property.Name is "actor" or "ticks",
                "camera.geometry" => property.Name is "distance" or "vertical_fov" or "azimuth" or "pitch" or "sprite_near", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        if (bound) foreach (var property in operands.EnumerateObject())
        {
            bool accepted = type switch
            {
                "camera.point" => property.Name == "position", "camera.view_rotation" => property.Name is "x" or "y" or "z", "camera.follow" => property.Name == "ticks",
                "camera.geometry" => property.Name is "distance" or "vertical_fov" or "azimuth" or "pitch" or "sprite_near", _ => false
            };
            if (!accepted) throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        }
        XenoPresentationAction apply;
        if(type=="camera.view_rotation")
        {
            double x=args.TryGetProperty("x",out var literalX)?literalX.GetDouble():0,y=args.TryGetProperty("y",out var literalY)?literalY.GetDouble():0,z=args.TryGetProperty("z",out var literalZ)?literalZ.GetDouble():0;
            Func<XenoWorld,double> rx=_=>x,ry=_=>y,rz=_=>z;
            if(bound && operands.TryGetProperty("x",out var pathX))rx=NumberPath(pathX);
            if(bound && operands.TryGetProperty("y",out var pathY))ry=NumberPath(pathY);
            if(bound && operands.TryGetProperty("z",out var pathZ))rz=NumberPath(pathZ);
            apply=(XenoWorld world,in PresentationReceipt _)=>scene.SetCameraViewRotation((new Quaternion(Vector3.Back,(float)rz(world))*new Quaternion(Vector3.Up,(float)ry(world))*new Quaternion(Vector3.Right,(float)rx(world))).Normalized());
        }
        else if(type=="camera.hold")
        {
            CameraPart component=args.GetProperty("component").GetString() switch {"eye"=>CameraPart.Eye,"target"=>CameraPart.Target,_=>throw new ArgumentException("Invalid camera hold component.")};
            apply=(XenoWorld _,in PresentationReceipt _)=>scene.SnapCamera(component,component==CameraPart.Eye?scene.CameraEye:scene.CameraTarget);
        }
        else if(type=="camera.frustum_offset")
        {
            var source=args.GetProperty("offset");if(source.GetArrayLength()!=2)throw new ArgumentException("A projection offset needs two components.");
            var offset=new Vector2(source[0].GetSingle(),source[1].GetSingle());apply=(XenoWorld _,in PresentationReceipt _)=>scene.SetCameraFrustumOffset(offset);
        }
        else if (type == "camera.capture")
        {
            bool target = args.TryGetProperty("target", out var flag) && flag.GetBoolean(), position = args.TryGetProperty("position", out flag) && flag.GetBoolean();
            var writeEye = _writeCameraEyeStart; var writeTarget = _writeCameraTargetStart;
            apply = (XenoWorld world, in PresentationReceipt _) =>
            {
                if (target) writeTarget(world, scene.CameraTarget);
                if (position) writeEye(world, scene.CameraEye);
                return Error.Ok;
            };
        }
        else if (type == "camera.script")
        {
            bool enabled = !args.TryGetProperty("enabled", out var flag) || flag.GetBoolean();
            apply = (XenoWorld _, in PresentationReceipt _) => { scene.SetCameraScriptMode(enabled); return Error.Ok; };
        }
        else if (type == "camera.follow")
        {
            string actor = args.GetProperty("actor").GetString()!;
            Func<XenoWorld, double> ticks = args.TryGetProperty("ticks", out var duration) ? NumberLiteral(duration) : static _ => 0;
            if (bound && operands.TryGetProperty("ticks", out var path)) ticks = NumberPath(path);
            apply = (XenoWorld world, in PresentationReceipt _) => scene.FollowCamera(actor, (float)ticks(world));
        }
        else if (type == "camera.point")
        {
            CameraPart component = args.GetProperty("component").GetString() switch { "eye" => CameraPart.Eye, "target" => CameraPart.Target, _ => throw new ArgumentException("Invalid camera point component.") };
            bool end = args.GetProperty("role").GetString() switch { "start" => false, "end" => true, _ => throw new ArgumentException("Invalid camera point role.") };
            Func<XenoWorld, double>? x = null, y = null, z = null;
            if (args.TryGetProperty("position", out var literal))
            {
                foreach (var property in literal.EnumerateObject()) if (property.Name is not ("x" or "y" or "z")) throw new ArgumentException("Unknown camera point component: " + property.Name);
                x = NumberLiteral(literal.GetProperty("x")); y = NumberLiteral(literal.GetProperty("y")); z = NumberLiteral(literal.GetProperty("z"));
            }
            if (bound && operands.TryGetProperty("position", out var path)) { x = NumberPath(path, component: "x"); y = NumberPath(path, component: "y"); z = NumberPath(path, component: "z"); }
            if (x == null || y == null || z == null) throw new ArgumentException("A camera point needs bound coordinates.");
            apply = (XenoWorld world, in PresentationReceipt _) => scene.SetCameraPoint(component, end, new((float)x(world), (float)y(world), (float)z(world)));
        }
        else
        {
            Func<XenoWorld, double>? distance = args.TryGetProperty("distance", out var literal) ? NumberLiteral(literal) : null,
                fov = args.TryGetProperty("vertical_fov", out literal) ? NumberLiteral(literal) : null,
                azimuth = args.TryGetProperty("azimuth", out literal) ? NumberLiteral(literal) : null,
                pitch = args.TryGetProperty("pitch", out literal) ? NumberLiteral(literal) : null;
            Func<XenoWorld, double> near = args.TryGetProperty("sprite_near", out literal) ? NumberLiteral(literal) : static _ => 0;
            if (bound && operands.TryGetProperty("distance", out var path)) distance = NumberPath(path);
            if (bound && operands.TryGetProperty("vertical_fov", out path)) fov = NumberPath(path);
            if (bound && operands.TryGetProperty("azimuth", out path)) azimuth = NumberPath(path);
            if (bound && operands.TryGetProperty("pitch", out path)) pitch = NumberPath(path);
            if (bound && operands.TryGetProperty("sprite_near", out path)) near = NumberPath(path);
            if (distance == null || fov == null || azimuth == null || pitch == null) throw new ArgumentException("Camera geometry needs all projection parameters.");
            apply = (XenoWorld world, in PresentationReceipt _) => scene.SetCameraGeometry((float)distance(world), (float)fov(world), (float)azimuth(world), (float)pitch(world), (float)near(world));
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
}
