using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// Scripted walks on the disc path, as a field sandbox (not a route claim): New Game's campaign from the kernel, field F
/// loaded at entry E and run by its own scripts at 30 Hz with no input (confirm while a dialogue is open). Every actor's
/// movement comes from its scripts through the frame's actor update (FieldInterpreter.ActorFrame) and the one mover. Every
/// 30 ticks it prints the actors that moved (whole field units, the script's +0x104 direction, the slot's pc and opcode);
/// at the end, each actor's path length. Captures (with a renderer) at the given ticks. Args: --disc-root=PATH --field=F
/// [--entry=E] --ticks=N [--capture=PATH --capture-ticks=T1,T2,...].
/// </summary>
public partial class ValidateDiscWalkers : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        void Press(string action, bool pressed) => Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = pressed });
        try
        {
            TitleLoop.DiscFields = true;
            int field = 141, entry = 0, ticks = 600; string capture = ""; var captureTicks = new HashSet<int>();
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
                else if (arg.StartsWith("--entry=", StringComparison.Ordinal)) entry = int.Parse(arg[8..]);
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
                else if (arg.StartsWith("--capture-ticks=", StringComparison.Ordinal)) foreach (var t in arg[16..].Split(',')) captureTicks.Add(int.Parse(t));
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.Campaign = null; loop.ChangeField(field, entry);
            var last = new Dictionary<int, Fixed3>(); var travelled = new Dictionary<int, double>();
            int frames = 0;
            for (int tick = 0; tick < ticks; tick++)
            {
                if (tick % 150 == 0) GD.Print($"DISC_WALKERS progress tick={tick} field={(IsInstanceValid(loop.DiscField) ? loop.DiscField!.FieldId : -1)}");
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                if (IsInstanceValid(loop.DiscField))
                {
                    var view = loop.DiscField!;
                    Press("ui_accept", view.Field.Dialogues.Count > 0 && tick % 12 < 2);
                    var vm = view.Interpreter; frames++;
                    var moved = new List<string>();
                    for (int actor = 0; actor < vm.Entities.Length; actor++)
                    {
                        if (!view.Host.TryActorPosition(actor, out var at)) continue;
                        if (last.TryGetValue(actor, out var before) && before != at)
                        {
                            double dx = (at.X - before.X) / 65536.0, dz = (at.Z - before.Z) / 65536.0;
                            travelled[actor] = travelled.GetValueOrDefault(actor) + Math.Sqrt(dx * dx + dz * dz);
                        }
                        if (tick % 30 == 0 && last.TryGetValue(actor, out var earlier) && travelled.ContainsKey(actor))
                        {
                            var entity = vm.Entities[actor];
                            moved.Add($"{actor}:({at.X >> 16},{at.Y >> 16},{at.Z >> 16}) dir={view.Host.Actor(actor).Direction:x4} pc={entity.Pc:x4} op={FieldOpcodes.Bytes(vm.Code, entity.Pc, 3)}");
                        }
                        last[actor] = at;
                    }
                    if (tick % 30 == 0 && moved.Count > 0) GD.Print($"DISC_WALKERS tick={tick} field={view.FieldId} {string.Join(" ", moved)}");
                    if (captureTicks.Contains(tick) && capture != "" && DisplayServer.GetName() != "headless")
                    {
                        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        using var image = GetViewport().GetTexture().GetImage();
                        string path = $"{(capture.EndsWith(".png", StringComparison.Ordinal) ? capture[..^4] : capture)}-{tick:d4}.png";
                        image.SavePng(path); GD.Print("DISC_WALKERS capture " + path);
                    }
                }
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            var walkers = travelled.Where(kv => kv.Value >= 1).OrderBy(kv => kv.Key).ToList();
            GD.Print($"DISC_WALKERS field={field} frames={frames} walkers={walkers.Count} {string.Join(" ", walkers.Select(kv => $"{kv.Key}:{kv.Value:0}"))}");
            if (walkers.Count > 0) { GD.Print($"DISC_WALKERS_PASS field={field} walkers={walkers.Count}"); code = 0; }
        }
        catch (Exception error) { GD.PrintErr("DISC_WALKERS error " + error.Message); }
        Press("ui_accept", false);
        GetTree().Quit(code);
    }
}
