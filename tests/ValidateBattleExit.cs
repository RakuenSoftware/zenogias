using Godot;
using System;
using System.Linq;
using System.Text.Json;
using Wol.Engine;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Plays a random encounter to its end with pad input only and checks how the battle hands the campaign back.
/// The party walks back and forth until the field's own encounter check launches a battle, then
/// --outcome=win attacks until the formation falls and confirms the result pages, --outcome=escape picks Escape until
/// the roll succeeds, and --outcome=defeat only Defends (Charges in a Gear) until the party falls.
/// Checked against retail: the field main loop (8007838c) starts music 29 and keeps the field's piece (8001b66c);
/// field start (800790c4 -> 80085e74) resumes it from its position, rising from silence over 0xf0; a lost battle
/// (end byte 0x81, 8001b6c4) goes to the title field 490 with music 14 (8007908c), which the title script stops
/// (`75 ff 80`) before its menu. Nothing is written into the campaign, the field or the battle.
/// Arguments: --assets-root=DIR --world=save.json --field=N [--entry=N] [--gear] --outcome=win|escape|defeat
/// [--capture-prefix=path].</summary>
public partial class ValidateBattleExit : Node
{
    private static readonly (int Button,StringName Action)[] Buttons=[(0x20,"ui_accept"),(0x40,"ui_cancel"),(0x80,"field_jump"),(0x10,"battle_medium"),(0x1000,"ui_up"),(0x2000,"ui_right"),(0x4000,"ui_down"),(0x8000,"ui_left")];
    private TitleLoop _loop=null!;
    private int _held;
    private void Hold(int buttons)
    {
        foreach(var (button,action) in Buttons)
        {
            if((buttons&button)!=0 && (_held&button)==0)Input.ActionPress(action);
            else if((buttons&button)==0 && (_held&button)!=0)Input.ActionRelease(action);
        }
        _held=buttons;
    }
    private AudioStreamPlayer? MusicPlayer=>_loop.Audio.GetChildren().OfType<AudioStreamPlayer>().FirstOrDefault(player=>player.Bus.ToString().StartsWith("wol_music_",StringComparison.Ordinal));
    /// <summary>One source tick with the given pad state; the loop reads the pad itself (TitleLoop.SourceButtons).</summary>
    private async System.Threading.Tasks.Task<bool> Step(int buttons,int tick)
    {
        Hold(buttons);
        if(_loop.Failure!="")throw new InvalidOperationException(_loop.Failure);
        var scenes=GetNode<SceneManager>("/root/SceneManager");
        if(_loop.Paused || scenes.IsTransitioning){await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);return false;}
        if(IsInstanceValid(_loop.FieldView))_loop.FieldView!.Field.SetPhysicsProcess(false);
        _loop._PhysicsProcess(1d/_loop.SceneTickHz);
        if(tick%4==0)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        return true;
    }
    private static int GearCommand(BattleEncounter encounter,bool defend)
    {
        var state=encounter.State;var selection=state.Selection;var actor=state[state.Cycle.Slot];var pilot=actor.Character;long fuel=pilot.Gear.Fuel;var table=encounter.GearAttacks;
        if(selection.Stage is BattleSelectionStage.Targeting or BattleSelectionStage.List)return 0x20;
        var controls=state.Controls;
        if(defend)return controls.GuardCommand?0x20:controls.AttackPage?0x40:controls.AttackCommand?0x8000:0x2000;
        if(controls.AttackPage)
        {
            if(state.GearStep!=0)
            {
                for(int strength=3;strength>=1;strength--){int record=encounter.GearRecord(strength);if(record>=0 && fuel>=table[record].Fuel)return strength==3?0x20:strength==2?0x10:0x80;}
                return 0x40;
            }
            return fuel>=table[2].Fuel?0x20:fuel>=table[1].Fuel?0x10:fuel>=table[0].Fuel?0x80:0x40;
        }
        if(fuel<table[0].Fuel)return controls.GuardCommand?0x20:controls.AttackCommand?0x8000:0x2000;
        return controls.AttackCommand?0x20:0x2000;
    }
    private static int FootCommand(BattleEncounter encounter,string outcome)
    {
        var state=encounter.State;var selection=state.Selection;var controls=state.Controls;
        if(selection.Stage==BattleSelectionStage.Targeting)return 0x20;
        if(selection.Stage==BattleSelectionStage.List)return 0x40;
        // The on-foot ring (routes 1..10 of the combat package): left leads from any command to Defend (3), and from
        // Defend to Escape (9).
        if(outcome=="escape")return controls.EscapeCommand?0x20:controls.AttackPage?0x40:0x8000;
        if(outcome=="defeat")return controls.GuardCommand?0x20:controls.AttackPage?0x40:0x8000;
        return controls.AttackPage?(state.RemainingAp>=3?0x20:state.RemainingAp>=2?0x10:0x80):controls.AttackCommand?0x20:0x8000;
    }
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        _loop=GetNode<TitleLoop>("/root/TitleLoop");_loop.SetPhysicsProcess(false);
        try
        {
            string? worldPath=null,prefix=null,outcome=null;int field=-1,entry=0;bool gear=false;
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                else if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--field="))field=int.Parse(argument[8..]);
                else if(argument.StartsWith("--entry="))entry=int.Parse(argument[8..]);
                else if(argument=="--gear")gear=true;
                else if(argument.StartsWith("--outcome="))outcome=argument[10..];
                else if(argument.StartsWith("--capture-prefix="))prefix=argument[17..];
            }
            if(worldPath==null || field<0 || outcome is not ("win" or "escape" or "defeat"))throw new ArgumentException("Supply --world, --field and --outcome=win|escape|defeat.");
            var loop=_loop;
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            var campaign=loop.Campaign!;
            loop.ChangeField(field|(gear?0x4000:0),entry);
            GD.Print($"XENO_BATTLE_EXIT_START field={field} entry={entry} gear={gear} outcome={outcome}");
            // 1. The field becomes playable with its own piece.
            FieldView? retained=null;int tick=0;
            for(;tick<6000;tick++)
            {
                if(!await Step(0,tick))continue;
                if(IsInstanceValid(loop.FieldView) && loop.FieldView!.ScriptState is { } ready && loop.FieldView.Field.ControlEnabled && ready.InitializedCount==ready.Entities.Length && ready.EncountersEnabled && tick>60){retained=loop.FieldView;break;}
            }
            if(retained==null)throw new InvalidOperationException("The field did not become playable with random encounters enabled.");
            var fieldState=retained.ScriptState!;var events=retained.ScriptEvents!;
            for(int settle=0;settle<60;settle++)await Step(0,++tick);
            string fieldMusic=loop.Audio.MusicKey;
            if(fieldMusic=="" || fieldMusic=="29")throw new InvalidOperationException($"The field plays no piece of its own (music={fieldMusic}).");
            GD.Print($"XENO_BATTLE_EXIT_FIELD field={loop.FieldId} music={fieldMusic} control={retained.Field.ControlEnabled}");
            // 2. Walk back and forth until the field's own check launches a battle.
            BattleHandoff battle=default;bool launchedBattle=false;float fieldPosition=0;int walked=0;
            for(int walk=0;walk<20000 && !launchedBattle;walk++,tick++)
            {
                int direction=(walk/45)%2==0?0x1000:0x4000;
                var player=MusicPlayer;if(player is { Playing:true } && loop.Audio.MusicKey==fieldMusic)fieldPosition=player.GetPlaybackPosition();
                if(!await Step(direction,tick))continue;walked++;
                if(loop.NativeBattle is { } launched){battle=launched;launchedBattle=true;}
            }
            Hold(0);
            if(!launchedBattle)throw new InvalidOperationException($"Walking {walked} ticks launched no encounter (countdown={fieldState.Encounters.Countdown} period={fieldState.Encounters.Period}).");
            if(!battle.Resume)throw new InvalidOperationException("A random encounter does not return to its field.");
            var parked=retained.Field.Actors[retained.Field.PlayerId].Position;uint gold=campaign.Gold;
            // 8007838c: music 29 starts at the launch and the field's piece is kept, not dropped. The audio server reports
            // a started stream as playing a mix later.
            for(int wait=0;wait<30 && loop.Audio.MusicKey!="29";wait++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            if(loop.Audio.MusicKey!="29" || !loop.Audio.MusicSuspended)throw new InvalidOperationException($"The launch plays {loop.Audio.MusicKey} (suspended={loop.Audio.MusicSuspended}), not encounter music 29 over the kept field piece.");
            GD.Print($"XENO_BATTLE_EXIT_MUSIC_PASS field_music={fieldMusic} battle_music={loop.Audio.MusicKey} suspended={loop.Audio.MusicSuspended} field_position={fieldPosition:0.00} formation={battle.Formation} walked={walked}");
            // 3. Fight with pad input only.
            int inputs=0,turns=0;string endPose="";BattlePhase last=BattlePhase.Initializing;bool sawFader=false,titleStarted=false,returned=false,musicFaded=false;
            // Opening (2615 801e6bdc, entry mode 0): the first party sprite leaves its home, comes down onto it, and the
            // battle waits for that landing (801e6c80) before anyone can act.
            int battleTicks=0,landed=-1,firstAct=-1,defeatTicks=-1;bool mountedParty=false;float peak=0,landingError=-1;ulong? endCamera=null;int expectedCamera=-1;bool cameraSeen=false;
            for(int fight=0;fight<200000;fight++,tick++)
            {
                int buttons=0;
                if(IsInstanceValid(loop.FieldView) && loop.FieldView!.Encounter is { } encounter && !loop.Paused)
                {
                    var state=encounter.State;last=state.Phase;battleTicks++;if(battleTicks==1)mountedParty=state[0].Mounted;
                    if(state[0].Filled && !state[0].Mounted && landed<0)
                    {
                        var body=loop.FieldView.Field.Actors[state[0].ActorId].Position;var home=state[0].Home;
                        peak=Math.Max(peak,body.Y-home.Y);
                        if(peak>3 && Math.Abs(body.Y-home.Y)<=1f/64){landed=battleTicks;landingError=new Vector2(body.X-home.X,body.Z-home.Z).Length();}
                    }
                    if(encounter.PlayerCanAct && firstAct<0)firstAct=battleTicks;
                    if(loop.FieldView.BattleReturnToTitle && defeatTicks<0)defeatTicks=0;
                    // 800bc404 ahead of the end poses: every combatant on a victory, none on an escape.
                    if(state.Phase is BattlePhase.Victory or BattlePhase.Escaped && state.Cycle.Stage==TurnStage.Finished)
                    {
                        // The camera the battle ends on (held from the end poses to the return).
                        cameraSeen=true;endCamera=loop.FieldView.Field.CameraFit?.SelectionMask;expectedCamera=0;
                        if(state.Phase==BattlePhase.Victory)for(int slot=0;slot<BattleState.SlotCount;slot++)if(state[slot].Filled && !state[slot].Hidden)expectedCamera|=1<<slot;
                    }
                    if(encounter.PlayerCanAct && (fight&1)==0)
                    {
                        var actor=state[state.Cycle.Slot];
                        buttons=actor.Mounted?(outcome=="escape"?(state.Controls.EscapeCommand?0x20:state.Controls.AttackPage?0x40:0x8000):GearCommand(encounter,outcome=="defeat")):FootCommand(encounter,outcome);
                        inputs++;
                    }
                    else if(state.Phase==BattlePhase.Victory && fight%10==0)buttons=0x20;
                    if(state.Phase==BattlePhase.Escaped && loop.FieldView.Field.HasColorEffect)sawFader=true;
                    // 800b853c: the standing on-foot party takes the victory (0x18) or escape (5) animation at the end.
                    if(state.Phase is BattlePhase.Victory or BattlePhase.Escaped && state[0].Filled && !state[0].Mounted && state[0].Hp>0 && endPose=="" && loop.FieldView.Field.ActorForcedAnimations.TryGetValue(state[0].ActorId,out var pose) && pose.StartsWith("animation.",StringComparison.Ordinal))endPose=pose;
                    if(loop.FieldView.BattleReturnToTitle && loop.Audio.MusicKey=="29" && MusicPlayer is { } fading && fading.VolumeLinear<.99f)musicFaded=true;
                    if(fight%3000==0)GD.Print($"XENO_BATTLE_EXIT_FIGHT phase={state.Phase} party_hp={state[0].Hp}/{(state[1].Filled?state[1].Hp:-1)} enemy_hp={(state[3].Filled?state[3].Hp:-1)} inputs={inputs} music={loop.Audio.MusicKey}");
                }
                if(!await Step(buttons,tick))continue;
                if(prefix!=null && DisplayServer.GetName()!="headless" && battleTicks is 12 or 24 or 36 or 48 or 90 && loop.FieldView?.Encounter!=null)
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    GetViewport().GetTexture().GetImage().SavePng($"{prefix}-opening-{battleTicks:000}.png");
                }
                if(defeatTicks>=0 && loop.Title==null)defeatTicks++;
                if(outcome=="defeat" && loop.Title!=null && loop.Campaign==null){titleStarted=true;break;}
                if(outcome!="defeat" && loop.NativeBattle==null && ReferenceEquals(loop.FieldView,retained) && !loop.Paused){returned=true;break;}
            }
            Hold(0);
            if(battle.RunsPartyEntry && mountedParty)
            {
                // A Gear body has no sprite in 800ccb3c: no opening animation, only the 0x10 frames of 801e6c80.
                if(firstAct<0x10*2)throw new InvalidOperationException($"The Gear battle let the party act at tick {firstAct}, before 801e6c80's 0x10 frames.");
                GD.Print($"XENO_BATTLE_EXIT_OPENING_PASS entry={battle.Entry} gear_party=1 first_command_tick={firstAct}");
            }
            else if(battle.RunsPartyEntry)
            {
                if(landed<0 || peak<5 || landingError>1f/64)throw new InvalidOperationException($"The opening animation did not bring the party down onto its home (peak={peak:0.00} landed={landed} error={landingError:0.000}).");
                if(firstAct<landed)throw new InvalidOperationException($"The battle let the party act at tick {firstAct}, before the opening landed at {landed} (801e6c80).");
                GD.Print($"XENO_BATTLE_EXIT_OPENING_PASS entry={battle.Entry} peak={peak:0.00} landed_tick={landed} first_command_tick={firstAct} home_error={landingError:0.000}");
            }
            if(outcome=="defeat")
            {
                // Counted from the tick after the one that starts the fade, up to the tick the title takes over.
                if(defeatTicks!=FieldView.DefeatFrames*2)throw new InvalidOperationException($"The lost battle's music faded for {defeatTicks} ticks before the title, not the result program's {FieldView.DefeatFrames} frames (801e211c).");
                if(!titleStarted || last!=BattlePhase.Defeat)throw new InvalidOperationException($"The battle did not end in a defeat that reaches the title (phase={last}).");
                // 8001b6c4: end byte 0x81 selects field 490 (the title field) with result 1; 8007908c gives it music 14.
                if(loop.FieldId>=0 || loop.Audio.MusicKey!=TitleLoop.GameOverMusic || loop.Audio.MusicSuspended)throw new InvalidOperationException($"The defeat reached field {loop.FieldId} with music {loop.Audio.MusicKey} (suspended={loop.Audio.MusicSuspended}).");
                int stopped=-1;
                for(int title=0;title<20000;title++,tick++)
                {
                    if(!await Step(0,tick))continue;
                    if(loop.Audio.MusicKey==""){stopped=title;break;}
                }
                if(stopped<0)throw new InvalidOperationException("The title never stopped the music of the lost battle.");
                GD.Print($"XENO_BATTLE_EXIT_DEFEAT_PASS title_field=490 title_music={TitleLoop.GameOverMusic} battle_music_faded={(musicFaded?1:0)} stopped_after={stopped} fade_ticks_before_title={defeatTicks} inputs={inputs} game_over_screen=0");
                GetTree().Quit(0);return;
            }
            if(!returned)throw new InvalidOperationException($"The battle did not hand the field back (phase={last}).");
            if(outcome=="escape" && (last!=BattlePhase.Escaped || !sawFader && DisplayServer.GetName()!="headless"))throw new InvalidOperationException($"The battle ended in {last} without the escape fader (fader={sawFader}).");
            if(outcome=="win" && last!=BattlePhase.Victory)throw new InvalidOperationException($"The battle ended in {last}, not a victory.");
            // 800b853c walks the sprite table only: a Gear party keeps its stance.
            string wantedPose=mountedParty?"":outcome=="win"?"animation.24":"animation.5";
            if(endPose!=wantedPose)throw new InvalidOperationException($"The party ended the battle in pose '{endPose}', not {wantedPose} (800b853c).");
            if(!cameraSeen || endCamera!=(ulong)expectedCamera)throw new InvalidOperationException($"The battle ended with camera selection {endCamera}, not {expectedCamera} (800bc404).");
            // 4. The field is the retained one, unchanged, and its piece resumes.
            if(retained.ScriptEvents!=events || !ReferenceEquals(loop.Campaign,campaign) || campaign.Battle!=null)throw new InvalidOperationException("The return replaced the campaign or the retained field program.");
            if(fieldState.BattlePending || fieldState.Encounters.Requested!=fieldState.Encounters.Completed)throw new InvalidOperationException("The field still holds its encounter request.");
            if(retained.Field.Actors[retained.Field.PlayerId].Position.DistanceTo(parked)>.01f)throw new InvalidOperationException("The party moved during the battle.");
            if(outcome=="escape" && campaign.Gold!=gold || outcome=="win" && campaign.Gold<gold)throw new InvalidOperationException($"Gold {gold} -> {campaign.Gold} after {outcome}.");
            var music=MusicPlayer;float resumedAt=music?.GetPlaybackPosition()??-1,volume=music?.VolumeLinear??-1;
            if(loop.Audio.MusicKey!=fieldMusic || loop.Audio.MusicSuspended)throw new InvalidOperationException($"The field returned with music {loop.Audio.MusicKey} (suspended={loop.Audio.MusicSuspended}), not its piece {fieldMusic}.");
            if(resumedAt+.05f<fieldPosition)throw new InvalidOperationException($"The field piece restarted at {resumedAt:0.00}s instead of resuming from {fieldPosition:0.00}s.");
            if(volume>.5f)throw new InvalidOperationException($"The field piece resumed at volume {volume:0.00} instead of rising from silence.");
            int risen=-1;
            for(int rise=0;rise<600;rise++,tick++)
            {
                if(!await Step(0,tick))continue;
                if(MusicPlayer is { } player && player.VolumeLinear>=.999f){risen=rise;break;}
            }
            if(risen<0)throw new InvalidOperationException("The resumed field piece never reached full volume.");
            var overlay=loop.FieldReturn;
            GD.Print($"XENO_BATTLE_EXIT_{outcome.ToUpperInvariant()}_PASS phase={last} field_music={fieldMusic} resumed_at={resumedAt:0.00} suspended_at={fieldPosition:0.00} start_volume={volume:0.00} full_after_ticks={risen} retained_field=1 position=1 gold={gold}->{campaign.Gold} escape_fader={(sawFader?1:0)} end_pose={endPose} end_camera={expectedCamera:x} inputs={inputs} rendered={(DisplayServer.GetName()=="headless"?0:1)}");
            GetTree().Quit(0);
        }
        catch(Exception error){GD.PushError("XENO_BATTLE_EXIT_FAIL "+error);GetTree().Quit(1);}
        finally{Hold(0);}
    }
}
