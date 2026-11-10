using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Measure fe 25's held follow height on an installed field: where the camera layer stops the follow target,
/// how far the body's ground height moves while it stays stopped, and what the camera shows in both modes.</summary>
public partial class ValidateFollowHeight : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? worldPath=null,capture=null;int fieldId=1,entry=0;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--field="))fieldId=int.Parse(argument[8..]);
                else if(argument.StartsWith("--entry="))entry=int.Parse(argument[8..]);
                else if(argument.StartsWith("--capture="))capture=argument[10..];
            }
            if(worldPath!=null){using var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath));loop.Campaign=XenoWorld.ReadSave(source.RootElement);}
            loop.ChangeField(fieldId,entry);FieldScene? field=null;
            for(int tick=0;tick<1800;tick++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                field=loop.FieldView!.Field;field.SetPhysicsProcess(false);GetNode<SceneManager>("/root/SceneManager").RestorePresentationPoses();
                if(tick>240 && field.ControlEnabled && field.PlayerId!="" && !field.CameraScriptMode && field.Dialogues.Count==0 && field.CameraLimits!=null)break;
                loop._PhysicsProcess(1d/loop.SceneTickHz);if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if(field==null || !field.ControlEnabled || field.CameraScriptMode || field.CameraLimits==null)throw new InvalidOperationException("The field did not reach a controlled follow camera with limits.");
            if(!field.CameraFollowHeightHold)throw new InvalidOperationException("The field did not start in the retail holding mode.");
            GetNode<SceneManager>("/root/SceneManager").RestorePresentationPoses();
            string player=field.PlayerId;var body=field.Actors[player];var layer=field.WalkLayer!;int layerId=field.ActorWalkmeshes.GetValueOrDefault(player);var start=body.Position;int startTriangle=field.PlayerTriangle;
            var triangles=layer.Triangles;var centres=new Vector3[triangles.Length];
            for(int index=0;index<triangles.Length;index++){var face=triangles[index];centres[index]=(layer.Vertices[face.Vertices[0]]+layer.Vertices[face.Vertices[1]]+layer.Vertices[face.Vertices[2]])/3;}
            // The scene alone is stepped: scripts stay where they are while the body is placed.
            Vector3 Settle(int triangle,int ticks=24)
            {
                field.SetActorPosition(player,centres[triangle]);field.PlayerTriangle=triangle;
                for(int tick=0;tick<ticks;tick++)field.AdvancePresentation();
                return field.CameraTarget;
            }
            field.CameraFollowHeightHold=false;var stopped=new bool[triangles.Length];int free=-1,stoppedCount=0,walkable=0;
            for(int index=0;index<triangles.Length;index++)
            {
                if(!triangles[index].Walkable)continue;walkable++;
                var target=Settle(index);var position=body.Position;
                stopped[index]=Math.Abs(target.X-position.X)>.02f || Math.Abs(target.Z-position.Z)>.02f;
                if(stopped[index])stoppedCount++;else if(free<0)free=index;
            }
            if(free<0)throw new InvalidOperationException("The camera layer stops the follow target everywhere.");
            int pairs=0,worstFrom=-1,worstTo=-1;float worst=0,largestStep=0;int mismatches=0;
            for(int from=0;from<triangles.Length;from++)
            {
                if(!stopped[from] || !triangles[from].Walkable)continue;
                foreach(int to in triangles[from].Neighbours)
                {
                    if(to<0 || to>=triangles.Length || !stopped[to] || !triangles[to].Walkable)continue;
                    pairs++;float step=centres[to].Y-centres[from].Y;largestStep=Math.Max(largestStep,Math.Abs(step));
                    field.CameraFollowHeightHold=true;Settle(free,4);Settle(from,4);var held=Settle(to);
                    field.CameraFollowHeightHold=false;Settle(free,4);Settle(from,4);var tracked=Settle(to);
                    // Held: the ground height at the first stopped triangle. Tracked: half a unit above the body.
                    if(Math.Abs(held.Y-centres[from].Y)>.02f || Math.Abs(tracked.Y-(centres[to].Y+.5f))>.02f || Math.Abs(held.X-tracked.X)>.02f || Math.Abs(held.Z-tracked.Z)>.02f)
                    {
                        if(mismatches++<5)GD.Print($"FOLLOW_HEIGHT_MISMATCH from={from} to={to} held={held} tracked={tracked} ground_from={centres[from].Y} ground_to={centres[to].Y}");
                    }
                    float difference=Math.Abs(held.Y-tracked.Y);
                    if(difference>worst){worst=difference;worstFrom=from;worstTo=to;}
                }
            }
            GD.Print($"FOLLOW_HEIGHT_FIELD field={fieldId} entry={entry} triangles={triangles.Length} walkable={walkable} stopped={stoppedCount} stopped_neighbour_pairs={pairs} largest_ground_step={largestStep:F3} largest_target_difference={worst:F3} worst_from={worstFrom} worst_to={worstTo} mismatches={mismatches}");
            if(capture!=null && worstFrom>=0 && DisplayServer.GetName()!="headless")
            {
                foreach(bool hold in new[]{false,true})
                {
                    field.CameraFollowHeightHold=hold;Settle(free,4);Settle(worstFrom,4);var target=Settle(worstTo,60);
                    for(int frame=0;frame<4;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();
                    string path=capture.GetBaseName()+(hold?"-hold.png":"-track.png");image.SavePng(path);
                    GD.Print($"FOLLOW_HEIGHT_CAPTURE mode={(hold?"hold":"track")} body={body.Position} target={target} eye={field.CameraEye} file={path}");
                }
            }
            field.CameraFollowHeightHold=true;field.SetActorPosition(player,start);field.PlayerTriangle=startTriangle;field.ActorWalkmeshes[player]=layerId;
            if(mismatches!=0)throw new InvalidOperationException("The follow target did not match the held or tracked height on "+mismatches+" stopped steps.");
            GD.Print($"XENO_FOLLOW_HEIGHT_FIELD_PASS field={fieldId} stopped_triangles={stoppedCount} stopped_steps={pairs} largest_target_difference={worst:F3}");
            loop.Paused=true;await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene);GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
