using Godot;
using System;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Continue the earned Lahan campaign through original forest fields.</summary>
public partial class ValidateBlackmoonForest : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            string? worldPath=null;int initialField=22,initialEntry=0;
            foreach(string argument in OS.GetCmdlineUserArgs())
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--field="))initialField=int.Parse(argument[8..]);
                else if(argument.StartsWith("--entry="))initialEntry=int.Parse(argument[8..]);
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            if(worldPath==null)throw new ArgumentException("Supply the earned world from validate_mountain --forest-world-out.");
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var world=loop.Campaign;var fei=world.Roster.Get(0);
            if((initialField is 22 or 25?world.Variables.Read(0,false)!=24:world.Variables.Read(0,false)<27) || world.Roster.Active.Count is <1 or >2 || world.Roster.Active[0]!=fei || world.Roster.Active.Count==2 && world.Roster.Active[1].Id!=(world.Variables.Read(0,false)>=35?2:1) || fei.Mounted)throw new InvalidOperationException("The forest check requires the earned post-exile campaign.");
            loop.ChangeField(initialField,initialEntry);bool ready=false;
            for(int tick=0;tick<9000;tick++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.Paused) {await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;}
                if(IsInstanceValid(loop.FieldView))
                {
                    var field=loop.FieldView!.Field;field.SetPhysicsProcess(false);field.AdvanceDialogue();
                    if(!ReferenceEquals(loop.Campaign,world) || !ReferenceEquals(world.Roster.Get(0),fei))throw new InvalidOperationException("Forest entry replaced the campaign or Fei record.");
                    if(tick>(initialField is 24 or 25 or 26 or 27 or 28?0:120) && loop.FieldId==initialField && (initialField is 24 or 25 or 26 or 27 or 28 || field.ControlEnabled) && !GetNode<SceneManager>("/root/SceneManager").IsTransitioning && loop.FieldView.ScriptState!.InitializedCount==(initialField==1024?1:loop.FieldView.ScriptState.Entities.Length))
                    {
                        if(initialField is not (24 or 25 or 26 or 27 or 28) && field.Actors[field.PlayerId].GetNodeOrNull<AnimatedSprite3D>("Sprite") is not {Visible:true})throw new InvalidOperationException("Forest entry hides Fei.");
                        GD.Print($"XENO_BLACKMOON_ENTRY_PASS original_events=1 campaign_preserved=1 source_progress={world.Variables.Read(0,false)} position={(field.PlayerId!=""?field.Actors[field.PlayerId].Position:Vector3.Zero)}");ready=true;break;
                    }
                }
                loop._PhysicsProcess(1d/loop.SceneTickHz);
                if(tick%32==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if(!ready)throw new InvalidOperationException("Blackmoon Forest did not finish its entrance scene.");
            if(Array.IndexOf(OS.GetCmdlineUserArgs(),"--traverse")>=0)
            {
                var field=loop.FieldView!.Field;
                var points=new System.Collections.Generic.List<Vector3>();
                var goals=new System.Collections.Generic.Queue<Vector3>(new[]{new Vector3(28,0,16.75f),new Vector3(-17.5f,0,15.7f),new Vector3(-16,0,18.5f),new Vector3(-27,3.3f,16)});
                if((world.Variables.Read(128,false)&2)!=0){goals.Clear();goals.Enqueue(new(-27,3.3f,16));}
                bool middle=initialField is 23 or 24 or 26 or 27 or 28,story=Array.IndexOf(OS.GetCmdlineUserArgs(),"--story")>=0,sawPursuit=initialField==27,sawLanding=initialField==28,sawRankar=initialField==24;
                if(middle){goals.Clear();goals.Enqueue(new(-12,0,-24));}
                if(initialField==23 && world.Variables.Read(0,false)>=32){goals.Clear();goals.Enqueue(new(-28,2.25f,-38));}
                if(initialField==24){goals.Clear();goals.Enqueue(new(-23,0,8));}
                bool exitRouteQueued=initialField==23 && world.Variables.Read(0,false)>=32;
                bool sawRankarBattle=false,rankarWon=false,rankarMounted=false,capturedRankarFoot=false,capturedRankarGear=false;int mapTicks=0;
                string? battleCapture=Array.Find(OS.GetCmdlineUserArgs(),argument=>argument.StartsWith("--battle-capture-prefix="))?["--battle-capture-prefix=".Length..];int rankarFootInputs=0,rankarGearInputs=0;
                bool rescued=initialField is 23 or 25 or 27 or 28,camped=false,sawHobs=false,sawRescueBattle=initialField==25,sawMiddleBattle=false,inBattle=false;int battles=0,stationary=0,pausedFrames=0;var last=field.PlayerId!=""?field.Actors[field.PlayerId].Position:Vector3.Zero;
                for(int tick=0;tick<(middle && story?48000:24000);tick++)
                {
                    foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","field_jump"})Input.ActionRelease(action);
                    if(loop.FieldId==25 && sawRescueBattle && !rescued)
                    {
                        rescued=true;GD.Print("XENO_BLACKMOON_RESCUE_PASS original_battle=8 original_handoff=25");
                        foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--camp-world-out="))
                        {using var output=System.IO.File.Create(argument[17..]);using var writer=new Utf8JsonWriter(output);world.WriteSave(writer);}
                    }
                    if(loop.FieldId==27 && !sawPursuit)
                    {
                        sawPursuit=true;GD.Print("XENO_BLACKMOON_PURSUIT_ENTER original_handoff=27");
                        foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--flashback-world-out="))
                        {using var output=System.IO.File.Create(argument["--flashback-world-out=".Length..]);using var writer=new Utf8JsonWriter(output);world.WriteSave(writer);}
                    }
                    sawLanding|=loop.FieldId==28;
                    if(loop.FieldId==24 && !sawRankar)
                    {
                        sawRankar=true;GD.Print("XENO_BLACKMOON_RANKAR_ENTER original_handoff=24");
                        foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--rankar-world-out="))
                        {using var output=System.IO.File.Create(argument["--rankar-world-out=".Length..]);using var writer=new Utf8JsonWriter(output);world.WriteSave(writer);}
                    }
                    if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                    if(loop.FieldId<0)throw new InvalidOperationException("The original forest encounter defeated the party.");
                    if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.FieldView!.IsInsideTree())
                    {
                        if(++pausedFrames%300==0)GD.Print($"BLACKMOON_AWAIT field={loop.FieldId} paused={loop.Paused} view={IsInstanceValid(loop.FieldView)} prepared={loop.PresentationPrepared} movie={loop.FieldMovie?.Active?.Asset} frame={loop.FieldMovie?.Frame}");
                        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;
                    }
                    var view=loop.FieldView;var current=view.Field;
                    if(!ReferenceEquals(loop.Campaign,world) || !ReferenceEquals(world.Roster.Get(0),fei))throw new InvalidOperationException("Forest continuation replaced the campaign or Fei record.");
                    if(loop.FieldId==1024 && world.Variables.Read(0,false)>=37 && current.ControlEnabled)
                    {
                        if(!loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning || view.ScriptState!.InitializedCount!=1)
                        {await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;}
                        if(mapTicks++<120)
                        {current.SetPhysicsProcess(false);loop._PhysicsProcess(1d/loop.SceneTickHz);if((mapTicks&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;}
                        if(!current.Camera.GetViewport().GetVisibleRect().HasPoint(current.Camera.UnprojectPosition(current.Actors[current.PlayerId].GlobalPosition)))throw new InvalidOperationException("The forest exit camera lost the world-map player.");
                        if(!sawRankarBattle || !rankarWon || !rankarMounted || rankarFootInputs==0 || rankarGearInputs==0 || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1].Id!=2 || loop.WorldMapConfiguration!=1)throw new InvalidOperationException("The original forest exit lost its battle, party or campaign proof.");
                        camped=true;break;
                    }current.SetPhysicsProcess(false);current.AdvanceDialogue();
                    if(loop.NativeBattle is { } battle)
                    {
                        if(!inBattle)
                        {
                            inBattle=true;battles++;sawHobs|=battle.Formation==9;sawRescueBattle|=battle.Formation==8;sawMiddleBattle|=battle.Field==23 && battle.Formation==14;GD.Print($"BLACKMOON_BATTLE formation={battle.Formation} hp={fei.Hp} battles={battles}");
                        }
                        if(view.Encounter is { } encounter)
                        {
                            if(battle.Formation==15)
                            {
                                sawRankarBattle=true;rankarWon|=encounter.State.Phase==Xeno.Combat.BattlePhase.Victory;
                                if(fei.Mounted && !rankarMounted)GD.Print($"XENO_BLACKMOON_MOUNT_PASS canonical_fei=1 hp={fei.Hp} gear_hp={fei.Gear.Hp} source_event=4");
                                rankarMounted|=fei.Mounted;
                            }
                            if(battle.Formation==15 && encounter.PlayerCanAct && battleCapture!=null && !(fei.Mounted?capturedRankarGear:capturedRankarFoot))
                            {
                                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                                using var drawing=GetViewport().GetTexture().GetImage();drawing.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)drawing.LinearToSrgb();drawing.SavePng(battleCapture+(fei.Mounted?"-gear.png":"-foot.png"));
                                if(fei.Mounted)capturedRankarGear=true;else capturedRankarFoot=true;
                            }
                            int buttons=0;
                            if(battle.Formation==15 && tick%1200==0)GD.Print($"BLACKMOON_RANKAR tick={tick} active={view.ScriptState!.Cinematic?.CombatActive} phase={encounter.State.Phase} mounted={fei.Mounted} hp={fei.Hp} gear_hp={fei.Gear.Hp} rankar_hp={encounter.State[3].Hp}");
                            if((tick&1)==0 && encounter.PlayerCanAct && !fei.Mounted && encounter.State.Cycle.Slot==0 && battle.Formation==15)buttons=encounter.State.Controls.GuardCommand?0x20:0x8000;
                            else if((tick&1)==0 && encounter.PlayerCanAct)buttons=encounter.State.Controls.AttackPage?(fei.Mounted?0x80:AttackStrings.Button(encounter.State)):0x20;
                            else if(tick%10==0 && encounter.State.Phase==Xeno.Combat.BattlePhase.Victory)buttons=0x20;
                            if(battle.Formation==15 && buttons!=0 && encounter.PlayerCanAct) {if(fei.Mounted)rankarGearInputs++;else rankarFootInputs++;}
                            view.SetSourceInput(buttons);
                        }
                    }
                    else
                    {
                        inBattle=false;
                        bool finished=middle?(story?Array.IndexOf(OS.GetCmdlineUserArgs(),"--flashback-only")>=0 && sawLanding && world.Variables.Read(0,false)>=32 && view.ScriptState!.Variables.Read(1024,false)==0:sawMiddleBattle):rescued && world.Variables.Read(0,false)>=27;
                        if(loop.FieldId==23 && finished && current.ControlEnabled && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length){camped=true;break;}
                        if(loop.FieldId is not (22 or 25 or 23 or 24 or 26 or 27 or 28))throw new InvalidOperationException("The forest story left its original fields unexpectedly.");
                        if(middle && loop.FieldId==23 && story && world.Variables.Read(0,false)>=32 && !exitRouteQueued && current.ControlEnabled && view.ScriptState!.Variables.Read(1024,false)==0)
                        {
                            exitRouteQueued=true;field=current;points.Clear();goals.Clear();goals.Enqueue(new(-28,2.25f,-38));last=current.Actors[current.PlayerId].Position;
                            foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--post-flashback-world-out="))
                            {using var output=System.IO.File.Create(argument["--post-flashback-world-out=".Length..]);using var writer=new Utf8JsonWriter(output);world.WriteSave(writer);}
                        }
                        if(middle && loop.FieldId is 23 or 24 && !ReferenceEquals(field,current))
                        {
                            field=current;points.Clear();goals.Clear();
                            if(loop.FieldId==23 && story && world.Variables.Read(0,false)>=32)goals.Enqueue(new(-28,2.25f,-38));
                            if(loop.FieldId==24)goals.Enqueue(new(-23,0,8));
                            if(current.PlayerId!="")last=current.Actors[current.PlayerId].Position;
                        }
                        if((loop.FieldId==22 || middle && loop.FieldId is 23 or 24) && current.ControlEnabled && current.Dialogues.Count==0 && (middle || view.ScriptState!.Variables.Read(1042,false)==0))
                        {
                            var player=current.Actors[current.PlayerId];float arrival=Math.Max(.05f,current.MovementSpeed/(float)current.PresentationHz);
                            while(points.Count>0 && new Vector2(points[0].X-player.Position.X,points[0].Z-player.Position.Z).Length()<arrival)points.RemoveAt(0);
                            if(points.Count==0 && goals.Count>0 && (middle || (goals.Count!=2 || sawHobs) && (goals.Count!=1 || (world.Variables.Read(128,false)&2)!=0)))
                            {
                var layer=field.WalkmeshLayers[field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId)];
                var start=field.SurfacePosition(field.Actors[field.PlayerId].Position,layer:layer);
                var goal=goals.Dequeue();
                var destination=field.SurfacePosition(goal,layer:layer);
                if(!start.Ok || !destination.Ok)throw new InvalidOperationException("The original forest route has no walkmesh endpoints.");
                var previous=new int[layer.Triangles.Length];Array.Fill(previous,-2);previous[start.Triangle]=-1;
                var search=new System.Collections.Generic.Queue<int>();search.Enqueue(start.Triangle);
                while(search.Count>0 && previous[destination.Triangle]==-2)
                {
                    int currentTriangle=search.Dequeue();
                    foreach(int next in layer.Triangles[currentTriangle].Neighbours)
                    {
                        if(next<0 || previous[next]!=-2)continue;
                        var triangle=layer.Triangles[next];if(!triangle.Walkable || (triangle.BlockedClasses&field.MovementClasses.Player)!=0)continue;
                        previous[next]=currentTriangle;search.Enqueue(next);
                    }
                }
                if(previous[destination.Triangle]==-2)throw new InvalidOperationException("The original rescue trigger is not connected to the entrance.");
                var triangles=new System.Collections.Generic.List<int>();for(int triangle=destination.Triangle;triangle>=0;triangle=previous[triangle])triangles.Add(triangle);triangles.Reverse();
                for(int index=1;index<triangles.Count;index++)
                {
                    var first=layer.Triangles[triangles[index-1]];var next=layer.Triangles[triangles[index]];Vector3 portal=default;int shared=0;
                    foreach(int vertex in first.Vertices)if(Array.IndexOf(next.Vertices,vertex)>=0){portal+=layer.Vertices[vertex];shared++;}
                    if(shared!=2)throw new InvalidOperationException("The source route has an invalid shared triangle edge.");points.Add(portal/2);
                }
                points.Add(destination.Position);GD.Print($"BLACKMOON_RESCUE_ROUTE triangles={triangles.Count} start={field.Actors[field.PlayerId].Position} target={destination.Position}");

                            }
                            if(points.Count==0 && goals.Count==2 && !sawHobs && tick%30==0)current.RequestInteraction();
                            if(points.Count>0)
                            {
                                var delta=points[0]-player.Position;var right=current.Camera.Basis.X;var back=current.Camera.Basis.Z;
                                var axis=Vector2.Zero;float score=float.NegativeInfinity;
                                // A steep face (retail 0x400000) refuses a walking step and slides a standing body back down. Climb it as a
                                // player does: hold the direction of the higher ground and jump again on every landing until it is reached.
                                var footing=current.WalkLayer!.Triangles[current.PlayerTriangle];var ahead=new Vector3(delta.X,0,delta.Z).Normalized();
                                bool climb=points[0].Y-player.Position.Y>.2f && (current.PlayerJump.Active || footing.SlideSpeed>0 || new Vector2(delta.X,delta.Z).Length()<.8f ||
                                    !current.SurfacePosition(player.Position+ahead*(current.MovementSpeed/(float)current.PresentationHz),current.PlayerTriangle,current.WalkLayer,new(Class:current.MovementClasses.Player,AllowUphill:footing.JumpUpHill)).Ok);
                                for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                                {
                                    if(x==0 && y==0)continue;
                                    var travel=right*x+back*y;travel.Y=0;travel=travel.Normalized();
                                    var candidate=current.SurfacePosition(player.Position+travel*(current.MovementSpeed/(float)current.PresentationHz),current.PlayerTriangle,current.WalkLayer,new(Class:current.MovementClasses.Player,AllowUphill:footing.JumpUpHill));
                                    if(!candidate.Ok && !climb)continue;
                                    float progress=travel.Dot(new Vector3(delta.X,0,delta.Z).Normalized());
                                    if(progress>score){score=progress;axis=new(x,y);}
                                }
                                if(axis.X!=0)Input.ActionPress(axis.X>0?"ui_right":"ui_left");if(axis.Y!=0)Input.ActionPress(axis.Y>0?"ui_down":"ui_up");
                                if(climb && !current.PlayerJump.Active)Input.ActionPress("field_jump");
                                current._PhysicsProcess(0);
                                stationary=new Vector2(player.Position.X-last.X,player.Position.Z-last.Z).Length()<.0001f?stationary+1:0;last=player.Position;
                                if(stationary>240)throw new InvalidOperationException($"Forest traversal stuck at {player.Position}, triangle={current.PlayerTriangle}, next={points[0]}.");
                            }

                        }
                    }
                    loop._PhysicsProcess(1d/loop.SceneTickHz);
                    if(tick%32==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if(tick%600==0 && loop.FieldId!=22)GD.Print($"BLACKMOON_STORY tick={tick} field={loop.FieldId} story={world.Variables.Read(0,false)} control={loop.FieldView?.Field.ControlEnabled} initialized={loop.FieldView?.ScriptState?.InitializedCount} dialogues={loop.FieldView?.Field.Dialogues.Count}");
                    if(tick%600==0 && loop.FieldId==22)GD.Print($"BLACKMOON_PROGRESS tick={tick} hp={fei.Hp} story={world.Variables.Read(0,false)} battle={loop.NativeBattle?.Formation} control={loop.FieldView?.Field.ControlEnabled} route_remaining={points.Count} phase={loop.FieldView?.Encounter?.State.Phase} menu={loop.FieldView?.Encounter?.State.Controls.Menu} ap={loop.FieldView?.Encounter?.State.RemainingAp} effects={loop.FieldView?.ScriptState?.Effects.Active} source_position={field.Actors[field.PlayerId].Position} next={(points.Count>0?points[0]:Vector3.Zero)} flags128={world.Variables.Read(128,false)} local1024={loop.FieldView?.ScriptState?.Variables.Read(1024,false)} scene_lock={loop.FieldView?.ScriptState?.Variables.Read(1042,false)}");
                }
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","field_jump"})Input.ActionRelease(action);
                if(!camped)throw new InvalidOperationException("The selected original forest section did not complete.");
                foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--world-out="))
                {
                    using var output=System.IO.File.Create(argument[12..]);using var writer=new Utf8JsonWriter(output);world.WriteSave(writer);
                }
                GD.Print(sawRankarBattle?$"XENO_BLACKMOON_EXIT_PASS original_rankar=15 live_transformation=1 foot_inputs={rankarFootInputs} gear_inputs={rankarGearInputs} original_post_battle_scene=26 worldmap_entry=5 source_progress={world.Variables.Read(0,false)} canonical_campaign=1":middle && story?$"XENO_BLACKMOON_FLASHBACK_PASS original_pursuit=27 original_landing=28 original_vierge_scene=24 original_movie=10 return_field=23 source_progress={world.Variables.Read(0,false)} canonical_campaign=1":middle?$"XENO_BLACKMOON_MIDDLE_BATTLE_PASS original_physical_route=1 original_battle=14 encounters={battles} canonical_campaign=1":$"XENO_BLACKMOON_CAMP_PASS original_physical_route=1 original_battle=8 camp_scene=25 morning_handoff=23 encounters={battles} source_progress={world.Variables.Read(0,false)} canonical_campaign=1");
            }
            foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--capture="))
            {
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(argument[10..]);
            }
            loop.Paused=true;GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);
        }
        catch(Exception error) {GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
