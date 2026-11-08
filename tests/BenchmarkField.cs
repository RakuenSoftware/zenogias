using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Measure the real native source tick and shared renderer with no alternate simulation.</summary>
public partial class BenchmarkField:Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().CurrentScene=null;
        var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.Paused=true;loop.SetPhysicsProcess(false);
        try
        {
            bool battle=Array.IndexOf(OS.GetCmdlineUserArgs(),"--battle")>=0,profile=Array.IndexOf(OS.GetCmdlineUserArgs(),"--profile")>=0;int ticks=180;
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--ticks=")) ticks=int.Parse(argument[8..]);
                else if (argument.StartsWith("--event=")) { int split=argument.IndexOf('=',8);assets.ResolvedAssets[argument[8..split]]=argument[(split+1)..]; }
                else if (argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;
                    using var manifest=System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));foreach (var entry in manifest.RootElement.EnumerateObject()) assets.ResolvedAssets[entry.Name]=folder+"/"+entry.Value.GetProperty("file").GetString();
                }
            }
            if (ticks<1) throw new ArgumentException("A benchmark needs at least one source tick.");
            string key=battle?"field.2.events":"field.1.events",entryProfile=battle?".3":".7";
            if (assets.ResolvedAssets.TryGetValue(key+entryProfile,out var original)) assets.ResolvedAssets[key]=original;
            loop.ChangeField(battle?2:1,battle?0:7);
            int measured=0,warm=0;long bytes=0,total=0,worst=0;var durations=new long[ticks];
            Input.ActionPress(battle?"ui_accept":"ui_right");
            for (int step=0;step<30000;step++)
            {
                if (loop.Failure!="") throw new InvalidOperationException(loop.Failure);
                if (loop.FieldMovie is { Active:not null } movie) loop.FieldMovieFinished(movie.Receipt);
                if (loop.Paused || GetNode<SceneManager>("/root/SceneManager").IsTransitioning) { await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);continue; }
                var view=loop.FieldView??throw new InvalidOperationException("The benchmark has no native scene.");view.Field.SetPhysicsProcess(false);
                if(profile && view.Field.CpuTimings==null)view.Field.CpuTimings=new();
                if (step%10==0 && view.Field.Dialogues.Count>0) view.Field.AdvanceDialogue();
                bool ready=!battle || loop.NativeBattle.HasValue;
                long before=GC.GetAllocatedBytesForCurrentThread(),started=System.Diagnostics.Stopwatch.GetTimestamp();
                view.Field._PhysicsProcess(1d/loop.SceneTickHz);loop._PhysicsProcess(1d/loop.SceneTickHz);
                long elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-started,allocated=GC.GetAllocatedBytesForCurrentThread()-before;
                if(profile && allocated!=0)GD.Print($"XENO_FIELD_ALLOCATION tick={view.Field.ActorPresentationTick} bytes={allocated} renderer={view.Field.CpuTimings!.AllocatedBytes} motion={view.Field.CpuTimings.MotionBytes} characters={view.Field.CpuTimings.CharactersBytes} camera={view.Field.CpuTimings.CameraBytes} jobs={view.Field.CpuTimings.JobsBytes} dialogue={view.Field.CpuTimings.DialogueBytes}");
                if (ready && ++warm>64) { durations[measured++]=elapsed;bytes+=allocated;total+=elapsed;worst=Math.Max(worst,elapsed); }
                if (measured==ticks)
                {
                    if(Array.IndexOf(OS.GetCmdlineUserArgs(),"--require-zero-allocation")>=0 && bytes!=0)throw new InvalidOperationException("Native field ticks allocated "+bytes+" bytes.");
                    Array.Sort(durations);double micros=1e6/System.Diagnostics.Stopwatch.Frequency;
                    GD.Print($"XENO_NATIVE_FIELD_BENCHMARK scene={(battle?"opening_combat":"village")} ticks={ticks} source_hz={loop.SceneTickHz} mean_us={total*micros/ticks:F3} p95_us={durations[(ticks-1)*95/100]*micros:F3} max_us={worst*micros:F3} allocated_bytes={bytes} managed_live={GC.GetTotalMemory(false)} renderer=shared state_copies=0");
                    if(profile)GD.Print("XENO_FIELD_QUERY_PROFILE facing_queries=",view.Field.CpuTimings!.FacingQueries);
                    loop.Paused=true;GetTree().Quit();return;
                }
                if (step%4==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            throw new InvalidOperationException("The source scene did not reach its benchmark phase.");
        }
        catch (Exception error) { GD.PushError(error.ToString());GetTree().Quit(1); }
        finally { Input.ActionRelease("ui_accept");Input.ActionRelease("ui_right"); }
    }
}
