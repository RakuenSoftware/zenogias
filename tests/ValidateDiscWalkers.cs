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
            int field = 141, entry = 0, ticks = 600; string capture = ""; bool roam = false; string held = ""; int seek = -1;
            // --seek=A: the player first learns which way each direction button walks (held 10 ticks each), then holds the
            // button whose walk points most toward actor A, tapping circle as it goes (a player steering to an NPC).
            var learned = new Dictionary<string, (double X, double Z)>(); Fixed3 learnFrom = default;
            string[] directions = ["ui_up", "ui_right", "ui_down", "ui_left"]; var talking = new HashSet<(int, int)>(); var captureTicks = new HashSet<int>();
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
                else if (arg.StartsWith("--entry=", StringComparison.Ordinal)) entry = int.Parse(arg[8..]);
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
                else if (arg.StartsWith("--capture-ticks=", StringComparison.Ordinal)) foreach (var t in arg[16..].Split(',')) captureTicks.Add(int.Parse(t));
                else if (arg == "--roam") roam = true;
                else if (arg.StartsWith("--seek=", StringComparison.Ordinal)) { roam = true; seek = int.Parse(arg[7..]); }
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
                    // --roam: a player walking the field (a direction held for 45 ticks in turn) and tapping circle (talk) every
                    // 20 ticks; dialogue is advanced the same way.
                    Press("ui_accept", (view.Field.Dialogues.Count > 0 || roam) && tick % (roam ? 20 : 12) < 2);
                    if (roam)
                    {
                        string direction = view.Field.Dialogues.Count > 0 ? "" : directions[tick / 45 % 4];
                        int player = view.Host.ControlledActor;
                        if (seek >= 0 && view.Field.Dialogues.Count == 0 && view.Host.TryActorPosition(player, out var me))
                        {
                            int phase = tick / 10;
                            if (phase < 4)
                            {
                                direction = directions[phase];
                                if (tick % 10 == 0) learnFrom = me;
                                if (tick % 10 == 9) learned[direction] = ((me.X - learnFrom.X) / 65536.0, (me.Z - learnFrom.Z) / 65536.0);
                            }
                            else if (view.Host.TryActorPosition(seek, out var goal))
                            {
                                double gx = (goal.X - me.X) / 65536.0, gz = (goal.Z - me.Z) / 65536.0, best = double.MinValue;
                                foreach (var (button, way) in learned)
                                {
                                    double length = Math.Sqrt(way.X * way.X + way.Z * way.Z); if (length < 1e-6) continue;
                                    double score = (way.X * gx + way.Z * gz) / length;
                                    if (score > best) { best = score; direction = button; }
                                }
                                if (Math.Sqrt(gx * gx + gz * gz) < 24) direction = "";   // close enough: stand and talk
                            }
                        }
                        if (held != direction) { if (held != "") Press(held, false); if (direction != "") Press(direction, true); held = direction; }
                    }
                    var vm = view.Interpreter; frames++;
                    // Scripts the talk / contact check (8008399c) started: script 2 (talk) or 3 (contact) in a slot.
                    for (int actor = 0; actor < vm.Entities.Length; actor++)
                        for (int slot = 0; slot < 8; slot++)
                        {
                            int script = vm.Entities[actor].Slots[slot].Script;
                            if (script is 2 or 3 && talking.Add((actor, slot))) GD.Print($"DISC_WALKERS tick={tick} field={view.FieldId} {(script == 2 ? "talk" : "contact")} actor={actor} slot={slot}");
                            else if (script is not (2 or 3)) talking.Remove((actor, slot));
                        }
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
                    if (tick % 30 == 0)
                        foreach (int traced in new[] { view.Host.ControlledActor, 10 })
                        {
                            if ((uint)traced >= (uint)vm.Entities.Length) continue;
                            var e = vm.Entities[traced]; var w = view.Host.Actor(traced);
                            view.Host.TryActorPosition(traced, out var tp);
                            GD.Print($"DISC_WALKERS trace tick={tick} actor={traced} at=({tp.X >> 16},{tp.Z >> 16}) f0={e.Flags0:x8} f4={e.Flags4:x8} obj={e.ObjectFlags:x4} dir={w.Direction:x4} d106={w.Direction106:x4} vel=({w.Velocity.X:x},{w.Velocity.Z:x}) speed18={w.ModelSpeed:x} rate={w.ModelRate:x} anim={w.Animation} walkanim={w.WalkAnimation} idle={w.IdleAnimation} spd76={w.AnimationSpeed:x} pc={e.Pc:x4} pad={view.State.Input.Buttons:x} hold={view.State.Control.PlayerHold}");
                        }
                    if (tick % 30 == 0 && view.Host.ChildrenDrawing is { } children && children != (0, 0)) GD.Print($"DISC_WALKERS tick={tick} field={view.FieldId} children sprites={children.Sprites} models={children.Models} tasks={view.Host.SpriteVm.Tasks.Count}");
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
        foreach (var direction in new[] { "ui_up", "ui_right", "ui_down", "ui_left" }) Press(direction, false);
        GetTree().Quit(code);
    }
}
