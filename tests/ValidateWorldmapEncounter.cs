using Godot;
using System;
using System.Text.Json;
using Wol.Engine;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Leaves Lahan through its authored boundary, walks on the opening world map with held direction input
/// until the retail step timer and selection start a battle from encounter region 0, escapes through the battle
/// menu and resumes the same map. Arguments: --installation=&lt;root&gt; --assets=&lt;assets.json&gt; --seed=&lt;campaign
/// seed&gt; --step=&lt;due step&gt; --formation=&lt;index&gt; from tests/validate_worldmap_encounters.py, --capture=&lt;png prefix&gt;.
/// The map must be armed by its installation (every formation its regions can select is installed).</summary>
public partial class ValidateWorldmapEncounter : Node
{
    private static readonly string[] Directions=["ui_down","ui_right","ui_up","ui_left"];
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.Paused=true; int held=-1;
        try
        {
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets"); uint seed=0; int expectedStep=-1,expectedFormation=-1; string capture="";
            foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--installation=")) { assets.RootPath=argument[15..]; assets.ReloadAssets(); }
            if (assets.Failure!="") throw new InvalidOperationException(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var additions=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var asset in additions.RootElement.EnumerateObject()) assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
                else if (argument.StartsWith("--seed=")) seed=uint.Parse(argument[7..]);
                else if (argument.StartsWith("--step=")) expectedStep=int.Parse(argument[7..]);
                else if (argument.StartsWith("--formation=")) expectedFormation=int.Parse(argument[12..]);
                else if (argument.StartsWith("--capture=")) capture=argument[10..];
            }
            if (expectedStep<0 || expectedFormation<0) throw new ArgumentException("Supply --seed, --step and --formation from the retail oracle.");
            var scenes=GetNode<SceneManager>("/root/SceneManager");
            async System.Threading.Tasks.Task Capture(string name)
            {
                if (capture=="" || DisplayServer.GetName()=="headless") return;
                await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(capture+name+".png");
            }
            loop.ChangeField(1,8); bool staged=false;
            for (int tick=0;tick<3000 && loop.FieldId!=1024;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Paused || scenes.IsTransitioning) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); continue; }
                var village=loop.FieldView!;
                if (loop.FieldId==1 && !staged && village.ScriptState!.InitializedCount==village.ScriptState.Entities.Length)
                {
                    // The source actor-50 boundary owns the handoff to the map.
                    village.Field.SetActorPosition("1",new(31,-.375f,0)); village.Field.SetCameraScriptMode(true);
                    village.Field.SnapCamera(CameraPart.Eye,new(0,15,14)); village.Field.SnapCamera(CameraPart.Target,Vector3.Zero); staged=true;
                }
                loop._PhysicsProcess(1d/30);
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            for (int tick=0;tick<600 && (loop.Paused || scenes.IsTransitioning || !IsInstanceValid(loop.FieldView));tick++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            if (loop.FieldId!=1024 || loop.WorldMapConfiguration!=0 || !IsInstanceValid(loop.FieldView)) throw new InvalidOperationException("Lahan's boundary did not reach the opening world map.");
            var map=loop.FieldView!; var field=map.Field; var campaign=loop.Campaign!; var fei=campaign.Roster.Get(0); var program=map.ScriptEvents!;
            var encounters=map.ScriptState!.WorldMap??throw new InvalidOperationException("The installed map has no encounter owner.");
            if (campaign.Variables.Read(0,false)>=24 || encounters.Package.Configuration!=0) throw new InvalidOperationException("The check needs the opening map.");
            bool production=encounters.Armed; if (!production) throw new InvalidOperationException("The installed opening map is not armed: a formation of its regions is missing."); campaign.RandomSeed=seed; uint gold=campaign.Gold;
            var start=field.Actors[field.PlayerId].Position;
            for (int tick=0;tick<30;tick++) { loop._PhysicsProcess(1d/30); if (loop.Failure!="") throw new InvalidOperationException(loop.Failure); }
            if (encounters.Steps!=0 || campaign.RandomSeed!=seed || loop.NativeBattle!=null || encounters.Period!=encounters.Package.FootPeriod || encounters.Count!=1) throw new InvalidOperationException("Standing still stepped the encounter timer or drew from the campaign seed.");
            await Capture("map");
            // Held direction input; the direction changes only when the terrain stops the party.
            int direction=0,blocked=0;
            async System.Threading.Tasks.Task Walk(int ticks)
            {
                int stationary=0; var last=field.Actors[field.PlayerId].Position; held=direction; Input.ActionPress(Directions[direction]);
                for (int tick=0;tick<ticks && loop.NativeBattle==null;tick++)
                {
                    loop._PhysicsProcess(1d/30); if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                    var position=field.Actors[field.PlayerId].Position;
                    if (position.DistanceTo(last)>=.0001f) stationary=0;
                    else if (++stationary>=6) { Input.ActionRelease(Directions[direction]); direction=(direction+1)%Directions.Length; held=direction; Input.ActionPress(Directions[direction]); stationary=0; blocked++; }
                    last=position;
                    if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                }
                Input.ActionRelease(Directions[direction]); held=-1;
            }
            await Walk(1200);
            if (loop.NativeBattle is not { Resume:true } handoff) throw new InvalidOperationException($"Walking did not start a map battle: steps={encounters.Steps} timer={encounters.Timers[0]} countdown={encounters.Countdown} fade={encounters.FadeFrames} position={field.Actors[field.PlayerId].Position}.");
            var parked=field.Actors[field.PlayerId].Position; int countdown=encounters.Countdown; ushort timer=encounters.Timers[0];
            if (handoff.Field!=0x800 || encounters.Region!=0 || encounters.Source!=0x800 || handoff.Formation!=encounters.Formation || handoff.Entry!=BattleEntryMode.Encounter) throw new InvalidOperationException($"The battle is not from encounter region 0 of the opening map: source={handoff.Field} region={encounters.Region} entry={handoff.Entry}.");
            if (encounters.Steps!=expectedStep || handoff.Formation!=expectedFormation) throw new InvalidOperationException($"The encounter differs from the retail prediction: step {encounters.Steps} (retail {expectedStep}), formation {handoff.Formation} (retail {expectedFormation}).");
            if (parked.DistanceTo(start)<1 || encounters.Enabled || timer!=0) throw new InvalidOperationException("The battle was not reached by walking, or the map kept its encounters enabled.");
            GD.Print($"XENO_WORLDMAP_ENCOUNTER_TRIGGER_PASS configuration=0 region=0 source={handoff.Field} formation={handoff.Formation} step={encounters.Steps} seed={seed} held_input=1 direction_changes={blocked} idle_timer_frozen=1 entry_mode=0 production_armed={(production?1:0)} armed_by_check={(production?0:1)}");
            bool returned=false,fought=false,captured=false;
            for (int tick=0;tick<20000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Paused || scenes.IsTransitioning) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); continue; }
                var view=loop.FieldView!; view.Field.SetPhysicsProcess(false);
                if (view.Encounter is { } battle)
                {
                    fought=true;
                    if (!captured && battle.PlayerCanAct) { captured=true; await Capture("battle"); }
                    view.SetSourceInput((tick&1)==0 && battle.PlayerCanAct?(battle.State.Controls.Menu==9?0x20:0x8000):0);
                }
                loop._PhysicsProcess(1d/60);
                if (!loop.Paused && !scenes.IsTransitioning && loop.NativeBattle==null && ReferenceEquals(loop.FieldView,map) && field.ControlEnabled) { returned=true; break; }
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if (!returned || !fought || !ReferenceEquals(map.ScriptEvents,program) || campaign.Battle!=null || !ReferenceEquals(loop.Campaign,campaign) || !ReferenceEquals(campaign.Roster.Get(0),fei) || loop.FieldId!=1024) throw new InvalidOperationException("The battle did not return to the same map, campaign and character record.");
            for (int tick=0;tick<3;tick++) loop._PhysicsProcess(1d/30);
            if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
            if (!encounters.Enabled || encounters.Formation!=-1 || encounters.FadeFrames<encounters.Package.FadeFrames-4 || encounters.Countdown!=countdown || encounters.Steps!=expectedStep || campaign.Gold!=gold || field.Actors[field.PlayerId].Position.DistanceTo(parked)>.01f)
                throw new InvalidOperationException($"The map lost its state across the battle: enabled={encounters.Enabled} formation={encounters.Formation} fade={encounters.FadeFrames} countdown={countdown}->{encounters.Countdown} steps={encounters.Steps} position={field.Actors[field.PlayerId].Position}.");
            await Capture("returned");
            // The map goes on: more held input walks further without a second battle inside this timer period.
            await Walk(90); int resumed=encounters.Steps-expectedStep;
            if (resumed<30 || loop.NativeBattle!=null || encounters.Countdown!=countdown-resumed) throw new InvalidOperationException($"The resumed map did not keep stepping its timer: steps={resumed} countdown={encounters.Countdown}.");
            GD.Print($"XENO_WORLDMAP_ENCOUNTER_RETURN_PASS formation={handoff.Formation} native_escape_menu=1 retained_map=1 same_campaign=1 position=1 timers_kept=1 fade_restarted=1 encounters_enabled=1 resumed_steps={resumed} rendered={(DisplayServer.GetName()=="headless"?0:1)}");
            loop.Paused=true; GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
        finally { if (held>=0) Input.ActionRelease(Directions[held]); }
    }
}
