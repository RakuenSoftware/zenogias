using Godot;
using System;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Exercise the original transport scenes, conversations and chronological handoffs.</summary>
public partial class ValidateTransport:Node
{
    private enum Stage { Flyover,Dream,Cain,Observer,Attack,Surface,Desert,SecondAttack,Cell,Deck,Hold }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? worldPath=null,capture=null,output=null;Stage stage=Stage.Flyover;bool skipMovies=false,trace=false;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument=="--dream")stage=Stage.Dream;
                else if(argument=="--cain")stage=Stage.Cain;
                else if(argument=="--observer")stage=Stage.Observer;
                else if(argument=="--attack")stage=Stage.Attack;
                else if(argument=="--surface")stage=Stage.Surface;
                else if(argument=="--desert")stage=Stage.Desert;
                else if(argument=="--second-attack")stage=Stage.SecondAttack;
                else if(argument=="--cell")stage=Stage.Cell;
                else if(argument=="--deck")stage=Stage.Deck;
                else if(argument=="--hold")stage=Stage.Hold;
                else if(argument=="--skip-movies")skipMovies=true;
                else if(argument=="--trace")trace=true;
                else if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--world-out="))output=argument[12..];
                else if(argument.StartsWith("--capture="))capture=argument[10..];
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            }
            if(worldPath==null)throw new ArgumentException("Supply the earned Grahf/Wyrm exit campaign.");
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var world=loop.Campaign;var fei=world.Roster.Get(0);var citan=world.Roster.Get(2);
            if(world.Variables.Read(0,false)!=(stage is Stage.Attack or Stage.Surface or Stage.Desert or Stage.SecondAttack or Stage.Cell or Stage.Deck or Stage.Hold?43:42) || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=(stage is Stage.SecondAttack or Stage.Cell?world.Roster.Get(3):fei) || world.Roster.Active[1]!=citan)throw new InvalidOperationException("The transport requires the original Wyrm victory handoff.");
            int initial=stage switch {Stage.Dream or Stage.Observer=>56,Stage.Cain=>515,Stage.Attack or Stage.SecondAttack=>287,Stage.Surface=>280,Stage.Desert=>278,Stage.Cell=>60,Stage.Deck=>58,Stage.Hold=>57,_=>63};
            int destination=stage switch {Stage.Dream=>515,Stage.Cain=>56,Stage.Observer=>287,Stage.Attack=>280,Stage.Surface=>278,Stage.Desert=>287,Stage.SecondAttack=>60,Stage.Cell=>58,Stage.Deck=>57,Stage.Hold=>59,_=>56};
            var path=new System.Collections.Generic.Queue<Vector3>();
            loop.ChangeField(initial,stage==Stage.Hold?1:0);bool observer=false,preparedOverlay=false,completed=false,captured=false;int ticks=0,combatInputs=0,victories=0,navigationLayer=-1,stationary=0;Vector3 lastPosition=Vector3.Inf;bool fighting=false;ulong speakers=0;
            for(int tick=0;tick<18000;tick++)
            {
                if(skipMovies && loop.FieldMovie is {Active:not null} movie)loop.FieldMovieFinished(movie.Receipt);
                if(loop.FieldId==destination)
                {
                    if(stage==Stage.Flyover && (observer || !preparedOverlay) || stage==Stage.Observer && !observer || ticks<120 || !ReferenceEquals(loop.Campaign,world) || !ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(2),citan))throw new InvalidOperationException("The transport flyover skipped its drawing, showed the later observer view or replaced the campaign roster.");
                    if(stage==Stage.Desert && (world.Roster.Active[0]!=world.Roster.Get(3) || !world.Roster.Get(3).Mounted || world.Roster.Active[1]!=citan))throw new InvalidOperationException("The native pirate scene did not hand control to mounted Bart beside on-foot Citan.");
                    if(stage==Stage.Cain && (speakers&((1UL<<17)|(1UL<<19)))!=((1UL<<17)|(1UL<<19)))throw new InvalidOperationException("The first Cain/Citan conversation was skipped.");
                    if(stage==Stage.Attack && (world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=citan))throw new InvalidOperationException("The first attack pass changed the captive party before its source handoff.");
                    completed=true;break;
                }
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;}
                GetNode<SceneManager>("/root/SceneManager").RestorePresentationPoses();
                var view=loop.FieldView!;var field=view.Field;field.SetPhysicsProcess(false);field.AdvanceDialogue();
                foreach(string speaker in field.Dialogues.Keys)if(int.TryParse(speaker,out int actor) && (uint)actor<64)speakers|=1UL<<actor;
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","field_jump"})Input.ActionRelease(action);
                if(stage is Stage.Deck or Stage.Hold && loop.NativeBattle is { } battle)
                {
                    if(battle.Field!=initial || battle.Formation<0 || battle.Formation>(stage==Stage.Hold?3:2))throw new InvalidOperationException("The transport entered another battle family.");fighting=true;
                    if(view.Encounter is { } encounter)
                    {
                        if(encounter.State.Phase==Xeno.Combat.BattlePhase.Defeat)throw new InvalidOperationException("The transport party was defeated.");
                        int buttons=0;
                        if((tick&1)==0 && encounter.PlayerCanAct)
                        {
                            var state=encounter.State;var selection=state.Selection;var actor=state[state.Cycle.Slot];
                            if(selection.Stage==Xeno.Combat.BattleSelectionStage.Targeting)buttons=0x20;
                            else if(selection.Stage==Xeno.Combat.BattleSelectionStage.List)
                            {
                                int target=Array.IndexOf(state.Items.Order,1),selected=selection.Scroll*2+selection.Cursor;
                                buttons=target<0?0x40:selected==target?0x20:selected<target?0x2000:0x8000;
                            }
                            else if(!actor.Mounted && state.Controls.ItemsEnabled && actor.Hp<=actor.MaxHp/3 && world.Inventory.Quantity(1)>0 && state.Controls.Menu!=5)buttons=state.Controls.Menu==2?0x20:0x4000;
                            else buttons=state.Controls.Menu==5 && !actor.Mounted?(state.RemainingAp>=3?0x20:state.RemainingAp>=2?0x10:0x80):0x20;
                            combatInputs++;
                        }
                        else if(tick%10==0 && encounter.State.Phase==Xeno.Combat.BattlePhase.Victory)buttons=0x20;
                        view.SetSourceInput(buttons);
                        if(ticks%600==0)GD.Print($"TRANSPORT_DECK_BATTLE formation={battle.Formation} phase={encounter.State.Phase} fei_hp={fei.Hp} citan_hp={citan.Hp} inputs={combatInputs}");
                    }
                    loop._PhysicsProcess(1d/loop.SceneTickHz);ticks++;if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;
                }
                if(fighting){fighting=false;victories++;path.Clear();stationary=0;lastPosition=Vector3.Inf;GD.Print($"TRANSPORT_DECK_VICTORY count={victories}");}
                if((stage==Stage.Cell && loop.FieldId==60 || stage==Stage.Deck && loop.FieldId==58 || stage==Stage.Hold && loop.FieldId==57) && ticks>900 && field.ControlEnabled && field.Dialogues.Count==0)
                {
                    var player=field.Actors[field.PlayerId];var surface=field.WalkLayer!;
                    int layer=field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId);if(layer!=navigationLayer){navigationLayer=layer;path.Clear();}
                    bool ramp=stage==Stage.Deck && layer!=1;
                    if(path.Count==0)
                    {
                        var target=stage==Stage.Cell?new Vector3(-20.88f,-5.015625f,-1.05f):stage==Stage.Hold?new Vector3(-7.85f,1.875f,-12.6f):ramp?new Vector3(12.38f,2.391f,-5.854f):new Vector3(12.5f,6.7f,10.55f);var end=field.SurfacePosition(target,-1,surface,new(Class:field.MovementClasses.Player,AllowUphill:true));int from=field.PlayerTriangle;
                        if(!end.Ok || from<0)throw new InvalidOperationException($"No transport hatch surface: player={player.Position} target={target}.");
                        var previous=new int[surface.Triangles.Length];Array.Fill(previous,-1);previous[from]=from;var search=new System.Collections.Generic.Queue<int>();search.Enqueue(from);
                        while(search.Count>0 && previous[end.Triangle]<0)
                        {
                            int current=search.Dequeue();foreach(int next in surface.Triangles[current].Neighbours)
                            {
                                if(next<0 || previous[next]>=0 || !surface.Triangles[next].Walkable || (surface.Triangles[next].BlockedClasses&field.MovementClasses.Player)!=0)continue;
                                var triangle=surface.Triangles[next];var center=(surface.Vertices[triangle.Vertices[0]]+surface.Vertices[triangle.Vertices[1]]+surface.Vertices[triangle.Vertices[2]])/3;bool occupied=false;
                                foreach(var obstacle in field.ActorBounds)
                                {
                                    if(obstacle.Key==field.PlayerId || !(field.ActorPhysics.GetValueOrDefault(obstacle.Key)?.Collision??false))continue;
                                    var delta=field.Actors[obstacle.Key].Position-center;var volume=obstacle.Value;if(delta.Y>1.5f || delta.Y<-volume.Height)continue;
                                    occupied=volume.Shape==Wol.Engine.World.ActorBoundsShape.Box?Math.Abs(delta.X)<volume.Width+.2f && Math.Abs(delta.Z)<volume.Depth+.2f:new Vector2(delta.X,delta.Z).Length()<(volume.Radius??.25f)+.3f;
                                    if(occupied)break;
                                }
                                if(occupied && next!=end.Triangle)continue;
                                previous[next]=current;search.Enqueue(next);
                            }
                        }
                        if(previous[end.Triangle]<0)throw new InvalidOperationException("The cell and original transport hatch are not connected.");
                        var route=new System.Collections.Generic.List<int>();for(int at=end.Triangle;at!=from;at=previous[at])route.Add(at);route.Reverse();
                        int previousTriangle=from;
                        foreach(int at in route)
                        {
                            var triangle=surface.Triangles[previousTriangle];int edge=Array.IndexOf(triangle.Neighbours,at);if(edge<0)throw new InvalidOperationException("A hatch route lost its shared walk edge.");
                            path.Enqueue((surface.Vertices[triangle.Vertices[edge]]+surface.Vertices[triangle.Vertices[(edge+1)%3]])/2);previousTriangle=at;
                        }
                        path.Enqueue(end.Position);GD.Print($"TRANSPORT_HATCH_WALK player={field.PlayerId} from={player.Position} triangles={route.Count}");
                    }
                    while(path.Count>1 && new Vector2(path.Peek().X-player.Position.X,path.Peek().Z-player.Position.Z).Length()<.12f)path.Dequeue();
                    var aim=path.Peek()-player.Position;aim.Y=0;aim=aim.Normalized();Vector2 selected=default;float best=float.NegativeInfinity;
                    for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                    {
                        if(x==0 && y==0)continue;var travel=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;travel.Y=0;travel=travel.Normalized();
                        var candidate=field.SurfacePosition(player.Position+travel*(field.MovementSpeed/(float)field.PresentationHz),field.PlayerTriangle,surface,new(Class:field.MovementClasses.Player,AllowUphill:stage==Stage.Cell || field.PlayerJump.Active || surface.Triangles[field.PlayerTriangle].JumpUpHill));if(!candidate.Ok)continue;
                        float score=travel.Dot(aim);if(score>best){best=score;selected=new(x,y);}
                    }
                    if(selected.X!=0)Input.ActionPress(selected.X>0?"ui_right":"ui_left");if(selected.Y!=0)Input.ActionPress(selected.Y>0?"ui_down":"ui_up");
                    if((tick&31)==0 && !field.PlayerJump.Active && (ramp || path.Peek().Y>player.Position.Y+.03f) && new Vector2(path.Peek().X-player.Position.X,path.Peek().Z-player.Position.Z).Length()<1.5f)
                    {
                        Input.ActionPress("field_jump");

                    }
                    field._PhysicsProcess(0);
                    stationary=player.Position.DistanceTo(lastPosition)<.005f?stationary+1:0;lastPosition=player.Position;
                    if((tick&31)==0)field.RequestInteraction();
                    if(stationary==60)
                    {
                        GD.Print($"TRANSPORT_WALK_WAIT player={player.Position} target={path.Peek()} layer={layer} triangle={field.PlayerTriangle} jumping={field.PlayerJump.Active}");
                        foreach(var obstacle in field.ActorBounds)if(obstacle.Key!=field.PlayerId && (field.ActorPhysics.GetValueOrDefault(obstacle.Key)?.Collision??false) && field.Actors[obstacle.Key].Position.DistanceTo(player.Position)<3)GD.Print($"TRANSPORT_OBSTACLE actor={obstacle.Key} at={field.Actors[obstacle.Key].Position} radius={obstacle.Value.Radius} width={obstacle.Value.Width} height={obstacle.Value.Height}");
                    }
                    if(stationary>240)throw new InvalidOperationException("The transport walk stopped before its original hatch.");
                    if(ticks%600==0)GD.Print($"TRANSPORT_HATCH_POSITION {player.Position} next={path.Peek()} layer={layer} jump={field.PlayerJump.Active}");
                }
                if(stage==Stage.Dream && loop.FieldId==56 && ticks>900 && field.ControlEnabled && field.Dialogues.Count==0 && view.ScriptState!.Variables.Read(1048,false)==1)
                {
                    var player=field.Actors[field.PlayerId];var aim=field.Actors["4"].Position+field.ActorInteractionOffsets.GetValueOrDefault("4")-player.Position;aim.Y=0;
                    var direction=aim.Normalized();Vector2 selected=default;float best=float.NegativeInfinity;
                    for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                    {
                        if(x==0 && y==0)continue;var travel=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;travel.Y=0;float score=travel.Normalized().Dot(direction);if(score>best){best=score;selected=new(x,y);}
                    }
                    if(selected.X!=0)Input.ActionPress(selected.X>0?"ui_right":"ui_left");if(selected.Y!=0)Input.ActionPress(selected.Y>0?"ui_down":"ui_up");
                    if(aim.Length()<1.6f){field._PhysicsProcess(0);if((tick&15)==0)field.RequestInteraction();}
                }
                preparedOverlay|=field.ScreenQuads.TryGetValue("observer",out var overlay) && overlay.Drawings.Count==109;observer|=overlay?.Active??false;
                if(capture!=null && !captured && (stage==Stage.Cain?ticks>30 && field.Dialogues.Count>0:ticks>(stage==Stage.Observer?120:360)) && (stage!=Stage.Observer || observer && loop.FieldId==63) && (stage is not (Stage.Cell or Stage.Deck or Stage.Hold) || ticks>1050 && field.ControlEnabled))
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(capture);captured=true;
                }
                if(ticks%600==0)GD.Print($"TRANSPORT_STEP field={loop.FieldId} tick={ticks} progress={world.Variables.Read(0,false)} stage={world.Variables.Read(320,false)} overlay={observer} control={field.ControlEnabled} dialogues={field.Dialogues.Count}");
                if(trace && ticks%1200==0 && view.ScriptEvents!=null)for(int slot=0;slot<view.ScriptEvents.ProgramCount;slot++)
                {var status=view.ScriptEvents.Status(slot);if(status is Wol.Engine.Flow.FlowStatus.Running or Wol.Engine.Flow.FlowStatus.Delayed or Wol.Engine.Flow.FlowStatus.AwaitingPresentation or Wol.Engine.Flow.FlowStatus.AwaitingSignal)GD.Print($"TRANSPORT_FLOW {view.ScriptProgramNames[slot]} {status} instruction={view.ScriptEvents.Instruction(slot)}");}
                loop._PhysicsProcess(1d/loop.SceneTickHz);ticks++;
                if(loop.FieldId==destination)continue;
                if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if(!completed)throw new InvalidOperationException("The original transport scene did not reach its next chronological field.");
            if(output!=null){using var stream=System.IO.File.Create(output);using var writer=new Utf8JsonWriter(stream);world.WriteSave(writer);}
            GD.Print($"XENO_TRANSPORT_{stage.ToString().ToUpperInvariant()}_PASS original_field={initial} original_next_field={destination} observer_visible={(observer?1:0)} speakers={speakers:x} source_progress={world.Variables.Read(0,false)} canonical_roster=1 battles={victories} combat_inputs={combatInputs}");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
