using Godot;
using System;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Exercise the production synchronous clock against elapsed wall time.</summary>
public partial class ValidateBattleTiming : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.FieldId = 2;
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--event=")) {int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..];}
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var entry in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[entry.Name]=System.IO.Path.Combine(folder,entry.Value.GetProperty("file").GetString()!);
                }
            }
            loop.SetPhysicsProcess(false);loop.ChangeField(2);ulong deadline=Time.GetTicksMsec()+30000;
            while(loop.NativeBattle==null || loop.Paused || GetTree().Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning || !IsInstanceValid(loop.FieldView))
            {
                if(loop.Failure!="" || Time.GetTicksMsec()>deadline)throw new InvalidOperationException("Battle setup: "+loop.Failure);
                loop.FieldView?.Field.AdvanceDialogue();loop._PhysicsProcess(1d/30);
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            // Pausing the tree must stop the source simulation.
            loop.SetPhysicsProcess(false);
            loop._PhysicsProcess(1d / loop.SceneTickHz);
            int pausedClock = checked((int)loop.FieldView!.ScriptEvents!.Tick); GetTree().Paused = true;
            for (int frame = 0; frame < 4; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (checked((int)loop.FieldView!.ScriptEvents!.Tick) != pausedClock) throw new InvalidOperationException("The source clock advanced while the scene tree was paused.");
            GetTree().Paused = false; loop.SetPhysicsProcess(true);
            var field = loop.FieldView!.Field; bool profile = Array.IndexOf(OS.GetCmdlineUserArgs(), "--profile") >= 0; field.CpuTimings = profile ? new() : null; RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true); double start = Time.GetTicksMsec() / 1000d; int tick = field.PresentationTick; double next = start + 1, previous = start, lastHitWorst = 0; int lastHitStart = -1, lastHitFrames = 0;  bool full = Array.IndexOf(OS.GetCmdlineUserArgs(), "--full") >= 0;
            while (Time.GetTicksMsec() / 1000d - start < (full ? 80 : 12))
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (!IsInstanceValid(loop.FieldView) || loop.FieldView!.Field != field) { loop.Paused = true; break; }
                if (field.Dialogues.Count > 0) field.AdvanceDialogue();
                double now = Time.GetTicksMsec() / 1000d;
                if (field.Rigs["0"].Player.CurrentAnimation == "bank2_pose68" && lastHitStart < 0) lastHitStart = field.PresentationTick;
                if (lastHitStart >= 0 && field.PresentationTick - lastHitStart <= 90) { lastHitWorst = Math.Max(lastHitWorst, (now - previous) * 1000); lastHitFrames++; }
                if(now-previous>.05)GD.Print($"BATTLE_FRAME_HITCH ms={(now-previous)*1000:F2} tick={field.PresentationTick-tick} physics_ms={Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess)*1000:F2} gpu_ms={RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid()):F2} draws={Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} clip={field.Rigs["0"].Player.CurrentAnimation}");
                previous=now;
                if(profile && now>=next && field.PresentationTick-tick>1300 && field.PresentationTick-tick<1500)GD.Print("LAST_HIT_CPU "+System.Text.Json.JsonSerializer.Serialize(field.CpuTimings));
                if (now >= next) { GD.Print($"BATTLE_WALL_CLOCK seconds={now - start:F3} ticks={field.PresentationTick - tick} backlog={loop.SceneTickAccumulator:F2}"); next += 1; }
            }
            double elapsed = Time.GetTicksMsec() / 1000d - start, rate = (field.PresentationTick - tick) / elapsed;
            if (rate < field.PresentationHz * .95 || loop.SceneTickAccumulator > 6) throw new InvalidOperationException($"Battle source clock fell behind wall time: {rate:F2} Hz; backlog {loop.SceneTickAccumulator:F2}.");
            if (full && (lastHitFrames == 0 || !profile && lastHitWorst > 50)) throw new InvalidOperationException($"Finishing strike did not retain smooth rendering: frames={lastHitFrames}, worst_ms={lastHitWorst:F2}.");
            GD.Print($"XENO_BATTLE_TIMING_PASS last_hit_frames={lastHitFrames} last_hit_max_ms={lastHitWorst:F2} source_hz={rate:F2} backlog={loop.SceneTickAccumulator:F2}"); loop.Paused = true;
            if(Array.IndexOf(OS.GetCmdlineUserArgs(),"--close")>=0)
            {
                loop.Paused=false;loop.SceneTickAccumulator+=3;
                loop._PhysicsProcess(0);
                GetNode<SceneManager>("/root/SceneManager")._Notification((int)NotificationWMCloseRequest);return;
            }
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
