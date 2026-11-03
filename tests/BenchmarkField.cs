using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Wol.Engine;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Measures the real presentation and background event pump, without simulated receipts.</summary>
public partial class BenchmarkField : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; bool battle = Array.IndexOf(OS.GetCmdlineUserArgs(), "--battle") >= 0; int ticks = 180;
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--ticks=")) ticks = int.Parse(arg[8..]);
            loop.State = new() { ["world"] = new GDictionary { ["vars"] = new GDictionary { ["0"] = battle ? 3 : 7 } } }; loop.ChangeField(battle ? 2 : 1, battle ? 0 : 7); Input.ActionPress(battle ? "ui_accept" : "ui_right");
            ulong deadline = Time.GetTicksUsec() + 90000000;
            while (!IsInstanceValid(loop.FieldView) || loop.Paused || battle && loop.BattleRequest.Count == 0)
            {
                if (loop.Failure != "" || Time.GetTicksUsec() > deadline) throw new InvalidOperationException("Benchmark initialization failed: " + loop.Failure); if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.AdvanceDialogue(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--presentation-profile") >= 0) loop.FieldView!.Field.CpuTimings = new();
            RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
            loop.Runtime!.Diagnostics = Array.IndexOf(OS.GetCmdlineUserArgs(), "--no-diagnostics") >= 0 ? new() : new() { ["enabled"] = true }; if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--flows") >= 0) loop.Runtime.TransitionCounts = new(); var samples = new List<double>(); var jobs = new List<double>(); long allocatedBytes = 0; int allocatedJobs = 0; ulong last = Time.GetTicksUsec(); deadline = last + 90000000; int firstClock = loop.State["world"].AsGodotDictionary()["_event_clock"].AsInt32(); int lastClock = firstClock; ulong measuredStart = last; int measuredClock = firstClock;
            while (Time.GetTicksUsec() < deadline && loop.State["world"].AsGodotDictionary()["_event_clock"].AsInt32() - firstClock < ticks)
            {
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); loop.FieldView!.Field.AdvanceDialogue(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); ulong now = Time.GetTicksUsec(); int clock = loop.State["world"].AsGodotDictionary()["_event_clock"].AsInt32(); if (clock - firstClock > 30) samples.Add((now - last) / 1000d); else { measuredStart = now; measuredClock = clock; }
                if (lastClock != clock) { jobs.Add(loop.Runtime.ClockJobUsec / 1000d); allocatedBytes += loop.Runtime.ClockJobAllocatedBytes; allocatedJobs++; lastClock = clock; }
                last = now;
            }
            samples.Sort(); jobs.Sort(); if (samples.Count == 0) throw new InvalidOperationException("No benchmark samples."); double seconds = (last - measuredStart) / 1000000d;
            GD.Print($"XENO_CSHARP_BENCHMARK scene={(battle ? "battle" : "village")} frames={samples.Count} fps={samples.Count / seconds:F2} logical_hz={(lastClock - measuredClock) / seconds:F2} median_ms={samples[samples.Count / 2]:F3} p95_ms={samples[(int)(samples.Count * .95)]:F3} event_job_p95_ms={jobs[(int)(jobs.Count * .95)]:F3} event_bytes_per_tick={allocatedBytes / Math.Max(1, allocatedJobs)} scale={GetViewport().Scaling3DScale} msaa={GetViewport().Msaa3D} size={GetViewport().GetVisibleRect().Size} physics_ms={Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000:F3} gpu_ms={RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid()):F3} gc={GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)} managed_mb={GC.GetTotalMemory(false) / 1048576d:F1} metrics={Json.Stringify(loop.Runtime.Diagnostics)}");
            if (loop.FieldView!.Field.CpuTimings != null) GD.Print("PRESENTATION_CPU " + System.Text.Json.JsonSerializer.Serialize(loop.FieldView.Field.CpuTimings));
            if (loop.Runtime.TransitionCounts != null) GD.Print("EVENT_FLOW_COUNTS " + System.Text.Json.JsonSerializer.Serialize(loop.Runtime.TransitionCounts.OrderByDescending(pair => pair.Value).Take(16)));
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--capture=") && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); string path = arg[10..]; DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir()); using var capture = GetViewport().GetTexture().GetImage(); capture.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) capture.LinearToSrgb(); if (capture.SavePng(path) != Error.Ok) throw new InvalidOperationException("Capture failed.");
            }
            loop.Paused = true; Input.ActionRelease("ui_right"); Input.ActionRelease("ui_accept"); loop.ReturnToTitle(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
