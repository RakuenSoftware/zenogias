using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace Xeno;

public partial class XenoFieldBindings<TPresentation> where TPresentation:struct
{
    private void RegisterEffectState(JsonElement program)
    {
        var source=program.GetProperty("world");var state=Field.Effects;
        if (source.TryGetProperty("presentation",out var presentation) && presentation.TryGetProperty("effects_active",out var active)) state.Active=active.GetInt64();
        Integer("presentation/effects_active",_=>state.Active,(_,value)=>state.Active=value);
        if (!source.TryGetProperty("battle_effects",out var definitions)) return;
        state.Invocations=new BattleEffectInvocation[definitions.EnumerateObject().Count(property=>(property.Value.TryGetProperty("requested",out _) || property.Value.TryGetProperty("completed",out _) || property.Value.TryGetProperty("running",out _)))];
        state.Generations=new BattleEffectGeneration[definitions.EnumerateObject().Where(property=>property.Name=="_owners").Sum(property=>property.Value.EnumerateObject().Count())];
        state.Pools=new BattleEffectPool[definitions.EnumerateObject().Where(property=>property.Name=="_pool").Sum(property=>property.Value.EnumerateObject().Count())];
        state.Motions=new BattleEffectMotion[definitions.EnumerateObject().Count(property=>property.Name is not ("_pool" or "_voices" or "_shared") && !(property.Value.TryGetProperty("requested",out _) || property.Value.TryGetProperty("completed",out _) || property.Value.TryGetProperty("running",out _)) && !(property.Name=="_owners"))];
        int invocation=0,motion=0,generation=0,pool=0;
        foreach (var definition in definitions.EnumerateObject())
        {
            string prefix="battle_effects/"+definition.Name+"/";
            if(definition.Name=="_shared")
            {
                foreach(var property in definition.Value.EnumerateObject())if(property.Name!="bytes")throw new ArgumentException("Unknown shared drawing local bank.");
                var values=definition.Value.GetProperty("bytes");state.SharedLocals=new byte[values.GetArrayLength()];int index=0;
                foreach(var value in values.EnumerateArray())
                {
                    int slot=index++;state.SharedLocals[slot]=value.GetByte();
                    Integer(prefix+"bytes/"+slot.ToString(CultureInfo.InvariantCulture),_=>state.SharedLocals[slot],(_,number)=>state.SharedLocals[slot]=checked((byte)number));
                }
                continue;
            }
            if (definition.Name=="_voices")
            {
                foreach (var field in definition.Value.EnumerateObject()) switch (field.Name)
                {
                    case "enabled":state.VoiceEnabled=field.Value.GetBoolean();Boolean(prefix+"enabled",_=>state.VoiceEnabled,(_,value)=>state.VoiceEnabled=value);break;
                    case "seen":state.VoiceSeen=field.Value.GetInt64();Integer(prefix+"seen",_=>state.VoiceSeen,(_,value)=>state.VoiceSeen=value);break;
                    default:throw new ArgumentException("Unknown effect voice register: "+field.Name);
                }
                continue;
            }
            if (definition.Name=="_owners")
            {
                foreach (var owner in definition.Value.EnumerateObject())
                {
                    var entry=state.Generations[generation++]=new() { Generation=owner.Value.GetProperty("generation").GetInt64() };
                    foreach (var field in owner.Value.EnumerateObject()) if (field.Name!="generation") throw new ArgumentException("Unknown effect owner register: "+field.Name);
                    Integer(prefix+owner.Name+"/generation",_=>entry.Generation,(_,value)=>entry.Generation=value);
                }
                continue;
            }
            if (definition.Name=="_pool")
            {
                foreach (var owner in definition.Value.EnumerateObject())
                {
                    var entry=state.Pools[pool++]=new();string address=prefix+owner.Name+"/";
                    foreach (var field in owner.Value.EnumerateObject()) switch (field.Name)
                    {
                        case "owner":entry.Owner=field.Value.GetString()!;Text(address+"owner",_=>entry.Owner,(_,value)=>entry.Owner=value??"");break;
                        case "active":entry.Active=field.Value.GetInt64();Integer(address+"active",_=>entry.Active,(_,value)=>entry.Active=value);break;
                        case "generation":entry.Generation=field.Value.GetInt64();Integer(address+"generation",_=>entry.Generation,(_,value)=>entry.Generation=value);break;
                        default:throw new ArgumentException("Unknown effect pool register: "+field.Name);
                    }
                }
                continue;
            }
            BattleEffectMotion registers;
            BattleEffectInvocation? effect=null;
            if ((definition.Value.TryGetProperty("requested",out _) || definition.Value.TryGetProperty("completed",out _) || definition.Value.TryGetProperty("running",out _))) registers=effect=state.Invocations[invocation++]=new();
            else registers=state.Motions[motion++]=new();
            foreach (var field in definition.Value.EnumerateObject())
            {
                switch (field.Name)
                {
                    case "target_slot":registers.TargetSlot=field.Value.GetInt32();Integer(prefix+"target_slot",_=>registers.TargetSlot,(_,value)=>{if(value is <0 or >10)throw new ArgumentOutOfRangeException(nameof(value));registers.TargetSlot=(int)value;});break;
                    case "parent_actor":registers.ParentActor=field.Value.GetString()!;Text(prefix+"parent_actor",_=>registers.ParentActor,(_,value)=>registers.ParentActor=value??"");break;
                    case "random":registers.Random=field.Value.GetInt64();Integer(prefix+"random",_=>registers.Random,(_,value)=>registers.Random=value);break;
                    case "scratch":registers.Scratch=field.Value.GetInt64();Integer(prefix+"scratch",_=>registers.Scratch,(_,value)=>registers.Scratch=value);break;
                    case "move_speed":registers.MoveSpeed=field.Value.GetInt64();Integer(prefix+"move_speed",_=>registers.MoveSpeed,(_,value)=>registers.MoveSpeed=value);break;
                    case "move_operand":registers.MoveOperand=field.Value.GetInt64();Integer(prefix+"move_operand",_=>registers.MoveOperand,(_,value)=>registers.MoveOperand=value);break;
                    case "attachment_extent":registers.AttachmentExtent=field.Value.GetInt64();Integer(prefix+"attachment_extent",_=>registers.AttachmentExtent,(_,value)=>registers.AttachmentExtent=value);break;
                    case "attachment_height":registers.AttachmentHeight=field.Value.GetInt64();Integer(prefix+"attachment_height",_=>registers.AttachmentHeight,(_,value)=>registers.AttachmentHeight=value);break;
                    case "attachment_y":registers.AttachmentY=field.Value.GetDouble();Number(prefix+"attachment_y",_=>registers.AttachmentY,(_,value)=>registers.AttachmentY=value);break;
                    case "heading":registers.Heading=field.Value.GetDouble();Number(prefix+"heading",_=>registers.Heading,(_,value)=>registers.Heading=value);break;
                    case "pitch":registers.Pitch=field.Value.GetDouble();Number(prefix+"pitch",_=>registers.Pitch,(_,value)=>registers.Pitch=value);break;
                    case "camera_ratio":registers.CameraRatio=field.Value.GetInt64();Integer(prefix+"camera_ratio",_=>registers.CameraRatio,(_,value)=>registers.CameraRatio=value);break;
                    case "radius":registers.Radius=field.Value.GetDouble();Number(prefix+"radius",_=>registers.Radius,(_,value)=>registers.Radius=value);break;
                    case "scale_word":registers.ScaleWord=field.Value.GetInt64();Integer(prefix+"scale_word",_=>registers.ScaleWord,(_,value)=>registers.ScaleWord=value);break;
                    case "display_scale":registers.DisplayScale=field.Value.GetDouble();Number(prefix+"display_scale",_=>registers.DisplayScale,(_,value)=>registers.DisplayScale=value);break;
                    case "offset_vector":
                        registers.OffsetVector=new(field.Value.GetProperty("x").GetSingle(),field.Value.GetProperty("y").GetSingle(),field.Value.GetProperty("z").GetSingle());
                        for (int index=0;index<3;index++)
                        {
                            int axis=index;Number(prefix+"offset_vector/"+"xyz"[axis],_=>registers.OffsetVector[axis],(_,value)=>{ var point=registers.OffsetVector;point[axis]=(float)value;registers.OffsetVector=point; });
                        }
                        Record(prefix+"offset_vector",_=>registers.OffsetVector,(_,value)=>registers.OffsetVector=value,static value=>new Vector3(value.GetProperty("x").GetSingle(),value.GetProperty("y").GetSingle(),value.GetProperty("z").GetSingle()),prefix+"offset_vector/x",prefix+"offset_vector/y",prefix+"offset_vector/z");break;
                    case "motion_speed":registers.MotionSpeed=field.Value.GetDouble();Number(prefix+"motion_speed",_=>registers.MotionSpeed,(_,value)=>registers.MotionSpeed=value);break;
                    case "velocity_scale":registers.VelocityScale=field.Value.GetDouble();Number(prefix+"velocity_scale",_=>registers.VelocityScale,(_,value)=>registers.VelocityScale=value);break;
                    case "vertical_speed":registers.VerticalSpeed=field.Value.GetDouble();Number(prefix+"vertical_speed",_=>registers.VerticalSpeed,(_,value)=>registers.VerticalSpeed=value);break;
                    case "position":
                        registers.Position=new(field.Value.GetProperty("x").GetSingle(),field.Value.GetProperty("y").GetSingle(),field.Value.GetProperty("z").GetSingle());
                        for (int index=0;index<3;index++)
                        {
                            int axis=index;Number(prefix+"position/"+"xyz"[axis],_=>registers.Position[axis],(_,value)=>{ var point=registers.Position;point[axis]=(float)value;registers.Position=point; });
                        }
                        Record(prefix+"position",_=>registers.Position,(_,value)=>registers.Position=value,static value=>new Vector3(value.GetProperty("x").GetSingle(),value.GetProperty("y").GetSingle(),value.GetProperty("z").GetSingle()),prefix+"position/x",prefix+"position/y",prefix+"position/z");break;
                    case "axis_scale_delta":registers.AxisScaleDelta=field.Value.GetDouble();Number(prefix+"axis_scale_delta",_=>registers.AxisScaleDelta,(_,value)=>registers.AxisScaleDelta=value);break;
                    case "axis_scale_step":registers.AxisScaleStep=field.Value.GetInt64();Integer(prefix+"axis_scale_step",_=>registers.AxisScaleStep,(_,value)=>registers.AxisScaleStep=value);break;
                    case "axis_scale":
                        var axes=registers.AxisScale=new long[2];
                        foreach(var entry in field.Value.EnumerateObject())
                        {
                            int index=int.Parse(entry.Name,CultureInfo.InvariantCulture);if((uint)index>=axes.Length)throw new ArgumentException("Invalid effect axis scale register.");
                            axes[index]=entry.Value.GetInt64();Integer(prefix+"axis_scale/"+entry.Name,_=>axes[index],(_,value)=>axes[index]=value);
                        }
                        break;
                    case "locals":
                        var locals=registers.Locals=new long[16];
                        foreach(var entry in field.Value.EnumerateObject())
                        {
                            int index=int.Parse(entry.Name,CultureInfo.InvariantCulture);if((uint)index>=locals.Length)throw new ArgumentException("Invalid effect local register.");
                            locals[index]=entry.Value.GetInt64();Integer(prefix+"locals/"+entry.Name,_=>locals[index],(_,value)=>locals[index]=value);
                        }
                        break;
                    case "camera_climb":
                        registers.CameraClimb=new(field.Value.GetProperty("x").GetSingle(),field.Value.GetProperty("y").GetSingle(),field.Value.GetProperty("z").GetSingle());
                        for (int index=0;index<3;index++)
                        {
                            int axis=index;Number(prefix+"camera_climb/"+"xyz"[axis],_=>registers.CameraClimb[axis],(_,value)=>{ var point=registers.CameraClimb;point[axis]=(float)value;registers.CameraClimb=point; });
                        }
                        Record(prefix+"camera_climb",_=>registers.CameraClimb,(_,value)=>registers.CameraClimb=value,static value=>new Vector3(value.GetProperty("x").GetSingle(),value.GetProperty("y").GetSingle(),value.GetProperty("z").GetSingle()),prefix+"camera_climb/x",prefix+"camera_climb/y",prefix+"camera_climb/z");break;
                    case "rotation":
                        registers.Rotation=new(field.Value.GetProperty("x").GetSingle(),field.Value.GetProperty("y").GetSingle(),field.Value.GetProperty("z").GetSingle());
                        for (int index=0;index<3;index++)
                        {
                            int axis=index;Number(prefix+"rotation/"+"xyz"[axis],_=>registers.Rotation[axis],(_,value)=>{ var point=registers.Rotation;point[axis]=(float)value;registers.Rotation=point; });
                        }
                        Record(prefix+"rotation",_=>registers.Rotation,(_,value)=>registers.Rotation=value,static value=>new Vector3(value.GetProperty("x").GetSingle(),value.GetProperty("y").GetSingle(),value.GetProperty("z").GetSingle()),prefix+"rotation/x",prefix+"rotation/y",prefix+"rotation/z");break;
                    case "color_bytes":
                        var integers=registers.ColorBytes=new long[3];
                        foreach (var entry in field.Value.EnumerateObject())
                        {
                            int index=int.Parse(entry.Name,CultureInfo.InvariantCulture);if ((uint)index>=integers.Length) throw new ArgumentException("Invalid effect local register.");
                            integers[index]=entry.Value.GetInt64();Integer(prefix+field.Name+"/"+entry.Name,_=>integers[index],(_,value)=>integers[index]=value);
                        }
                        break;
                    case "polar":
                        var polar=registers.Polar=new();
                        foreach (var entry in field.Value.EnumerateObject())
                        {
                            long value=entry.Value.GetInt64();string address=prefix+"polar/"+entry.Name;
                            switch (entry.Name)
                            {
                                case "x":polar.X=value;Integer(address,_=>polar.X,(_,next)=>polar.X=next);break;
                                case "y":polar.Y=value;Integer(address,_=>polar.Y,(_,next)=>polar.Y=next);break;
                                case "z":polar.Z=value;Integer(address,_=>polar.Z,(_,next)=>polar.Z=next);break;
                                case "radius":polar.Radius=value;Integer(address,_=>polar.Radius,(_,next)=>polar.Radius=next);break;
                                case "yaw":polar.Yaw=value;Integer(address,_=>polar.Yaw,(_,next)=>polar.Yaw=next);break;
                                case "roll":polar.Roll=value;Integer(address,_=>polar.Roll,(_,next)=>polar.Roll=next);break;
                                default:throw new ArgumentException("Unknown polar register: "+entry.Name);
                            }
                        }
                        break;
                    case "display_color":
                        var colors=registers.DisplayColor=new double[3];
                        foreach (var entry in field.Value.EnumerateObject())
                        {
                            int index=int.Parse(entry.Name,CultureInfo.InvariantCulture);if ((uint)index>=3) throw new ArgumentException("Invalid effect color component.");
                            colors[index]=entry.Value.GetDouble();Number(prefix+"display_color/"+entry.Name,_=>colors[index],(_,value)=>colors[index]=value);
                        }
                        break;
                    default:
                        if (effect==null) throw new ArgumentException("Unknown effect motion register: "+field.Name);
                        switch (field.Name)
                        {
                            case "requested":effect.Requested=field.Value.GetInt64();Integer(prefix+"requested",_=>effect.Requested,(_,value)=>effect.Requested=value);break;
                            case "running":effect.Running=field.Value.GetInt64();Integer(prefix+"running",_=>effect.Running,(_,value)=>effect.Running=value);break;
                            case "completed":effect.Completed=field.Value.GetInt64();Integer(prefix+"completed",_=>effect.Completed,(_,value)=>effect.Completed=value);break;
                            case "generation":effect.Generation=field.Value.GetInt64();Integer(prefix+"generation",_=>effect.Generation,(_,value)=>effect.Generation=value);break;
                            case "reaction_generation":effect.ReactionGeneration=field.Value.GetInt64();Integer(prefix+"reaction_generation",_=>effect.ReactionGeneration,(_,value)=>effect.ReactionGeneration=value);break;
                            case "clock_start":effect.ClockStart=field.Value.GetInt64();Integer(prefix+"clock_start",_=>effect.ClockStart,(_,value)=>effect.ClockStart=value);break;
                            case "deadline":effect.Deadline=field.Value.GetInt64();Integer(prefix+"deadline",_=>effect.Deadline,(_,value)=>effect.Deadline=value);break;
                            case "voice_at":effect.VoiceAt=field.Value.GetInt64();Integer(prefix+"voice_at",_=>effect.VoiceAt,(_,value)=>effect.VoiceAt=value);break;
                            case "wait_duration":effect.WaitDuration=field.Value.GetInt64();Integer(prefix+"wait_duration",_=>effect.WaitDuration,(_,value)=>effect.WaitDuration=value);break;
                            case "approach_watch":effect.ApproachWatch=field.Value.GetInt64();Integer(prefix+"approach_watch",_=>effect.ApproachWatch,(_,value)=>effect.ApproachWatch=value);break;
                            case "approach_interrupt":effect.ApproachInterrupt=field.Value.GetInt64();Integer(prefix+"approach_interrupt",_=>effect.ApproachInterrupt,(_,value)=>effect.ApproachInterrupt=value);break;
                            case "cycles":effect.Cycles=field.Value.GetInt64();Integer(prefix+"cycles",_=>effect.Cycles,(_,value)=>effect.Cycles=value);break;
                            case "approach_tick":effect.ApproachTick=field.Value.GetInt64();Integer(prefix+"approach_tick",_=>effect.ApproachTick,(_,value)=>effect.ApproachTick=value);break;
                            case "protected":effect.Protected=field.Value.GetBoolean();Boolean(prefix+"protected",_=>effect.Protected,(_,value)=>effect.Protected=value);break;
                            case "bound":
                                effect.Bound=new BattleEffectOperands[field.Value.EnumerateObject().Count()];int bound=0;
                                foreach (var point in field.Value.EnumerateObject())
                                {
                                    var operands=effect.Bound[bound++]=new();
                                    foreach(var operand in point.Value.EnumerateObject())switch(operand.Name)
                                    {
                                        case "velocity_x":operands.VelocityX=operand.Value.GetDouble();Number(prefix+"bound/"+point.Name+"/velocity_x",_=>operands.VelocityX,(_,value)=>operands.VelocityX=value);break;
                                        case "speed_toward_destination":operands.SpeedTowardDestination=operand.Value.GetDouble();Number(prefix+"bound/"+point.Name+"/speed_toward_destination",_=>operands.SpeedTowardDestination,(_,value)=>operands.SpeedTowardDestination=value);break;
                                        case "radians":operands.Radians=operand.Value.GetDouble();Number(prefix+"bound/"+point.Name+"/radians",_=>operands.Radians,(_,value)=>operands.Radians=value);break;
                                        case "ticks":operands.Ticks=operand.Value.GetInt64();Integer(prefix+"bound/"+point.Name+"/ticks",_=>operands.Ticks,(_,value)=>operands.Ticks=value);break;
                                        case "actors":operands.Actors=operand.Value.GetInt64();Integer(prefix+"bound/"+point.Name+"/actors",_=>operands.Actors,(_,value)=>operands.Actors=value);break;
                                        case "seed":operands.Seed=operand.Value.GetInt64();Integer(prefix+"bound/"+point.Name+"/seed",_=>operands.Seed,(_,value)=>operands.Seed=value);break;
                                        case "velocity_rotation":
                                        {
                                            string address=prefix+"bound/"+point.Name+"/velocity_rotation";
                                            operands.VelocityRotation=new(operand.Value.GetProperty("x").GetSingle(),operand.Value.GetProperty("y").GetSingle(),operand.Value.GetProperty("z").GetSingle());
                                            for(int index=0;index<3;index++){int axis=index;Number(address+"/"+"xyz"[axis],_=>operands.VelocityRotation[axis],(_,value)=>{var rotation=operands.VelocityRotation;rotation[axis]=(float)value;operands.VelocityRotation=rotation;});}
                                            Record(address,_=>operands.VelocityRotation,(_,value)=>operands.VelocityRotation=value,static value=>new Vector3(value.GetProperty("x").GetSingle(),value.GetProperty("y").GetSingle(),value.GetProperty("z").GetSingle()),address+"/x",address+"/y",address+"/z");
                                            break;
                                        }
                                        default:throw new ArgumentException("Unknown captured drawing operand: "+operand.Name);
                                    }
                                }
                                break;
                            default:throw new ArgumentException("Unknown effect invocation register: "+field.Name);
                        }
                        break;
                }
            }
        }
    }
}
