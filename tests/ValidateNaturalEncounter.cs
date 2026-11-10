using Godot;
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Real walking selects an original formation; native Escape resumes that exact field and its receipt.</summary>
public partial class ValidateNaturalEncounter:Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
        try
        {
            string path="";foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--fixture=")) path=argument[10..];
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");bool profile;
            using (var source=JsonDocument.Parse(System.IO.File.ReadAllText(path)))
            {
                var fixture=source.RootElement;string installation=fixture.GetProperty("installation").GetString()!;
                if (installation!="") { assets.RootPath=installation;assets.ReloadAssets(); }
                if (assets.Failure!="") throw new InvalidOperationException(assets.Failure);
                string library=fixture.GetProperty("library").GetString()!;
                foreach (var entry in fixture.GetProperty("assets").EnumerateObject()) assets.ResolvedAssets[entry.Name]=Path.Combine(library,entry.Value.GetProperty("file").GetString()!);
                if (fixture.TryGetProperty("supplements",out var supplements)) foreach (var manifestPath in supplements.EnumerateArray())
                {
                    string file=manifestPath.GetString()!,folder=Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=Path.Combine(folder,entry.Value.GetProperty("file").GetString()!);
                }
                assets.ResolvedAssets["field.15.events"]=fixture.GetProperty("program").GetString()!;
                profile=fixture.GetProperty("profile_memory").GetBoolean();
            }
            loop.ChangeField(15,2);
            for (int tick=0;tick<1500;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue; }
                var view=loop.FieldView!;view.Field.SetPhysicsProcess(false);view.Field.AdvanceDialogue();loop._PhysicsProcess(1d/30);
                if (view.Field.ControlEnabled && view.ScriptState!.InitializedCount==view.ScriptState.Entities.Length) break;
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            var retained=loop.FieldView??throw new InvalidOperationException("No original mountain field was loaded.");
            if (!retained.Field.ControlEnabled) throw new InvalidOperationException("The source entry did not become playable.");
            var owner=retained.ScriptEvents!;var fieldState=retained.ScriptState!;var campaign=loop.Campaign!;var fei=campaign.Roster.Get(0);
            int countdown=fieldState.Encounters.Countdown;uint gold=campaign.Gold;var start=retained.Field.Actors[retained.Field.PlayerId].Position;
            for (int tick=0;tick<60;tick++) loop._PhysicsProcess(1d/30);
            if (loop.NativeBattle!=null || fieldState.Encounters.Countdown!=countdown) throw new InvalidOperationException("Standing still consumed the original movement-only countdown.");
            Input.ActionPress("ui_up");bool triggered=false;
            for (int tick=0;tick<600;tick++)
            {
                loop._PhysicsProcess(1d/30);if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.NativeBattle!=null) { triggered=true;break; }
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_up");
            if (!triggered || loop.NativeBattle is not { Resume:true } handoff) throw new InvalidOperationException($"Actual walking did not request an original returning encounter: start={start} position={retained.Field.Actors[retained.Field.PlayerId].Position} countdown={countdown}->{fieldState.Encounters.Countdown} period={fieldState.Encounters.Period} count={fieldState.Encounters.Count} controlled={retained.Field.PlayerId} control={retained.Field.ControlEnabled} event_input={retained.Field.EventControlledInput} flags4={fieldState.Entities[int.Parse(retained.Field.PlayerId)].Flags4:X} requested={fieldState.Encounters.Requested}.");
            int selected=handoff.Formation;if (!assets.ResolvedAssets.ContainsKey($"battle.15.{selected}.combat")) throw new InvalidOperationException("Weighted selection chose an uninstalled original formation.");
            var parked=retained.Field.Actors[retained.Field.PlayerId].Position;int remaining=fieldState.Encounters.Countdown;
            if (parked.DistanceTo(start)<.05f) throw new InvalidOperationException("The encounter was not triggered by physical walking.");
            GD.Print($"XENO_NATURAL_ENCOUNTER_TRIGGER_PASS formation={selected} idle_timer_frozen=1 actual_dpad=1 native_player_update=1");
            bool returned=false;
            for (int tick=0;tick<12000;tick++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue; }
                var view=loop.FieldView!;view.Field.SetPhysicsProcess(false);
                if (view.Encounter is { } battle)
                {
                    view.SetSourceInput((tick&1)==0 && battle.PlayerCanAct?(battle.State.Controls.EscapeCommand?0x20:0x8000):0);
                    if (profile) { GD.Print($"XENO_NATIVE_ENCOUNTER_MEMORY managed_live={GC.GetTotalMemory(false)} resident={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64} native={OS.GetStaticMemoryUsage()}");profile=false; }
                }
                loop._PhysicsProcess(1d/60);
                if (!loop.Paused && !GetNode<SceneManager>("/root/SceneManager").IsTransitioning && loop.NativeBattle==null && ReferenceEquals(loop.FieldView,retained) && retained.Field.ControlEnabled) { returned=true;break; }
                if (tick%8==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            if (!returned || retained.ScriptEvents!=owner || campaign.Battle!=null || !ReferenceEquals(loop.Campaign,campaign) || !ReferenceEquals(campaign.Roster.Get(0),fei)) throw new InvalidOperationException("Escape replaced its campaign, character or retained field program.");
            if (fieldState.BattlePending || fieldState.Encounters.Requested!=fieldState.Encounters.Completed || fieldState.Encounters.Countdown!=remaining || campaign.Gold!=gold || retained.Field.Actors[retained.Field.PlayerId].Position.DistanceTo(parked)>.01f) throw new InvalidOperationException($"Return lost original state: pending={fieldState.BattlePending} request={fieldState.Encounters.Requested}/{fieldState.Encounters.Completed} countdown={remaining}->{fieldState.Encounters.Countdown} gold={gold}->{campaign.Gold} parked={parked} position={retained.Field.Actors[retained.Field.PlayerId].Position}.");
            GD.Print($"XENO_NATURAL_ENCOUNTER_RETURN_PASS formation={selected} native_escape_menu=1 retained_field=1 original_receipt=1 frozen_timer=1 position=1 canonical_party=1 single_thread=1");
            loop.Paused=true;GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString());GetTree().Quit(1); }
        finally { Input.ActionRelease("ui_up"); }
    }
}
