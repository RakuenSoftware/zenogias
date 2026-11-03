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
            loop.StartBattle(new GDictionary { ["asset"] = 1 }); ulong deadline = Time.GetTicksMsec() + 30000;
            while (loop.Paused || !IsInstanceValid(loop.FieldView))
            {
                if (loop.Failure != "" || Time.GetTicksMsec() > deadline) throw new InvalidOperationException("Battle setup: " + loop.Failure);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            var field = loop.FieldView!.Field; double start = Time.GetTicksMsec() / 1000d; int tick = field.PresentationTick; double next = start + 1;
            while (Time.GetTicksMsec() / 1000d - start < 12)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (field.Dialogues.Count > 0) field.AdvanceDialogue();
                double now = Time.GetTicksMsec() / 1000d;
                if (now >= next) { GD.Print($"BATTLE_WALL_CLOCK seconds={now-start:F3} ticks={field.PresentationTick-tick} backlog={loop.SceneTickAccumulator:F2}"); next += 1; }
            }
            double elapsed = Time.GetTicksMsec() / 1000d - start, rate = (field.PresentationTick - tick) / elapsed;
            if (rate < field.PresentationHz * .95 || loop.SceneTickAccumulator > 6) throw new InvalidOperationException($"Battle source clock fell behind wall time: {rate:F2} Hz; backlog {loop.SceneTickAccumulator:F2}.");
            GD.Print($"XENO_BATTLE_TIMING_PASS source_hz={rate:F2} backlog={loop.SceneTickAccumulator:F2}"); loop.Paused = true;
            await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
