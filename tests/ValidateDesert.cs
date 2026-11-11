using Godot;
using System;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Walk the desert from the earned Dazil departure and fight natural encounters.</summary>
public partial class ValidateDesert : Node
{
    /// <summary>The next learned on-foot technique 0/1 not yet cast that Fei can afford (1, the healing Chi, first), or -1.</summary>
    static int WantedTechnique(Xeno.Combat.BattleEncounter encounter,CharacterState fei,int cast,bool waitForBoth)
    {
        // Beside --deathblows, wait until both are learned so the earlier battles play exactly as the Deathblow run.
        if(waitForBoth && (fei.Abilities1&0xc000)!=0xc000)return -1;
        for(int ability=1;ability>=0;ability--)if((cast&(1<<ability))==0 && (fei.Abilities1&(0x8000>>ability))!=0 && encounter.Techniques.Length==16 && encounter.Techniques[ability] is { } technique && fei.Ep>=technique.Cost)return ability;
        return -1;
    }

    /// <summary>The attack-page button that continues a learned Deathblow row 0 (1 AP, X) or 1 (1 AP, 1 AP, X), or 0.</summary>
    static int DeathblowButton(Xeno.Combat.BattleEncounter encounter,CharacterState fei,int played)
    {
        var state=encounter.State;
        for(int row=0;row<2;row++)
        {
            if((played&(1<<row))!=0 || (fei.Abilities0&(0x8000>>row))==0)continue;
            int ones=row+1;
            for(int index=0;index<state.InputCount;index++)if(index>=ones || state.InputCodes[index]!=2)return 0;
            if(state.InputCount==0 && state.RemainingAp<ones+3)continue;
            return state.InputCount<ones?0x80:0x20;
        }
        return 0;
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? worldPath=null,output=null,capture=null;int required=1;bool story=false,resumeFlyover=false,bikes=false,resumeBikes=false,running=false,trace=false,ambush=false,resumeAmbush=false,grahf=false,resumeGrahf=false,chi=false,expectDefeat=false,deathblows=false;bool deathblowDefeat=false,techniques=false;bool deathblowTechnique=false;int techniquesCast=0,deathblowsPlayed=0,deathblowStart=-1,deathblowRow=-1,deathblowCaptures=0,deathblowInputs=0;
            foreach(string arg in OS.GetCmdlineUserArgs())
            {
                if(arg=="--grahf"){grahf=true;ambush=true;bikes=true;story=true;}
                else if(arg=="--resume-grahf"){resumeGrahf=true;grahf=true;ambush=true;bikes=true;story=true;}
                else if(arg=="--resume-ambush"){resumeAmbush=true;ambush=true;bikes=true;story=true;}
                else if(arg=="--run")running=true;
                else if(arg=="--trace")trace=true;
                else if(arg=="--chi")chi=true;
                else if(arg=="--techniques")techniques=true; // Cast each learned on-foot technique 0/1 from the menu and capture it.
                else if(arg=="--deathblows")deathblows=true; // Play each learned on-foot Deathblow row 0/1 with its button pattern and capture it.
                else if(arg=="--expect-defeat")expectDefeat=true;
                else if(arg=="--ambush"){ambush=true;bikes=true;story=true;}
                else if(arg=="--bikes"){bikes=true;story=true;}
                else if(arg=="--resume-bikes"){bikes=true;story=true;resumeBikes=true;}
                else if(arg=="--resume-flyover"){resumeFlyover=true;story=true;}
                else if(arg=="--story")story=true;
                else if(arg.StartsWith("--assets-root=")){assets.RootPath=arg[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(arg.StartsWith("--world="))worldPath=arg[8..];
                else if(arg.StartsWith("--world-out="))output=arg[12..];
                else if(arg.StartsWith("--capture="))capture=arg[10..];
                else if(arg.StartsWith("--battles="))required=int.Parse(arg[10..]);
                else if(arg.StartsWith("--assets="))
                {
                    string file=arg[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            }
            if(worldPath==null || required<1)throw new ArgumentException("Supply the earned Dazil departure and a positive encounter count.");
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var world=loop.Campaign;var fei=world.Roster.Get(0);var citan=world.Roster.Get(2);
            if(world.Variables.Read(0,false)!=39 || world.Roster.Active.Count!=(resumeAmbush || resumeGrahf?2:1) || world.Roster.Active[0]!=fei || !resumeAmbush && !resumeGrahf && fei.Mounted)throw new InvalidOperationException("The desert requires the actual solo Fei departure.");
            loop.ChangeField(resumeGrahf?55:resumeAmbush?54:resumeBikes?50:resumeFlyover?49:53,0);int escapes=0;Xeno.Combat.BattleState? lastBattle=null;int wins=0,goal=0,settled=0,inputs=0,healingInputs=0,consumed=0;long previousHp=fei.Hp,previousQuantity=world.Inventory.Quantity(1);bool fighting=false,captured=false,capturedItems=false,capturedEffect=false,completed=false,sawFlyover=false;int flyoverTicks=0,bikeTicks=0,grahfTicks=0;bool sawBikes=false,ambushVictory=false,capturedGear=false;int gearInputs=0,techniqueCasts=0;long lastGearTicket=-1,previousEp=fei.Ep;
            Vector3[] goals=[new(0,0,0),new(15,0,10),new(-15,0,10),new(-15,0,-10),new(15,0,-10)];
            var formations=new System.Collections.Generic.HashSet<int>();
            for(int tick=0;tick<90000;tick++)
            {
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","ui_cancel"})Input.ActionRelease(action);
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(expectDefeat && loop.Campaign==null && loop.FieldId<0)
                {
                    if(fei.Gear.Hp!=0 || gearInputs==0 || techniqueCasts!=0)throw new InvalidOperationException("The expected defeat did not retire the actual player Gear battle.");
                    completed=true;GD.Print($"XENO_DESERT_GEAR_DEFEAT_PASS gear_inputs={gearInputs} canonical_gear_hp={fei.Gear.Hp} source_title_return=1");break;
                }
                if(ambush && loop.FieldId==(grahf?63:55) && loop.NativeBattle==null && world.Battle==null)
                {
                    if(!ambushVictory || gearInputs==0 || fei.Gear.Hp<=0 || (grahf?techniqueCasts==0:fei.Gear.Fuel>=fei.Gear.MaxFuel))throw new InvalidOperationException("The ambush handoff has no player-controlled Gear victory.");
                    completed=true;wins++;GD.Print($"XENO_DESERT_{(grahf?"GRAHF":"AMBUSH")}_PASS original_formation={(grahf?1:0)} gear_inputs={gearInputs} technique_casts={techniqueCasts} pilot_ep={fei.Ep} source_progress={world.Variables.Read(0,false)} canonical_roster=1");break;
                }
                if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;}
                var view=loop.FieldView!;var field=view.Field;field.SetPhysicsProcess(false);field.AdvanceDialogue();
                if(!ReferenceEquals(loop.Campaign,world) || !ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(2),citan))throw new InvalidOperationException("Desert combat replaced canonical campaign records.");
                if(loop.NativeBattle is { } battle)
                {
                    if(!(ambush && (battle.Field==54 && battle.Formation==0 || grahf && battle.Field==55 && battle.Formation==1)) && (battle.Field!=53 || battle.Formation is <0 or >3))throw new InvalidOperationException("The desert selected another encounter family.");
                    if(!fighting){fighting=true;formations.Add(battle.Formation);GD.Print($"DESERT_BATTLE formation={battle.Formation} hp={fei.Hp}");}
                    if(view.Encounter is { } encounter)
                    {
                        if(battle.Field is 54 or 55)
                        {
                            ambushVictory|=encounter.State.Phase==Xeno.Combat.BattlePhase.Victory;
                            if(capture!=null && encounter.PlayerCanAct && !capturedGear){await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var drawing=GetViewport().GetTexture().GetImage();drawing.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)drawing.LinearToSrgb();drawing.SavePng(System.IO.Path.ChangeExtension(capture,"gear.png"));capturedGear=true;}
                        }
                        if(deathblows || techniques)
                        {
                            var playback=encounter.State.Queue.Playback;
                            bool drawing=playback.AwaitingPlayback && playback.Current.Kind==Xeno.Combat.BattleActionKind.Attack && (deathblows && playback.Current.Animation is 7 or 8 || techniques && playback.Current.Animation is 22 or 23) && encounter.State.Queue.Actor?.Slot==0;bool cast=deathblowStart>=0?deathblowTechnique:drawing && playback.Current.Animation>=22;string label=cast?"technique":"deathblow";
                            if(drawing && deathblowStart<0){deathblowStart=tick;deathblowTechnique=cast;deathblowRow=playback.Current.Animation-(cast?22:7);GD.Print($"DESERT_{label.ToUpperInvariant()}_START row={deathblowRow} effects_learned={fei.Abilities1:x} ep={fei.Ep} record={playback.Current.DamageRecord} target={playback.Current.Target} learned={fei.Abilities0:x} codes={string.Join(',',encounter.State.InputCodes[..encounter.State.InputCount])}");}
                            if(deathblowStart>=0)
                            {
                                int age=tick-deathblowStart;
                                if(capture!=null && age is 4 or 20 or 40 or 60 or 90 or 120 or 160 or 220)
                                {
                                    var camera=view.Field.Camera;GD.Print($"DESERT_{label.ToUpperInvariant()}_VIEW row={deathblowRow} tick={age} eye={camera.GlobalPosition} forward={-camera.GlobalBasis.Z} fov={camera.Fov} effects={view.ScriptState!.Effects.Active}");
                                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(System.IO.Path.ChangeExtension(capture,$"{label}{deathblowRow}-{age}.png"));deathblowCaptures++;
                                }
                                if(!drawing){if(cast)techniquesCast|=1<<deathblowRow;else deathblowsPlayed|=1<<deathblowRow;GD.Print($"DESERT_{label.ToUpperInvariant()}_DONE row={deathblowRow} ticks={age} enemy_hp={encounter.State[3].Hp}");deathblowStart=-1;}
                            }
                        }
                        lastBattle=encounter.State;
                        // Both rows verified: a later defeat (no healing left) ends the check without a save.
                        if((!deathblows || deathblowsPlayed==3) && (!techniques || techniquesCast==3) && (deathblows || techniques) && deathblowStart<0 && encounter.State.Phase==Xeno.Combat.BattlePhase.Defeat){completed=true;deathblowDefeat=true;output=null;break;}
                        if(!expectDefeat && encounter.State.Phase==Xeno.Combat.BattlePhase.Defeat)throw new InvalidOperationException("Fei was defeated in the natural desert encounter.");
                        if(capture!=null && !captured && encounter.PlayerCanAct)
                        {
                            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(capture);captured=true;
                        }
                        long quantity=world.Inventory.Quantity(1);
                        if(quantity<previousQuantity)
                        {
                            if(previousQuantity-quantity!=1 || fei.Hp<=previousHp)throw new InvalidOperationException("The Aquasol transaction failed to consume one item and heal the canonical Fei.");
                            consumed++;GD.Print($"DESERT_HEAL consumed={consumed} hp_before={previousHp} hp_after={fei.Hp} remaining={quantity}");
                        }
                        previousQuantity=quantity;previousHp=fei.Hp;
                        if(fei.Ep<previousEp)
                        {
                            if(previousEp-fei.Ep!=2 || encounter.State.Selection.Kind!=Xeno.Combat.BattleSelectionKind.Techniques)throw new InvalidOperationException("The confirmed technique did not spend exactly two canonical pilot EP.");
                            techniqueCasts++;GD.Print($"DESERT_TECHNIQUE casts={techniqueCasts} ep={fei.Ep} enemy_hp={encounter.State[3].Hp}");
                        }
                        previousEp=fei.Ep;
                        bool itemList=encounter.State.Selection.Stage==Xeno.Combat.BattleSelectionStage.List;
                        bool itemEffect=encounter.State.Selection.Stage==Xeno.Combat.BattleSelectionStage.Committed && view.ScriptState!.Effects.Active>5;
                        if(capture!=null && (itemList && !capturedItems || itemEffect && !capturedEffect))
                        {
                            string suffix=encounter.State.Selection.Kind==Xeno.Combat.BattleSelectionKind.Techniques?(itemList?"techniques":"ether"):itemList?"items":"healing";
                            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(capture)!,System.IO.Path.GetFileNameWithoutExtension(capture)+"-"+suffix+".png"));
                            if(itemList)capturedItems=true;else capturedEffect=true;
                        }
                        int buttons=0;
                        if((tick&1)==0 && encounter.PlayerCanAct)
                        {
                            var items=encounter.State.Items;var selection=encounter.State.Selection;
                            if(selection.Stage==Xeno.Combat.BattleSelectionStage.Targeting){buttons=0x20;healingInputs++;}
                            else if(selection.Stage==Xeno.Combat.BattleSelectionStage.List)
                            {
                                if(selection.Kind==Xeno.Combat.BattleSelectionKind.Techniques){int wanted=techniques?WantedTechnique(encounter,fei,techniquesCast,deathblows):-1;int selected=selection.Scroll*2+selection.Cursor;buttons=wanted<0 || selected==wanted?0x20:selected<wanted?0x2000:0x8000;}
                                else
                                {
                                int target=Array.IndexOf(items.Order,1);if(target<0)throw new InvalidOperationException("The actual Aquasol stack was absent from the item menu.");
                                int selected=selection.Scroll*2+selection.Cursor;buttons=selected==target?0x20:selected<target?0x2000:0x8000;healingInputs++;
                                }
                            }
                            else if((story || (deathblows || techniques) && (!deathblows || deathblowsPlayed==3) && (!techniques || techniquesCast==3)) && !expectDefeat && battle.Field==53 && !fei.Mounted && world.Inventory.Quantity(1)==0 && fei.Hp<=fei.MaxHp/2 && !encounter.State.Controls.AttackPage)
                                buttons=encounter.State.Controls.EscapeCommand?0x20:0x8000; // Out of healing on the long walk: use the original Escape command.
                            else if((!expectDefeat && (chi && techniqueCasts==0 || techniques && WantedTechnique(encounter,fei,techniquesCast,deathblows)>=0 || grahf && battle.Field==55 && battle.Formation==1)) && !encounter.State.Controls.AttackPage)buttons=encounter.State.Controls.TechniqueCommand?0x20:0x1000;
                            else if(!fei.Mounted && encounter.State.Controls.ItemsEnabled && fei.Hp<=fei.MaxHp/2 && world.Inventory.Quantity(1)>0 && !encounter.State.Controls.AttackPage)
                            {buttons=encounter.State.Controls.ItemCommand?0x20:0x4000;healingInputs++;}
                            else if(deathblows && !fei.Mounted && encounter.State.Controls.AttackPage && DeathblowButton(encounter,fei,deathblowsPlayed) is int strike and >0){buttons=strike;deathblowInputs++;}
                            else buttons=encounter.State.Controls.AttackPage && fei.Mounted?0x20:encounter.State.Controls.AttackPage?(encounter.State.RemainingAp>=3?0x20:encounter.State.RemainingAp>=2?0x10:0x80):0x20;
                            inputs++;if(battle.Field is 54 or 55)gearInputs++;
                        }
                        else if(tick%10==0 && encounter.State.Phase==Xeno.Combat.BattlePhase.Victory)buttons=0x20;
                        view.SetSourceInput(buttons);
                        if(tick%1200==0)GD.Print($"DESERT_COMBAT tick={tick} phase={encounter.State.Phase} hp={fei.Hp} gear_hp={fei.Gear.Hp} fuel={fei.Gear.Fuel} enemy_hp={encounter.State[3].Hp} menu={encounter.State.Controls.Menu} effects={view.ScriptState!.Effects.Active}");
                        if(trace && view.ScriptState!.Cinematic is { } cinematic && (tick%1200==0 || cinematic.GearTicket!=lastGearTicket))for(int gear=0;gear<cinematic.Gears.Length;gear++){var controller=cinematic.Gears[gear];if(controller!=null)GD.Print($"DESERT_GEAR slot={gear} owner={controller.Owner} generation={controller.Generation} initialized={controller.Initialized} done={controller.Done} ticket={controller.Ticket} completed={controller.CompletedTicket}");}
                        if(trace && (tick%1200==0 || view.ScriptState!.Cinematic?.GearTicket!=lastGearTicket)){lastGearTicket=view.ScriptState!.Cinematic?.GearTicket??lastGearTicket;var queue=encounter.State.Queue;GD.Print($"DESERT_QUEUE requested={queue.Requested} completed={queue.Completed} program={queue.Program} expected={queue.ExpectedProgram} awaiting={queue.Playback.AwaitingPlayback}");for(int slot=0;slot<view.ScriptProgramNames.Count;slot++){var status=view.ScriptEvents!.Status(slot);if(status is Wol.Engine.Flow.FlowStatus.Running or Wol.Engine.Flow.FlowStatus.AwaitingPresentation or Wol.Engine.Flow.FlowStatus.AwaitingSignal)GD.Print($"DESERT_FLOW {view.ScriptProgramNames[slot]} {status} instruction={view.ScriptEvents.Instruction(slot)}");}}
                    }
                }
                else
                {
                    if(loop.FieldId!=53 && (!story || loop.FieldId!=49 && (!bikes || loop.FieldId is not (50 or 54) && !(grahf && loop.FieldId==55))))throw new InvalidOperationException("The desert walk reached another scene: "+loop.FieldId);
                    if(bikes && !ambush && loop.FieldId==54){completed=true;GD.Print($"XENO_DESERT_BIKES_PASS original_field=50 original_handoff=54 source_progress={world.Variables.Read(0,false)} battles={wins} canonical_party=1");break;}
                    if(loop.FieldId==55)
                    {
                        grahfTicks++;
                        if(capture!=null && grahfTicks is 120 or 360 or 720 or 1200 or 1800)
                        {
                            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(System.IO.Path.ChangeExtension(capture,$"grahf-{grahfTicks}.png"));
                        }
                    }
                    if(loop.FieldId==50)
                    {
                        if(!sawBikes){sawBikes=true;GD.Print("DESERT_BIKES_ENTER original_boundary=1");}bikeTicks++;
                        if(capture!=null && bikeTicks is 120 or 360 or 720 or 1200)
                        {
                            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(capture)!,System.IO.Path.GetFileNameWithoutExtension(capture)+"-bikes-"+bikeTicks+".png"));
                        }
                    }
                    if(loop.FieldId==49)
                    {
                        if(!sawFlyover){sawFlyover=true;GD.Print("DESERT_FLYOVER_ENTER original_boundary=1");}
                        flyoverTicks++;
                        if(flyoverTicks is 60 or 180 or 360 or 600 or 900 or 1200)GD.Print($"DESERT_FLYOVER_VIEW tick={flyoverTicks} camera={field.Camera.Position} rotation={field.Camera.Rotation} fov={field.Camera.Fov} far={field.Camera.Far}");
                        if(capture!=null && flyoverTicks is 60 or 180 or 360 or 600 or 900 or 1200)
                        {
                            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var picture=GetViewport().GetTexture().GetImage();picture.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)picture.LinearToSrgb();picture.SavePng(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(capture)!,System.IO.Path.GetFileNameWithoutExtension(capture)+"-flyover-"+flyoverTicks+".png"));
                        }
                    }
                    if(fighting){fighting=false;settled=0;if(lastBattle?.Phase==Xeno.Combat.BattlePhase.Escaped){escapes++;GD.Print($"DESERT_ESCAPE escapes={escapes} hp={fei.Hp}");}else if(lastBattle?.Phase==Xeno.Combat.BattlePhase.Victory){wins++;GD.Print($"DESERT_VICTORY wins={wins} hp={fei.Hp} inputs={inputs}");}else throw new InvalidOperationException("A desert battle retired without an earned victory or escape.");}
                    settled=field.ControlEnabled && field.Dialogues.Count==0 && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length?settled+1:0;
                    if(settled>60 && (story?!bikes && sawFlyover && loop.FieldId==53 && (world.Variables.Read(386,false)&2)!=0:deathblows || techniques?(!deathblows || deathblowsPlayed==3) && (!techniques || techniquesCast==3):wins>=required)){completed=true;break;}
                    if(settled>60 && loop.FieldId==53)
                    {
                        if(running)Input.ActionPress("ui_cancel");
                        var player=field.Actors[field.PlayerId];var delta=(story?new Vector3(0,0,45):goals[goal])-player.Position;delta.Y=0;
                        if(!story && delta.Length()<.5f){goal=goal==goals.Length-1?1:goal+1;delta=goals[goal]-player.Position;delta.Y=0;}
                        Vector2 axis=default;float best=float.NegativeInfinity;
                        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                        {
                            if(x==0 && y==0)continue;var travel=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;travel.Y=0;travel=travel.Normalized();
                            var candidate=field.SurfacePosition(player.Position+travel*(field.MovementSpeed/(float)field.PresentationHz),field.PlayerTriangle,field.WalkLayer,new(Class:field.MovementClasses.Player,AllowUphill:field.WalkLayer!.Triangles[field.PlayerTriangle].JumpUpHill));
                            if(!candidate.Ok)continue;float score=(candidate.Position-player.Position).Dot(delta.Normalized());if(score>best){best=score;axis=new(x,y);}
                        }
                        if(axis.X!=0)Input.ActionPress(axis.X>0?"ui_right":"ui_left");if(axis.Y!=0)Input.ActionPress(axis.Y>0?"ui_down":"ui_up");field._PhysicsProcess(0);
                    }
                    if(tick%1200==0)GD.Print($"DESERT_WALK tick={tick} field={loop.FieldId} player={field.PlayerId} settled={settled} goal={goal}");
                }
                loop._PhysicsProcess(1d/loop.SceneTickHz);if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","ui_cancel"})Input.ActionRelease(action);
            if(!completed || !story && inputs==0 || (!bikes && world.Roster.Active.Count!=1) || world.Roster.Active[0]!=fei)throw new InvalidOperationException("The desert route did not retain its canonical party.");
            if(chi && techniqueCasts==0)throw new InvalidOperationException("The on-foot playthrough never confirmed Raijin.");
            if(techniques)GD.Print($"XENO_DESERT_TECHNIQUES_PASS cast={techniquesCast} learned={fei.Abilities1:x} casts={techniqueCasts} captures={deathblowCaptures} victories={wins} after={(deathblowDefeat?"defeat":"field")} canonical_party=1");
            if(deathblows)GD.Print($"XENO_DESERT_DEATHBLOWS_PASS rows_played={deathblowsPlayed} learned={fei.Abilities0:x} button_inputs={deathblowInputs} captures={deathblowCaptures} victories={wins} after={(deathblowDefeat?"defeat":"field")} canonical_party=1");
            if(output!=null){using var stream=System.IO.File.Create(output);using var writer=new Utf8JsonWriter(stream);world.WriteSave(writer);}
            if(story && !bikes)GD.Print($"XENO_DESERT_FLYOVER_PASS source_progress={world.Variables.Read(0,false)} source_flags={world.Variables.Read(386,false)} original_field=49 returned_field=53 victories={wins} canonical_party=1");
            GD.Print($"XENO_DESERT_BATTLES_PASS victories={wins} formations={string.Join(',',formations)} player_inputs={inputs} healing_inputs={healingInputs} items_consumed={consumed} source_progress={world.Variables.Read(0,false)} canonical_party=1");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
