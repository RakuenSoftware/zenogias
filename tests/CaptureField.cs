using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Load an earned save into an installed field and capture it as a player would see it: the scripts run,
/// open dialogue is confirmed, nothing is injected. Captures land at the requested scene ticks; the actor shadow
/// count (shown shadows of visible actors) is printed with each.</summary>
public partial class CaptureField : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? worldPath=null,capture=null;int fieldId=1,entry=0;var ticks=new List<int>{120};bool confirm=true;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--field="))fieldId=int.Parse(argument[8..]);
                else if(argument.StartsWith("--entry="))entry=int.Parse(argument[8..]);
                else if(argument.StartsWith("--capture="))capture=argument[10..];
                else if(argument.StartsWith("--ticks=")){ticks.Clear();foreach(var item in argument[8..].Split(','))ticks.Add(int.Parse(item));}
                else if(argument=="--no-confirm")confirm=false;
            }
            if(worldPath!=null){using var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath));loop.Campaign=XenoWorld.ReadSave(source.RootElement);}
            loop.ChangeField(fieldId,entry);int tick=0,next=0;
            for(int step=0;step<40000 && next<ticks.Count;step++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.FieldMovie is { Active:not null } movie) loop.FieldMovieFinished(movie.Receipt);
                if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                var field=loop.FieldView!.Field;field.SetPhysicsProcess(false);
                if(confirm && tick%10==0 && field.Dialogues.Count>0)field.AdvanceDialogue();
                loop._PhysicsProcess(1d/loop.SceneTickHz);tick++;
                if(tick==ticks[next])
                {
                    GetNode<SceneManager>("/root/SceneManager").RestorePresentationPoses();
                    for(int frame=0;frame<3;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    int shadows=0;var actors=new List<string>();
                    foreach(var pair in field.Actors){var shadow=pair.Value.GetNodeOrNull<MeshInstance3D>("Shadow");if(shadow!=null && shadow.Visible && pair.Value.Visible){shadows++;actors.Add(pair.Key);}}
                    string path=capture==null?"":$"{capture}-{ticks[next]}.png";
                    if(capture!=null && DisplayServer.GetName()!="headless")
                    {
                        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(path);
                    }
                    GD.Print($"XENO_CAPTURE_FIELD field={loop.FieldId} tick={tick} shadows={shadows} actors={string.Join(',',actors)} file={path}");
                    next++;
                }
                else if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if(next<ticks.Count)throw new InvalidOperationException("The field did not reach the requested capture ticks.");
            GD.Print($"XENO_CAPTURE_FIELD_PASS field={loop.FieldId} captures={ticks.Count}");
            loop.Paused=true;await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene);GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
