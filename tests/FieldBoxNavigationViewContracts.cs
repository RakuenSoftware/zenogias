// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xeno.Field;
namespace Xeno.Tests;

// Isolated p57/nearby-pose fixture. After setup, only normal pads and original field scripts move or depart.
public partial class FieldBoxNavigationViewContracts : Node
{
    TitleLoop loop = null!; string? held;
    async Task Tick(string? input = null)
    {
        if (held != input) { if (held != null) RouteBattlePlayer.PressInput(held, false); if (input != null) RouteBattlePlayer.PressInput(input, true); held = input; }
        loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (loop.Failure != "") throw new Exception(loop.Failure);
    }
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null; int result = 1;
        try
        {
            loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            string card = OS.GetCmdlineUserArgs().First(a => a.StartsWith("--world-card="))[13..]; byte[] original = File.ReadAllBytes(card);
            loop.Campaign = TitleLoop.ReadCard(original, DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            loop.Campaign.Variables.Write(0, 57); loop.Campaign.Variables.Write(0x1c2, loop.Campaign.Variables.Read(0x1c2, false) | 0x1203);
            loop.ChangeField(79, 0);
            for (int t = 0; t < 1200 && (!GodotObject.IsInstanceValid(loop.DiscField) || loop.DiscField!.Host.SceneData == null); t++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var view = loop.DiscField ?? throw new Exception("No field79"); for (int t = 0; t < 120; t++) await Tick();
            int player = view.Host.ControlledActor; view.Host.PlaceActor(player, -239, -323);
            int facing = 0; bool talked = false; int questions = 0; bool wasQuestion = false;
            double bestDistance = double.MaxValue; int stuck = 0;
            var ways = new Dictionary<string, (double X, double Z)>();
            for (int t = 0; t < 6000 && loop.FieldId == 79; t++)
            {
                view.Host.TryActorPosition(player, out var me); var window = view.Host.DialogueWindows.Windows.FirstOrDefault(w => w.Closing == 0);
                bool question = window is { Owner: 34, Choice: 0, Age: 0, Transition: 0 }; if (question && !wasQuestion) questions++; wasQuestion = question;
                bool running = view.Interpreter.Entities[34].Slots.Any(s => !s.IsFree && s.Script == 2 && s.Priority == 3); talked |= running;
                string? want = null;
                if (window != null || view.Host.PlayerControlHeld) { if (t % 12 < 4) want = "ui_accept"; }
                else
                {
                    var target = view.Host.ActorPosition(34); double dx = (target.X - me.X) / 65536.0, dz = (target.Z - me.Z) / 65536.0;
                    double distance = Math.Sqrt(dx * dx + dz * dz);
                    if (distance < bestDistance - 1) { bestDistance = distance; stuck = 0; } else stuck++;
                    bool reached = RouteFieldTalk.BoxReached(view.Host, 34, me);
                    if (!reached || facing < 8)
                    {
                        if (reached) facing++;
                        else
                        {
                            var aim = ValidateDiscOpening.NavigateAim(view.Host.Walkmesh, view.Host, view.Interpreter, me, target.X >> 16, target.Z >> 16, -1, out var goal, 34);
                            if (goal == null || aim == null) throw new Exception("No grounded box approach");
                            dx = aim.Value.X - me.X / 65536.0; dz = aim.Value.Z - me.Z / 65536.0;
                            // The same ordinary side step policy used by ValidateDiscOpening when walking stalls.
                            if (stuck >= 240 && stuck % 240 < 40)
                            { int side = (stuck / 240) % 2 == 1 ? 1 : -1; (dx, dz) = (-dz * side + dx * 0.2, dx * side + dz * 0.2); }
                        }
                        ValidateDiscOpening.CameraWays(view, ways);
                        want = ways.OrderByDescending(p => (p.Value.X * dx + p.Value.Z * dz) / Math.Sqrt(p.Value.X * p.Value.X + p.Value.Z * p.Value.Z)).First().Key;
                        if (!reached && RouteFieldAvoidance.Alternative(view.Host, view.Interpreter, view.Host.Walkmesh!, me, ways, want, dx, dz, 34, out _) is { } around) want = around;
                    }
                    else if (t % 12 < 4) want = "ui_accept";
                }
                if (t % 240 == 0) GD.Print($"BOX_NAV_TRACE tick={t} at={me.X >> 16},{me.Y >> 16},{me.Z >> 16} facing={facing} talk={talked} hold={view.Host.PlayerControlHeld} pad={want}");
                await Tick(want);
            }
            if (loop.FieldId != 84 || !talked || questions != 1) throw new Exception($"Hangar departure failed field={loop.FieldId} talk={talked} questions={questions}");
            for (int t = 0; t < 120 && (!GodotObject.IsInstanceValid(loop.DiscField) || loop.DiscField!.Host.SceneData == null); t++) await Tick();
            if (!original.SequenceEqual(File.ReadAllBytes(card))) throw new Exception("Fixture changed card");
            GD.Print("FIELD_BOX_NAVIGATION_VIEW_PASS field=79 actor=34 ordinary_walk=1 question=1 departure=84 analysis_only=1 card_unchanged=1"); result = 0;
        }
        catch (Exception error) { GD.PrintErr("FIELD_BOX_NAVIGATION_VIEW_ERROR " + error); }
        if (held != null) RouteBattlePlayer.PressInput(held, false); GetTree().Quit(result);
    }
}
