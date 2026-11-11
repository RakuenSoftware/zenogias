using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindSpriteClip(JsonElement command)
    {
        var args=command.GetProperty("args");string actor=args.GetProperty("actor").GetString()!;
        foreach(var property in args.EnumerateObject())if(property.Name is not ("actor" or "side" or "height"))throw new ArgumentException("Unbound sprite clip argument: "+property.Name);
        Func<XenoWorld,long>? side=args.TryGetProperty("side",out var source)?IntegerLiteral(source):null;
        Func<XenoWorld,double>? height=args.TryGetProperty("height",out source)?NumberLiteral(source):null;
        if(command.TryGetProperty("args_from",out var operands))foreach(var property in operands.EnumerateObject())
            if(property.Name=="side")side=IntegerPath(property.Value);else if(property.Name=="height")height=NumberPath(property.Value);else throw new ArgumentException("Unbound sprite clip operand.");
        if(side==null || height==null)throw new ArgumentException("A sprite clip needs its side and ordinate.");var scene=_scene;
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _) => scene.SetSpriteClip(actor,(int)(side(world)&3),(float)height(world)));return _=>prepared;
    }

    /// <summary>Polar placement around the motion destination (C3 20, 800b5cc0): radius, yaw and roll are integers
    /// bound from the drawing's registers; the steps, fixed-point one and axis mapping are installed.</summary>
    private Func<XenoWorld,XenoPresentation> BindActorPolar(JsonElement command)
    {
        var args=command.GetProperty("args");string actor=args.GetProperty("actor").GetString()!;var scene=_scene;
        foreach(var property in args.EnumerateObject())if(property.Name is not ("actor" or "enabled" or "steps" or "fixed_point_one" or "axis_scale"))throw new ArgumentException("Unbound polar placement argument: "+property.Name);
        if(!args.GetProperty("enabled").GetBoolean())
        {
            if(command.TryGetProperty("args_from",out var none) && none.EnumerateObject().MoveNext())throw new ArgumentException("A cleared polar placement takes no operands.");
            var cleared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>scene.SetActorPolarPlacement(actor,null));return _=>cleared;
        }
        int steps=args.GetProperty("steps").GetInt32(),one=args.GetProperty("fixed_point_one").GetInt32();var axes=args.GetProperty("axis_scale");
        if(axes.GetArrayLength()!=3)throw new ArgumentException("A polar axis mapping needs three scales.");
        var axisScale=new Vector3(axes[0].GetSingle(),axes[1].GetSingle(),axes[2].GetSingle());
        Func<XenoWorld,long>? radius=null,yaw=null,roll=null;
        foreach(var property in command.GetProperty("args_from").EnumerateObject())
            switch(property.Name){case "radius":radius=IntegerPath(property.Value);break;case "yaw":yaw=IntegerPath(property.Value);break;case "roll":roll=IntegerPath(property.Value);break;default:throw new ArgumentException("Unbound polar placement operand: "+property.Name);}
        if(radius==null || yaw==null || roll==null)throw new ArgumentException("A polar placement needs its radius, yaw and roll.");
        var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _)=>scene.SetActorPolarPlacement(actor,new(radius(world),yaw(world),roll(world),steps,one,axisScale)));
        return _=>prepared;
    }

    private Func<XenoWorld,XenoPresentation> BindModelTextureShift(JsonElement command)
    {
        var args=command.GetProperty("args");string actor=args.GetProperty("actor").GetString()!;
        foreach(var property in args.EnumerateObject())if(property.Name is not ("actor" or "delta"))throw new ArgumentException("Unbound model texture argument.");
        if(command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext())throw new ArgumentException("Texture translation operands must be bound at installation.");
        if(_scene.PrepareModelStyle(actor,out var model)!=Error.Ok)throw new ArgumentException("Missing installed texture-translation model.");
        var source=args.GetProperty("delta");if(source.GetArrayLength()!=2)throw new ArgumentException("Invalid texture delta.");
        var delta=new Vector2(source[0].GetSingle(),source[1].GetSingle());
        var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>model!.TranslateTextureCoordinates(delta));return _=>prepared;
    }

    private Func<XenoWorld,XenoPresentation> BindSpriteStyle(JsonElement command)
    {
        var args=command.GetProperty("args"); string actor=args.GetProperty("actor").GetString()!; var scene=_scene;
        var style=SpriteStyle.Load(args);
        bool modeled=command.GetProperty("type").GetString()=="model.style";
        ModelInstance? model=null;
        if(modeled)
        {if(scene.PrepareModelStyle(actor,out model)!=Error.Ok)throw new ArgumentException("No installed model style actor: "+actor);}
        else if(scene.PrepareSpriteStyles(actor)!=Error.Ok)throw new ArgumentException("No installed sprite style actor: "+actor);
        if(style.MotionLineSeconds is >0)_scene.SpriteStates[actor].PrepareMotionLine();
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
        Func<XenoWorld,double>? secondRed=null,secondGreen=null,secondBlue=null;
        Func<XenoWorld,double>? scale=null;
        Func<XenoWorld,double>? stripSpeed=null;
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
        Func<XenoWorld,string>? depthFromActor=null;
        Func<XenoWorld,string>? motionLineToActor=null;
        if (command.TryGetProperty("args_from",out var operands)) foreach (var property in operands.EnumerateObject())
            switch (property.Name)
            {
                case "facing_from_actor": facingFromActor=TextPath(property.Value); break;
                case "scale_from_actor": scaleFromActor=TextPath(property.Value); break;
                case "depth_from_actor": depthFromActor=TextPath(property.Value); break;
                case "motion_line_to_actor": motionLineToActor=TextPath(property.Value); break;
                case "angle_from_actor": angleFromActor=TextPath(property.Value); break;
                case "blend": blend=TextPath(property.Value); break;
                case "facing_from_heading": facingFromHeading=BooleanPath(property.Value); break;
                case "mirror_angle": mirrorAngle=BooleanPath(property.Value); break;
                case "align_velocity": alignVelocity=BooleanPath(property.Value); break;
                case "transform_mirror": transformMirror=BooleanPath(property.Value); break;
                case "red": red=NumberPath(property.Value); break;
                case "green": green=NumberPath(property.Value); break;
                case "blue": blue=NumberPath(property.Value); break;
                case "second_red": secondRed=NumberPath(property.Value); break;
                case "second_green": secondGreen=NumberPath(property.Value); break;
                case "second_blue": secondBlue=NumberPath(property.Value); break;
                case "opacity": opacity=NumberPath(property.Value); break;
                case "scale": scale=NumberPath(property.Value); break;
                case "strip_speed":stripSpeed=NumberPath(property.Value);break;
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
            if(stripSpeed!=null)style.StripSpeed=(float)stripSpeed(world);
            if (facingFromActor!=null) style.FacingFromActor=facingFromActor(world);
            if (scaleFromActor!=null) style.ScaleFromActor=scaleFromActor(world);
            if (depthFromActor!=null) style.DepthFromActor=depthFromActor(world);
            if (motionLineToActor!=null) style.MotionLineToActor=motionLineToActor(world);
            if (angleFromActor!=null) style.AngleFromActor=angleFromActor(world);
            if (blend!=null) style.Blend=blend(world);
            if (facingFromHeading!=null) style.FacingFromHeading=facingFromHeading(world);
            if (mirrorAngle!=null) style.MirrorAngle=mirrorAngle(world);
            if (alignVelocity!=null) style.AlignVelocity=alignVelocity(world);
            if (transformMirror!=null) style.TransformMirror=transformMirror(world);
            if (red!=null) style.Red=red(world);
            if (green!=null) style.Green=green(world);
            if (blue!=null) style.Blue=blue(world);
            if (secondRed!=null) style.SecondRed=secondRed(world);
            if (secondGreen!=null) style.SecondGreen=secondGreen(world);
            if (secondBlue!=null) style.SecondBlue=secondBlue(world);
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
            return modeled ? scene.ApplyModelStyle(model!,style) : scene.ApplySpriteStyle(actor,style);
        });
        return _=>prepared;
    }
}
