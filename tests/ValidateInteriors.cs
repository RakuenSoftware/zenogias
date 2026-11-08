using Godot;
using System;
using System.Threading.Tasks;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Invokes original door and NPC events, separately from physical path coverage.</summary>
public partial class ValidateInteriors : Node
{
    private TitleLoop _loop=null!;
    private async Task Pump(int ticks)
    {
        for(int tick=0;tick<ticks;tick++)
        {
            if(GetTree().Paused){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
            if(_loop.Failure!="")throw new InvalidOperationException(_loop.Failure);
            if(IsInstanceValid(_loop.FieldView)){_loop.FieldView!.Field.SetPhysicsProcess(false);_loop.FieldView.Field._PhysicsProcess(0);}
            _loop._PhysicsProcess(1d/60);if(tick%15==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        }
    }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            _loop=GetNode<TitleLoop>("/root/TitleLoop");_loop.Paused=true;_loop.SetPhysicsProcess(false);var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--event=")) { int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..]; }
                else if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=System.IO.Path.Combine(folder,entry.Value.GetProperty("file").GetString()!);
                }
            }
            // These routes exercise the peaceful village at story progress 7.
            if(assets.ResolvedAssets.TryGetValue("field.1.events.7",out var village))assets.ResolvedAssets["field.1.events"]=village;
            foreach(var route in new[]{(Door:57,Room:10,Exit:12,Entrance:5),(Door:51,Room:11,Exit:13,Entrance:6)})
            {
                _loop.ChangeField(1,7);await Pump(180);
                if(route.Room==11)
                {
                    _loop.FieldView!.RequestScriptInteraction("37",false);for(int tick=0;tick<240;tick++){if(IsInstanceValid(_loop.FieldView)&&tick%15==0)_loop.FieldView!.Field.AdvanceDialogue();await Pump(1);}
                    if(!_loop.FieldView!.ScriptState!.Entities[51].Enabled)throw new InvalidOperationException("Original door prerequisite was skipped.");
                }
                _loop.FieldView!.RequestScriptInteraction(route.Door.ToString(),false);
                for(int tick=0;tick<1800 && _loop.FieldId==1;tick++) await Pump(1);
                await Pump(180);
                if(_loop.FieldId!=route.Room)throw new InvalidOperationException($"Original door did not enter room {route.Room}: request={_loop.FieldView!.ScriptState!.Requests[route.Door*32+2].Requested}/{_loop.FieldView.ScriptState.Requests[route.Door*32+2].Completed} transition={_loop.FieldView.ScriptState.Transition.Phase} control={_loop.FieldView.Field.ControlEnabled} position={_loop.FieldView.Field.Actors[_loop.FieldView.Field.PlayerId].Position}");var field=_loop.FieldView!.Field;if(!field.ControlEnabled||field.PlayerTriangle<0)throw new InvalidOperationException("Room did not restore control.");
                _loop.FieldView!.RequestScriptInteraction("9",false);bool dialogue=false;
                for(int tick=0;tick<300;tick++){if(field.Dialogues.Count>0){dialogue=true;if(tick%15==0)field.AdvanceDialogue();}await Pump(1);}
                var request=_loop.FieldView!.ScriptState!.Requests[9*32+2];if(!dialogue||request.Requested!=request.Completed)throw new InvalidOperationException("Original conversation failed.");
                _loop.FieldView!.RequestScriptInteraction(route.Room==10?"10":"11",false);await Pump(180);_loop.FieldView!.RequestScriptInteraction(route.Exit.ToString(),false);await Pump(240);
                if(_loop.FieldId!=1||_loop.FieldEntry!=route.Entrance||_loop.Campaign!.Variables.Read(0,false)!=7||!_loop.FieldView!.Field.ControlEnabled)throw new InvalidOperationException($"Room {route.Room} exit lost the original village entrance: field={_loop.FieldId}, entry={_loop.FieldEntry}, progress={_loop.Campaign!.Variables.Read(0,false)}, control={_loop.FieldView?.Field.ControlEnabled}.");
                GD.Print($"LAHAN_INTERIOR_PASS field={route.Room} entrance={route.Entrance}");
            }
            _loop.Paused=true;await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene);GD.Print("XENO_CSHARP_INTERIORS_PASS doors=2 conversations=2 secondary_interactions=2 returns=2");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
