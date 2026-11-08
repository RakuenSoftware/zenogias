using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindSpriteStyle(JsonElement command)
    {
        var args=command.GetProperty("args"); string actor=args.GetProperty("actor").GetString()!; var scene=_scene;
        var style=SpriteStyle.Load(args);
        bool modeled=command.GetProperty("type").GetString()=="model.style";
        ModelInstance? model=null;
        Func<bool>? modelMirror=null; Func<Vector3>? modelScale=null, modelAngles=null;
        if (modeled)
        {
            if (scene.PrepareModelStyle(actor,out model)!=Error.Ok) throw new ArgumentException("No installed model style actor: "+actor);
            if (style.FacingFromActor is { } facing)
            {
                if (scene.SpriteStates.ContainsKey(facing)) modelMirror=()=>scene.SpriteStates[facing].MirroredTransform;
                else { if(scene.PrepareModelStyle(facing,out var parent)!=Error.Ok)throw new ArgumentException("No model facing source."); modelMirror=()=>parent!.Mirrored; }
            }
            if (style.ScaleFromActor is { } scaled)
            {
                if (scene.Actors.TryGetValue(scaled,out var sourceActor) && sourceActor.GetNodeOrNull<AnimatedSprite3D>("Sprite") is { } sprite) modelScale=()=>sprite.Scale;
                else { if(scene.PrepareModelStyle(scaled,out var parent)!=Error.Ok)throw new ArgumentException("No model scale source."); modelScale=()=>parent!.Scale; }
            }
            if (style.AngleFromActor is { } angled)
            {
                if (scene.SpriteStates.TryGetValue(angled,out var sprite)) modelAngles=()=>new(sprite.Tilt.X,sprite.Tilt.Y,sprite.Angle);
                else { if(scene.PrepareModelStyle(angled,out var parent)!=Error.Ok)throw new ArgumentException("No model angle source."); modelAngles=()=>parent!.Angles; }
            }
        }
        else if (scene.PrepareSpriteStyles(actor)!=Error.Ok) throw new ArgumentException("No installed sprite style actor: "+actor);
        Func<XenoWorld,double>? angle=null;
        Func<XenoWorld,double>? angleDelta=null;
        Func<XenoWorld,double>? angleX=null;
        Func<XenoWorld,double>? angleXDelta=null;
        Func<XenoWorld,double>? angleY=null;
        Func<XenoWorld,double>? angleYDelta=null;
        Func<XenoWorld,double>? blue=null;
        Func<XenoWorld,double>? green=null;
        Func<XenoWorld,double>? opacity=null;
        Func<XenoWorld,double>? red=null;
        Func<XenoWorld,double>? scale=null;
        Func<XenoWorld,double>? scaleXDelta=null;
        Func<XenoWorld,double>? scaleYDelta=null;
        Func<XenoWorld,double>? scaleZDelta=null;
        Func<XenoWorld,bool>? alignVelocity=null;
        Func<XenoWorld,bool>? facingFromHeading=null;
        Func<XenoWorld,bool>? mirrorAngle=null;
        Func<XenoWorld,bool>? transformMirror=null;
        Func<XenoWorld,string>? angleFromActor=null;
        Func<XenoWorld,string>? blend=null;
        Func<XenoWorld,string>? facingFromActor=null;
        Func<XenoWorld,string>? scaleFromActor=null;
        if (command.TryGetProperty("args_from",out var operands)) foreach (var property in operands.EnumerateObject())
            switch (property.Name)
            {
                case "facing_from_actor" or "scale_from_actor" or "angle_from_actor" when modeled: throw new ArgumentException("Model appearance sources must bind to installed actors.");
                case "facing_from_actor": facingFromActor=TextPath(property.Value); break;
                case "scale_from_actor": scaleFromActor=TextPath(property.Value); break;
                case "angle_from_actor": angleFromActor=TextPath(property.Value); break;
                case "blend": blend=TextPath(property.Value); break;
                case "facing_from_heading": facingFromHeading=BooleanPath(property.Value); break;
                case "mirror_angle": mirrorAngle=BooleanPath(property.Value); break;
                case "align_velocity": alignVelocity=BooleanPath(property.Value); break;
                case "transform_mirror": transformMirror=BooleanPath(property.Value); break;
                case "red": red=NumberPath(property.Value); break;
                case "green": green=NumberPath(property.Value); break;
                case "blue": blue=NumberPath(property.Value); break;
                case "opacity": opacity=NumberPath(property.Value); break;
                case "scale": scale=NumberPath(property.Value); break;
                case "scale_x_delta": scaleXDelta=NumberPath(property.Value); break;
                case "scale_y_delta": scaleYDelta=NumberPath(property.Value); break;
                case "scale_z_delta": scaleZDelta=NumberPath(property.Value); break;
                case "angle": angle=NumberPath(property.Value); break;
                case "angle_delta": angleDelta=NumberPath(property.Value); break;
                case "angle_x": angleX=NumberPath(property.Value); break;
                case "angle_x_delta": angleXDelta=NumberPath(property.Value); break;
                case "angle_y": angleY=NumberPath(property.Value); break;
                case "angle_y_delta": angleYDelta=NumberPath(property.Value); break;
                default: throw new ArgumentException("Unbound sprite style operand: "+property.Name);
            }
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _) =>
        {
            if (facingFromActor!=null) style.FacingFromActor=facingFromActor(world);
            if (scaleFromActor!=null) style.ScaleFromActor=scaleFromActor(world);
            if (angleFromActor!=null) style.AngleFromActor=angleFromActor(world);
            if (blend!=null) style.Blend=blend(world);
            if (facingFromHeading!=null) style.FacingFromHeading=facingFromHeading(world);
            if (mirrorAngle!=null) style.MirrorAngle=mirrorAngle(world);
            if (alignVelocity!=null) style.AlignVelocity=alignVelocity(world);
            if (transformMirror!=null) style.TransformMirror=transformMirror(world);
            if (red!=null) style.Red=red(world);
            if (green!=null) style.Green=green(world);
            if (blue!=null) style.Blue=blue(world);
            if (opacity!=null) style.Opacity=opacity(world);
            if (scale!=null) style.Scale=(float)scale(world);
            if (scaleXDelta!=null) style.ScaleXDelta=(float)scaleXDelta(world);
            if (scaleYDelta!=null) style.ScaleYDelta=(float)scaleYDelta(world);
            if (scaleZDelta!=null) style.ScaleZDelta=(float)scaleZDelta(world);
            if (angle!=null) style.Angle=(float)angle(world);
            if (angleDelta!=null) style.AngleDelta=(float)angleDelta(world);
            if (angleX!=null) style.AngleX=(float)angleX(world);
            if (angleXDelta!=null) style.AngleXDelta=(float)angleXDelta(world);
            if (angleY!=null) style.AngleY=(float)angleY(world);
            if (angleYDelta!=null) style.AngleYDelta=(float)angleYDelta(world);
            return modeled ? scene.ApplyModelStyle(model!,style,modelMirror?.Invoke(),modelScale?.Invoke(),modelAngles?.Invoke()) : scene.ApplySpriteStyle(actor,style);
        });
        return _=>prepared;
    }
}
