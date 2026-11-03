using Godot;
using System;
using Wol.Engine;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Exercise the production asynchronous clock against elapsed wall time.</summary>
public partial class ValidateBattleTiming : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.FieldId = 2;
            loop.State = new() { ["world"] = Json.ParseString("""{"vars":{"0":3},"party":[0,2]}""") };
            loop.StartBattle(new GDictionary { ["asset"] = 1, ["return_field"] = 14, ["entry"] = 0 }); ulong deadline = Time.GetTicksMsec() + 30000;
            while (loop.Paused || GetTree().Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning || !IsInstanceValid(loop.FieldView))
            {
                if (loop.Failure != "" || Time.GetTicksMsec() > deadline) throw new InvalidOperationException("Battle setup: " + loop.Failure);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            // ClockReady is a synchronization-context continuation, so it must
            // respect a paused tree even though Godot has stopped physics calls.
            loop.SetPhysicsProcess(false);
            if (loop.Runtime!.ClockTask == null) loop._PhysicsProcess(1d / loop.SceneTickHz);
            int pausedClock = loop.State["world"].AsGodotDictionary()["_event_clock"].AsInt32(); GetTree().Paused = true;
            for (int frame = 0; frame < 4; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (loop.State["world"].AsGodotDictionary()["_event_clock"].AsInt32() != pausedClock) throw new InvalidOperationException("A worker advanced the game while the scene tree was paused.");
            GetTree().Paused = false; loop.SetPhysicsProcess(true);
            var field = loop.FieldView!.Field; bool profile = Array.IndexOf(OS.GetCmdlineUserArgs(), "--profile") >= 0; loop.Runtime!.Diagnostics = profile ? new() { ["enabled"] = true } : new(); field.CpuTimings = profile ? new() : null; RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true); double start = Time.GetTicksMsec() / 1000d; int tick = field.PresentationTick; double next = start + 1, previous = start, lastHitWorst = 0; int lastHitStart = -1, lastHitFrames = 0; long lastPresent = 0, lastEvent = 0; bool full = Array.IndexOf(OS.GetCmdlineUserArgs(), "--full") >= 0;
            while (Time.GetTicksMsec() / 1000d - start < (full ? 80 : 12))
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (!IsInstanceValid(loop.FieldView) || loop.FieldView!.Field != field) { loop.Paused = true; break; }
                if (field.Dialogues.Count > 0) field.AdvanceDialogue();
                double now = Time.GetTicksMsec() / 1000d;
                if (field.RigPlayers["0"].CurrentAnimation == "bank2_pose68" && lastHitStart < 0) lastHitStart = field.PresentationTick;
                if (lastHitStart >= 0 && field.PresentationTick - lastHitStart <= 90) { lastHitWorst = Math.Max(lastHitWorst, (now - previous) * 1000); lastHitFrames++; }
                long present = loop.Runtime!.Diagnostics.GetValueOrDefault("adapter_present_usec", 0).AsInt64(), events = loop.Runtime.Diagnostics.GetValueOrDefault("adapter_event_usec", 0).AsInt64();
                if (now - previous > .05) GD.Print($"BATTLE_FRAME_HITCH ms={(now - previous) * 1000:F2} tick={field.PresentationTick - tick} job_ms={loop.Runtime!.ClockJobUsec / 1000d:F2} present_ms={(present - lastPresent) / 1000d:F2} events_ms={(events - lastEvent) / 1000d:F2} physics_ms={Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000:F2} gpu_ms={RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid()):F2} draws={Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} clip={field.RigPlayers["0"].CurrentAnimation}"); previous = now; lastPresent = present; lastEvent = events;
                if (profile && now >= next && field.PresentationTick - tick > 1300 && field.PresentationTick - tick < 1500) GD.Print("LAST_HIT_CPU " + System.Text.Json.JsonSerializer.Serialize(field.CpuTimings) + " COMMANDS " + Json.Stringify(loop.Runtime.Diagnostics.GetValueOrDefault("adapter_command_usec")));
                if (now >= next) { GD.Print($"BATTLE_WALL_CLOCK seconds={now - start:F3} ticks={field.PresentationTick - tick} backlog={loop.SceneTickAccumulator:F2} job_ms={loop.Runtime!.ClockJobUsec / 1000d:F2}"); next += 1; }
            }
            double elapsed = Time.GetTicksMsec() / 1000d - start, rate = (field.PresentationTick - tick) / elapsed;
            if (rate < field.PresentationHz * .95 || loop.SceneTickAccumulator > 6) throw new InvalidOperationException($"Battle source clock fell behind wall time: {rate:F2} Hz; backlog {loop.SceneTickAccumulator:F2}.");
            if (full && (lastHitFrames == 0 || !profile && lastHitWorst > 50)) throw new InvalidOperationException($"Finishing strike did not retain smooth rendering: frames={lastHitFrames}, worst_ms={lastHitWorst:F2}.");
            GD.Print($"XENO_BATTLE_TIMING_PASS last_hit_frames={lastHitFrames} last_hit_max_ms={lastHitWorst:F2} source_hz={rate:F2} backlog={loop.SceneTickAccumulator:F2}"); loop.Paused = true;
            if(Array.IndexOf(OS.GetCmdlineUserArgs(),"--close")>=0)
            {
                loop.Paused=false;loop.SceneTickAccumulator+=3;
                if(loop.Runtime!.ClockTask==null)loop._PhysicsProcess(0);
                GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
            }
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
