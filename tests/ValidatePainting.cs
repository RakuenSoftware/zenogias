using Godot;
using System;
using Wol.Engine;

namespace Xeno.Tests;

public partial class ValidatePainting : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--event=")) { int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..]; }
                else if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=folder+"/"+entry.Value.GetProperty("file").GetString();
                }
            }
            if (assets.ResolvedAssets.TryGetValue("field.14.events.3",out var original)) assets.ResolvedAssets["field.14.events"]=original;
            loop.ChangeField(14);
            for(int frame=0;frame<10;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);var field=loop.FieldView!.Field;field.SetPhysicsProcess(false);Input.ActionPress("ui_accept");var previous=-field.Camera.Basis.Z;Vector3 stable=Vector3.Zero;float maximum=0;
            for(int tick=0;tick<1000;tick++)
            {
                if(GetTree().Paused||loop.Paused){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}loop._PhysicsProcess(1d/loop.SceneTickHz);field._PhysicsProcess(1d/loop.SceneTickHz);if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);var forward=-field.Camera.Basis.Z;
                if(tick>10){float turn=Mathf.RadToDeg(previous.AngleTo(forward));maximum=Math.Max(maximum,turn);if(turn>=10)throw new InvalidOperationException("Painting camera snapped at tick "+tick);}
                if(tick==50&&field.Actors["1"].GetNode<Node3D>("Sprite").Visible)throw new InvalidOperationException("Fei appeared inside the painting close-up.");if(tick==300&&!field.Actors["1"].GetNode<Node3D>("Sprite").Visible)throw new InvalidOperationException("Pullback did not reveal Fei.");previous=forward;if(tick==900)stable=field.CameraEye;if(tick>900&&!field.CameraEye.IsEqualApprox(stable))throw new InvalidOperationException("Idle painting camera drifted.");
                if(field.Dialogues.Count>0&&tick%10==0)field.AdvanceDialogue();if(tick%5==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");var capture=field.CameraPoints[(int)Wol.Engine.World.CameraPart.Target].Start;
            if(!field.ControlEnabled || loop.Campaign!.Roster.Active.Count!=1 || capture.IsZeroApprox())throw new InvalidOperationException("Camera capture or wake-up state failed.");
            GD.Print($"XENO_CSHARP_PAINTING_PASS close_up=1 pullback=1 reveal=1 idle_stable=1 max_turn_degrees={maximum:F3}");loop.Paused=true;await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene);GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
