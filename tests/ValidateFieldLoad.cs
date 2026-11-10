using Godot;
using System;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Load check, not a route check: each installed field is entered from an earned campaign at its entry,
/// every actor script must initialize and the room must run idle for a few seconds (180 original game ticks, driven
/// one per frame) without a conversion or presentation failure. No input, variables or positions are changed.
/// Arguments: --assets-root=, --world= (earned save), --fields=F[:entry],F[:entry]..., --capture-prefix=</summary>
public partial class ValidateFieldLoad:Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string prefix="";string[] fields=[];
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world=")){using var saved=JsonDocument.Parse(System.IO.File.ReadAllText(argument[8..]));loop.Campaign=XenoWorld.ReadSave(saved.RootElement);}
                else if(argument.StartsWith("--fields="))fields=argument[9..].Split(',');
                else if(argument.StartsWith("--capture-prefix="))prefix=argument[17..];
                else throw new ArgumentException("Unknown argument: "+argument);
            }
            if(fields.Length==0 || loop.Campaign==null)throw new ArgumentException("Supply --world and --fields.");
            int loaded=0;var failed=new System.Collections.Generic.List<string>();
            foreach(string item in fields)
            {
                string[] parts=item.Split(':');int field=int.Parse(parts[0]),entry=parts.Length>1?int.Parse(parts[1]):0;
                loop.ChangeField(field,entry);int idle=0,ticks=0;bool initialized=false;
                for(int tick=0;tick<3000 && idle<180;tick++)
                {
                    if(loop.Failure!="")break;
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if(loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning)continue;
                    var view=loop.FieldView;if(view?.ScriptState==null)continue;
                    if(!initialized && view.ScriptState.InitializedCount==view.ScriptState.Entities.Length)initialized=true;
                    if(initialized){idle++;if(view.Field.Dialogues.Count>0 && tick%20==0)view.Field.AdvanceDialogue();}
                    // The loop's own physics callback is off; run exactly one original game tick per frame, as the
                    // other validators do. Without it no source frame passes and a startup that yields never resumes.
                    loop._PhysicsProcess(1d/loop.SceneTickHz);ticks++;
                }
                if(loop.Failure!="" || !initialized)
                {
                    string reason=loop.Failure;
                    if(reason=="")
                    {
                        var waiting=new System.Collections.Generic.List<int>();var entities=loop.FieldView?.ScriptState?.Entities;
                        if(entities!=null)for(int index=0;index<entities.Length;index++)if(!entities[index].Initialized)waiting.Add(index);
                        reason="its actor scripts did not initialize (actors "+string.Join(' ',waiting)+")";
                        var names=loop.FieldView?.ScriptProgramNames;var events=loop.FieldView?.ScriptEvents;
                        if(names!=null && events!=null)foreach(int actor in waiting)
                        {
                            int slot=-1;for(int index=0;index<names.Count;index++)if(names[index].EndsWith($".actor.{actor}.script.0"))slot=index;
                            if(slot>=0)GD.Print($"XENO_FIELD_LOAD_WAITING field={field} actor={actor} status={events.Status(slot)} instruction={events.Instruction(slot)} suspended={events.IsSuspended(slot)}");
                        }
                    }GD.Print($"XENO_FIELD_LOAD_FAILED field={field} entry={entry} ticks={ticks} reason={reason}");
                    failed.Add(field.ToString());loop.Failure="";loop.Paused=true;continue;
                }
                if(prefix!="")
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using var image=GetViewport().GetTexture().GetImage();image.SavePng($"{prefix}{field}.png");
                }
                GD.Print($"XENO_FIELD_LOADED field={field} entry={entry} actors={loop.FieldView!.ScriptState!.Entities.Length} ticks={ticks}");loaded++;
            }
            if(failed.Count>0){GD.Print($"XENO_FIELD_LOAD_SUMMARY loaded={loaded} failed={string.Join(',',failed)}");GetTree().Quit(1);return;}
            GD.Print($"XENO_FIELD_LOAD_PASS fields={loaded}");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
