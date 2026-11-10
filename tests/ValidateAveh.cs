using Godot;
using System;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Continue the earned forest campaign into Dazil and the original Aveh route.</summary>
public partial class ValidateAveh : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? worldPath=null,capture=null;bool story=false,resumeTown=false,desert=false,stockUp=false;int supplies=8;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument=="--stock-up")stockUp=true;
                else if(argument.StartsWith("--supplies=")){stockUp=true;supplies=int.Parse(argument[11..]);if(supplies<1 || supplies>99)throw new ArgumentException("Invalid supply count.");}
                else if(argument=="--desert"){desert=true;story=true;}
                else if(argument=="--story")story=true;
                else if(argument=="--resume-town")resumeTown=true;
                else if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--capture="))capture=argument[10..];
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            }
            if(worldPath==null)throw new ArgumentException("Supply the earned Blackmoon exit campaign.");
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var world=loop.Campaign;var fei=world.Roster.Get(0);var citan=world.Roster.Get(2);
            if(world.Variables.Read(0,false)!=(resumeTown?38:37) || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=citan || fei.Mounted)throw new InvalidOperationException("The next route requires the earned forest exit and its actual Fei/Citan party.");
            loop.ChangeField(resumeTown?35:1024,resumeTown?16:5);var goals=new System.Collections.Generic.Queue<Vector3>(new[]{new Vector3(430,0,-194),new Vector3(422,0,-188.3f)});
            int stationary=0,mapTicks=0,townTicks=0,settled=0;Vector3 last=default;bool entered=false,completed=false;int phase=resumeTown && desert?8:0,lastField=-1,phaseTicks=0,navigationLayer=-1;string navigationActor="";var path=new System.Collections.Generic.Queue<Vector3>();var mapBattles=new MapBattlePlayer();
            for(int tick=0;tick<18000;tick++)
            {
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","ui_accept","field_jump"})Input.ActionRelease(action);
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.Shop.IsOpen)
                {
                    var shop=loop.Shop.State!;int merchant=phase==1?2:phase==2?3:-1;
                    if(shop.Catalog.Merchant!=merchant)throw new InvalidOperationException($"The walk opened merchant {shop.Catalog.Merchant}, expected {merchant}.");
                    if(loop.Shop.Press(4)!=Error.Ok || shop.Page!=ShopPage.Buy)throw new InvalidOperationException("The original Buy option did not open.");
                    if(merchant==3)
                    {
                        for(int row=0;row<8;row++)loop.Shop.Press(1);
                        if(shop.Scroll!=1 || shop.Cursor!=7 || shop.Catalog.Stock.Length!=9)throw new InvalidOperationException("The ninth equipment row was not reachable.");
                    }
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using(var picture=GetViewport().GetTexture().GetImage()){picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng($".cache/dazil-merchant-{merchant}.png");}
                    if(stockUp && merchant==2)
                    {
                        if(shop.Catalog.Stock[0].Item!=1)throw new InvalidOperationException("The original first merchant row is not Aquasol.");
                        int owned=world.Inventory.Quantity(1);uint gold=world.Gold;
                        for(int item=0;item<supplies;item++)loop.Shop.Press(0);
                        uint total=shop.PurchaseTotal;loop.Shop.Press(4);loop.Shop.Press(2);loop.Shop.Press(4);
                        if(shop.Page!=ShopPage.Main || world.Inventory.Quantity(1)!=owned+supplies || world.Gold!=gold-total)throw new InvalidOperationException("The original merchant did not complete the actual supply purchase.");
                        GD.Print($"XENO_DAZIL_SUPPLIES_PASS aquasol={supplies} paid={total} canonical_inventory=1");
                    }
                    for(int cancel=0;cancel<2 && loop.Shop.IsOpen;cancel++)loop.Shop.Press(5);
                    if(loop.Shop.IsOpen)throw new InvalidOperationException("The original merchant return did not finish.");
                    GD.Print($"XENO_DAZIL_MERCHANT_PASS merchant={merchant} native_stock={shop.Catalog.Stock.Length} original_buy_menu=1 canonical_inventory=1");
                    phase++;phaseTicks=0;navigationActor="";path.Clear();
                }
                if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.FieldView!.IsInsideTree() || !loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning)
                {await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;}
                var view=loop.FieldView;var field=view.Field;field.SetPhysicsProcess(false);field.AdvanceDialogue();
                if(!ReferenceEquals(loop.Campaign,world) || !ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(2),citan))throw new InvalidOperationException("The Aveh continuation replaced its campaign or character records.");
                // Random battles of the armed map are answered through the battle's command ring like a player (MapBattlePlayer).
                if(mapBattles.Drive(loop,tick,"aveh")){loop._PhysicsProcess(1d/60);if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                if(loop.FieldId<0)throw new InvalidOperationException("A map battle defeated the party.");
                if(loop.FieldId==1024)
                {
                    if(phase==11)
                    {
                        phase=12;mapTicks=0;goals.Clear();goals.Enqueue(new Vector3(410,0,-188));goals.Enqueue(new Vector3(404,0,-188));GD.Print("XENO_DAZIL_DEPARTURE_PASS source_progress=39 citan_inactive=1 canonical_records=1");
                    }
                    if(loop.WorldMapConfiguration!=1)throw new InvalidOperationException("The original Dazil approach selected a different world map.");
                    var player=field.Actors[field.PlayerId];
                    if(mapTicks++<120){loop._PhysicsProcess(1d/loop.SceneTickHz);if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;}
                    while(goals.Count>0 && new Vector2(goals.Peek().X-player.Position.X,goals.Peek().Z-player.Position.Z).Length()<.35f)goals.Dequeue();
                    if(goals.Count==0)
                    {
                        if(field.InputPrompt is not {Visible:true})throw new InvalidOperationException("Walking did not reach Dazil's original entrance prompt.");
                        Input.ActionPress("ui_accept");
                    }
                    else
                    {
                        var direction=goals.Peek()-player.Position;direction.Y=0;direction=direction.Normalized();
                        Vector2 axis=default;float best=float.NegativeInfinity;
                        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                        {
                            if(x==0 && y==0)continue;
                            var travel=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;travel.Y=0;travel=travel.Normalized();
                            var candidate=field.SurfacePosition(player.Position+travel*(field.MovementSpeed/(float)field.PresentationHz),field.PlayerTriangle,field.WalkLayer,new(Class:field.MovementClasses.Player));
                            if(!candidate.Ok)continue;
                            float score=travel.Dot(direction);if(score>best){best=score;axis=new(x,y);}
                        }
                        if(axis.X!=0)Input.ActionPress(axis.X>0?"ui_right":"ui_left");if(axis.Y!=0)Input.ActionPress(axis.Y>0?"ui_down":"ui_up");
                        field._PhysicsProcess(0);
                        stationary=player.Position.DistanceTo(last)<.005f?stationary+1:0;last=player.Position;
                        if(stationary>240)throw new InvalidOperationException($"Dazil approach stopped at {player.Position}, next={goals.Peek()}.");
                    }
                }
                else if(loop.FieldId is 35 or 45 or 39 or 36 or 53)
                {
                    if(lastField!=loop.FieldId){lastField=loop.FieldId;phaseTicks=0;settled=0;path.Clear();navigationActor="";GD.Print($"AVEH_FIELD field={loop.FieldId} entry={loop.FieldEntry} phase={phase} flags={world.Variables.Read(228,false)}");}
                    if(!entered && loop.FieldId==35){entered=true;GD.Print($"XENO_DAZIL_ENTER original_worldmap_exit=3 entry={loop.FieldEntry} canonical_campaign=1 map_battles={mapBattles.Battles} victories={mapBattles.Victories} escapes={mapBattles.Escapes}");}
                    townTicks++;phaseTicks++;
                    settled=field.ControlEnabled && field.Dialogues.Count==0 && (!view.PartyActors.TryGetValue(2,out var follower) || !field.ActorJobs.ContainsKey(follower)) && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length?settled+1:0;
                    if(phase==0 && townTicks>120 && settled>120)
                    {
                        var player=field.Actors[field.PlayerId];
                        if(field.Camera.IsPositionBehind(player.GlobalPosition) || !GetViewport().GetVisibleRect().HasPoint(field.Camera.UnprojectPosition(player.GlobalPosition)))throw new InvalidOperationException("The Dazil camera lost its actual player.");
                        if(field.Actors[view.PartyActors[2]].Visible)throw new InvalidOperationException("Citan remained visible after the original party gather.");
                        GD.Print($"XENO_DAZIL_ENTRY_PASS initialized={view.ScriptState!.InitializedCount} source_progress={world.Variables.Read(0,false)} position={player.Position} canonical_fei=1 canonical_citan=1");
                        if(!story){completed=true;break;}phase=1;phaseTicks=0;
                    }
                    if(phase==3 && loop.FieldId==45 && settled>120){phase=4;phaseTicks=0;}
                    if(phase==4 && (world.Variables.Read(228,false)&1024)!=0 && settled>120){phase=5;phaseTicks=0;path.Clear();navigationActor="";GD.Print("XENO_DAZIL_REPAIRS_PASS original_conversation=1 parts_unavailable=1");}
                    if(phase==5 && loop.FieldId==35 && (world.Variables.Read(228,false)&2048)!=0 && settled>120)
                    {phase=6;phaseTicks=0;path.Clear();navigationActor="";GD.Print("XENO_DAZIL_TOWN_RETURN_PASS original_transition=1 citan_scene=1");}
                    if(phase==6 && loop.FieldId==39){phase=7;phaseTicks=0;path.Clear();navigationActor="";}
                    if(phase==7 && loop.FieldId==35 && settled>120)
                    {GD.Print($"XENO_DAZIL_STORY_PASS source_progress={world.Variables.Read(0,false)} flags={world.Variables.Read(228,false)} merchants=2 repairs=1 dig_sites=1 canonical_campaign=1");if(!desert){completed=true;break;}phase=8;phaseTicks=0;path.Clear();navigationActor="";}
                    if(phase==8 && loop.FieldId==36 && settled>120){phase=9;phaseTicks=0;path.Clear();navigationActor="";}
                    if(phase==9 && world.Variables.Read(0,false)==39 && settled>120)
                    {
                        if(world.Roster.Active.Count!=1 || world.Roster.Active[0]!=fei || world.Roster.Get(2)!=citan)throw new InvalidOperationException("The buggy scene did not move the same Citan record out of the active party.");
                        phase=10;phaseTicks=0;path.Clear();navigationActor="";GD.Print("XENO_DAZIL_BUGGY_PASS source_progress=39 canonical_citan_inactive=1");
                    }
                    if(phase==10 && loop.FieldId==35 && settled>120){phase=11;phaseTicks=0;path.Clear();navigationActor="";}
                    if(phase==12 && loop.FieldId==53 && settled>120){completed=true;GD.Print($"XENO_AVEH_DESERT_ARRIVAL_PASS source_progress={world.Variables.Read(0,false)} field=53 original_worldmap_exit=1 canonical_campaign=1 map_battles={mapBattles.Battles} victories={mapBattles.Victories} escapes={mapBattles.Escapes}");break;}
                    string destination=(loop.FieldId,phase) switch {(35,1)=>"18",(35,2)=>"27",(35,3)=>"35",(45,4)=>(world.Variables.Read(228,false)&1024)==0?"13":"",(45,5)=>"20",(35,6)=>"29",(39,7)=>"",(35,8)=>"52",(36,9)=>world.Variables.Read(0,false)==38?"13":"",(36,10)=>"16",(35,11)=>"55",_=>""};
                    if(destination!="" && field.ControlEnabled && field.Dialogues.Count==0 && phaseTicks>120)
                    {
                        var player=field.Actors[field.PlayerId];var target=field.Actors[destination].Position+field.ActorInteractionOffsets.GetValueOrDefault(destination);
                        if(phase==5 && loop.FieldId==45)target=new(0,0,-6.1f);
                        if(phase==4)target+=Vector3.Left*.85f; // Approach the mechanic from the aisle, away from the repair warning trigger.
                        if(navigationLayer!=field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId)){navigationActor="";navigationLayer=field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId);path.Clear();}
                        if(navigationActor!=destination)
                        {
                            navigationActor=destination;path.Clear();var surface=field.WalkLayer!;var end=field.SurfacePosition(target,-1,surface,new(Class:field.MovementClasses.Player,AllowUphill:true));
                            if(!end.Ok)
                            {
                                for(float radius=.25f;radius<=1.25f && !end.Ok;radius+=.25f)for(int angle=0;angle<16 && !end.Ok;angle++)
                                {var candidate=target+new Vector3(Mathf.Sin(angle*Mathf.Tau/16),0,Mathf.Cos(angle*Mathf.Tau/16))*radius;end=field.SurfacePosition(candidate,-1,surface,new(Class:field.MovementClasses.Player,AllowUphill:true));}
                            }
                            Vector3? landing=null;int targetLayer=navigationLayer;float targetHeight=end.Ok?Math.Abs(end.Position.Y-target.Y):float.PositiveInfinity;
                            foreach(int other in phase>=8?field.MovementLayers:Array.Empty<int>())
                            {
                                var sample=field.SurfacePosition(target,-1,field.WalkmeshLayers[other],new(Class:field.MovementClasses.Player,AllowUphill:true));
                                if(!sample.Ok)for(float radius=.25f;radius<=1 && !sample.Ok;radius+=.25f)for(int angle=0;angle<16 && !sample.Ok;angle++)
                                {var nearby=target+new Vector3(Mathf.Sin(angle*Mathf.Tau/16),0,Mathf.Cos(angle*Mathf.Tau/16))*radius;sample=field.SurfacePosition(nearby,-1,field.WalkmeshLayers[other],new(Class:field.MovementClasses.Player,AllowUphill:true));}
                                if(sample.Ok && Math.Abs(sample.Position.Y-target.Y)<targetHeight-.1f){targetLayer=other;targetHeight=Math.Abs(sample.Position.Y-target.Y);}
                            }
                            if(targetLayer!=navigationLayer)
                            {
                                float shortest=float.PositiveInfinity;
                                for(int index=0;index<surface.Triangles.Length;index++)
                                {
                                    var triangle=surface.Triangles[index];if(!triangle.Walkable || (triangle.BlockedClasses&field.MovementClasses.Player)!=0)continue;
                                    var center=(surface.Vertices[triangle.Vertices[0]]+surface.Vertices[triangle.Vertices[1]]+surface.Vertices[triangle.Vertices[2]])/3;
                                    for(int edge=0;edge<3;edge++)
                                    {
                                        if(triangle.Neighbours[edge]>=0)continue;var midpoint=(surface.Vertices[triangle.Vertices[edge]]+surface.Vertices[triangle.Vertices[(edge+1)%3]])/2;
                                        var outward=midpoint-center;outward.Y=0;var outside=midpoint+outward.Normalized()*.65f;
                                        if(field.SurfacePosition(outside,-1,surface,new(Class:field.MovementClasses.Player,AllowUphill:true)).Ok)continue;
                                        var lower=field.SurfacePosition(outside,-1,field.WalkmeshLayers[targetLayer],new(Class:field.MovementClasses.Player,AllowUphill:true));if(!lower.Ok || lower.Position.Y>midpoint.Y+.05f)continue;
                                        float cost=player.Position.DistanceTo(midpoint)+lower.Position.DistanceTo(target);if(cost>=shortest)continue;
                                        shortest=cost;end=new(true,midpoint,index);landing=outside;
                                    }
                                }
                                if(!landing.HasValue)throw new InvalidOperationException("No walkable descent toward the original street entrance.");
                            }
                            int from=field.PlayerTriangle,to=end.Triangle;if(!end.Ok || from<0)throw new InvalidOperationException($"No walk surface for field {loop.FieldId} actor {destination} at {target}.");
                            int[] previous=new int[surface.Triangles.Length];var search=new System.Collections.Generic.Queue<int>();
                            // Walk on level ground: a sliding face (retail 0x400000/0x20000) carries the body back down, so it is crossed only where no level route exists.
                            for(int pass=0;pass<2 && (pass==0 || previous[to]<0);pass++)
                            {
                            Array.Fill(previous,-1);previous[from]=from;search.Clear();search.Enqueue(from);
                            while(search.Count>0 && previous[to]<0)
                            {
                                int current=search.Dequeue();foreach(int next in surface.Triangles[current].Neighbours)
                                {
                                    if(next<0 || previous[next]>=0)continue;var triangle=surface.Triangles[next];if(!triangle.Walkable || (triangle.BlockedClasses&field.MovementClasses.Player)!=0)continue;
                                    var center=(surface.Vertices[triangle.Vertices[0]]+surface.Vertices[triangle.Vertices[1]]+surface.Vertices[triangle.Vertices[2]])/3;bool occupied=false;
                                    foreach(var obstacle in field.ActorBounds)
                                    {
                                        if(obstacle.Key==field.PlayerId || !(field.ActorPhysics.GetValueOrDefault(obstacle.Key)?.Collision??false))continue;
                                        var delta=field.Actors[obstacle.Key].Position-center;var volume=obstacle.Value;
                                        if(delta.Y>1.5f || delta.Y<-volume.Height)continue;
                                        occupied=volume.Shape==Wol.Engine.World.ActorBoundsShape.Box?Math.Abs(delta.X)<volume.Width+.2f && Math.Abs(delta.Z)<volume.Depth+.2f:new Vector2(delta.X,delta.Z).Length()<(volume.Radius??.25f)+.3f;
                                        if(occupied)break;
                                    }
                                    if((occupied || pass==0 && triangle.SlideSpeed>0) && next!=to)continue;
                                    previous[next]=current;search.Enqueue(next);
                                }
                            }
                            }
                            if(previous[to]<0)throw new InvalidOperationException($"No connected walk route to field {loop.FieldId} actor {destination}.");
                            var reverse=new System.Collections.Generic.List<int>();for(int at=to;at!=from;at=previous[at])reverse.Add(at);reverse.Reverse();
                            foreach(int at in reverse){var triangle=surface.Triangles[at];path.Enqueue((surface.Vertices[triangle.Vertices[0]]+surface.Vertices[triangle.Vertices[1]]+surface.Vertices[triangle.Vertices[2]])/3);}
                            path.Enqueue(end.Position);if(landing.HasValue)path.Enqueue(landing.Value);stationary=0;last=player.Position;GD.Print($"DAZIL_WALK field={loop.FieldId} actor={destination} from={player.Position} to={target} triangles={reverse.Count}");
                        }
                        while(path.Count>1 && new Vector2(path.Peek().X-player.Position.X,path.Peek().Z-player.Position.Z).Length()<.7f)path.Dequeue();
                        float distance=new Vector2(target.X-player.Position.X,target.Z-player.Position.Z).Length();
                        bool portal=loop.FieldId==35 && destination is "35" or "29" || loop.FieldId==45 && destination=="20" || loop.FieldId==39 && destination=="13";
                        if(phase==4 && path.Count==1 && new Vector2(path.Peek().X-player.Position.X,path.Peek().Z-player.Position.Z).Length()<.4f || distance<(portal?.2f:phase==4?.4f:(field.ActorBounds.GetValueOrDefault(destination)?.Radius??.35f)+.8f))
                        {
                            var aim=field.Actors[destination].Position+field.ActorInteractionOffsets.GetValueOrDefault(destination)-player.Position;aim.Y=0;aim=aim.Normalized();Vector2 facing=default;float score=float.NegativeInfinity;
                            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++){if(x==0 && y==0)continue;var direction=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;direction.Y=0;float alignment=direction.Normalized().Dot(aim);if(alignment>score){score=alignment;facing=new(x,y);}}
                            if(facing.X!=0)Input.ActionPress(facing.X>0?"ui_right":"ui_left");if(facing.Y!=0)Input.ActionPress(facing.Y>0?"ui_down":"ui_up");field._PhysicsProcess(0);
                            if(phase==4 || (tick&3)==0)field.RequestInteraction(); // One digital step can straddle the arrival radius every other tick.
                        }
                        else if(path.Count>0)
                        {
                            var direction=path.Peek()-player.Position;direction.Y=0;direction=direction.Normalized();Vector2 axis=default;float best=float.NegativeInfinity;
                            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                            {
                                if(x==0 && y==0)continue;var travel=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;travel.Y=0;travel=travel.Normalized();
                                var candidate=field.SurfacePosition(player.Position+travel*(field.MovementSpeed/(float)field.PresentationHz),field.PlayerTriangle,field.WalkLayer,new(Class:field.MovementClasses.Player,AllowUphill:field.PlayerJump.Active || field.WalkLayer!.Triangles[field.PlayerTriangle].JumpUpHill));
                                if(!candidate.Ok && phase>=8)foreach(int other in field.MovementLayers)
                                {var alternative=field.SurfacePosition(player.Position+travel*(field.MovementSpeed/(float)field.PresentationHz),-1,field.WalkmeshLayers[other],new(Class:field.MovementClasses.Player));if(alternative.Ok && alternative.Position.Y<=player.Position.Y){candidate=alternative;break;}}
                                if(!candidate.Ok)continue;
                                float score=(candidate.Position-player.Position).Dot(direction);if(score>best){best=score;axis=new(x,y);}
                            }
                            if(axis.X!=0)Input.ActionPress(axis.X>0?"ui_right":"ui_left");if(axis.Y!=0)Input.ActionPress(axis.Y>0?"ui_down":"ui_up");if((tick&31)==0 && !field.PlayerJump.Active && path.Peek().Y>player.Position.Y+.03f && new Vector2(path.Peek().X-player.Position.X,path.Peek().Z-player.Position.Z).Length()<1)Input.ActionPress("field_jump");field._PhysicsProcess(0);
                        }
                        stationary=player.Position.DistanceTo(last)<.005f?stationary+1:0;last=player.Position;
                        if(stationary>600)throw new InvalidOperationException($"Dazil walk stopped in {loop.FieldId} at {player.Position}, actor={destination}, next={(path.Count>0?path.Peek():target)}, distance={distance}.");
                    }
                }
                else throw new InvalidOperationException("The Dazil approach left its original route: "+loop.FieldId);
                loop._PhysicsProcess(1d/loop.SceneTickHz);
                if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                if(tick%600==0)GD.Print($"AVEH_ROUTE tick={tick} field={loop.FieldId} progress={world.Variables.Read(0,false)} initialized={loop.FieldView?.ScriptState?.InitializedCount} control={loop.FieldView?.Field.ControlEnabled} phase={phase} pos={loop.FieldView?.Field.Actors[loop.FieldView.Field.PlayerId].Position} next={(path.Count>0?path.Peek():Vector3.Zero)}");
            }
            foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","ui_accept","field_jump"})Input.ActionRelease(action);
            if(!completed)throw new InvalidOperationException("The Dazil entrance did not finish.");
            foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--world-out="))
            {using var output=System.IO.File.Create(argument[12..]);using var writer=new Utf8JsonWriter(output);world.WriteSave(writer);}
            if(capture!=null)
            {
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(capture);
            }
            GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
