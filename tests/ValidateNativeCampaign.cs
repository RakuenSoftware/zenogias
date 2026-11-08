using Godot;
using System;
using System.Threading.Tasks;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Runs the real campaign host through the retail prologue and native scene handoffs.</summary>
public partial class ValidateNativeCampaign : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");
        try
        {
            loop.Paused=true; loop.SetPhysicsProcess(false);
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            if (assets.Failure!="") throw new InvalidOperationException(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--assets=",StringComparison.Ordinal))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var additions=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var asset in additions.RootElement.EnumerateObject()) assets.ResolvedAssets[asset.Name]=folder+"/"+asset.Value.GetProperty("file").GetString();
                    continue;
                }
                if (!argument.StartsWith("--event=",StringComparison.Ordinal)) continue;
                int split=argument.IndexOf('=',8);
                if (split<0) throw new ArgumentException("Use --event=asset=local-path.");
                assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..];
            }
            loop.ChangeField(4);
            XenoWorld? campaign=null; CharacterState? fei=null;
            bool battle=false,movie=false; int previous=-1,stable=0,routeField=-1;
            var routed=new System.Collections.Generic.HashSet<int>(); var points=new System.Collections.Generic.List<Vector3>();
            for (int tick=0;tick<30000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Campaign is { } world)
                {
                    campaign??=world; fei??=world.Roster.Get(0);
                    if (!ReferenceEquals(world,campaign) || !ReferenceEquals(world.Roster.Get(0),fei)) throw new InvalidOperationException("A scene handoff replaced campaign or Fei's canonical record.");
                }
                if (loop.FieldId!=previous) { previous=loop.FieldId; GD.Print("XENO_NATIVE_CAMPAIGN_FIELD field=",previous," progress=",loop.Campaign?.Variables.Read(0,false)??0); }
                if (loop.FieldMovie is { Active:not null } request)
                {
                    movie=true; loop.FieldMovieFinished(request.Receipt);
                }
                if (loop.NativeBattle.HasValue) battle=true;
                if (loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning)
                {
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); continue;
                }
                var view=loop.FieldView??throw new InvalidOperationException("The unpaused host has no native field.");
                if (tick%20==0 && view.Field.Dialogues.Count>0) view.Field.AdvanceDialogue();
                var field=view.Field;
                if (loop.FieldId is 14 or 13 && field.ControlEnabled && field.PlayerId=="1" && field.Dialogues.Count==0 && view.ScriptState?.InitializedCount==view.ScriptState?.Entities.Length && !routed.Contains(loop.FieldId))
                {
                    routeField=loop.FieldId;
                    Vector3 target=routeField==14?new(5.24f,0,-.4f):field.Actors["17"].Position;
                    if (routeField==13)
                    {
                        float nearest=float.PositiveInfinity; var original=target;
                        foreach (var triangle in field.WalkTriangles)
                        {
                            if (!triangle.Walkable || triangle.JumpUpHill || (triangle.BlockedClasses&field.MovementClasses.Player)!=0) continue;
                            var vertices=triangle.Vertices; var center=(field.WalkVertices[vertices[0]]+field.WalkVertices[vertices[1]]+field.WalkVertices[vertices[2]])/3;
                            float distance=new Vector2(center.X-original.X,center.Z-original.Z).LengthSquared(); if (distance<nearest) { nearest=distance; target=center; }
                        }
                    }
                    var start=field.SurfacePosition(field.Actors["1"].Position); var finish=field.SurfacePosition(target);
                    if (!start.Ok || !finish.Ok) throw new InvalidOperationException("The authored room exit has no walkable approach.");
                    var parents=new int[field.WalkTriangles.Length]; Array.Fill(parents,-2); parents[start.Triangle]=-1;
                    var queue=new System.Collections.Generic.Queue<int>(); queue.Enqueue(start.Triangle);
                    while (queue.Count>0 && parents[finish.Triangle]==-2)
                    {
                        int at=queue.Dequeue(); foreach (int next in field.WalkTriangles[at].Neighbours)
                        {
                            if (next<0 || parents[next]!=-2) continue; var triangle=field.WalkTriangles[next];
                            if (!triangle.Walkable || triangle.JumpUpHill || (triangle.BlockedClasses&field.MovementClasses.Player)!=0) continue;
                            parents[next]=at; queue.Enqueue(next);
                        }
                    }
                    if (parents[finish.Triangle]==-2) throw new InvalidOperationException("The room exit is disconnected.");
                    var route=new System.Collections.Generic.List<int>(); for (int at=finish.Triangle;at!=start.Triangle;at=parents[at]) route.Insert(0,at);
                    points.Clear(); int from=start.Triangle;
                    foreach (int next in route)
                    {
                        int first=-1,second=-1;
                        foreach (int vertex in field.WalkTriangles[next].Vertices) if (Array.IndexOf(field.WalkTriangles[from].Vertices,vertex)>=0) { if (first<0) first=vertex; else second=vertex; }
                        if (second<0) throw new InvalidOperationException("The exit route has non-adjacent walk triangles.");
                        points.Add((field.WalkVertices[first]+field.WalkVertices[second])/2); from=next;
                    }
                    points.Add(finish.Position); routed.Add(routeField);
                }
                if (field.ControlEnabled && field.Dialogues.Count==0 && routeField==loop.FieldId && points.Count>0)
                {
                    var direction=points[0]-field.Actors["1"].Position; direction.Y=0;
                    if (direction.Length()<.05f) points.RemoveAt(0);
                    else field.MoveActor(direction.Normalized(),Math.Min(1.0/loop.SceneTickHz,direction.Length()/field.MovementSpeed));
                }
                if (loop.FieldId==13 && routed.Contains(13) && points.Count==0 && tick%30==0) field.RequestInteraction();
                loop._PhysicsProcess(1.0/loop.SceneTickHz);
                if (loop.FieldId==1 && loop.NativeBattle==null && view.ScriptState?.InitializedCount==view.ScriptState?.Entities.Length)
                {
                    if (++stable==240)
                    {
                        if (!battle || movie || !routed.Contains(14) || !routed.Contains(13) || campaign==null || view.ScriptEvents?.World!=campaign) throw new InvalidOperationException("The native host skipped a retail prologue owner.");
                        GD.Print("XENO_NATIVE_CAMPAIGN_OPENING_PASS source_ticks=",tick," attract_movie_replay=0 opening_battle=1 painting_room=1 stairs=1 house_exit=1 same_campaign=1 same_fei=1 lahan_ready=1 source_position_tables=0");
                        loop.Paused=true; loop.FieldView.RetireTypedEvents(); GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest); return;
                    }
                }
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException("The native campaign did not reach playable Lahan; field="+loop.FieldId+" progress="+loop.Campaign?.Variables.Read(0,false));
        }
        catch (Exception error) { loop.Paused=true; GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
