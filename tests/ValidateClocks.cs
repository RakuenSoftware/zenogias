using Godot;
using System;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Runs the application clock at varied callback rates against original title and Gear programs.</summary>
public partial class ValidateClocks : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--event=")) {int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..];}
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=System.IO.Path.Combine(folder,entry.Value.GetProperty("file").GetString()!);
                }
            }
            loop.Start();bool ready=false;
            for(int tick=0;tick<6000;tick++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(!loop.Paused && !GetNode<SceneManager>("/root/SceneManager").IsTransitioning)
                {
                    if(loop.Title?.Movie!=null)loop.TitleMovieFinished(loop.Title.MovieReceipt);
                    else if(loop.MenuVisible){ready=true;break;}
                    else {Input.ActionPress("ui_accept");loop._PhysicsProcess(1d/30);}
                }
                if(tick%8==0 || loop.Paused)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            if(!ready)throw new InvalidOperationException($"Original title did not reach its native menu: clock={loop.Title?.Events.Tick} movie={loop.Title?.Movie?.Asset} paused={loop.Paused}.");
            foreach(int callback in new[]{30,60,120,240})
            {
                long start=loop.Title!.Events.Tick;loop.SceneTickAccumulator=0;
                for(int frame=0;frame<callback;frame++){loop.MenuActivity();loop._PhysicsProcess(1d/callback);}
                if(loop.Title.Events.Tick-start!=30 || Math.Abs(loop.SceneTickAccumulator)>.00001)throw new InvalidOperationException($"Title clock changed at {callback} callbacks.");
            }
            loop.ChangeField(2);ready=false;
            for(int tick=0;tick<6000;tick++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.NativeBattle!=null && !loop.Paused && !GetNode<SceneManager>("/root/SceneManager").IsTransitioning && loop.FieldView?.ScriptEvents!=null){ready=true;break;}
                loop.FieldView?.Field.AdvanceDialogue();loop._PhysicsProcess(1d/30);
                if(tick%8==0 || loop.Paused)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if(!ready || loop.SceneTickHz!=60)throw new InvalidOperationException("Original Gear scene did not establish its 60 Hz event clock.");
            var view=loop.FieldView!;view.Field.SetPhysicsProcess(false);var events=view.ScriptEvents!;
            foreach(int callback in new[]{30,60,120,240})
            {
                long start=events.Tick;loop.SceneTickAccumulator=0;
                for(int frame=0;frame<callback;frame++)loop._PhysicsProcess(1d/callback);
                if(loop.Failure!="" || events.Tick-start!=60 || Math.Abs(loop.SceneTickAccumulator)>.00001)throw new InvalidOperationException($"Gear clock changed at {callback} callbacks: {events.Tick-start}. {loop.Failure}");
            }
            long parked=events.Tick;GetTree().Paused=true;loop._PhysicsProcess(1);
            if(events.Tick!=parked)throw new InvalidOperationException("Paused tree advanced the original event clock.");
            GetTree().Paused=false;loop.Paused=true;view.RetireTypedEvents();
            GD.Print("XENO_CSHARP_CLOCKS_PASS original_programs=1 source_hz=30,60 callback_hz=30,60,120,240 seconds=1 pause=1 receipts_native=1");GetTree().Quit();
        }
        catch(Exception error){Input.ActionRelease("ui_accept");GetTree().Paused=false;GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
