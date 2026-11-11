using Godot;
using System;
using System.Linq;
using System.Text.Json;
using Wol.Engine;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Exercise the original transport scenes, conversations and chronological handoffs.</summary>
public partial class ValidateTransport:Node
{
    private long reportedAttack=-1;
    private string[] gearPurchases=[];
    private static async System.Threading.Tasks.Task PressButton(Node parent,string prefix)
    {
        var pending=new System.Collections.Generic.Stack<Node>();pending.Push(parent);
        while(pending.TryPop(out var node))
        {
            if(node is Button button && button.Text.StartsWith(prefix,StringComparison.Ordinal) && !button.Disabled && button.IsVisibleInTree())
            {
                button.GrabFocus();await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);
                Input.ParseInputEvent(new InputEventKey {Keycode=Key.Enter,PhysicalKeycode=Key.Enter,Pressed=true});await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);
                Input.ParseInputEvent(new InputEventKey {Keycode=Key.Enter,PhysicalKeycode=Key.Enter,Pressed=false});await parent.ToSignal(parent.GetTree(),SceneTree.SignalName.ProcessFrame);return;
            }
            foreach(var child in node.GetChildren())pending.Push(child);
        }
        throw new InvalidOperationException("No available button: "+prefix);
    }
    /// <summary>Gear commands a player would choose from visible state: Bart keeps Wild Smile on the enemy Gear, each pilot
    /// builds one attack level with a basic attack, spends it on the strongest learned Deathblow, and Charges when fuel runs short.</summary>
    internal static int GearCommand(Xeno.Combat.BattleEncounter encounter)
    {
        var state=encounter.State;var selection=state.Selection;var actor=state[state.Cycle.Slot];var pilot=actor.Character;long fuel=pilot.Gear.Fuel;var table=encounter.GearAttacks;
        if(selection.Stage is Xeno.Combat.BattleSelectionStage.Targeting or Xeno.Combat.BattleSelectionStage.List)return 0x20;
        var controls=state.Controls;int opening=0;
        for(int tier=Math.Min(state.GearTurnLevel,3);tier>=1 && opening==0 && table.Length==15;tier--)
            for(int strength=3;strength>=1;strength--)
            {
                int record=3+(tier-1)*3+strength-1;
                if((pilot.Abilities2&(0x8000>>record))!=0 && table[record].Installed && fuel>=table[tier-1].Fuel+table[record].Fuel){opening=tier;break;}
            }
        if(controls.AttackPage)
        {
            if(state.GearStep!=0)
            {
                for(int strength=3;strength>=1;strength--){int record=encounter.GearRecord(strength);if(record>=0 && fuel>=table[record].Fuel)return strength==3?0x20:strength==2?0x10:0x80;}
                return 0x40;
            }
            if(opening!=0)return opening==3?0x20:opening==2?0x10:0x80;
            return fuel>=table[2].Fuel?0x20:fuel>=table[1].Fuel?0x10:fuel>=table[0].Fuel?0x80:0x40;
        }
        Xeno.Combat.BattleParticipant? enemy=null;for(int slot=3;slot<Xeno.Combat.BattleState.SlotCount;slot++)if(state[slot].Filled && state[slot].Hp>0 && state[slot].Mounted){enemy=state[slot];break;}
        if(pilot.Id==3 && enemy!=null && (enemy.Character.Gear.Status7c&0x10)==0 && encounter.TechniqueAvailable(0))return controls.TechniqueCommand?0x20:controls.AttackCommand?0x1000:0x2000;
        if(fuel<table[0].Fuel+table[3].Fuel)return controls.GuardCommand?0x20:controls.AttackCommand?0x8000:0x2000;
        return controls.AttackCommand?0x20:0x2000;
    }
    /// <summary>A talk goal with an explicit reach (<actor>!..@r) that the player already stands within: it talks from there
    /// (across a counter) instead of walking to the person.</summary>
    private static bool CounterTalk(FieldScene field,string goal)
    {
        if(!goal.Contains('!') || !goal.Contains('@'))return false;
        string person=goal[..goal.IndexOf('!')];float reach=float.Parse(goal[(goal.IndexOf('@')+1)..],System.Globalization.CultureInfo.InvariantCulture);
        var offset=field.Actors[person].Position+field.ActorInteractionOffsets.GetValueOrDefault(person)-field.Actors[field.PlayerId].Position;offset.Y=0;
        return offset.Length()<reach;
    }
    private static Vector3 StoryGoal(FieldScene field,string goal)
    {
        // A talk goal is <actor>![choice]: the optional number picks that line of the answer list (1 = first).
        if(goal.Contains('!'))goal=goal[..goal.IndexOf('!')];
        if(!goal.Contains('/'))return field.Actors[goal].Position;
        var axes=goal.Split('/');return new Vector3(float.Parse(axes[0],System.Globalization.CultureInfo.InvariantCulture),float.Parse(axes[1],System.Globalization.CultureInfo.InvariantCulture),float.Parse(axes[2],System.Globalization.CultureInfo.InvariantCulture));
    }
    private enum Stage { Flyover,Dream,Cain,Observer,Attack,Surface,Desert,SecondAttack,Cell,Deck,Hold,Escape,Launch,Duel,CaveFall,CaveLanding,CaveEntrance,CavePassage,CaveChamber,CaveShelter,CaveReturn,CaveSensor,CaveRetrace,CaveHallSensor,CaveGenerator,CavePower,CaveLift,CaveCalamity,CaveExit,Story }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");FieldChangeProbe? changeProbe=null;string? mapDrive=null;int mapExpect=-1;string? worldPath=null,capture=null,output=null;Stage stage=Stage.Flyover;int storyField=-1,storyGraphics=0,storyEntry=0,storyProgress=-1,storyNext=-1;var storyRoute=new System.Collections.Generic.Dictionary<int,string[]>();string[] traceActors=[];bool skipMovies=false,fromShelter=false,repairReturn=false,trace=false,poseCheck=false,sensorRetreat=false,sensorsReturn=false;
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
                else if(argument=="--escape")stage=Stage.Escape;
                else if(argument=="--launch")stage=Stage.Launch;
                else if(argument=="--duel")stage=Stage.Duel;
                else if(argument=="--cave-fall")stage=Stage.CaveFall;
                else if(argument=="--cave-landing")stage=Stage.CaveLanding;
                else if(argument=="--cave-entrance")stage=Stage.CaveEntrance;
                else if(argument=="--cave-passage")stage=Stage.CavePassage;
                else if(argument=="--cave-chamber")stage=Stage.CaveChamber;
                else if(argument=="--cave-shelter")stage=Stage.CaveShelter;
                else if(argument=="--cave-power")stage=Stage.CavePower;
                else if(argument=="--cave-lift")stage=Stage.CaveLift;
                else if(argument=="--from-shelter")fromShelter=true;
                else if(argument=="--repair-shelter"){stage=Stage.CaveShelter;sensorsReturn=true;repairReturn=true;}
                else if(argument=="--cave-calamity")stage=Stage.CaveCalamity;
                else if(argument=="--cave-exit")stage=Stage.CaveExit;
                else if(argument.StartsWith("--story="))
                {
                    // --story=<field>:<entry>:<progress>: play from a source entry like a player and stop at the first field change.
                    stage=Stage.Story;var parts=argument[8..].Split(':');storyField=int.Parse(parts[0]);storyGraphics=storyField&0xc000;storyField&=0x3fff;storyEntry=int.Parse(parts[1]);storyProgress=int.Parse(parts[2]);
                }
                else if(argument.StartsWith("--expect="))storyNext=int.Parse(argument[9..]);
                else if(argument.StartsWith("--map-drive="))mapDrive=argument[12..];
                else if(argument.StartsWith("--map-expect="))mapExpect=int.Parse(argument[13..]);
                // --gear-shop=<Kind>:<part>[,<Kind>:<part>]: when a Gear workshop opens, upgrade (Frame/Engine/Armour) or buy
                // (Accessory/Weapon) each named part through its buttons like a player, then leave.
                else if(argument.StartsWith("--gear-shop="))gearPurchases=argument[12..].Split(',');
                else if(argument.StartsWith("--route="))
                {
                    // --route=<field>:<goal>,<goal>;<field>:... A goal is an actor id (walk to it; suffix ! to talk to it
                    // with the action button) or x/y/z[/reach]. Goals are visited in order each time the field is entered.
                    foreach(string leg in argument[8..].Split(';')){var parts=leg.Split(':');storyRoute[int.Parse(parts[0])]=parts[1].Split(',');}
                }
                else if(argument=="--cave-generator")stage=Stage.CaveGenerator;
                else if(argument=="--sensors-passage"){stage=Stage.CavePassage;sensorsReturn=true;}
                else if(argument=="--sensors-chamber"){stage=Stage.CaveChamber;sensorsReturn=true;}
                else if(argument=="--sensors-shelter"){stage=Stage.CaveShelter;sensorsReturn=true;}
                else if(argument=="--cave-return")stage=Stage.CaveReturn;
                else if(argument=="--cave-hall-sensor")stage=Stage.CaveHallSensor;
                else if(argument=="--cave-retrace")stage=Stage.CaveRetrace;
                else if(argument=="--cave-sensor")stage=Stage.CaveSensor;
                else if(argument=="--sensor-retreat"){stage=Stage.CaveSensor;sensorRetreat=true;}
                else if(argument=="--skip-movies")skipMovies=true;
                else if(argument=="--trace")trace=true;
                else if(argument.StartsWith("--trace-actors=")){trace=true;traceActors=argument[15..].Split(',');}
                else if(argument=="--cave-pose-check")poseCheck=true;
                else if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--world-out="))output=argument[12..];
                else if(argument.StartsWith("--capture="))capture=argument[10..];
                else if(argument.StartsWith("--probe-transitions"))AddChild(changeProbe=new FieldChangeProbe(argument.StartsWith("--probe-transitions=")?argument[20..]:""));
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            }
            if(worldPath==null)throw new ArgumentException("Supply the earned Grahf/Wyrm exit campaign.");
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var world=loop.Campaign;var fei=world.Roster.Get(0);var citan=world.Roster.Get(2);
            if(stage==Stage.CaveExit)
            {
                if(world.Variables.Read(0,false)!=52 || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=world.Roster.Get(3))throw new InvalidOperationException("The cave exit requires the earned Calamity victory and the Fei/Bart party.");
            }
            else if(stage==Stage.Story)
            {
                if(world.Variables.Read(0,false)!=storyProgress)throw new InvalidOperationException($"The story stage expects earned progress {storyProgress}, not {world.Variables.Read(0,false)}.");
            }
            else if(stage is Stage.CavePassage or Stage.CaveChamber or Stage.CaveShelter or Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity)
            {
                if(world.Variables.Read(0,false)!=(repairReturn || stage is Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity?52:sensorsReturn || stage is Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity?51:48) || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=world.Roster.Get(3))throw new InvalidOperationException("The cave passage requires the earned Fei/Bart exploration party.");
            }
            else if(stage==Stage.CaveEntrance)
            {
                if(world.Variables.Read(0,false)!=48 || world.Roster.Active.Count!=1 || world.Roster.Active[0]!=fei)throw new InvalidOperationException("The cave entrance requires Fei alone while Bart remains the source NPC.");
            }
            else if(stage==Stage.CaveLanding)
            {
                if(world.Variables.Read(0,false)!=48 || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=world.Roster.Get(3))throw new InvalidOperationException("The cave landing requires the original Fei/Bart fall.");
            }
            else if(stage==Stage.CaveFall)
            {
                if(world.Variables.Read(0,false)!=45 || world.Roster.Active.Count!=1 || world.Roster.Active[0]!=fei || !fei.Mounted)throw new InvalidOperationException("The cave opening requires the earned transport Gear victory.");
            }
            else if(world.Variables.Read(0,false)!=(stage is Stage.Attack or Stage.Surface or Stage.Desert or Stage.SecondAttack or Stage.Cell or Stage.Deck or Stage.Hold or Stage.Escape or Stage.Launch or Stage.Duel?43:42) || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=(stage is Stage.SecondAttack or Stage.Cell?world.Roster.Get(3):fei) || world.Roster.Active[1]!=citan)throw new InvalidOperationException("The transport requires the original Wyrm victory handoff.");
            if(stage is Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity && (world.Variables.Read(192,false)&0x218)!=0x218)throw new InvalidOperationException("The generator entrance requires the opened Sand Barrier.");
            if(sensorsReturn && (world.Variables.Read(192,false)&0x18)!=0x18)throw new InvalidOperationException("The shelter return requires both earned Sand Sensor acknowledgements.");
            int initial=stage switch {Stage.Dream or Stage.Observer=>56,Stage.Cain=>515,Stage.Attack or Stage.SecondAttack=>287,Stage.Surface=>280,Stage.Desert=>278,Stage.Cell=>60,Stage.Deck=>58,Stage.Hold=>57,Stage.Escape=>59,Stage.Launch=>61,Stage.Duel=>62,Stage.CaveFall=>72,Stage.CaveLanding=>281,Stage.CaveEntrance or Stage.CaveHallSensor=>64,Stage.CavePassage or Stage.CaveRetrace=>67,Stage.CaveChamber or Stage.CaveSensor=>65,Stage.CaveShelter or Stage.CaveReturn or Stage.CaveGenerator or Stage.CaveLift=>66,Stage.CavePower=>69,Stage.CaveCalamity=>70,Stage.CaveExit=>73,Stage.Story=>storyField,_=>63};
            int destination=stage switch {Stage.Dream=>515,Stage.Cain=>56,Stage.Observer=>287,Stage.Attack=>280,Stage.Surface=>278,Stage.Desert=>287,Stage.SecondAttack=>60,Stage.Cell=>58,Stage.Deck=>57,Stage.Hold=>59,Stage.Escape=>61,Stage.Launch=>62,Stage.Duel=>72,Stage.CaveFall=>281,Stage.CaveLanding=>64,Stage.CaveEntrance or Stage.CaveHallSensor=>67,Stage.CavePassage=>65,Stage.CaveRetrace=>64,Stage.CaveChamber=>66,Stage.CaveSensor=>sensorRetreat?67:66,Stage.CaveShelter=>71,Stage.CaveReturn=>65,Stage.CaveGenerator=>69,Stage.CavePower=>66,Stage.CaveLift=>70,Stage.CaveCalamity=>73,Stage.CaveExit=>293,Stage.Story=>storyNext,_=>56};
            var path=new System.Collections.Generic.Queue<Vector3>();Xeno.Combat.BattleState? activeBattle=null;
            bool storySeen=false,storyTalked=false,storyPressed=false,storyLeft=false;int[] storyAnswers=[];DialogueChoice? storyChoice=null;int storyChoiceCount=0;int storyRoom=-1,storyStep=0,storyQuiet=0;var storyLines=new System.Collections.Generic.HashSet<string>();
            loop.ChangeField(initial|(stage==Stage.Story?storyGraphics:0)|(stage is Stage.CaveEntrance or Stage.CavePassage or Stage.CaveChamber or Stage.CaveShelter or Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity?0x4000:0),stage==Stage.Story?storyEntry:repairReturn?2:stage==Stage.CaveLift?(fromShelter?3:2):stage==Stage.CaveCalamity?0:stage==Stage.Hold?1:stage is Stage.CaveReturn or Stage.CaveGenerator?3:stage==Stage.CaveSensor?2:stage==Stage.CavePower?0:stage is Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity?1:0);bool observer=false,preparedOverlay=false,completed=false,captured=false,boulderCaptured=false;int ticks=0,chamberStage=stage==Stage.CaveChamber && sensorsReturn?2:0,chamberChoices=0,chamberQuiet=0,boulderQuiet=0,combatInputs=0,commandedParty=0,playerCameraTicks=0,victories=0,escapes=0,navigationLayer=-1,stationary=0;Vector3 lastPosition=Vector3.Inf,companionOrigin=Vector3.Inf;RouteNavigator? navigator=null;RouteNavigator.Maneuver? pendingLink=null,activeLink=null;RouteNavigator.Route? route=null;ulong waitStarted=0;int savePrompts=0;int linkTicks=0,linkFailures=0,approachTicks=0,offRoute=0,maneuvers=0,jumps=0,unreachable=0,linkHops=0,slopeHops=0;bool linkJumped=false;bool poseSeen=false,followed=false,fighting=false,retreating=false,battleWon=false,battleEscaped=false,duelWon=false,bossWon=false,areaDirections=false,currentSituation=false;ulong speakers=0;
            for(int tick=0;tick<36000;tick++)
            {
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","field_jump","ui_cancel"})Input.ActionRelease(action); // Never carry a held route input into a scene change or battle.
                if(skipMovies && loop.FieldMovie is {Active:not null} movie)loop.FieldMovieFinished(movie.Receipt);
                storySeen|=loop.FieldId==initial;
                if(stage==Stage.Story && storyNext<0 && storySeen && loop.FieldId!=initial){destination=loop.FieldId;GD.Print($"STORY_FIELD_CHANGE from={initial} to={loop.FieldId} progress={world.Variables.Read(0,false)} entry={world.Variables.Read(2,false)}");}
                storyLeft|=storySeen && loop.FieldId!=initial;
                // A story stage may return to the field it started in (--expect=<start field>): it counts after leaving.
                if(loop.FieldId==destination && (stage!=Stage.Story || destination!=initial || storyLeft))
                {
                    if(stage==Stage.Flyover && (observer || !preparedOverlay) || stage==Stage.Observer && !observer || ticks<120 && stage!=Stage.Story || !ReferenceEquals(loop.Campaign,world) || !ReferenceEquals(world.Roster.Get(0),fei) || !ReferenceEquals(world.Roster.Get(2),citan))throw new InvalidOperationException("The transport flyover skipped its drawing, showed the later observer view or replaced the campaign roster.");
                    if(stage==Stage.Desert && (world.Roster.Active[0]!=world.Roster.Get(3) || !world.Roster.Get(3).Mounted || world.Roster.Active[1]!=citan))throw new InvalidOperationException("The native pirate scene did not hand control to mounted Bart beside on-foot Citan.");
                    if(stage==Stage.Cain && (speakers&((1UL<<17)|(1UL<<19)))!=((1UL<<17)|(1UL<<19)))throw new InvalidOperationException("The first Cain/Citan conversation was skipped.");
                    // Field 73 sets progress 54 (its actor 1 update script) before it changes to the Yggdrasil.
                    if(stage==Stage.CaveExit && world.Variables.Read(0,false)!=54)throw new InvalidOperationException("The cave exit reached the Yggdrasil without its progress 54.");
                    if(stage==Stage.Attack && (world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=citan))throw new InvalidOperationException("The first attack pass changed the captive party before its source handoff.");
                    if(stage==Stage.Duel)
                    {
                        if(!duelWon || combatInputs==0 || world.Variables.Read(0,false)!=45)throw new InvalidOperationException("The Gear encounter did not earn its original victory and cave handoff.");
                        if(fighting)victories++;
                    }
                    if(stage==Stage.CaveEntrance && ((world.Variables.Read(192,false)&2)==0 || !currentSituation || capture!=null && !boulderCaptured))throw new InvalidOperationException("The original cooperative boulder scene must finish before leaving the Great Hall.");
                    if(stage==Stage.CaveFall && (world.Variables.Read(0,false)!=48 || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=world.Roster.Get(3)))throw new InvalidOperationException("The cave opening lost the original Fei/Bart handoff.");
                    if(stage==Stage.CaveLanding && (!loop.FieldGearGraphics || world.Roster.Active.Count!=1 || world.Roster.Active[0]!=fei))throw new InvalidOperationException("The cave entrance lost the native Gear drawing mode.");
                    if(stage is Stage.CaveEntrance or Stage.CavePassage && (world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=world.Roster.Get(3) || !fei.Mounted || !world.Roster.Get(3).Mounted || (commandedParty&3)!=3 || victories==0))throw new InvalidOperationException("Cave exploration must retain both canonical pilots and accept commands for each Gear.");
                    if(stage==Stage.CaveChamber && !sensorsReturn && (chamberStage!=2 || (chamberChoices&12)!=12 || !areaDirections || !currentSituation || (world.Variables.Read(192,false)&0x1000)==0))throw new InvalidOperationException("The cave terminal's two source choices and Bart's observation must complete before leaving.");
                    if(stage==Stage.CaveShelter && ((world.Variables.Read(192,false)&0x4000)==0 || !sensorsReturn && (speakers&1)==0 || world.Roster.Active.Count!=2 || world.Roster.Active[0]!=fei || world.Roster.Active[1]!=world.Roster.Get(3) || fei.Mounted || world.Roster.Get(3).Mounted))throw new InvalidOperationException("The shelter approach skipped Bart's discovery or failed to dismount both canonical pilots.");
                    if(stage==Stage.CaveCalamity && (!bossWon || !fei.Mounted || !world.Roster.Get(3).Mounted))throw new InvalidOperationException("The cave exit requires an earned victory over the Calamity in both Gears.");
                    if(stage==Stage.CavePower && (chamberStage!=3 || !fei.Mounted || !world.Roster.Get(3).Mounted || !areaDirections || (world.Variables.Read(192,false)&0x40)==0))throw new InvalidOperationException("The generator did not acknowledge restored main power.");
                    if(stage==Stage.CaveHallSensor && (!areaDirections || (world.Variables.Read(192,false)&0x18)!=0x18))throw new InvalidOperationException("Both original cave sensors must be disengaged before the Great Hall return.");
                    if(stage==Stage.CaveSensor && (!areaDirections || (world.Variables.Read(192,false)&0x10)==0))throw new InvalidOperationException("The Waterfall Grotto sensor did not acknowledge disengagement before its original return.");
                    if(stage==Stage.CaveReturn && (!fei.Mounted || !world.Roster.Get(3).Mounted || fei.Gear.EngineId!=5))throw new InvalidOperationException("The shelter return did not restore the original mounted party and its purchased engine.");
                    if(stage is Stage.CaveChamber or Stage.CaveShelter or Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity && !followed)throw new InvalidOperationException("Bart did not follow the actual movement route before the next cave handoff.");
                    if(poseCheck && !poseSeen)throw new InvalidOperationException("The cave regression did not play an original Gear pose request.");
                    completed=true;break;
                }
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                if(stage==Stage.Escape && loop.FieldId!=initial)throw new InvalidOperationException("The cruiser sank before Fei reached the original escape event.");
                if(loop.Paused || !IsInstanceValid(loop.FieldView) || !loop.PresentationPrepared || GetNode<SceneManager>("/root/SceneManager").IsTransitioning)
                {
                    if(waitStarted==0)waitStarted=Time.GetTicksMsec();
                    if(loop.Paused && GetTree().Paused && IsInstanceValid(loop.FieldView) && loop.FieldView!.ScriptState?.Menu is {Mode:1,Receipt:not null} && Time.GetTicksMsec()-waitStarted>500)
                    {
                        // The route touched the original save point: decline its prompt with the normal Cancel key.
                        Input.ParseInputEvent(new InputEventKey {Keycode=Key.Escape,PhysicalKeycode=Key.Escape,Pressed=true});await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                        Input.ParseInputEvent(new InputEventKey {Keycode=Key.Escape,PhysicalKeycode=Key.Escape,Pressed=false});await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                        if(loop.Paused && Time.GetTicksMsec()-waitStarted>5000)loop.CloseSaveSlots();
                        savePrompts++;GD.Print($"ROUTE_SAVE_PROMPT_DECLINED closed={(loop.Paused?0:1)} tick={ticks}");
                    }
                    if(stage==Stage.Story && loop.GearShop.IsOpen && Time.GetTicksMsec()-waitStarted>500)
                    {
                        var shop=loop.GearShop.State!;
                        foreach(string purchase in gearPurchases)
                        {
                            var parts=purchase.Split(':');var kind=Enum.Parse<GearPartKind>(parts[0]);uint before=world.Gold;
                            await PressButton(loop.GearShop,(kind is GearPartKind.Accessory or GearPartKind.Weapon?"Buy ":"Upgrade ")+kind);await PressButton(loop.GearShop,parts[1]+"  ");await PressButton(loop.GearShop,"Yes");
                            if(shop.Result!=GearShopResult.Ok)throw new InvalidOperationException($"The Gear workshop refused {purchase}: {shop.Result}.");
                            GD.Print($"ROUTE_GEAR_PURCHASE part={purchase} gold={before}->{world.Gold} frame={shop.Pilot!.Gear.FrameId} engine={shop.Pilot.Gear.EngineId} hp={shop.Pilot.Gear.Hp}/{shop.Pilot.Gear.MaxHp} output={shop.Pilot.Gear.EngineOutput}");
                        }
                        gearPurchases=[];await PressButton(loop.GearShop,"Leave");waitStarted=0;await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;
                    }
                    if(Time.GetTicksMsec()-waitStarted>240000)throw new InvalidOperationException($"The scene handoff never finished: paused={loop.Paused} tree_paused={GetTree().Paused} view={IsInstanceValid(loop.FieldView)} prepared={loop.PresentationPrepared} transitioning={GetNode<SceneManager>("/root/SceneManager").IsTransitioning} battle={(loop.NativeBattle is { } pending?$"{pending.Field}/{pending.Formation}":"none")} field={loop.FieldId} shop={loop.Shop.IsOpen}/{loop.GearShop.IsOpen} tick={ticks}.");
                    await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);tick--;continue;
                }
                waitStarted=0;
                GetNode<SceneManager>("/root/SceneManager").RestorePresentationPoses();
                var view=loop.FieldView!;var field=view.Field;field.SetPhysicsProcess(false);bool terminalRead=false;
                if(stage is Stage.CaveChamber or Stage.CaveShelter or Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity && loop.NativeBattle==null && view.PartyActors.TryGetValue(3,out var companion))
                {
                    var position=field.Actors[companion].Position;if(companionOrigin==Vector3.Inf)companionOrigin=position;
                    followed|=position.DistanceTo(companionOrigin)>4 && position.DistanceTo(field.Actors[field.PlayerId].Position)<2.5f && field.ActorPhysics[companion].FollowPlayer;
                }
                if(stage==Stage.CavePower)
                {
                    if(field.Dialogues.TryGetValue("6",out var power))areaDirections|=power.Label.Text.Contains("Main power is turned on.");
                    terminalRead=chamberStage==1 && areaDirections;
                    if(chamberStage is 1 or 2 && !fei.Mounted && !field.CharacterDefinitions[field.PlayerId].Animations["idle.4"][0].Drawing.Asset.StartsWith("graphics/character.fei.",StringComparison.Ordinal))throw new InvalidOperationException("The dismounted pilot retained a Gear drawing.");
                    foreach(var choice in field.DialogueChoices.Values)if(choice.Selected!=2)field.SelectDialogue(choice.Selected<2?1:-1);
                    bool arrived=field.ControlEnabled && field.Dialogues.Count==0 && (chamberStage==0?field.Actors[field.PlayerId].Position.X>12 && !fei.Mounted && !world.Roster.Get(3).Mounted:chamberStage==1?(world.Variables.Read(192,false)&0x40)!=0:chamberStage==2?field.Actors[field.PlayerId].Position.X<5 && fei.Mounted && world.Roster.Get(3).Mounted:false);
                    chamberQuiet=arrived?chamberQuiet+1:0;
                    if(chamberQuiet==(chamberStage==1?30:1)){chamberStage++;chamberQuiet=0;path.Clear();stationary=0;lastPosition=Vector3.Inf;GD.Print($"CAVE_GENERATOR_STAGE {chamberStage} mounted={fei.Mounted}/{world.Roster.Get(3).Mounted} power={(world.Variables.Read(192,false)&0x40)!=0}");}
                }
                if(stage==Stage.CaveEntrance)
                {
                    foreach(var dialogue in field.Dialogues.Values)currentSituation|=dialogue.Label.Text.Contains("try pushing it");
                    if(chamberStage==0 && (world.Variables.Read(192,false)&2)!=0 && field.ControlEnabled && field.Dialogues.Count==0)boulderQuiet++;else boulderQuiet=0;
                    if(boulderQuiet==30){chamberStage=1;path.Clear();GD.Print("CAVE_BOULDER_COOPERATION_COMPLETE original_bit=1");}
                }
                if(stage is Stage.CaveSensor or Stage.CaveHallSensor)
                {
                    if(field.Dialogues.TryGetValue(stage==Stage.CaveHallSensor?"9":"6",out var sensor))areaDirections|=sensor.Label.Text.Contains("Disengaged!");
                    terminalRead=chamberStage==0 && (world.Variables.Read(192,false)&(stage==Stage.CaveHallSensor?8:16))!=0;
                    chamberQuiet=terminalRead && field.Dialogues.Count==0?chamberQuiet+1:0;
                    if(chamberStage==0 && chamberQuiet==30){chamberStage=1;path.Clear();stationary=0;lastPosition=Vector3.Inf;GD.Print($"CAVE_SENSOR_DISENGAGED original_bit={(stage==Stage.CaveHallSensor?3:4)}");}
                }
                if(stage==Stage.CaveChamber)
                {
                    if(field.DialogueChoices.TryGetValue("8",out var choice))
                    {
                        if(chamberStage==1 && choice.Selected==2)field.SelectDialogue(1);
                        chamberChoices|=1<<choice.Selected;
                    }
                    if(field.Dialogues.TryGetValue("8",out var terminal))
                    {
                        areaDirections|=terminal.Label.Text.Contains("There is a barrier wall");
                        currentSituation|=terminal.Label.Text.Contains("abnormal amount of sand");
                    }
                    terminalRead=chamberStage==0?(chamberChoices&4)!=0 && (world.Variables.Read(192,false)&0x1000)!=0:chamberStage==1 && (chamberChoices&8)!=0 && areaDirections;
                    chamberQuiet=terminalRead && field.Dialogues.Count==0?chamberQuiet+1:0;
                    if(chamberQuiet==30){chamberStage++;path.Clear();stationary=0;lastPosition=Vector3.Inf;GD.Print($"CAVE_TERMINAL_STAGE {chamberStage} choices={chamberChoices:x}");}
                }
                if(stage==Stage.Story)foreach(var (speaker,dialogue) in field.Dialogues){string text=dialogue.Label.Text.Replace('\n',' ');if(storyLines.Add(speaker+":"+text))GD.Print($"STORY_DIALOGUE field={loop.FieldId} actor={speaker} {text}");}
                // Move the answer cursor like a player before confirming the conversation the route asked for.
                // A talk goal <actor>!a/b/..: the n-th answer list of the conversation takes the n-th number (the last repeats).
                if(stage==Stage.Story && storyPressed && storyAnswers.Length>0)foreach(var answer in field.DialogueChoices.Values)
                {
                    if(!ReferenceEquals(answer,storyChoice)){storyChoice=answer;storyChoiceCount++;}
                    int wanted=storyAnswers[Math.Min(storyChoiceCount,storyAnswers.Length)-1];
                    if(answer.Selected<answer.First+wanted-1)field.SelectDialogue(1);
                }
                field.AdvanceDialogue();
                foreach(string speaker in field.Dialogues.Keys)if(int.TryParse(speaker,out int actor) && (uint)actor<64)speakers|=1UL<<actor;
                foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right","field_jump","ui_cancel"})Input.ActionRelease(action);
                if(stage is Stage.Deck or Stage.Hold or Stage.Duel or Stage.CaveEntrance or Stage.CavePassage or Stage.CaveChamber or Stage.CaveShelter or Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity or Stage.Story && loop.NativeBattle is { } battle)
                {
                    if(stage==Stage.CavePower && (!fei.Mounted || !world.Roster.Get(3).Mounted))throw new InvalidOperationException("The generator gondola enabled encounters during its original on-foot trip.");
                    // A story stage fights whatever its scenes start (scripted Gear battles chain across fields).
                    if(stage!=Stage.Story && (battle.Field!=initial && !(stage==Stage.CaveLift && battle.Field==69) || (stage==Stage.Duel?battle.Formation!=2:stage is Stage.CaveEntrance or Stage.CavePassage or Stage.CaveChamber or Stage.CaveShelter or Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity?(battle.Formation is <1 or >5) && !(battle.Field==69 && battle.Formation==0) && !(stage==Stage.CaveCalamity && battle.Formation==15):battle.Formation<0 || battle.Formation>(stage==Stage.Hold?3:2))))throw new InvalidOperationException("The transport entered another battle family.");
                    if(!fighting){retreating=initial is >=64 and <=67 && fei.Gear.Hp<fei.Gear.MaxHp/3;battleWon=battleEscaped=false;}fighting=true;
                    if(view.Encounter is { } encounter)
                    {
                        activeBattle=encounter.State;
                        battleWon|=encounter.State.Phase==Xeno.Combat.BattlePhase.Victory;
                        battleEscaped|=encounter.State.Phase==Xeno.Combat.BattlePhase.Escaped;
                        if(stage==Stage.Duel && battleWon)duelWon=true;
                        if(stage==Stage.CaveCalamity && battle.Formation==15 && battleWon)bossWon=true;
                        if(stage==Stage.Duel && capture!=null && !captured && combatInputs>=4 && encounter.PlayerCanAct && playerCameraTicks>=25)
                        {
                            if(field.CameraFit?.SelectionMask!=9)throw new InvalidOperationException("The command camera did not select both Gears.");
                            var size=GetViewport().GetVisibleRect().Size;
                            foreach(var rig in field.Rigs)
                            {
                                var nodes=new System.Collections.Generic.Stack<Node>();nodes.Push(rig.Value);
                                while(nodes.TryPop(out var node))
                                {
                                    if(node is MeshInstance3D mesh && mesh.IsVisibleInTree())for(int corner=0;corner<8;corner++)
                                    {
                                        var point=mesh.ToGlobal(mesh.GetAabb().GetEndpoint(corner));var pixel=field.Camera.UnprojectPosition(point);
                                        if(field.Camera.IsPositionBehind(point) || pixel.X<0 || pixel.Y<0 || pixel.X>size.X || pixel.Y>size.Y)throw new InvalidOperationException("The command camera cropped a visible Gear.");
                                    }
                                    foreach(var child in node.GetChildren())nodes.Push(child);
                                }
                            }
                            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();image.SavePng(capture);captured=true;
                        }
                        if(encounter.State.Phase==Xeno.Combat.BattlePhase.Defeat)throw new InvalidOperationException("The transport party was defeated.");
                        if(stage==Stage.CaveEntrance && capture!=null && encounter.PlayerCanAct && combatInputs==0 && playerCameraTicks==25)
                        {
                            if(!encounter.State[0].Filled || !encounter.State[1].Filled || encounter.State[2].Filled || !encounter.State[0].Mounted || !encounter.State[1].Mounted || !encounter.State[3].Mounted || encounter.State[4].Mounted)throw new InvalidOperationException("The source encounter did not retain both party Gears and the mixed enemy bodies.");
                            await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var mixedImage=GetViewport().GetTexture().GetImage();mixedImage.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)mixedImage.LinearToSrgb();mixedImage.SavePng(capture);
                        }
                        if(stage is Stage.Duel or Stage.CaveEntrance)playerCameraTicks=encounter.PlayerCanAct?playerCameraTicks+1:0;
                        if(encounter.State.Queue.Playback.AwaitingPlayback && encounter.State.Queue.Actor is {Mounted:true} && encounter.State.Queue.Playback.Current.Kind==Xeno.Combat.BattleActionKind.Animation && encounter.State.Queue.Playback.Current.Animation==27)poseSeen=true;
                        bool holdForPose=poseCheck && battle.Formation==3 && !poseSeen;
                        if(holdForPose && encounter.PlayerCanAct)encounter.Defend();
                        int buttons=0;
                        if(!holdForPose && (tick&1)==0 && encounter.PlayerCanAct && (stage is not (Stage.Duel or Stage.CaveEntrance) || playerCameraTicks>=30))
                        {
                            var state=encounter.State;var selection=state.Selection;var actor=state[state.Cycle.Slot];
                            if(retreating)buttons=state.Controls.EscapeCommand?0x20:0x8000;
                            else if(selection.Stage==Xeno.Combat.BattleSelectionStage.Targeting)buttons=0x20;
                            else if(selection.Stage==Xeno.Combat.BattleSelectionStage.List)
                            {
                                if(selection.Kind==Xeno.Combat.BattleSelectionKind.Techniques)buttons=0x20;
                                else
                                {
                                int target=Array.IndexOf(state.Items.Order,1),selected=selection.Scroll*2+selection.Cursor;
                                buttons=target<0?0x40:selected==target?0x20:selected<target?0x2000:0x8000;
                                }
                            }
                            else if((stage==Stage.CaveCalamity && battle.Formation==15 || stage==Stage.Story) && actor.Mounted)buttons=GearCommand(encounter);
                            else if(battle.Formation==5 && actor.Mounted && actor.Character.Id==0 && encounter.TechniqueAvailable(0) && !state.Controls.AttackPage)buttons=state.Controls.TechniqueCommand?0x20:0x1000;
                            else if(battle.Formation==5 && actor.Mounted && actor.Character.Id==3 && !state.Controls.AttackPage)buttons=state.Controls.GuardCommand?0x20:0x8000;
                            else if(!actor.Mounted && state.Controls.ItemsEnabled && actor.Hp<=actor.MaxHp/3 && world.Inventory.Quantity(1)>0 && !state.Controls.AttackPage)buttons=state.Controls.ItemCommand?0x20:0x4000;
                            else buttons=state.Controls.AttackPage && !actor.Mounted?AttackStrings.Button(state):0x20;
                            combatInputs++;commandedParty|=1<<actor.Slot;
                        }
                        else if(tick%10==0 && encounter.State.Phase==Xeno.Combat.BattlePhase.Victory)buttons=0x20;
                        view.SetSourceInput(buttons);
                        if(ticks%600==0)GD.Print($"TRANSPORT_DECK_BATTLE formation={battle.Formation} phase={encounter.State.Phase} leader_hp={encounter.State[0].Hp} ally_hp={(encounter.State[1].Filled?encounter.State[1].Hp:-1)} enemy_hp={(encounter.State[3].Filled?encounter.State[3].Hp:-1)} fuel={fei.Gear.Fuel} ep={fei.Ep} inputs={combatInputs} attack_levels={encounter.State[0].AttackLevel}/{(encounter.State[1].Filled?encounter.State[1].AttackLevel:-1)} enemy_gear_status={(encounter.State[3].Filled?encounter.State[3].Character.Gear.Status7c:0):x}");
                        if(stage==Stage.CaveCalamity && encounter.State.Queue.Playback.AwaitingPlayback && encounter.State.Queue.Playback.Current.Kind==Xeno.Combat.BattleActionKind.Attack && encounter.State.Queue.Playback.Requested!=reportedAttack)
                        {
                            reportedAttack=encounter.State.Queue.Playback.Requested;var current=encounter.State.Queue.Playback.Current;int owner=encounter.State.Queue.Actor!.Slot;
                            GD.Print($"TRANSPORT_GEAR_ATTACK actor={owner} record={current.DamageRecord} target={current.Target} result={current.Impact[current.Target].Type} amount={current.Impact[current.Target].Amount} hp={encounter.State[0].Hp}/{encounter.State[1].Hp}/{encounter.State[3].Hp} fuel={encounter.State[0].Character.Gear.Fuel}/{encounter.State[1].Character.Gear.Fuel} levels={encounter.State[0].AttackLevel}/{encounter.State[1].AttackLevel}");
                        }
                    }
                    loop._PhysicsProcess(1d/loop.SceneTickHz);ticks++;if((tick&7)==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue;
                }
                if(fighting)
                {
                    fighting=false;battleWon|=activeBattle?.Phase==Xeno.Combat.BattlePhase.Victory;battleEscaped|=activeBattle?.Phase==Xeno.Combat.BattlePhase.Escaped;
                    if(battleWon)victories++;else if(battleEscaped)escapes++;else throw new InvalidOperationException("A natural battle retired without an earned victory or escape.");
                    path.Clear();stationary=0;lastPosition=Vector3.Inf;GD.Print($"TRANSPORT_DECK_OUTCOME victories={victories} escapes={escapes}");
                }
                if((stage==Stage.CaveCalamity && loop.FieldId==70 || stage is Stage.CavePower or Stage.CaveLift && loop.FieldId==69 || stage==Stage.Cell && loop.FieldId==60 || stage==Stage.Deck && loop.FieldId==58 || stage==Stage.Hold && loop.FieldId==57 || stage==Stage.Escape && loop.FieldId==59 || stage is Stage.CaveEntrance or Stage.CaveHallSensor && loop.FieldId==64 || stage is Stage.CavePassage or Stage.CaveRetrace && loop.FieldId==67 || stage is Stage.CaveChamber or Stage.CaveSensor && loop.FieldId==65 || stage is Stage.CaveShelter or Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity && loop.FieldId==66 || stage==Stage.Story && storyRoute.TryGetValue(loop.FieldId,out var legs) && storyStep<legs.Length && !CounterTalk(field,legs[storyStep])) && (stage==Stage.Story?ticks>30:stage==Stage.Escape?view.ScriptState!.Variables.Read(1042,false)==1:ticks>900) && field.ControlEnabled && field.Dialogues.Count==0)
                {
                    var player=field.Actors[field.PlayerId];int layer=field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId);
                    if(navigator==null || !navigator.Matches(field))
                    {
                        navigator=new RouteNavigator(field);path.Clear();pendingLink=activeLink=null;route=null;
                        GD.Print($"ROUTE_NAVIGATOR field={loop.FieldId} player={field.PlayerId} jump_apex={navigator.JumpApex:0.###} walk_speed={field.MovementSpeed} hz={field.PresentationHz}/{loop.SceneTickHz} maneuvers={navigator.LinkCount} build_ms={navigator.BuildMilliseconds}");
                        if(navigator.Level(layer,field.PlayerTriangle))GD.Print("ROUTE_LEVELS "+navigator.Describe(layer,field.PlayerTriangle,layer,field.PlayerTriangle));
                    }
                    if(path.Count==0){pendingLink=activeLink=null;}
                    if(layer!=navigationLayer){navigationLayer=layer;if(activeLink==null){path.Clear();pendingLink=null;}}
                    int footing=navigator.Node(layer,field.PlayerTriangle);bool level=!field.PlayerJump.Active && navigator.Level(layer,field.PlayerTriangle);float tickScale=(float)(loop.SceneTickHz/field.PresentationHz);
                    Vector3 aim=Vector3.Zero;bool steer=false;
                    if(activeLink!=null)
                    {
                        // One planned maneuver: stand still, confirm its predicted landing from the actual footing, then hold its direction.
                        bool left=layer!=activeLink.Layer || navigator.Component(layer,field.PlayerTriangle)!=navigator.Component(activeLink.Layer,activeLink.Triangle);
                        if(linkTicks<0)linkTicks++;
                        else if(linkTicks==0)
                        {
                            var predicted=level?navigator.Predict(navigator.Current(),activeLink.Direction,activeLink.Jump,activeLink.Run,activeLink.Hops.Length):null;
                            if(predicted==null || predicted.EndLayer!=activeLink.EndLayer || navigator.Component(predicted.EndLayer,predicted.EndTriangle)!=navigator.Component(activeLink.EndLayer,activeLink.EndTriangle))
                            {
                                if(++linkFailures>=3){navigator.Rejected.Add(activeLink);linkFailures=0;}
                                activeLink=pendingLink=null;path.Clear();
                            }
                            else
                            {
                                GD.Print($"ROUTE_MANEUVER_START jump={(activeLink.Jump?1:0)} run={(activeLink.Run?1:0)} contact={(predicted.Contact?1:0)} from={player.Position} layer={layer} direction={activeLink.Direction} predicted={predicted.End} predicted_layer={predicted.EndLayer} rise={predicted.Rise:0.###} top={predicted.Top:0.###} apex={navigator.JumpApex:0.###} ticks={predicted.Ticks}"+(predicted.Hops.Length>0?" slope_hops="+string.Join(";",predicted.Hops):""));
                                aim=activeLink.Direction;steer=true;if(activeLink.Jump)Input.ActionPress("field_jump");if(activeLink.Run)Input.ActionPress("ui_cancel");linkTicks=1;linkJumped=false;linkHops=0;
                            }
                        }
                        else
                        {
                            linkJumped|=field.PlayerJump.Active;
                            bool expired=linkTicks>(activeLink.Ticks+90)*tickScale,missed=activeLink.Jump && !linkJumped && linkTicks>6*tickScale;
                            if(level && (left || linkTicks>(activeLink.Ticks+8)*tickScale) && (!activeLink.Jump || linkJumped) || expired || missed)
                            {
                                bool arrived=level && layer==activeLink.EndLayer && navigator.Component(layer,field.PlayerTriangle)==navigator.Component(activeLink.EndLayer,activeLink.EndTriangle);
                                GD.Print($"ROUTE_MANEUVER_END arrived={(arrived?1:0)} jump={(activeLink.Jump?1:0)} jump_seen={(linkJumped?1:0)} at={player.Position} layer={layer} predicted={activeLink.End} ticks={linkTicks}");
                                if(arrived){linkFailures=0;maneuvers++;if(activeLink.Jump)jumps++;}
                                else if(++linkFailures>=3){navigator.Rejected.Add(activeLink);linkFailures=0;}
                                activeLink=pendingLink=null;path.Clear();stationary=0;
                            }
                            else
                            {
                                aim=activeLink.Direction;steer=true;if(activeLink.Run)Input.ActionPress("ui_cancel");linkTicks++;
                                // Jump again at once where the jump came down on a sliding surface.
                                if(linkJumped && linkHops<activeLink.Hops.Length && !field.PlayerJump.Active && navigator.Sliding(layer,field.PlayerTriangle)){Input.ActionPress("field_jump");linkHops++;slopeHops++;}
                            }
                        }
                    }
                    else
                    {
                        if(path.Count==0 && level)
                        {
                            var target=stage==Stage.Story?StoryGoal(field,storyRoute[loop.FieldId][storyStep]):stage==Stage.CaveCalamity?(bossWon?field.Actors["18"].Position:field.Actors["11"].Position):stage==Stage.CaveLift?(loop.FieldId==69?field.Actors[layer==2?"9":"10"].Position:new Vector3(-15f,0,-37f)):stage==Stage.CavePower?(chamberStage==0?field.Actors["14"].Position:chamberStage==1?field.Actors["6"].Position+new Vector3(0,0,.8f):chamberStage==2?field.Actors["15"].Position:new Vector3(-4,12.59375f,31.5f)):stage==Stage.CaveGenerator?new Vector3(-15f,0,-37f):stage==Stage.CaveHallSensor?(chamberStage==0?field.Actors["9"].Position+new Vector3(-.9f,0,0):new Vector3(-23.5f,-4.484375f,-31.8f)):stage==Stage.CaveSensor?(chamberStage==0?field.Actors["6"].Position+new Vector3(.8f,0,0):sensorRetreat?new Vector3(20.5f,0,21f):new Vector3(3.52f,.890625f,-23.84f)):stage==Stage.CaveRetrace?new Vector3(49f,0,32f):stage==Stage.CaveReturn?new Vector3(25.4f,0,11.5f):stage==Stage.CaveShelter?new Vector3(4.7f,0,-15.3f):stage==Stage.CaveChamber?(chamberStage<2?field.Actors["8"].Position+new Vector3(.8f,0,0):new Vector3(3.52f,.890625f,-23.84f)):stage==Stage.CavePassage?new Vector3(-48.12f,.03125f,-59.98f):stage==Stage.CaveEntrance?(chamberStage==0?field.Actors["7"].Position+new Vector3(0,0,2.9f):new Vector3(-23.5f,-4.484375f,-31.8f)):stage==Stage.Cell?new Vector3(-20.88f,-5.015625f,-1.05f):stage==Stage.Hold?new Vector3(-7.85f,1.875f,-12.6f):stage==Stage.Escape?new Vector3(0,0,-25):new Vector3(11.44f,7.53f,11.09f);
                            var probe=new SurfaceConstraints(Class:field.MovementClasses.Player,AllowUphill:true);var end=SurfaceHit.Missing;int endLayer=-1;
                            for(int ring=-1;ring<32 && !end.Ok;ring++)
                            {
                                // Stand on the nearest level ground when the authored point itself lies on a sliding surface.
                                float angle=ring*Mathf.Tau/8,reach=ring<0?0:.45f*(1+ring/8);var point=target+new Vector3(Mathf.Sin(angle)*reach,0,Mathf.Cos(angle)*reach);float gap=float.PositiveInfinity;
                                foreach(int candidateLayer in navigator.Layers)
                                {
                                    var located=field.SurfacePosition(point,-1,field.WalkmeshLayers[candidateLayer],probe);if(!located.Ok || !navigator.Level(candidateLayer,located.Triangle))continue;
                                    float difference=Math.Abs(located.Position.Y-point.Y)-(candidateLayer==layer?1:0);
                                    if(difference<gap){gap=difference;end=located;endLayer=candidateLayer;}
                                }
                                if(end.Ok && ring>=0)GD.Print($"ROUTE_TARGET_ADJUSTED target={target} standing={end.Position} layer={endLayer}");
                            }
                            if(!end.Ok)throw new InvalidOperationException($"No transport hatch surface: player={player.Position} target={target}.");
                            int goal=navigator.Node(endLayer,end.Triangle);
                            // A step or jump never lands on a step-on edge: the layer selection would lift the body off it again.
                            bool stepsUp(int candidateLayer,int candidate)=>view.WalkLayers?.LiftsAt(field,candidateLayer,candidate)==true;
                            bool hazard(int candidateLayer,int candidate)=>stage==Stage.Escape && field.WalkmeshLayers[candidateLayer].Triangles[candidate].MaterialIndex is 152 or 153 or 154;
                            bool clear(int candidateLayer,int candidate)
                            {
                                if(hazard(candidateLayer,candidate))return false;
                                if(navigator.Node(candidateLayer,candidate)==goal)return true;
                                if(stepsUp(candidateLayer,candidate))return false; // walking over a step-on edge would lift the body to another layer
                                var surface=field.WalkmeshLayers[candidateLayer];var triangle=surface.Triangles[candidate];
                                var center=(surface.Vertices[triangle.Vertices[0]]+surface.Vertices[triangle.Vertices[1]]+surface.Vertices[triangle.Vertices[2]])/3;
                                foreach(var obstacle in field.ActorBounds)
                                {
                                    if(obstacle.Key==field.PlayerId || !(field.ActorPhysics.GetValueOrDefault(obstacle.Key)?.Collision??false))continue;
                                    var delta=field.Actors[obstacle.Key].Position-center;var volume=obstacle.Value;if(delta.Y>1.5f || delta.Y<-volume.Height)continue;
                                    if(volume.Shape==Wol.Engine.World.ActorBoundsShape.Box?Math.Abs(delta.X)<volume.Width+.2f && Math.Abs(delta.Z)<volume.Depth+.2f:new Vector2(delta.X,delta.Z).Length()<(volume.Radius??.25f)+.3f)return false;
                                }
                                return true;
                            }
                            // Landings are predicted against the actors themselves; walking keeps clear of them when it can.
                            route=navigator.Plan(layer,field.PlayerTriangle,endLayer,end.Triangle,end.Position,clear,(candidateLayer,candidate)=>!hazard(candidateLayer,candidate) && !stepsUp(candidateLayer,candidate))??navigator.Plan(layer,field.PlayerTriangle,endLayer,end.Triangle,end.Position,(candidateLayer,candidate)=>!hazard(candidateLayer,candidate),(candidateLayer,candidate)=>!hazard(candidateLayer,candidate) && !stepsUp(candidateLayer,candidate));
                            if(route==null && ++unreachable<300)stationary=0; // A scripted ride or boarding may still be changing the surfaces.
                            else if(route==null)
                            {
                                GD.Print($"WALK_DISCONNECTED player={field.PlayerId} position={player.Position} target={target} standing={end.Position} layer={layer} camera={field.Camera.Position}/{field.CameraTarget}");
                                GD.Print("ROUTE_UNREACHABLE "+navigator.Describe(layer,field.PlayerTriangle,endLayer,end.Triangle));
                                foreach(var pilot in view.PartyActors){var node=field.Actors[pilot.Value];GD.Print($"WALK_PARTY character={pilot.Key} actor={pilot.Value} position={node.Position} visible={node.IsVisibleInTree()} sprite={node.GetNodeOrNull<AnimatedSprite3D>("Sprite")?.IsVisibleInTree()} screen={field.Camera.UnprojectPosition(node.GlobalPosition)}");}
                                foreach(var obstacle in field.ActorBounds)if(obstacle.Key!=field.PlayerId && field.ActorPhysics.GetValueOrDefault(obstacle.Key)?.Collision==true)GD.Print($"WALK_BLOCKER actor={obstacle.Key} at={field.Actors[obstacle.Key].Position} radius={obstacle.Value.Radius} width={obstacle.Value.Width} depth={obstacle.Value.Depth} height={obstacle.Value.Height}");
                                throw new InvalidOperationException("The player and original field destination are not connected by level ground and jumps within the body's reach.");
                            }
                            else
                            {
                                unreachable=0;
                                foreach(var point in route.Points)path.Enqueue(point);pendingLink=route.Link;approachTicks=0;offRoute=0;
                                GD.Print($"TRANSPORT_HATCH_WALK player={field.PlayerId} from={player.Position} layer={layer} triangles={route.Triangles} maneuvers={route.Links}"+(route.Link is { } planned?$" next={(planned.Run?"running ":"")}{(planned.Jump?"jump":"step")}@{planned.Start}->{planned.End} rise={planned.Rise:0.###} slope_hops={planned.Hops.Length}":"")+$" target={target} standing={end.Position}/{endLayer}");
                            }
                        }
                        if(path.Count>0)
                        {
                            while(path.Count>1 && new Vector2(path.Peek().X-player.Position.X,path.Peek().Z-player.Position.Z).Length()<(stage is Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity?.35f:.12f))path.Dequeue();
                            aim=path.Peek()-player.Position;aim.Y=0;steer=true;
                            if(level && route!=null && !route.Walk.Contains(footing)){if(++offRoute>45){path.Clear();pendingLink=null;steer=false;}}else offRoute=0;
                            if(steer && pendingLink!=null && path.Count==1)
                            {
                                if(aim.Length()<.3f && level)
                                {
                                    var predicted=navigator.Predict(navigator.Current(),pendingLink.Direction,pendingLink.Jump,pendingLink.Run,pendingLink.Hops.Length);
                                    if(predicted!=null && predicted.EndLayer==pendingLink.EndLayer && navigator.Component(predicted.EndLayer,predicted.EndTriangle)==navigator.Component(pendingLink.EndLayer,pendingLink.EndTriangle)){activeLink=pendingLink;linkTicks=-3;steer=false;}
                                    else if(aim.Length()<.04f || ++approachTicks>90){navigator.Rejected.Add(pendingLink);pendingLink=null;path.Clear();steer=false;}
                                }
                            }
                            else if(steer)
                            {
                                bool atTerminal=stage==Stage.CaveChamber && chamberStage<2 && path.Count==1 && aim.Length()<.15f;
                                if(atTerminal && !terminalRead)aim=field.Actors["8"].Position-player.Position;
                                if(stage==Stage.CavePower && chamberStage==1 && !terminalRead && path.Count==1 && aim.Length()<.35f)aim=field.Actors["6"].Position-player.Position; // Face the console instead of stepping across the waypoint.
                                if(stage==Stage.CaveSensor && chamberStage==0 && path.Count==1){aim=field.Actors["6"].Position-player.Position;aim.Y=0;if(aim.Length()<1.1f)aim=Vector3.Zero;}
                                if(stage==Stage.CaveHallSensor && chamberStage==0 && path.Count==1){aim=field.Actors["9"].Position-player.Position;aim.Y=0;if(aim.Length()<1.3f)aim=Vector3.Zero;}
                            }
                        }
                    }
                    // Within reach of the lift console, turn to it as a player would before pressing: a battle on the
                    // last steps returns the party at the waypoint facing along its final correction, not at the console.
                    if(stage==Stage.CaveLift && loop.FieldId==69 && !field.PlayerJump.Active && activeLink==null)
                    {
                        string console=layer==2?"9":"10";var reach=field.Actors[console].Position+field.ActorInteractionOffsets.GetValueOrDefault(console)-player.Position;
                        if(reach.Length()<(field.ActorBounds.GetValueOrDefault(console)?.Radius??.35f)+.85f){aim=reach;steer=true;if(ticks%600==0)GD.Print($"TRANSPORT_LIFT_CONSOLE actor={console} reach={reach} heading={field.ActorHeadings.GetValueOrDefault(field.PlayerId)} control={field.ControlEnabled}");}
                    }
                    aim.Y=0;
                    if(steer && !terminalRead && !aim.IsZeroApprox())
                    {
                        aim=aim.Normalized();Vector2 selected=default;float best=float.NegativeInfinity;
                        for(int pass=0;pass<3 && best==float.NegativeInfinity;pass++)for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                        {
                            if(x==0 && y==0)continue;var travel=navigator.Travel(x,y);
                            if(activeLink==null && pass<2)
                            {
                                // Keep to level ground: never step onto a sliding surface between maneuvers.
                                var candidate=field.SurfacePosition(player.Position+travel*(field.MovementSpeed/(float)field.PresentationHz),field.PlayerTriangle,field.WalkLayer,new(Class:field.MovementClasses.Player,AllowUphill:field.PlayerJump.Active || navigator.Sliding(layer,field.PlayerTriangle)));
                                if(!candidate.Ok || pass==0 && (navigator.Sliding(layer,candidate.Triangle) || stage==Stage.Escape && field.WalkLayer!.Triangles[candidate.Triangle].MaterialIndex is 152 or 153 or 154))continue;
                            }
                            float score=travel.Dot(aim);if(score>best){best=score;selected=new(x,y);}
                        }
                        if(selected.X!=0)Input.ActionPress(selected.X>0?"ui_right":"ui_left");if(selected.Y!=0)Input.ActionPress(selected.Y>0?"ui_down":"ui_up");
                    }
                    field._PhysicsProcess(0);
                    stationary=player.Position.DistanceTo(lastPosition)<.005f?stationary+1:0;lastPosition=player.Position;
                    // A story scene can hand control back while a request still holds the player's own update script
                    // (the pad is read only by that script): a player waits for it as for a dialogue.
                    if(stage==Stage.Story && view.ScriptEvents!=null)
                    {
                        string own=$".actor.{field.PlayerId}.script.";
                        for(int slot=0;slot<view.ScriptEvents.ProgramCount;slot++)
                        {
                            string name=view.ScriptProgramNames[slot];int at=name.IndexOf(own,StringComparison.Ordinal);
                            if(at>=0 && int.Parse(name[(at+own.Length)..])>=2 && view.ScriptEvents.Status(slot) is Wol.Engine.Flow.FlowStatus.Running or Wol.Engine.Flow.FlowStatus.Delayed or Wol.Engine.Flow.FlowStatus.AwaitingPresentation or Wol.Engine.Flow.FlowStatus.AwaitingSignal){stationary=0;break;}
                        }
                    }
                    if(stage==Stage.CaveLift && loop.FieldId==69 && (tick&15)==0 && !field.PlayerJump.Active){string lift=layer==2?"9":"10";if(player.Position.DistanceTo(field.Actors[lift].Position+field.ActorInteractionOffsets.GetValueOrDefault(lift))<(field.ActorBounds.GetValueOrDefault(lift)?.Radius??.35f)+.85f)field.RequestInteraction();}
                    if(stage==Stage.CavePower && (tick&15)==0 && !field.PlayerJump.Active && chamberStage==1 && !terminalRead && player.Position.DistanceTo(field.Actors["6"].Position)<1.4f)field.RequestInteraction();
                    if(stage==Stage.CaveHallSensor && !field.PlayerJump.Active && route is {Links:0} && level && chamberStage==0 && !terminalRead && player.Position.DistanceTo(field.Actors["9"].Position)<1.5f)field.RequestInteraction();
                    if(stage==Stage.CaveSensor && !field.PlayerJump.Active && route is {Links:0} && level && chamberStage==0 && !terminalRead && player.Position.DistanceTo(field.Actors["6"].Position)<1.4f)field.RequestInteraction();
                    if(stage is not (Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity) && (tick&31)==0 && (stage!=Stage.CaveChamber || chamberStage<2 && !terminalRead) && !(stage==Stage.Story && storyRoute.TryGetValue(loop.FieldId,out var talkLegs) && storyStep<talkLegs.Length && talkLegs[storyStep].Contains('!')))field.RequestInteraction(); // a talk goal presses only beside its person
                    if(stationary==60)
                    {
                        GD.Print($"TRANSPORT_WALK_WAIT player={player.Position} target={(path.Count>0?path.Peek():Vector3.Inf)} layer={layer} triangle={field.PlayerTriangle} level={level} sliding={navigator.Sliding(layer,field.PlayerTriangle)} slide_speed={field.PlayerSlideSpeed} jumping={field.PlayerJump.Active} maneuver={(activeLink!=null?linkTicks:-99)} flags4={view.ScriptState!.Entities[int.Parse(field.PlayerId)].Flags4:x}");
                        foreach(var obstacle in field.ActorBounds)if(obstacle.Key!=field.PlayerId && (field.ActorPhysics.GetValueOrDefault(obstacle.Key)?.Collision??false) && field.Actors[obstacle.Key].Position.DistanceTo(player.Position)<3)GD.Print($"TRANSPORT_OBSTACLE actor={obstacle.Key} at={field.Actors[obstacle.Key].Position} radius={obstacle.Value.Radius} width={obstacle.Value.Width} height={obstacle.Value.Height}");
                    }
                    if(stage==Stage.Story && trace && (stationary%60==30 || ticks%300==0))GD.Print($"STORY_WALK_TRACE tick={ticks} player={player.Position} actors={string.Join(";",traceActors.Where(field.Actors.ContainsKey).Select(id=>id+"@"+field.Actors[id].Position))} flows={(view.ScriptEvents==null?"":string.Join(",",System.Linq.Enumerable.Where(System.Linq.Enumerable.Range(0,view.ScriptEvents.ProgramCount),slot=>view.ScriptEvents.Status(slot) is Wol.Engine.Flow.FlowStatus.Running or Wol.Engine.Flow.FlowStatus.Delayed or Wol.Engine.Flow.FlowStatus.AwaitingPresentation or Wol.Engine.Flow.FlowStatus.AwaitingSignal).Select(slot=>view.ScriptProgramNames[slot].Replace("field.","")+"@"+view.ScriptEvents.Instruction(slot)+(view.ScriptEvents.IsSuspended(slot)?"s":"")+(view.ScriptEvents.Status(slot)==Wol.Engine.Flow.FlowStatus.Running?"":view.ScriptEvents.Status(slot).ToString()[..2]))))}");
                    if(stationary==120 && activeLink==null){path.Clear();pendingLink=null;}
                    if(stationary>240 && !terminalRead)throw new InvalidOperationException("The transport walk stopped before its original hatch.");
                    if(ticks%600==0)GD.Print($"TRANSPORT_HATCH_POSITION {player.Position} next={(path.Count>0?path.Peek():Vector3.Inf)} layer={layer} jump={field.PlayerJump.Active} maneuvers={maneuvers} jumps={jumps}");
                }
                if(stage==Stage.Story && loop.FieldId!=storyRoom){storyRoom=loop.FieldId;storyStep=0;storyTalked=false;storyPressed=false;storyQuiet=0;GD.Print($"STORY_ROOM field={loop.FieldId} entry={world.Variables.Read(2,false)} progress={world.Variables.Read(0,false)} player={field.PlayerId}@{field.Actors[field.PlayerId].Position} control={field.ControlEnabled} tick={ticks}");}
                if(stage==Stage.Story && trace && ticks%15==0)GD.Print($"STORY_TRACE field={loop.FieldId} tick={ticks} player={field.Actors[field.PlayerId].Position} party={string.Join(";",view.PartyActors.Select(pair=>pair.Value+"@"+field.Actors[pair.Value].Position))} a13={(field.Actors.TryGetValue("13",out var door)?door.Position:Vector3.Zero)} actors={string.Join(";",traceActors.Where(field.Actors.ContainsKey).Select(id=>id+"@"+field.Actors[id].Position))} control={field.ControlEnabled} flows={(view.ScriptEvents==null?"":string.Join(",",System.Linq.Enumerable.Where(System.Linq.Enumerable.Range(0,view.ScriptEvents.ProgramCount),slot=>view.ScriptEvents.Status(slot) is Wol.Engine.Flow.FlowStatus.Running or Wol.Engine.Flow.FlowStatus.Delayed or Wol.Engine.Flow.FlowStatus.AwaitingPresentation or Wol.Engine.Flow.FlowStatus.AwaitingSignal).Select(slot=>view.ScriptProgramNames[slot].Replace("field.","")+"@"+view.ScriptEvents.Instruction(slot)+(view.ScriptEvents.IsSuspended(slot)?"s":"")+(view.ScriptEvents.Status(slot)==Wol.Engine.Flow.FlowStatus.Running?"":view.ScriptEvents.Status(slot).ToString()[..2]))))}");
                if(stage==Stage.Story && storyRoute.TryGetValue(loop.FieldId,out var storyLegs) && storyStep<storyLegs.Length && field.ControlEnabled)
                {
                    string goal=storyLegs[storyStep];var player=field.Actors[field.PlayerId];
                    if(goal.Contains('!'))
                    {
                        // Talk like a player: within reach, turn to the person and press the action button.
                        // An optional @r ends the goal: talk from within r units (a person behind a counter), not the default 1.6.
                        float talkReach=1.6f;if(goal.Contains('@')){talkReach=float.Parse(goal[(goal.IndexOf('@')+1)..],System.Globalization.CultureInfo.InvariantCulture);goal=goal[..goal.IndexOf('@')];}
                        string person=goal[..goal.IndexOf('!')];storyAnswers=goal.Length>person.Length+1?goal[(person.Length+1)..].Split('/').Select(int.Parse).ToArray():[];var reach=field.Actors[person].Position+field.ActorInteractionOffsets.GetValueOrDefault(person)-player.Position;reach.Y=0;
                        // Only a conversation opened after the action button counts; ambient scene lines do not.
                        storyTalked|=storyPressed && field.Dialogues.Count>0;
                        if(storyTalked){storyQuiet=field.Dialogues.Count==0?storyQuiet+1:0;if(storyQuiet>=30){storyStep++;storyTalked=false;storyPressed=false;storyQuiet=0;storyChoice=null;storyChoiceCount=0;path.Clear();GD.Print($"STORY_TALKED field={loop.FieldId} actor={person}");}}
                        else if(reach.Length()<talkReach && field.Dialogues.Count==0)
                        {
                            path.Clear();var direction=reach.Normalized();Vector2 selected=default;float best=float.NegativeInfinity;
                            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++){if(x==0 && y==0)continue;var travel=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;travel.Y=0;float score=travel.Normalized().Dot(direction);if(score>best){best=score;selected=new(x,y);}}
                            foreach(string action in new[]{"ui_up","ui_down","ui_left","ui_right"})Input.ActionRelease(action);
                            // Close and already facing the person: stand still and press, as a player would at a console.
                            bool facingPerson=Math.Abs(Mathf.AngleDifference(field.ActorHeadings.GetValueOrDefault(field.PlayerId),Mathf.Atan2(direction.X,direction.Z)))<.5f;
                            if(!(facingPerson && reach.Length()<1.2f && Xeno.XenoInteractionReach.Reaches(field,view.ScriptState!.Entities[int.Parse(person)].Flags0,person))){if(selected.X!=0)Input.ActionPress(selected.X>0?"ui_right":"ui_left");if(selected.Y!=0)Input.ActionPress(selected.Y>0?"ui_down":"ui_up");}
                            if((tick&15)==0){field._PhysicsProcess(0);field.RequestInteraction();storyPressed=true;}
                        }
                    }
                    else if(goal.Contains('/'))
                    {
                        var point=StoryGoal(field,goal)-player.Position;point.Y=0;
                        // An optional fourth component narrows the reach, e.g. to walk the length of a short ladder.
                        var axes=goal.Split('/');float reach=axes.Length>3?float.Parse(axes[3],System.Globalization.CultureInfo.InvariantCulture):.6f;
                        if(point.Length()<reach){storyStep++;path.Clear();GD.Print($"STORY_WAYPOINT field={loop.FieldId} at={player.Position}");}
                    }
                }
                if(stage==Stage.Dream && loop.FieldId==56 && (stage==Stage.Escape?view.ScriptState!.Variables.Read(1042,false)==1:ticks>900) && field.ControlEnabled && field.Dialogues.Count==0 && view.ScriptState!.Variables.Read(1048,false)==1)
                {
                    var player=field.Actors[field.PlayerId];var aim=field.Actors["4"].Position+field.ActorInteractionOffsets.GetValueOrDefault("4")-player.Position;aim.Y=0;
                    var direction=aim.Normalized();Vector2 selected=default;float best=float.NegativeInfinity;
                    for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
                    {
                        if(x==0 && y==0 || stage is Stage.CaveSensor or Stage.CaveHallSensor && aim.IsZeroApprox())continue;var travel=field.Camera.Basis.X*x+field.Camera.Basis.Z*y;travel.Y=0;float score=travel.Normalized().Dot(direction);if(score>best){best=score;selected=new(x,y);}
                    }
                    if(selected.X!=0)Input.ActionPress(selected.X>0?"ui_right":"ui_left");if(selected.Y!=0)Input.ActionPress(selected.Y>0?"ui_down":"ui_up");
                    if(aim.Length()<1.6f){field._PhysicsProcess(0);if((tick&15)==0)field.RequestInteraction();}
                }
                if(stage==Stage.CaveEntrance && capture!=null && !boulderCaptured && field.ActorForcedAnimations.GetValueOrDefault(field.PlayerId)=="animation.9")
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);using var poseImage=GetViewport().GetTexture().GetImage();poseImage.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)poseImage.LinearToSrgb();poseImage.SavePng(capture+".cooperation.png");boulderCaptured=true;
                }
                preparedOverlay|=field.ScreenQuads.TryGetValue("observer",out var overlay) && overlay.Drawings.Count==109;observer|=overlay?.Active??false;
                if(stage!=Stage.Duel && capture!=null && !captured && (stage is not (Stage.CaveChamber or Stage.CaveShelter or Stage.CaveReturn or Stage.CaveSensor or Stage.CaveRetrace or Stage.CaveHallSensor or Stage.CaveGenerator or Stage.CavePower or Stage.CaveLift or Stage.CaveCalamity) || followed) && (stage is not (Stage.CaveSensor or Stage.CaveHallSensor or Stage.CavePower) || areaDirections && chamberStage==(stage==Stage.CavePower?2:1)) && (stage==Stage.Cain?ticks>30 && field.Dialogues.Count>0:ticks>(stage==Stage.Observer?120:360)) && (stage!=Stage.Observer || observer && loop.FieldId==63) && (stage is not (Stage.Cell or Stage.Deck or Stage.Hold or Stage.Escape or Stage.CaveEntrance or Stage.CavePassage) || ticks>(stage is Stage.Escape or Stage.CaveEntrance or Stage.CavePassage?360:1050) && field.ControlEnabled))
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
            if(changeProbe!=null)
            {
                for(int settle=0;settle<120 && loop.FieldChange!=null;settle++)await ToSignal(GetTree(),SceneTree.SignalName.PhysicsFrame);
                GD.Print("FIELD_CHANGE_PROBE_SUMMARY "+changeProbe.Summary);
                if(changeProbe.Failures.Count!=0 || changeProbe.Changes==0)throw new InvalidOperationException("The field change styling differs from the retail loops: "+string.Join("; ",changeProbe.Failures));
            }
            if(mapDrive!=null)await DriveWorldMap(loop,world,mapDrive,mapExpect,capture);
            if(output!=null){using var stream=System.IO.File.Create(output);using var writer=new Utf8JsonWriter(stream);world.WriteSave(writer);}
            GD.Print($"XENO_TRANSPORT_{stage.ToString().ToUpperInvariant()}_PASS original_field={initial} original_next_field={destination} observer_visible={(observer?1:0)} speakers={speakers:x} source_progress={world.Variables.Read(0,false)} canonical_roster=1 battles={victories} escapes={escapes} combat_inputs={combatInputs} commanded_party={commandedParty:x} party_follow={(followed?1:0)} gear_pose={(poseSeen?1:0)} route_maneuvers={maneuvers} route_jumps={jumps} slope_hops={slopeHops}");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
