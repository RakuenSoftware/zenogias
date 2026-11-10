using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    /// <summary>Source colour of each directional light a command has written, so a partial colour keeps the other channels exactly.</summary>
    private readonly Dictionary<string,Color> _lightColors=new();
    /// <summary>Lights the installed field had before any command prepared one.</summary>
    private readonly HashSet<string> _installedLights=new(),_boundLights=new();
    private Func<XenoWorld,XenoPresentation> BindBackground(JsonElement command)
    {
        string type=command.GetProperty("type").GetString()!; var args=command.GetProperty("args"); var scene=_scene;
        bool bound=command.TryGetProperty("args_from",out var operands);
        if (command.TryGetProperty("await",out var wait) && wait.GetBoolean()) throw new ArgumentException("Background configuration does not own an asynchronous wait.");
        if (type=="compass.visible")
        {
            bool enabled=args.GetProperty("enabled").GetBoolean();
            foreach (var property in args.EnumerateObject()) if (property.Name!="enabled") throw new ArgumentException("Unbound compass argument.");
            if (bound && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A compass setting needs a literal visibility value.");
            // 800b21d1 is field state whether or not this scene installed compass artwork (battles and the world map do not).
            var field=Field;var configured=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>
            {
                field.CompassHidden=!enabled;
                if (scene.Compass!=null) scene.Compass.Visible=enabled;
                return Error.Ok;
            }); return _=>configured;
        }
        XenoPresentationAction apply;
        if (type=="background.texture")
        {
            if (bound && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Panorama resources bind at installation.");
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("asset" or "origin" or "size" or "palette" or "depth" or "turns")) throw new ArgumentException("Unbound panorama resource argument.");
            string resource=args.GetProperty("asset").GetString()!; BackgroundLayer? selected=null;
            foreach (var layer in scene.BackgroundLayers) if (layer.Resource==resource) selected=layer;
            if (selected==null || selected.Mode!=BackgroundMode.Panorama || selected.View==null) throw new ArgumentException("Missing installed panorama: "+resource);
            float turns=args.GetProperty("turns").GetSingle();
            if (!float.IsFinite(turns)) throw new ArgumentException("Invalid panorama turn count.");
            apply=(XenoWorld _,in PresentationReceipt __)=>scene.SetBackgroundPanorama(selected,turns);
        }
        else if (type=="background.anchor")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("distance" or "height" or "distance_scale" or "height_scale")) throw new ArgumentException("Unbound background anchor argument.");
            Func<XenoWorld,double>? distance=args.TryGetProperty("distance",out var value)?NumberLiteral(value):null,height=args.TryGetProperty("height",out value)?NumberLiteral(value):null;
            double distanceScale=args.TryGetProperty("distance_scale",out value)?value.GetDouble():1,heightScale=args.TryGetProperty("height_scale",out value)?value.GetDouble():1;
            if (!double.IsFinite(distanceScale) || !double.IsFinite(heightScale)) throw new ArgumentException("Invalid background coordinate scale.");
            if (bound) foreach (var property in operands.EnumerateObject())
                if (property.Name=="distance") distance=NumberPath(property.Value); else if (property.Name=="height") height=NumberPath(property.Value); else throw new ArgumentException("Unbound background anchor operand.");
            if (distance==null || height==null) throw new ArgumentException("Background geometry needs a distance and height.");
            apply=(XenoWorld world,in PresentationReceipt _)=>scene.SetBackgroundAnchor((float)(distance(world)*distanceScale),(float)(height(world)*heightScale));
        }
        else if (type=="background.colors")
        {
            BackgroundLayer? gradient=null;
            foreach (var layer in scene.BackgroundLayers) if (layer.Resource=="field.gradient") gradient=layer;
            if (gradient==null || gradient.Mode!=BackgroundMode.Gradient || gradient.View==null) throw new ArgumentException("Missing installed field gradient.");
            var channels=new Func<XenoWorld,long>[9]; int channel=0;
            foreach (string name in new[]{"top_red","top_green","top_blue","middle_red","middle_green","middle_blue","bottom_red","bottom_green","bottom_blue"})
            {
                if (args.TryGetProperty(name,out var value)) channels[channel]=IntegerLiteral(value);
                else if (bound && operands.TryGetProperty(name,out var path)) channels[channel]=IntegerPath(path);
                else throw new ArgumentException("A background color channel is missing: "+name);
                channel++;
            }
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("lower_anchor_scale" or "lower_anchor_scale_factor" or "panorama_distance_step" or "panorama_distance_offset") && Array.IndexOf(new[]{"top_red","top_green","top_blue","middle_red","middle_green","middle_blue","bottom_red","bottom_green","bottom_blue"},property.Name)<0) throw new ArgumentException("Unbound background color argument.");
            if (bound) foreach (var property in operands.EnumerateObject()) if (property.Name is not ("lower_anchor_scale" or "lower_anchor_scale_factor" or "panorama_distance_step" or "panorama_distance_offset") && Array.IndexOf(new[]{"top_red","top_green","top_blue","middle_red","middle_green","middle_blue","bottom_red","bottom_green","bottom_blue"},property.Name)<0) throw new ArgumentException("Unbound background color operand.");
            Func<XenoWorld,double>? lower=args.TryGetProperty("lower_anchor_scale",out var lowerValue)?NumberLiteral(lowerValue):null;
            double lowerFactor=args.TryGetProperty("lower_anchor_scale_factor",out var factor)?factor.GetDouble():1;
            if(bound && operands.TryGetProperty("lower_anchor_scale",out var lowerPath))lower=NumberPath(lowerPath);
            if(!double.IsFinite(lowerFactor))throw new ArgumentException("Invalid gradient anchor scale.");
            Func<XenoWorld,double>? distanceStep=args.TryGetProperty("panorama_distance_step",out var stepValue)?NumberLiteral(stepValue):null;
            Func<XenoWorld,double>? distanceOffset=args.TryGetProperty("panorama_distance_offset",out var offsetValue)?NumberLiteral(offsetValue):null;
            if(bound && operands.TryGetProperty("panorama_distance_step",out var stepPath))distanceStep=NumberPath(stepPath);
            if(bound && operands.TryGetProperty("panorama_distance_offset",out var offsetPath))distanceOffset=NumberPath(offsetPath);
            apply=(XenoWorld world,in PresentationReceipt _)=>
            {
                foreach(var layer in scene.BackgroundLayers)if(layer.Mode==BackgroundMode.Panorama)
                {
                    if(distanceStep!=null)layer.DistanceScaleStep=(float)distanceStep(world);
                    if(distanceOffset!=null)layer.DistanceScaleOffset=(float)distanceOffset(world);
                    if(distanceStep!=null || distanceOffset!=null){layer.DistanceScaleLevels=256;layer.DistanceScaleQuantum=1/64f;}
                }
                return scene.SetBackgroundColors(gradient,new((channels[0](world)&255)/255f,(channels[1](world)&255)/255f,(channels[2](world)&255)/255f),new((channels[3](world)&255)/255f,(channels[4](world)&255)/255f,(channels[5](world)&255)/255f),new((channels[6](world)&255)/255f,(channels[7](world)&255)/255f,(channels[8](world)&255)/255f),lower==null?null:(float)(lower(world)*lowerFactor));
            };
        }
        else throw new ArgumentException("Unbound background instruction: "+type);
        var prepared=new XenoPresentation(apply); return _=>prepared;
    }

    private Func<XenoWorld, XenoPresentation> BindEnvironment(JsonElement command)
    {
        string type = command.GetProperty("type").GetString()!; var args = command.GetProperty("args"); var scene = _scene;
        if (command.TryGetProperty("await", out var awaited) && awaited.GetBoolean()) throw new ArgumentException("Environment configuration does not own an asynchronous completion.");
        foreach (var property in args.EnumerateObject())
        {
            bool valid = type switch { "presentation.pause" => property.Name is "domain" or "ticks", "camera.shake" => property.Name is "amplitude" or "ticks" or "pattern" or "space" or "period",
                "environment.ambient" => property.Name is "color" or "color_space", "environment.fog" => property.Name is "color" or "near" or "far" or "distance_scale" or "minimum_span", "lighting.directional" => property.Name is "id" or "color" or "color_space" or "direction" or "red" or "green" or "blue" or "direction_x" or "direction_y" or "direction_z",
                "lighting.distance"=>property.Name is "id" or "start_color" or "end_color" or "distance" or "quantum" or "color_space" or "origin" or "actor" or "enabled",_ => false };
            if (!valid) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
        }
        bool bound = command.TryGetProperty("args_from", out var operands);
        if (bound) foreach (var property in operands.EnumerateObject())
            if (!(type switch { "presentation.pause" => property.Name == "ticks", "camera.shake" => property.Name is "ticks" or "period" or "amplitude_x" or "amplitude_y" or "amplitude_z", "environment.fog" => property.Name is "near" or "far", "lighting.directional"=>property.Name is "red" or "green" or "blue" or "direction_x" or "direction_y" or "direction_z",_ => false })) throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
        if(type=="lighting.distance")
        {
            string id=args.GetProperty("id").GetString()!;scene.PrepareDirectionalLight(id);
            Color? start=null,end=null;Vector3? origin=null;
            if(args.TryGetProperty("start_color",out var color)) {if(color.GetArrayLength()!=3)throw new ArgumentException("A distance-light color needs three components.");start=new(color[0].GetSingle(),color[1].GetSingle(),color[2].GetSingle());}
            if(args.TryGetProperty("end_color",out color)) {if(color.GetArrayLength()!=3)throw new ArgumentException("A distance-light color needs three components.");end=new(color[0].GetSingle(),color[1].GetSingle(),color[2].GetSingle());}
            if(args.TryGetProperty("origin",out var point)) {if(point.GetArrayLength()!=3)throw new ArgumentException("A distance-light origin needs three coordinates.");origin=new(point[0].GetSingle(),point[1].GetSingle(),point[2].GetSingle());}
            float? range=args.TryGetProperty("distance",out var distance)?distance.GetSingle():null,quantum=args.TryGetProperty("quantum",out var precision)?precision.GetSingle():null;
            string? actor=args.TryGetProperty("actor",out var target)?target.GetString():null;bool? enabled=args.TryGetProperty("enabled",out var flag)?flag.GetBoolean():null;
            bool linear=args.TryGetProperty("color_space",out var space) && space.GetString() switch {"linear"=>true,"srgb"=>false,_=>throw new ArgumentException("Unknown distance-light color space.")};
            var configured=new XenoPresentation((XenoWorld _,in PresentationReceipt _)=>scene.SetDirectionalLightDistance(id,start,end,range,origin,actor,enabled,quantum,linear));return _=>configured;
        }
        if (type is "environment.ambient" or "environment.fog") scene.PrepareEnvironment();
        XenoPresentationAction apply;
        if (type is "presentation.pause" or "camera.shake")
        {
            Func<XenoWorld, long> ticks = args.TryGetProperty("ticks", out var value) ? IntegerLiteral(value) : static _ => 1;
            if (bound && operands.TryGetProperty("ticks", out var path)) ticks = IntegerPath(path);
            if (type == "presentation.pause")
            {
                if (args.GetProperty("domain").GetString() != "actors") throw new ArgumentException("Unknown presentation clock domain.");
                apply = (XenoWorld world, in PresentationReceipt _) => scene.PauseActorClock(checked((int)ticks(world)));
            }
            else
            {
                var source = args.GetProperty("amplitude"); if (source.GetArrayLength() != 3) throw new ArgumentException("Invalid camera shake amplitude.");
                double x=source[0].GetDouble(),y=source[1].GetDouble(),z=source[2].GetDouble();
                Func<XenoWorld,double> amplitudeX=_=>x,amplitudeY=_=>y,amplitudeZ=_=>z;
                if(bound && operands.TryGetProperty("amplitude_x",out var amplitudePath))amplitudeX=NumberPath(amplitudePath);
                if(bound && operands.TryGetProperty("amplitude_y",out amplitudePath))amplitudeY=NumberPath(amplitudePath);
                if(bound && operands.TryGetProperty("amplitude_z",out amplitudePath))amplitudeZ=NumberPath(amplitudePath);
                var pattern = args.TryGetProperty("pattern", out value) ? value.GetString() switch { "random" => CameraShakePattern.Random, "alternate" => CameraShakePattern.Alternate, _ => throw new ArgumentException("Invalid camera shake pattern.") } : CameraShakePattern.Random;
                var space = args.TryGetProperty("space", out value) ? value.GetString() switch { "world" => CameraShakeSpace.World, "view" => CameraShakeSpace.View, _ => throw new ArgumentException("Invalid camera shake space.") } : CameraShakeSpace.World;
                Func<XenoWorld, long> period = args.TryGetProperty("period", out value) ? IntegerLiteral(value) : static _ => 2;
                if (bound && operands.TryGetProperty("period", out path)) period = IntegerPath(path);
                apply = (XenoWorld world, in PresentationReceipt _) => scene.ShakeCamera(new((float)amplitudeX(world),(float)amplitudeY(world),(float)amplitudeZ(world)), checked((int)ticks(world)), pattern, checked((int)period(world)), space);
            }
        }
        else
        {
            Color? color = null;
            if (args.TryGetProperty("color", out var source)) { if (source.GetArrayLength() != 3) throw new ArgumentException("Invalid environment color."); color = new(source[0].GetSingle(), source[1].GetSingle(), source[2].GetSingle()); }
            bool linear = args.TryGetProperty("color_space", out var space) && space.GetString() switch { "linear" => true, "srgb" or "" => false, _ => throw new ArgumentException("Unknown light color space.") };
            if (type == "lighting.directional")
            {
                string id = args.GetProperty("id").GetString()!; if(_boundLights.Add(id) && scene.DirectionalLights.ContainsKey(id))_installedLights.Add(id); scene.PrepareDirectionalLight(id); Vector3? direction = null;
                if (args.TryGetProperty("direction", out source)) { if (source.GetArrayLength() != 3) throw new ArgumentException("Invalid directional light vector."); direction = new(source[0].GetSingle(), source[1].GetSingle(), source[2].GetSingle()); }
                var channels=new Func<XenoWorld,double>?[6];
                string[] names=["red","green","blue","direction_x","direction_y","direction_z"];
                for(int index=0;index<channels.Length;index++)
                {
                    if(args.TryGetProperty(names[index],out var value))channels[index]=NumberLiteral(value);
                    if(bound && operands.TryGetProperty(names[index],out var path))channels[index]=NumberPath(path);
                }
                // A colour may name some channels only: fe 3e row 3 (8008afd8) stores into light 0's green and blue words.
                bool someColor=channels[0]!=null || channels[1]!=null || channels[2]!=null, allColor=channels[0]!=null && channels[1]!=null && channels[2]!=null;
                if(someColor && color.HasValue)throw new ArgumentException("A light colour is given twice.");
                if(channels[3]!=null || channels[4]!=null || channels[5]!=null)
                    if(channels[3]==null || channels[4]==null || channels[5]==null || direction.HasValue)throw new ArgumentException("A light vector needs exactly three components.");
                var colors=_lightColors;
                if(color is {} authored)colors[id]=authored;
                apply = (XenoWorld world, in PresentationReceipt _) =>
                {
                    Color? tint=color;
                    if(someColor)
                    {
                        Color current=default;
                        if(!allColor && !colors.TryGetValue(id,out current))
                        {
                            // The words still hold the installed light; a light no command has coloured is unknown.
                            if(!scene.DirectionalLights.TryGetValue(id,out var light) || !_installedLights.Contains(id))return Error.Unconfigured;
                            current=linear?light.LightColor.SrgbToLinear():light.LightColor;
                        }
                        tint=new Color(channels[0]!=null?(float)channels[0]!(world):current.R,channels[1]!=null?(float)channels[1]!(world):current.G,channels[2]!=null?(float)channels[2]!(world):current.B);
                    }
                    if(tint is {} stored)colors[id]=stored;
                    return scene.SetDirectionalLight(id, tint, channels[3]!=null?new Vector3((float)channels[3]!(world),(float)channels[4]!(world),(float)channels[5]!(world)):direction, linear);
                };
            }
            else
            {
                if (color == null) throw new ArgumentException("An environment command needs a color."); var tint = color.Value;
                if (type == "environment.ambient") apply = (XenoWorld _, in PresentationReceipt _) => scene.SetAmbientLight(tint, linear);
                else
                {
                    Func<XenoWorld, double>? near = args.TryGetProperty("near", out var value) ? NumberLiteral(value) : null, far = args.TryGetProperty("far", out value) ? NumberLiteral(value) : null;
                    if (bound && operands.TryGetProperty("near", out var path)) near = NumberPath(path);
                    if (bound && operands.TryGetProperty("far", out path)) far = NumberPath(path);
                    if (near == null || far == null) throw new ArgumentException("Depth fog needs bound near and far distances.");
                    double scale=args.TryGetProperty("distance_scale",out var factor)?factor.GetDouble():1;
                    if(!double.IsFinite(scale) || scale<=0)throw new ArgumentException("Invalid fog distance scale.");
                    float minimum=args.TryGetProperty("minimum_span",out var span)?span.GetSingle():0;
                    if(!float.IsFinite(minimum) || minimum<0)throw new ArgumentException("Invalid retained fog span.");
                    apply = (XenoWorld world, in PresentationReceipt _) => scene.SetDepthFog(tint, (float)(near(world)*scale), (float)(far(world)*scale),minimum,affectBackground:false);
                }
            }
        }
        var prepared = new XenoPresentation(apply); return _ => prepared;
    }
}
