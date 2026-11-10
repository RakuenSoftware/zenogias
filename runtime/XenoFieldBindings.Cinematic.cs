using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace Xeno;

public partial class XenoFieldBindings<TPresentation> where TPresentation : struct
{
    private void RegisterCinematicState(JsonElement program)
    {
        var source=program.GetProperty("world");
        if (!source.TryGetProperty("cadence",out var cadence)) return;
        var scene=Field.Cinematic=new BattleCinematicState();
        Boolean("battle_script/combat_active",_=>scene.CombatActive,(_,value)=>scene.CombatActive=value);
        Integer("battle_script/camera_mode",_=>scene.CameraMode,(_,value)=>scene.CameraMode=value is 1 or 2?(int)value:throw new InvalidOperationException("Unknown original battle camera mode."));
        if(source.TryGetProperty("battle_script",out var script))
        {
            foreach(var property in script.EnumerateObject())if(property.Name is not ("combat_active" or "camera_mode" or "halted" or "scripted_defeat" or "end_requested"))throw new ArgumentException("Unknown battle script state: "+property.Name);
            scene.EventInstalled=true;scene.CombatActive=script.GetProperty("combat_active").GetBoolean();scene.CameraMode=script.GetProperty("camera_mode").GetInt32();
            ReadDependency("battle_script/combat_active","_event_clock");
            // OP20, OP25 and OP21 only ever set their bytes (801e746c, 801e775c, 801e74b8).
            if(!script.TryGetProperty("halted",out var halted) || !script.TryGetProperty("scripted_defeat",out var defeat) || !script.TryGetProperty("end_requested",out var ended))throw new ArgumentException("Rebuild the installed battle event program for its halt, defeat and end state.");
            if(halted.GetBoolean() || defeat.GetBoolean() || ended.GetBoolean())throw new ArgumentException("A battle event starts without its halt, defeat or end flags.");
            Boolean("battle_script/halted",_=>scene.Halted,(_,value)=>{if(!value)throw new InvalidOperationException("Only battle end clears an event halt.");scene.Halt();});
            Boolean("battle_script/scripted_defeat",_=>scene.ScriptedDefeat,(_,value)=>{if(!value)throw new InvalidOperationException("Nothing clears a scripted defeat.");scene.ScriptedDefeat=true;});
            Boolean("battle_script/end_requested",_=>scene.EndRequested,(_,value)=>{if(!value)throw new InvalidOperationException("Nothing clears an event's battle end.");scene.RequestEnd();});
        }
        if(source.TryGetProperty("battle_event_variables",out var variables))foreach(var variable in variables.EnumerateObject())
        {
            int index=int.Parse(variable.Name,CultureInfo.InvariantCulture);if((uint)index>=512)throw new ArgumentException("Invalid battle variable address.");
            scene.Variables[index]=variable.Value.GetInt16();Integer("battle_event_variables/"+variable.Name,_=>scene.Variables[index],(_,value)=>scene.Variables[index]=unchecked((short)value));
            if(source.TryGetProperty("battle_script",out _))ReadDependency("battle_event_variables/"+variable.Name,"_event_clock");
            Number("battle_event_volume/"+variable.Name,_=>scene.Variables[index]/128d,(_,value)=>scene.Variables[index]=checked((short)(value*128)));
        }
        var sourceActors=source.GetProperty("actors"); scene.Actors=new CinematicActorState[sourceActors.EnumerateObject().Count()];
        foreach (var entry in sourceActors.EnumerateObject())
        {
            int index=int.Parse(entry.Name,CultureInfo.InvariantCulture);
            if ((uint)index>=scene.Actors.Length || scene.Actors[index]!=null) throw new ArgumentException("Invalid cinematic actor address.");
            var actor=scene.Actors[index]=new() { LastEntry=entry.Value.GetProperty("last_entry").GetInt64(),SelectedSlot=entry.Value.GetProperty("selected_slot").GetInt64(),SelectedSteps=entry.Value.GetProperty("selected_steps").GetInt64() }; string prefix="actors/"+entry.Name+"/";
            Integer(prefix+"last_entry",_=>actor.LastEntry,(_,value)=>actor.LastEntry=value);
            Integer(prefix+"selected_slot",_=>actor.SelectedSlot,(_,value)=>actor.SelectedSlot=value);
            Integer(prefix+"selected_steps",_=>actor.SelectedSteps,(_,value)=>actor.SelectedSteps=value);
            foreach (var slot in entry.Value.GetProperty("slots").EnumerateObject())
            {
                int selected=int.Parse(slot.Name,CultureInfo.InvariantCulture);
                if ((uint)selected>=8) throw new ArgumentException("Invalid cinematic invocation slot.");
                string address=prefix+"slots/"+slot.Name+"/";
                Integer(address+"routine",_=>actor.Slots[selected].Routine,(_,value)=>actor.Slots[selected].Routine=value);
                Integer(address+"priority",_=>actor.Slots[selected].Priority,(_,value)=>actor.Slots[selected].Priority=value);
                actor.Slots[selected]=new() { Routine=slot.Value.GetProperty("routine").GetInt64(),Priority=slot.Value.GetProperty("priority").GetInt64() };
            }
            foreach (var value in entry.Value.EnumerateObject()) if (value.Name is not ("slots" or "last_entry" or "selected_slot" or "selected_steps")) throw new ArgumentException("Unknown cinematic actor field.");
        }
        scene.ActorSteps=new long[scene.Actors.Length];
        Integer("cadence/tick",_=>scene.Tick,(_,value)=>scene.Tick=value);
        Integer("cadence/phase",_=>scene.Phase,(_,value)=>scene.Phase=value);
        Integer("cadence/quotient",_=>scene.Quotient,(_,value)=>scene.Quotient=value);
        foreach (var step in cadence.GetProperty("steps").EnumerateObject())
        {
            int actor=int.Parse(step.Name,CultureInfo.InvariantCulture);
            if ((uint)actor>=scene.ActorSteps.Length) throw new ArgumentException("Invalid cinematic cadence actor.");
            Integer("cadence/steps/"+step.Name,_=>scene.ActorSteps[actor],(_,value)=>scene.ActorSteps[actor]=value);
            scene.ActorSteps[actor]=step.Value.GetInt64();
        }
        scene.Tick=cadence.GetProperty("tick").GetInt64(); scene.Phase=cadence.GetProperty("phase").GetInt64(); scene.Quotient=cadence.GetProperty("quotient").GetInt64();
        Integer("gear_ticket",_=>scene.GearTicket,(_,value)=>scene.GearTicket=value);
        Record("presentation/dialogue_style",_=>scene.Dialogue,(_,value)=>scene.Dialogue=value,FieldDialogueStyle.Load);
        if (source.TryGetProperty("presentation",out var presentation))
        {
            if (presentation.TryGetProperty("dialogue_style",out var dialogue)) scene.Dialogue=FieldDialogueStyle.Load(dialogue);
        }
        Record("battle_result",_=>scene.Result,(_,value)=>scene.Result=value,static value=>
        {
            foreach (var property in value.EnumerateObject()) if (property.Name!="result") throw new ArgumentException("Unknown cinematic result component.");
            return new CinematicResult(value.GetProperty("result").GetString() switch { "success"=>CinematicOutcome.Success,"defeat"=>CinematicOutcome.Defeat,"escape"=>CinematicOutcome.Escape,_=>throw new ArgumentException("Unknown cinematic outcome.") });
        });
        Record("battle_result_presentation",_=>scene.ResultPresentation,(_,value)=>scene.ResultPresentation=value,static value=>
        {
            foreach (var property in value.EnumerateObject()) if (property.Name!="silent") throw new ArgumentException("Unknown cinematic result presentation component.");
            return new CinematicResultPresentation(value.GetProperty("silent").GetBoolean());
        });
        if (source.TryGetProperty("choreography",out var choreography))
        {
            var requests=choreography.GetProperty("requests"); scene.ChoreographyRequests=new long[requests.EnumerateObject().Count()];
            foreach (var request in requests.EnumerateObject())
            {
                int index=int.Parse(request.Name,CultureInfo.InvariantCulture);
                if ((uint)index>=scene.ChoreographyRequests.Length) throw new ArgumentException("Invalid choreography request.");
                Integer("choreography/requests/"+request.Name,_=>scene.ChoreographyRequests[index],(_,value)=>scene.ChoreographyRequests[index]=value);
                scene.ChoreographyRequests[index]=request.Value.GetInt64();
            }
            var instances=choreography.GetProperty("instances"); scene.ChoreographyRuns=new ChoreographyRun[instances.EnumerateObject().Count()]; int indexRun=0;
            foreach (var instance in instances.EnumerateObject())
            {
                var run=scene.ChoreographyRuns[indexRun++]=new() { Running=instance.Value.GetProperty("running").GetInt64(),Completed=instance.Value.GetProperty("completed").GetInt64() }; string prefix="choreography/instances/"+instance.Name+"/";
                Integer(prefix+"running",_=>run.Running,(_,value)=>run.Running=value);
                Integer(prefix+"completed",_=>run.Completed,(_,value)=>run.Completed=value);
            }
        }
        if (source.TryGetProperty("rig_resources",out var resources))
        {
            int count=0; foreach (var resource in resources.EnumerateObject()) count=Math.Max(count,int.Parse(resource.Name,CultureInfo.InvariantCulture)+1);
            if (count>256) throw new ArgumentException("Too many cinematic Gear actors.");
            scene.Gears=new GearControllerState[count];
            foreach (var resource in resources.EnumerateObject())
            {
                int actor=int.Parse(resource.Name,CultureInfo.InvariantCulture); var gear=scene.Gears[actor]=new(); string prefix="rig_resources/"+resource.Name+"/";
                Integer(prefix+"random_value",_=>gear.RandomValue,(_,value)=>gear.RandomValue=value);
                Integer(prefix+"generation",_=>gear.Generation,(_,value)=>gear.Generation=value);
                Integer(prefix+"initialized",_=>gear.Initialized,(_,value)=>gear.Initialized=value);
                Integer(prefix+"done",_=>gear.Done,(_,value)=>gear.Done=value);
                Integer(prefix+"ticket",_=>gear.Ticket,(_,value)=>gear.Ticket=value);
                Integer(prefix+"completed_ticket",_=>gear.CompletedTicket,(_,value)=>gear.CompletedTicket=value);
                Boolean(prefix+"ready",_=>gear.Ready,(_,value)=>gear.Ready=value);
                Boolean(prefix+"busy",_=>gear.Busy,(_,value)=>gear.Busy=value);
                Boolean(prefix+"defer",_=>gear.Defer,(_,value)=>gear.Defer=value);
                Boolean(prefix+"facing",_=>gear.Facing,(_,value)=>gear.Facing=value);
                Number(prefix+"camera_height",_=>gear.CameraHeight,(_,value)=>gear.CameraHeight=value);
                Number(prefix+"step",_=>gear.Step,(_,value)=>gear.Step=value);
                Text(prefix+"target",_=>gear.Target,(_,value)=>gear.Target=value??"");
                Record(prefix+"target_snapshot",_=>gear.TargetSnapshot,(_,value)=>gear.TargetSnapshot=value,static value=>new GearTargetSelection(value.GetString()));
                Text(prefix+"wait_mode",_=>gear.WaitMode,(_,value)=>gear.WaitMode=value??"");
                Text(prefix+"owner",_=>gear.Owner,(_,value)=>gear.Owner=value??"");
                Text(prefix+"anchor_actor",_=>gear.AnchorActor,(_,value)=>gear.AnchorActor=value??"");
                Record(prefix+"bank",_=>gear.Bank,(_,value)=>gear.Bank=value,static value=>new GearBankSelection(value.ValueKind==JsonValueKind.Null?null:value.GetInt32()));
                for (int index=0;index<3;index++)
                {
                    int axis=index; Number(prefix+"anchor/"+"xyz"[axis],_=>gear.Anchor[axis],(_,value)=> { var point=gear.Anchor; point[axis]=(float)value; gear.Anchor=point; });
                }
                Record(prefix+"anchor",_=>gear.Anchor,(_,value)=>gear.Anchor=value,static value=>new Vector3(value.GetProperty("x").GetSingle(),value.GetProperty("y").GetSingle(),value.GetProperty("z").GetSingle()),prefix+"anchor/x",prefix+"anchor/y",prefix+"anchor/z");
                foreach (var value in resource.Value.EnumerateObject())
                {
                    if (value.Name=="queue")
                    {
                        foreach (var entry in value.Value.EnumerateObject())
                        {
                            int slot=int.Parse(entry.Name,CultureInfo.InvariantCulture); if ((uint)slot>=4) throw new ArgumentException("Invalid Gear queue slot.");
                            string address=prefix+"queue/"+entry.Name+"/";
                            Text(address+"variant",_=>gear.Queue[slot].Variant,(_,next)=>gear.Queue[slot].Variant=next);
                            Integer(address+"action",_=>gear.Queue[slot].Action,(_,next)=>gear.Queue[slot].Action=next);
                            Integer(address+"ticket",_=>gear.Queue[slot].Ticket,(_,next)=>gear.Queue[slot].Ticket=next);
                            gear.Queue[slot]=new() { Variant=entry.Value.GetProperty("variant").GetString()!,Action=entry.Value.GetProperty("action").GetInt64(),Ticket=entry.Value.GetProperty("ticket").GetInt64() };
                        }
                    }
                    else if (value.Name=="callbacks")
                    {
                        foreach (var callback in value.Value.EnumerateObject())
                        {
                            var state=callback.Name switch { "distance"=>gear.Distance,"timer"=>gear.Timer,"ground"=>gear.Ground,_=>throw new ArgumentException("Unknown Gear callback kind.") };
                            string address=prefix+"callbacks/"+callback.Name+"/";
                            Integer(address+"serial",_=>state.Serial,(_,next)=>state.Serial=next);
                            Integer(address+"ready",_=>state.Ready,(_,next)=>state.Ready=next);
                            Integer(address+"consumed",_=>state.Consumed,(_,next)=>state.Consumed=next);
                            Integer(address+"destination",_=>state.Destination,(_,next)=>state.Destination=next);
                            Integer(address+"ticks",_=>state.Ticks,(_,next)=>state.Ticks=next);
                            Boolean(address+"active",_=>state.Active,(_,next)=>state.Active=next);
                            Number(address+"radius",_=>state.Radius,(_,next)=>state.Radius=next);
                            foreach (var operand in callback.Value.EnumerateObject()) switch (operand.Name)
                            {
                                case "serial": state.Serial=operand.Value.GetInt64(); break;
                                case "ready": state.Ready=operand.Value.GetInt64(); break;
                                case "consumed": state.Consumed=operand.Value.GetInt64(); break;
                                case "destination": state.Destination=operand.Value.GetInt64(); break;
                                case "ticks": state.Ticks=operand.Value.GetInt64(); break;
                                case "active": state.Active=operand.Value.GetBoolean(); break;
                                case "radius": state.Radius=operand.Value.GetDouble(); break;
                                default: throw new ArgumentException("Unknown Gear callback operand.");
                            }
                        }
                    }
                    else switch (value.Name)
                    {
                        case "random_value": gear.RandomValue=value.Value.GetInt64(); break;
                        case "generation": gear.Generation=value.Value.GetInt64(); break;
                        case "initialized": gear.Initialized=value.Value.GetInt64(); break;
                        case "done": gear.Done=value.Value.GetInt64(); break;
                        case "ticket": gear.Ticket=value.Value.GetInt64(); break;
                        case "completed_ticket": gear.CompletedTicket=value.Value.GetInt64(); break;
                        case "ready": gear.Ready=value.Value.GetBoolean(); break;
                        case "busy": gear.Busy=value.Value.GetBoolean(); break;
                        case "defer": gear.Defer=value.Value.GetBoolean(); break;
                        case "facing": gear.Facing=value.Value.GetBoolean(); break;
                        case "camera_height": gear.CameraHeight=value.Value.GetDouble(); break;
                        case "step": gear.Step=value.Value.GetDouble(); break;
                        case "target": gear.Target=value.Value.GetString()??""; break;
                        case "target_snapshot": gear.TargetSnapshot=new(value.Value.GetString()); break;
                        case "wait_mode": gear.WaitMode=value.Value.GetString()??""; break;
                        case "owner": gear.Owner=value.Value.GetString()??""; break;
                        case "anchor_actor": gear.AnchorActor=value.Value.GetString()??""; break;
                        case "bank": gear.Bank=new(value.Value.ValueKind==JsonValueKind.Null?null:value.Value.GetInt32()); break;
                        case "anchor": gear.Anchor=new(value.Value.GetProperty("x").GetSingle(),value.Value.GetProperty("y").GetSingle(),value.Value.GetProperty("z").GetSingle()); break;
                        case "cancelled_wait": if (value.Value.GetString()!="") throw new ArgumentException("A cinematic resource contains a live legacy receipt."); break;
                        default: throw new ArgumentException("Unknown Gear controller operand: "+value.Name);
                    }
                }
            }
        }
        if (source.TryGetProperty("gear_instances",out var gearInstances))
        {
            scene.GearPrograms=new GearProgramState[gearInstances.EnumerateObject().Count()]; int index=0;
            foreach (var instance in gearInstances.EnumerateObject())
            {
                var run=scene.GearPrograms[index++]=new() { Generation=instance.Value.GetProperty("generation").GetInt64() };
                Integer("gear_instances/"+instance.Name+"/generation",_=>run.Generation,(_,value)=>run.Generation=value);
                if(instance.Value.TryGetProperty("loop_counters",out var loops))
                {
                    run.LoopCounters=new long[loops.GetArrayLength()];
                    for(int cell=0;cell<run.LoopCounters.Length;cell++)
                    {
                        int slot=cell;run.LoopCounters[slot]=loops[slot].GetInt64();
                        Integer("gear_instances/"+instance.Name+"/loop_counters/"+slot,_=>run.LoopCounters[slot],(_,value)=>run.LoopCounters[slot]=value);
                    }
                }
            }
        }
        if (source.TryGetProperty("callback_instances",out var callbackInstances))
        {
            scene.CallbackRuns=new GearCallbackRun[callbackInstances.EnumerateObject().Count()]; int index=0;
            foreach (var instance in callbackInstances.EnumerateObject())
            {
                var run=scene.CallbackRuns[index++]=new() { Running=instance.Value.GetProperty("running").GetInt64(),Completed=instance.Value.GetProperty("completed").GetInt64() };
                Integer("callback_instances/"+instance.Name+"/running",_=>run.Running,(_,value)=>run.Running=value);
                Integer("callback_instances/"+instance.Name+"/completed",_=>run.Completed,(_,value)=>run.Completed=value);
            }
        }
        if (source.TryGetProperty("gear_timeline_instances",out var timelineInstances))
        {
            scene.TimelineRuns=new GearTimelineRun[timelineInstances.EnumerateObject().Count()]; int index=0;
            foreach (var instance in timelineInstances.EnumerateObject())
            {
                var run=scene.TimelineRuns[index++]=new() { Serial=instance.Value.GetProperty("serial").GetInt64() };
                Integer("gear_timeline_instances/"+instance.Name+"/serial",_=>run.Serial,(_,value)=>run.Serial=value);
            }
        }
        if (source.TryGetProperty("gear_timelines",out var timelines)) foreach (var timeline in timelines.EnumerateObject())
        {
            int actor=int.Parse(timeline.Name,CultureInfo.InvariantCulture);
            if ((uint)actor>=scene.Gears.Length || scene.Gears[actor] is not { } gear) throw new ArgumentException("A Gear timeline has no animation controller.");
            string prefix="gear_timelines/"+timeline.Name+"/";
            gear.Timeline=timeline.Value.GetProperty("key").GetString()!; gear.TimelineActive=timeline.Value.GetProperty("active").GetBoolean(); gear.TimelineSerial=timeline.Value.GetProperty("serial").GetInt64(); gear.HitType=timeline.Value.GetProperty("hit_type").GetInt64(); gear.Volume=timeline.Value.GetProperty("volume").GetDouble();
            Text(prefix+"key",_=>gear.Timeline,(_,value)=>gear.Timeline=value);
            Boolean(prefix+"active",_=>gear.TimelineActive,(_,value)=>gear.TimelineActive=value);
            Integer(prefix+"serial",_=>gear.TimelineSerial,(_,value)=>gear.TimelineSerial=value);
            Integer(prefix+"hit_type",_=>gear.HitType,(_,value)=>gear.HitType=value);
            Number(prefix+"volume",_=>gear.Volume,(_,value)=>gear.Volume=value);
        }
        if (source.TryGetProperty("gear_requests",out var invocations))
        {
            int count=0; foreach (var flow in invocations.EnumerateObject()) count+=flow.Value.EnumerateObject().Count();
            scene.Invocations=new GearInvocation[count]; int index=0;
            foreach (var flow in invocations.EnumerateObject()) foreach (var site in flow.Value.EnumerateObject())
            {
                var invocation=scene.Invocations[index++]=new() { Ticket=site.Value.GetInt64() };
                Integer("gear_requests/"+flow.Name+"/"+site.Name,_=>invocation.Ticket,(_,value)=>invocation.Ticket=value);
            }
        }
        if (source.TryGetProperty("gear_flush",out var flushes))
        {
            int count=0; foreach (var flow in flushes.EnumerateObject()) count+=flow.Value.EnumerateObject().Count();
            scene.Flushes=new GearFlushState[count]; int index=0;
            foreach (var flow in flushes.EnumerateObject()) foreach (var site in flow.Value.EnumerateObject())
            {
                var flush=scene.Flushes[index++]=new() { Requested=site.Value.GetInt64(),Consumed=source.GetProperty("gear_flush_consumed").GetProperty(flow.Name).GetProperty(site.Name).GetInt64() };
                string address=flow.Name+"/"+site.Name;
                Integer("gear_flush/"+address,_=>flush.Requested,(_,value)=>flush.Requested=value);
                Integer("gear_flush_consumed/"+address,_=>flush.Consumed,(_,value)=>flush.Consumed=value);
            }
        }
    }
}
