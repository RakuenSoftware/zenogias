using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

public sealed partial class XenoSceneBindings
{
    private Func<XenoWorld,XenoPresentation> BindParticles(JsonElement command)
    {
        string type=command.GetProperty("type").GetString()!; var args=command.GetProperty("args"); var scene=_scene;
        string actor=args.GetProperty("actor").GetString()!;
        bool dynamic=command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext();
        if (command.TryGetProperty("await",out var awaited) && awaited.GetBoolean()) throw new ArgumentException("Particles use source lifetimes, not awaited command receipts.");
        XenoPresentationAction apply;
        if (type is "particles.reset" or "particles.bank" or "particles.start" or "particles.stop" or "particles.views")
        {
            if (dynamic) throw new ArgumentException("Particle topology must be prepared at import.");
            foreach (var property in args.EnumerateObject())
                if (property.Name!="actor" && !(type switch {
                    "particles.reset"=>property.Name is "attachment" or "space" or "anchor" or "heading_offset" or "start_origin",
                    "particles.bank"=>property.Name is "bank" or "count" or "values",
                    "particles.stop"=>property.Name=="slot", "particles.views"=>property.Name is "first" or "offsets", _=>false })) throw new ArgumentException("Unbound particle topology argument: "+property.Name);
            if (type=="particles.reset")
            {
                string? attachment=args.TryGetProperty("attachment",out var target)?target.GetString():null;
                ParticleSpace space=!args.TryGetProperty("space",out var source)?ParticleSpace.Heading:source.GetString() switch
                {
                    "heading"=>ParticleSpace.Heading,"sprite"=>ParticleSpace.Sprite,"model"=>ParticleSpace.Model,"anchor"=>ParticleSpace.Anchor,
                    _=>throw new ArgumentException("Unknown installed particle emission space.")
                };
                string anchor=args.TryGetProperty("anchor",out var bone)?bone.GetString()!:"";
                float headingOffset=args.TryGetProperty("heading_offset",out var angle)?angle.GetSingle():0;
                bool startOrigin=args.TryGetProperty("start_origin",out var origin) && origin.GetBoolean();
                if (!float.IsFinite(headingOffset)) throw new ArgumentException("Invalid particle emission heading.");
                if (space==ParticleSpace.Anchor && (attachment==null || scene.BindAttachmentAnchor(attachment,anchor,out _)!=Error.Ok)) throw new ArgumentException("No installed particle emission anchor.");
                apply=(XenoWorld _,in PresentationReceipt __)=>scene.ResetParticles(attachment,space,anchor,headingOffset,startOrigin);
            }
            else if(type=="particles.views")
            {
                int first=args.GetProperty("first").GetInt32();var values=args.GetProperty("offsets");
                if(first is not (0 or 4) || values.GetArrayLength()!=4)throw new ArgumentException("A particle view bank needs four prepared offsets.");
                var offsets=new Vector2[4];int index=0;
                foreach(var value in values.EnumerateArray())
                {
                    if(value.GetArrayLength()!=2)throw new ArgumentException("A particle view offset needs two coordinates.");
                    offsets[index]=new(value[0].GetSingle(),value[1].GetSingle());if(!offsets[index++].IsFinite())throw new ArgumentException("A particle view offset is nonfinite.");
                }
                apply=(XenoWorld _,in PresentationReceipt _)=>{offsets.CopyTo(scene.CurrentParticleBank.ViewOffsets,first);return Error.Ok;};
            }
            else if (type=="particles.bank")
            {
                int bank=args.GetProperty("bank").GetInt32(),count=args.GetProperty("count").GetInt32(); var values=args.GetProperty("values");
                if (values.GetArrayLength()!=2) throw new ArgumentException("A particle bank needs its delay and emission lifetime.");
                int delay=values[0].GetInt32(),emission=values[1].GetInt32();
                apply=(XenoWorld _,in PresentationReceipt __)=>scene.SelectParticleBank(bank,count,delay,emission);
            }
            else if (type=="particles.start") apply=(XenoWorld _,in PresentationReceipt __)=>scene.StartParticles(actor);
            else
            {
                bool immediate=args.TryGetProperty("slot",out var value) && value.GetInt32()!=0;
                apply=(XenoWorld _,in PresentationReceipt __)=> { scene.StopParticles(actor,immediate); return Error.Ok; };
            }
        }
        else
        {
            if (type is not ("particles.position" or "particles.physics" or "particles.parameters" or "particles.scale" or "particles.color" or "particles.angle" or "particles.range_mode")) throw new ArgumentException("Unbound particle command: "+type);
            var setters=new List<Action<XenoWorld,ParticleBank>>();
            foreach (var property in args.EnumerateObject())
            {
                if (property.Name=="actor") continue;
                if (!dynamic || !operands.TryGetProperty(property.Name,out _)) BindParticleOperand(property.Name,property.Value,false,setters);
            }
            if (dynamic) foreach (var property in operands.EnumerateObject()) BindParticleOperand(property.Name,property.Value,true,setters);
            var assignments=setters.ToArray();
            apply=(XenoWorld world,in PresentationReceipt _)=> { var bank=scene.CurrentParticleBank; foreach (var assign in assignments) assign(world,bank); return Error.Ok; };
        }
        var prepared=new XenoPresentation(apply); return _=>prepared;
    }
    private void BindParticleOperand(string name,JsonElement source,bool dynamic,List<Action<XenoWorld,ParticleBank>> setters)
    {
        switch (name)
        {
            case "sorting":
            {
                if (dynamic) throw new ArgumentException("Particle depth pipelines must be selected from installed modes.");
                int value=source.GetInt32(); if ((uint)value>3) throw new ArgumentException("Invalid particle depth mode.");
                var depth=(ParticleDepth)value; setters.Add((_,bank)=>bank.Depth=depth); break;
            }
            case "count": { var value=dynamic?IntegerPath(source):IntegerLiteral(source); setters.Add((world,bank)=>bank.Count=checked((int)value(world))); break; }
            case "delay": { var value=dynamic?IntegerPath(source):IntegerLiteral(source); setters.Add((world,bank)=>bank.Delay=checked((int)value(world))); break; }
            case "emission_ticks": { var value=dynamic?IntegerPath(source):IntegerLiteral(source); setters.Add((world,bank)=>bank.EmissionTicks=checked((int)value(world))); break; }
            case "start_delay": { var value=dynamic?IntegerPath(source):IntegerLiteral(source); setters.Add((world,bank)=>bank.StartDelay=checked((int)value(world))); break; }
            case "end_delay": { var value=dynamic?IntegerPath(source):IntegerLiteral(source); setters.Add((world,bank)=>bank.EndDelay=checked((int)value(world))); break; }
            case "start_range": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.StartRange=(float)value(world)); break; }
            case "end_range": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.EndRange=(float)value(world)); break; }
            case "speed": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Speed=(float)value(world)); break; }
            case "speed_scale": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.SpeedScale=(float)value(world)); break; }
            case "angle": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Angle=(float)value(world)); break; }
            case "rotation_speed": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.RotationSpeed=(float)value(world)); break; }
            case "alpha": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Alpha=(float)value(world)); break; }
            case "fade_in": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.FadeIn=(float)value(world)); break; }
            case "fade_out": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.FadeOut=(float)value(world)); break; }
            case "start_x": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Start.X=(float)value(world)); break; }
            case "start_y": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Start.Y=(float)value(world)); break; }
            case "start_z": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Start.Z=(float)value(world)); break; }
            case "end_x": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.End.X=(float)value(world)); break; }
            case "end_y": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.End.Y=(float)value(world)); break; }
            case "end_z": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.End.Z=(float)value(world)); break; }
            case "gravity_x": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Gravity.X=(float)value(world)); break; }
            case "gravity_y": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Gravity.Y=(float)value(world)); break; }
            case "gravity_z": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Gravity.Z=(float)value(world)); break; }
            case "width": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Size.X=(float)value(world)); break; }
            case "height": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Size.Y=(float)value(world)); break; }
            case "width_delta": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.SizeDelta.X=(float)value(world)); break; }
            case "height_delta": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.SizeDelta.Y=(float)value(world)); break; }
            case "red": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Color.X=(float)value(world)); break; }
            case "green": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Color.Y=(float)value(world)); break; }
            case "blue": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.Color.Z=(float)value(world)); break; }
            case "red_delta": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.ColorDelta.X=(float)value(world)); break; }
            case "green_delta": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.ColorDelta.Y=(float)value(world)); break; }
            case "blue_delta": { var value=dynamic?NumberPath(source):NumberLiteral(source); setters.Add((world,bank)=>bank.ColorDelta.Z=(float)value(world)); break; }
            case "shape": { Func<XenoWorld,string> value; if (dynamic) value=TextPath(source); else { string text=source.GetString()!; value=_=>text; } setters.Add((world,bank)=>bank.Shape=value(world)); break; }
            case "blend": { Func<XenoWorld,string> value; if (dynamic) value=TextPath(source); else { string text=source.GetString()!; value=_=>text; } setters.Add((world,bank)=>bank.Blend=value(world)); break; }
            case "range_mode": { Func<XenoWorld,string> value; if (dynamic) value=TextPath(source); else { string text=source.GetString()!; value=_=>text; } setters.Add((world,bank)=>bank.RangeMode=value(world)); break; }
            case "prewarm": { Func<XenoWorld,bool> value; if (dynamic) value=BooleanPath(source); else { bool flag=source.GetBoolean(); value=_=>flag; } setters.Add((world,bank)=>bank.Prewarm=value(world)); break; }
            case "random_rotation": { Func<XenoWorld,bool> value; if (dynamic) value=BooleanPath(source); else { bool flag=source.GetBoolean(); value=_=>flag; } setters.Add((world,bank)=>bank.RandomRotation=value(world)); break; }
            default: throw new ArgumentException("Unbound particle operand: "+name);
        }
    }
}
