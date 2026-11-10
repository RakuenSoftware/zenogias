using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Xeno.Tests;

/// <summary>Enters an installed field from an earned save, selects a battle entry mode in the field's fe b8 register and
/// lets the field's own encounter check launch the battle, then captures the entry routine frame by frame and checks
/// its clock, its hold on the battle, the opening fader and the encounter music.
/// Arguments: --world=save.json --field=N [--gear] --entry=N --mode=0..5 --capture-prefix=path [--frames=1,10,...].</summary>
public partial class ValidateBattleEntry : Node
{
    public override async void _Ready()
    {
        // The scene manager replaces the current scene; this driver stays in the tree beside it.
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        try
        {
            string? worldPath=null,prefix=null;int field=-1,entry=0,mode=0;bool gear=false;var frames=new List<int> {1,6,12,24,40,60,80};
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();if(assets.Failure!="")throw new InvalidOperationException(assets.Failure);}
                if(argument.StartsWith("--world="))worldPath=argument[8..];
                else if(argument.StartsWith("--field="))field=int.Parse(argument[8..]);
                else if(argument.StartsWith("--entry="))entry=int.Parse(argument[8..]);
                else if(argument.StartsWith("--mode="))mode=int.Parse(argument[7..]);
                else if(argument=="--gear")gear=true;
                else if(argument.StartsWith("--capture-prefix="))prefix=argument[17..];
                else if(argument.StartsWith("--frames="))frames=argument[9..].Split(',').Select(int.Parse).ToList();
            }
            if(worldPath==null || field<0 || prefix==null)throw new ArgumentException("Supply --world, --field and --capture-prefix.");
            var loop=GetNode<TitleLoop>("/root/TitleLoop");
            using(var source=JsonDocument.Parse(System.IO.File.ReadAllText(worldPath)))loop.Campaign=XenoWorld.ReadSave(source.RootElement);
            GD.Print($"XENO_BATTLE_ENTRY_START field={field} entry={entry} mode={mode} assets={assets.ResolvedAssets.Count}");
            loop.ChangeField(field|(gear?0x4000:0),entry);
            var selected=(BattleEntryMode)mode;BattleEntryOverlay? overlay=null;int launched=-1,fieldTicks=0,battleTicksAtEntry=-1,completedAt=-1,steps=0,lastFrame=0,playingBefore=0;string musicBefore="";
            ulong started=0,finished=0,routineStarted=0;bool held=true,fieldCaptured=false;var pending=new Queue<int>(frames.OrderBy(value=>value));var after=new Queue<int>(new[] {1,20,45,90});
            for(int tick=0;tick<12000;tick++)
            {
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                if(loop.Failure!="")throw new InvalidOperationException(loop.Failure);
                overlay??=loop.GetChildren().OfType<BattleEntryOverlay>().FirstOrDefault();
                if(tick%300==299){var probe=IsInstanceValid(loop.FieldView)?loop.FieldView!.ScriptState:null;GD.Print($"XENO_BATTLE_ENTRY_WAIT tick={tick} field={loop.FieldId} paused={loop.Paused} view={IsInstanceValid(loop.FieldView)} field_ticks={fieldTicks} launched={launched} enabled={probe?.EncountersEnabled} requested={probe?.Encounters.Requested} completed={probe?.Encounters.Completed} running={probe?.Encounters.Running} countdown={probe?.Encounters.Countdown} period={probe?.Encounters.Period} count={probe?.Encounters.Count} overlay={overlay!=null}");}
                if(launched<0)
                {
                    if(loop.NativeBattle is { } battle)
                    {
                        if(battle.Entry!=selected)throw new InvalidOperationException($"The handoff carried entry {battle.Entry}, not {selected}.");
                        Input.ActionRelease("ui_up");launched=tick;started=Time.GetTicksMsec();GD.Print($"XENO_BATTLE_ENTRY_LAUNCH field={battle.Field} formation={battle.Formation} entry={battle.Entry} resume={battle.Resume} field_ticks={fieldTicks}");
                        continue;
                    }
                    if(!IsInstanceValid(loop.FieldView) || loop.FieldView!.ScriptState is not { } state || loop.Paused)continue;
                    fieldTicks++;
                    if(fieldTicks<90)continue;
                    if(!fieldCaptured){fieldCaptured=true;playingBefore=Playing(loop);musicBefore=loop.Audio.MusicKey;if(DisplayServer.GetName()!="headless")await Capture(prefix+$"-mode{mode}-field.png");}
                    // The register fe b8 writes for random encounters; the field's own check copies it to the launch.
                    state.BattleEntry.Encounter=selected;
                    if(!state.EncountersEnabled)throw new InvalidOperationException("This field has no random encounters.");
                    // The check only counts down while a direction is held (its buttons gate); one timer is brought to its
                    // last step so the field's own roll selects the formation on the next check.
                    Input.ActionPress("ui_up");state.Encounters.Timers[0]=1;
                    continue;
                }
                if(DisplayServer.GetName()=="headless")
                {
                    // Without a renderer there is no frame to capture: the battle must start without the routine.
                    if(overlay!=null)throw new InvalidOperationException("A headless run created the entry overlay.");
                    if(!IsInstanceValid(loop.FieldView) || loop.FieldView!.Encounter==null || loop.Paused)continue;
                    GD.Print($"XENO_BATTLE_ENTRY_PASS mode={mode} headless=True ticks={tick-launched}");GetTree().Quit(0);return;
                }
                if(completedAt<0)
                {
                    if(overlay!=null && IsInstanceValid(overlay) && !overlay.IsQueuedForDeletion())
                    {
                        var transition=overlay.Transition;
                        if(transition.Mode!=selected)throw new InvalidOperationException("The overlay runs another routine.");
                        if(transition.Frame!=lastFrame){if(lastFrame==0)routineStarted=Time.GetTicksMsec();steps+=transition.Frame-lastFrame;lastFrame=transition.Frame;}
                        held&=loop.Paused;
                        if(IsInstanceValid(loop.FieldView) && loop.FieldView!.Encounter is { } encounter){if(battleTicksAtEntry<0)battleTicksAtEntry=(int)loop.FieldView.Field.PresentationTick;else held&=loop.FieldView.Field.PresentationTick==battleTicksAtEntry;}
                        while(pending.Count>0 && transition.Frame>=pending.Peek())
                        {
                            int wanted=pending.Dequeue();
                            await Capture(prefix+$"-mode{mode}-frame{transition.Frame:000}.png");
                            GD.Print($"XENO_BATTLE_ENTRY_FRAME mode={mode} wanted={wanted} frame={transition.Frame} clear={transition.Clear} drawn={transition.Drawn.Count(value=>value)} shade0={transition.Shade[0]}");
                        }
                        continue;
                    }
                    if(overlay==null)throw new InvalidOperationException("The battle launched without its entry routine.");
                    steps+=overlay.Transition.Frame-lastFrame;lastFrame=overlay.Transition.Frame;completedAt=tick;finished=Time.GetTicksMsec();
                    int expected=new BattleEntryTransition(selected,0).Frames;
                    if(lastFrame<expected || !held)throw new InvalidOperationException($"The entry routine ended at frame {lastFrame} of {expected}, or the battle ran beneath it (held={held}).");
                    GD.Print($"XENO_BATTLE_ENTRY_DONE mode={mode} frames={lastFrame} expected={expected} wall_ms={finished-started} routine_ms={finished-routineStarted} source_ms={expected*1000/BattleEntryTransition.SourceHz} held={held}");
                    continue;
                }
                if(after.Count>0 && tick-completedAt>=after.Peek())
                {
                    int offset=after.Dequeue();var view=loop.FieldView!;
                    await Capture(prefix+$"-mode{mode}-battle{offset:00}.png");
                    // 800711a0: the battle opens under an additive white fader, released over 0x14 frames unless flag 20 is set.
                    var effect=view.Field.ScreenEffect?.Color??default;
                    if(!view.BattleOwnsOpeningScreen && view.Encounter!=null && (offset==1 && (effect.R<.5f || !view.Field.HasColorEffect) || offset==90 && (effect.R>.001f || view.Field.HasColorEffect)))throw new InvalidOperationException($"The opening fader is {effect} {offset} frames into the battle.");
                    GD.Print($"XENO_BATTLE_ENTRY_BATTLE mode={mode} offset={offset} effect={view.Field.ScreenEffect?.Color} has_effect={view.Field.HasColorEffect} owns_screen={view.BattleOwnsOpeningScreen} playing={Playing(loop)} before={playingBefore} paused={loop.Paused}");
                    if(after.Count==0)
                    {
                        // The battle program itself plays nothing (it only releases the field's sound-effect set); the field
                        // main loop started encounter music 29 at the launch (8007838c, table 800b2270 filled with 0x1d by
                        // 80070960) and kept the field's piece for its return (8001b66c).
                        if(loop.Audio.MusicKey!="29" || !loop.Audio.MusicSuspended || musicBefore=="")throw new InvalidOperationException($"Entry {selected} plays music {loop.Audio.MusicKey} (suspended={loop.Audio.MusicSuspended}, field piece {musicBefore}), not encounter music 29 over the kept field piece.");
                        GD.Print($"XENO_BATTLE_ENTRY_PASS mode={mode} frames={lastFrame} music_before={musicBefore} music_after={loop.Audio.MusicKey} field_piece_kept={loop.Audio.MusicSuspended}");
                        GetTree().Quit(0);return;
                    }
                }
            }
            throw new InvalidOperationException($"No battle entry completed (launched={launched}, field_ticks={fieldTicks}).");
        }
        catch(Exception error){GD.PushError("XENO_BATTLE_ENTRY_FAIL "+error);GetTree().Quit(1);}
    }
    private static int Playing(TitleLoop loop)=>loop.Audio.GetChildren().OfType<AudioStreamPlayer>().Count(player=>player.Playing && player.Bus.ToString().Contains("usic",StringComparison.Ordinal));
    private async System.Threading.Tasks.Task Capture(string path)
    {
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        using var image=GetViewport().GetTexture().GetImage();image.Convert(Image.Format.Rgba8);if(GetViewport().UseHdr2D)image.LinearToSrgb();
        if(image.SavePng(path)!=Error.Ok)throw new InvalidOperationException("Cannot save "+path);
    }
}
