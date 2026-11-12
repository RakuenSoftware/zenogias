using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Enter the earned shelter, use Balthasar's conversation and shop, then leave normally.</summary>
public partial class ValidateCaveWorkshop : Node
{
    private static async System.Threading.Tasks.Task Press(Node parent,string prefix)
    {
        var pending=new Stack<Node>();pending.Push(parent);
        while(pending.TryPop(out var node))
        {
            if(node is Button button && button.Text.StartsWith(prefix,StringComparison.Ordinal) && !button.Disabled)
            {button.GrabFocus();await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);
                Input.ParseInputEvent(new InputEventKey {Keycode=Key.Enter,PhysicalKeycode=Key.Enter,Pressed=true});
                await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);
                Input.ParseInputEvent(new InputEventKey {Keycode=Key.Enter,PhysicalKeycode=Key.Enter,Pressed=false});
                await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);return;}
            foreach(var child in node.GetChildren())pending.Push(child);
        }
        throw new InvalidOperationException("No available workshop button: "+prefix);
    }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? worldPath=null,output=null,capture=null;bool openBarrier=false,repairVisit=false;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument=="--open-barrier")openBarrier=true;
                else if(argument=="--service")repairVisit=true;
                else if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--world-out="))output=argument[12..];
                else if(argument.StartsWith("--capture="))capture=argument[10..];
            }
            if(worldPath==null)throw new ArgumentException("Supply the earned shelter entrance campaign.");
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var world=loop.Campaign;var fei=world.Roster.Get(0);var bart=world.Roster.Get(3);
            if(world.Variables.Read(0,false)!=(repairVisit?52:openBarrier?51:48) || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=bart || fei.Mounted || bart.Mounted)throw new InvalidOperationException("The workshop requires the earned, dismounted Fei/Bart party.");
            if(openBarrier && (world.Variables.Read(192,false)&0x18)!=0x18)throw new InvalidOperationException("The barrier requires both earned sensor acknowledgements.");
            loop.ChangeField(71);int ticks=0,shopVisits=0,storyLines=0,quiet=0,barrierTicks=0;bool purchased=repairVisit,footVisited=repairVisit,serviced=false,done=false,barrierSeen=false,returnedToShelter=false,barrierSpeech=false;uint gold=world.Gold;
            string previous="";var path=new Queue<Vector3>();Vector3 last=Vector3.Inf;int stationary=0;
            for(int tick=0;tick<24000;tick++)
            {
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(loop.FieldId!=71)
                {
                    if(openBarrier)
                    {
                        if(loop.FieldId!=66)throw new InvalidOperationException("The Sand Barrier sequence reached another field.");
                        barrierSeen=true;
                        if(world.Variables.Read(0,false)==52 && (world.Variables.Read(192,false)&0x200)!=0 && returnedToShelter && barrierSpeech){done=true;break;}
                    }
                    else if(repairVisit)
                    {
                        if(!serviced || world.Variables.Read(0,false)!=52 || loop.FieldId!=66 || fei.Gear.Hp!=fei.Gear.MaxHp || bart.Gear.Hp!=bart.Gear.MaxHp || !ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(3),bart))throw new InvalidOperationException("The repair visit did not service both canonical Gears before leaving.");
                        done=true;break;
                    }
                    else
                    {
                        if(!purchased || !footVisited || world.Variables.Read(0,false)!=51 || loop.FieldId!=66 || shopVisits<1 || !ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(3),bart))throw new InvalidOperationException("The workshop skipped its original shop or canonical party handoff.");
                        done=true;break;
                    }
                }
                if(openBarrier && barrierSeen && loop.FieldId==71 && world.Variables.Read(0,false)==52)returnedToShelter=true;
                if(loop.Shop.IsOpen)
                {
                    if(!purchased || loop.Shop.State?.Catalog.Merchant!=1)throw new InvalidOperationException("The shelter opened the wrong character merchant.");
                    // The merchant's opening loses presses until the arc has unfolded.
                    for(int frame=0;loop.Shop.Opening && frame<600;frame++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    Input.ParseInputEvent(new InputEventKey {Keycode=Key.Escape,PhysicalKeycode=Key.Escape,Pressed=true});
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    Input.ParseInputEvent(new InputEventKey {Keycode=Key.Escape,PhysicalKeycode=Key.Escape,Pressed=false});
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                    if(openBarrier && barrierSeen && loop.FieldId==71 && world.Variables.Read(0,false)==52)returnedToShelter=true;
                if(loop.Shop.IsOpen)throw new InvalidOperationException("The character merchant did not accept its normal Cancel input.");
                    footVisited=true;path.Clear();quiet=0;continue;
                }
                if(loop.GearShop.IsOpen)
                {
                    shopVisits++;var shop=loop.GearShop.State!;
                    if(capture!=null)
                    {
                        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(capture);capture=null;
                    }
                    if(repairVisit && !serviced)
                    {
                        foreach(int pilotId in new[]{0,3})
                        {
                            if(shop.Pilot!.Id!=pilotId)await GearShopPlay.Pilot(this,loop.GearShop,pilotId);
                            var selected=shop.Pilot!.Gear;if(selected.Hp==selected.MaxHp && selected.Fuel==selected.MaxFuel)continue;
                            long serviceCost=selected.Fuel==selected.MaxFuel?0:Math.Max(1L,(selected.MaxFuel-selected.Fuel)/100)*10;uint beforeService=world.Gold;
                            await GearShopPlay.Refuel(this,loop.GearShop);
                            if(selected.Hp!=selected.MaxHp || selected.Fuel!=selected.MaxFuel || world.Gold!=beforeService-serviceCost)throw new InvalidOperationException("The repair visit did not restore the selected canonical Gear at its original price.");
                        }
                        serviced=true;GD.Print($"CAVE_WORKSHOP_SERVICE fei={fei.Gear.Hp}/{fei.Gear.Fuel} bart={bart.Gear.Hp}/{bart.Gear.Fuel} gold={world.Gold}");
                    }
                    if(!purchased)
                    {
                        if(shop.Pilot!=fei)await GearShopPlay.Pilot(this,loop.GearShop,0);
                        var gear=fei.Gear;long cost=shop.Price(GearPartKind.Engine,5)-shop.TradeIn(GearPartKind.Engine);
                        await GearShopPlay.Get(this,loop.GearShop,GearPartKind.Engine,5);
                        if(gear.EngineId!=5 || gear.EngineOutput!=6 || world.Gold!=gold-cost || !ReferenceEquals(fei.Gear,gear))throw new InvalidOperationException("The conversation's Gear merchant failed its actual engine upgrade.");
                        long armourCost=shop.Price(GearPartKind.Armour,6)-shop.TradeIn(GearPartKind.Armour);uint beforeArmour=world.Gold;
                        await GearShopPlay.Get(this,loop.GearShop,GearPartKind.Armour,6);
                        if(gear.ArmourId!=6 || gear.Armour!=60 || world.Gold!=beforeArmour-armourCost)throw new InvalidOperationException("The Gear merchant failed the original armour upgrade and canonical defence recalculation.");
                        foreach(int pilotId in new[]{0,3})
                        {
                            if(shop.Pilot!.Id!=pilotId)await GearShopPlay.Pilot(this,loop.GearShop,pilotId);
                            var selected=shop.Pilot!.Gear;long serviceCost=selected.Fuel==selected.MaxFuel?0:Math.Max(1L,(selected.MaxFuel-selected.Fuel)/100)*10;uint beforeService=world.Gold;
                            await GearShopPlay.Refuel(this,loop.GearShop);
                            if(selected.Hp!=selected.MaxHp || selected.Fuel!=selected.MaxFuel || world.Gold!=beforeService-serviceCost)throw new InvalidOperationException("The original Gear servicing price or resources did not reach the selected canonical pilot.");
                        }
                        purchased=true;GD.Print($"CAVE_WORKSHOP_PURCHASE engine={gear.EngineId} output={gear.EngineOutput} cost={cost} gold={world.Gold}");
                    }
                    await GearShopPlay.Leave(this,loop.GearShop);path.Clear();quiet=0;continue;
                }
                if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;}
                var view=loop.FieldView!;var field=view.Field;field.SetPhysicsProcess(false);GetNode<SceneManager>("/root/SceneManager").RestorePresentationPoses();
                foreach(var dialogue in field.Dialogues.Values)
                {
                    string text=dialogue.Label.Text;barrierSpeech|=text.Contains("sand barrier");if(text!=previous){previous=text;storyLines++;GD.Print($"CAVE_WORKSHOP_DIALOGUE {text.Replace('\n',' ').Substring(0,Math.Min(text.Length,80))}");}
                }
                if(field.DialogueChoices.TryGetValue("3",out var choice) && field.Dialogues.TryGetValue("3",out var menu))
                {
                    int selected=menu.Label.Text.Contains("Got any parts")?2:menu.Label.Text.Contains("Sell us Gear parts")?3:menu.Label.Text.Contains("For Gear") || menu.Label.Text.Contains("Parts for Gears")?(purchased && (!repairVisit || serviced)?3:2):choice.Selected;
                    if(choice.Selected!=selected)field.SelectDialogue(choice.Selected<selected?1:-1);
                }
                if(openBarrier && loop.FieldId==66 && world.Variables.Read(0,false)==51 && ++barrierTicks==180 && capture!=null)
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(capture);capture=null;
                }
                field.AdvanceDialogue();
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","field_jump"})Input.ActionRelease(action);
                if(!field.ControlEnabled || field.Dialogues.Count>0){path.Clear();stationary=0;quiet=0;}
                bool leaveShelter=repairVisit?serviced:openBarrier?returnedToShelter:purchased && footVisited;
                if(loop.FieldId==71 && field.ControlEnabled && field.Dialogues.Count==0)
                {
                    quiet++;
                    var player=field.Actors[field.PlayerId];var surface=field.WalkLayer!;
                    if(path.Count==0)
                    {
                        var target=leaveShelter?new Vector3(0,0,26):field.Actors["3"].Position+new Vector3(0,0,1.2f);
                        var end=field.SurfacePosition(target,-1,surface,new(Class:field.MovementClasses.Player,AllowUphill:true));
                        if(!end.Ok || field.PlayerTriangle<0)throw new InvalidOperationException($"No workshop destination surface: player={player.Position}, target={target}.");
                        var previousTriangle=new int[surface.Triangles.Length];Array.Fill(previousTriangle,-1);int from=field.PlayerTriangle;previousTriangle[from]=from;var search=new Queue<int>();search.Enqueue(from);
                        while(search.TryDequeue(out int current) && previousTriangle[end.Triangle]<0)foreach(int next in surface.Triangles[current].Neighbours)
                        {
                            if(next<0 || previousTriangle[next]>=0 || !surface.Triangles[next].Walkable || (surface.Triangles[next].BlockedClasses&field.MovementClasses.Player)!=0 || RouteNavigator.Slides(surface,next))continue; // Sliding surfaces cannot be walked.
                            var tri=surface.Triangles[next];var center=(surface.Vertices[tri.Vertices[0]]+surface.Vertices[tri.Vertices[1]]+surface.Vertices[tri.Vertices[2]])/3;bool occupied=false;
                            foreach(var obstacle in field.ActorBounds)if(obstacle.Key!=field.PlayerId && obstacle.Key!="3" && field.ActorPhysics.GetValueOrDefault(obstacle.Key)?.Collision==true)
                            {
                                var position=field.Actors[obstacle.Key].Position;float radius=obstacle.Value.Radius??.5f;
                                if(new Vector2(center.X-position.X,center.Z-position.Z).Length()<radius+.1f){occupied=true;break;}
                            }
                            if(occupied)continue;previousTriangle[next]=current;search.Enqueue(next);
                        }
                        if(previousTriangle[end.Triangle]<0)throw new InvalidOperationException("Workshop destination disconnected.");
                        var route=new List<int>();for(int at=end.Triangle;at!=from;at=previousTriangle[at])route.Add(at);route.Reverse();int lastTriangle=from;
                        foreach(int at in route){var tri=surface.Triangles[lastTriangle];int edge=Array.IndexOf(tri.Neighbours,at);path.Enqueue((surface.Vertices[tri.Vertices[edge]]+surface.Vertices[tri.Vertices[(edge+1)%3]])/2);lastTriangle=at;}
                        path.Enqueue(end.Position);GD.Print($"CAVE_WORKSHOP_WALK player={player.Position} target={target} npc={field.Actors["3"].Position}");
                    }
                    while(path.Count>1 && new Vector2(path.Peek().X-player.Position.X,path.Peek().Z-player.Position.Z).Length()<.35f)path.Dequeue();
                    var aim=path.Peek()-player.Position;aim.Y=0;if(!leaveShelter && path.Count==1)aim=field.Actors["3"].Position-player.Position;aim=aim.Normalized();
                    Vector2 selected=default;float best=float.NegativeInfinity;
                    for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                    {
                        if(x==0 && y==0)continue;var direction=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;direction.Y=0;direction=direction.Normalized();
                        var candidate=field.SurfacePosition(player.Position+direction*(field.MovementSpeed/(float)field.PresentationHz),field.PlayerTriangle,surface,new(Class:field.MovementClasses.Player,AllowUphill:field.PlayerJump.Active || surface.Triangles[field.PlayerTriangle].JumpUpHill));
                        if(!candidate.Ok || RouteNavigator.Slides(surface,candidate.Triangle) && !RouteNavigator.Slides(surface,field.PlayerTriangle))continue;float score=direction.Dot(aim);
                        if(score>best){best=score;selected=new(x,y);}
                    }
                    if(selected.X!=0)Input.ActionPress(selected.X>0?"ui_right":"ui_left");if(selected.Y!=0)Input.ActionPress(selected.Y>0?"ui_down":"ui_up");field._PhysicsProcess(0);
                    if(!leaveShelter && player.Position.DistanceTo(field.Actors["3"].Position+field.ActorInteractionOffsets.GetValueOrDefault("3"))<(field.ActorBounds.GetValueOrDefault("3")?.Radius??.35f)+.85f)field.RequestInteraction();
                    stationary=player.Position.DistanceTo(last)<.005f?stationary+1:0;last=player.Position;
                    if(quiet>1800 || stationary>240)throw new InvalidOperationException($"Workshop movement stalled: player={player.Position}, target={path.Peek()}, end_count={path.Count}, npc={field.Actors["3"].Position}, heading={field.ActorHeadings.GetValueOrDefault(field.PlayerId)}, player_triangle={field.PlayerTriangle}.");
                }
                loop._PhysicsProcess(1d/loop.SceneTickHz);ticks++;if(ticks%600==0)GD.Print($"CAVE_WORKSHOP_STEP ticks={ticks} control={field.ControlEnabled} dialogues={field.Dialogues.Count} vars192={world.Variables.Read(192,false):x} player={field.Actors.GetValueOrDefault(field.PlayerId)?.Position} npc={field.Actors["3"].Position}");
                if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if(!done)throw new InvalidOperationException("The workshop did not reach its original exit.");
            if(output!=null){using var stream=System.IO.File.Create(output);using var writer=new Utf8JsonWriter(stream);world.WriteSave(writer);}
            if(openBarrier)
            {
                if(!ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(3),bart) || storyLines<10)throw new InvalidOperationException("The barrier sequence skipped the original Balthasar story or replaced its party.");
                GD.Print($"XENO_CAVE_BARRIER_PASS story_lines={storyLines} canonical_roster=1 source_progress={world.Variables.Read(0,false)} original_barrier_cutscene=1 shelter_return=1 original_exit=66");GetTree().Quit();return;
            }
            if(repairVisit){GD.Print($"XENO_CAVE_SERVICE_PASS shop_visits={shopVisits} serviced_pilots=2 canonical_roster=1 source_progress={world.Variables.Read(0,false)} original_exit=66");GetTree().Quit();return;}
            GD.Print($"XENO_CAVE_WORKSHOP_PASS shop_visits={shopVisits} story_lines={storyLines} canonical_roster=1 engine_purchase=1 serviced_pilots=2 character_shop=1 keyboard_input=1 original_exit=66");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
