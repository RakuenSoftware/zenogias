// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Xeno.Tests;

/// <summary>Isolated original street-label input contract. The p62 context precedes load;
/// this is not an earned market visit or campaign checkpoint.</summary>
public partial class FieldNavigationWindowViewContracts : Node
{
    private TitleLoop _loop = null!;
    private string? _held;
    private int _tick;

    private async Task Step(string? action)
    {
        if (_held != action)
        {
            if (_held != null) RouteBattlePlayer.PressInput(_held, false);
            if (action != null) RouteBattlePlayer.PressInput(action, true);
            _held = action;
        }
        _loop._PhysicsProcess(1.0 / 60);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _tick++;
        if (_loop.Failure != "") throw new InvalidOperationException(_loop.Failure);
    }

    private async Task StoryWindow(DiscFieldView view, bool baseline)
    {
        var reader = new RouteDialogueReadPause();
        bool sawScriptOwned = false;
        int confirmAge = 0;
        for (int frame = 0; frame < 1800; frame++)
        {
            var foreground = view.Host.DialogueWindows.Windows.FirstOrDefault(w => w.Closing == 0 && w.Age == 0);
            bool movement = RouteDialogueReadPause.MovementOwnsInput(view.Host.DialogueWindows,
                true, !view.Host.PlayerControlHeld, false, baseline || view.Host.PlayerControlTicked);
            if (foreground != null && !view.Host.PlayerControlHeld && !view.Host.PlayerControlTicked)
            {
                if (!sawScriptOwned)
                    GD.Print($"NAV_STORY_WINDOW tick={_tick} owner={foreground.Owner} anchor={foreground.Actor} flags={foreground.Flags:x} independent={foreground.Independent} control_ticked={view.Host.PlayerControlTicked}");
                sawScriptOwned = true;
            }
            if (view.Interpreter.Get(0) == 67 && view.Host.PlayerControlTicked && !view.Host.WindowsOpen) break;
            bool draining = reader.ObserveClosed(view.Host.DialogueWindows, view.Host.DialogueFrames);
            if (draining && !movement) { confirmAge = 0; await Step(null); continue; }
            string? action = movement ? "ui_up" : null;
            if (!movement && ++confirmAge % 12 < RouteBattlePlayer.Tap) action = "ui_accept";
            await Step(action);
        }
        await Step(null);
        bool finished = view.Interpreter.Get(0) == 67 && view.Host.PlayerControlTicked && !view.Host.WindowsOpen;
        if (!sawScriptOwned || (baseline ? finished : !finished))
            throw new InvalidOperationException($"Original automatic story: finished={finished}, script_window={sawScriptOwned}, GP={view.Interpreter.Get(0)}.");
        GD.Print($"NAV_STORY_PASS baseline={baseline} gp={view.Interpreter.Get(0)} control_ticked={view.Host.PlayerControlTicked} window={view.Host.WindowsOpen}");
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int status = 1;
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            bool baseline = args.Contains("--baseline");
            bool timed = args.Contains("--timed");
            bool story = args.Contains("--story");
            string card = args.Single(a => a.StartsWith("--world-card="))[13..];
            byte[] before = File.ReadAllBytes(card);
            _loop = GetNode<TitleLoop>("/root/TitleLoop");
            _loop.SetPhysicsProcess(false);
            _loop.Campaign = TitleLoop.ReadCard(before, DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            _loop.Campaign.Variables.Write(0, story ? 66 : 62); // Explicit initial analysis context only.
            if (story)
            {
                _loop.Campaign.LeaveParty(0); _loop.Campaign.LeaveParty(2); _loop.Campaign.JoinParty(3);
                _loop.Campaign.Variables.Write(0x82, 0x306b);
                _loop.Campaign.Variables.Write(0x84, 3);
            }
            _loop.ChangeField(story ? 105 : 101, story ? 0 : 1);
            for (int frame = 0; frame < 1200 && (!IsInstanceValid(_loop.DiscField) || _loop.DiscField!.Host.SceneData == null); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var view = _loop.DiscField ?? throw new InvalidOperationException("No native field view.");
            for (int frame = 0; frame < 120; frame++) await Step(null);
            if (story)
            {
                await StoryWindow(view, baseline);
                if (!before.AsSpan().SequenceEqual(File.ReadAllBytes(card))) throw new InvalidOperationException("Source card changed.");
                GD.Print("NAV_STORY_CARD_UNCHANGED");
                GetTree().Quit(0);
                return;
            }
            bool reached = false, movedWithLabel = false;
            int confirmAge = 0, applied = 0;
            var ways = new Dictionary<string, (double X, double Z)>();
            for (int frame = 0; frame < (timed ? 180 : 3600) && _loop.FieldId == 101; frame++)
            {
                int actor = view.Host.ControlledActor;
                view.Host.TryActorPosition(actor, out var position);
                bool inGoal = RouteFieldTrigger.Contains(view.Host.TriggerBlock, 3,
                    position.X >> 16, position.Y >> 16, position.Z >> 16, view.Host.Actor(actor).Height, false);
                if (inGoal && !reached)
                    GD.Print($"NAV_WINDOW_GOAL tick={_tick} at={position.Integer} windows={view.Host.WindowsOpen}");
                reached |= inGoal;
                bool movement = RouteDialogueReadPause.MovementOwnsInput(view.Host.DialogueWindows,
                    timed || !reached, view.State.Control.PlayerHold == 0, false, view.Host.PlayerControlTicked);
                if (baseline) movement &= !view.Host.WindowsOpen;
                string? action = null;
                if (movement)
                {
                    ValidateDiscOpening.CameraWays(view, ways);
                    action = ways.OrderByDescending(p => p.Value.Z / Math.Sqrt(p.Value.X * p.Value.X + p.Value.Z * p.Value.Z)).First().Key;
                    if (view.Host.WindowsOpen) movedWithLabel = true;
                    confirmAge = 0; applied++;
                }
                else if (++confirmAge % 12 < RouteBattlePlayer.Tap) action = "ui_accept";
                if (frame % 120 == 0)
                    GD.Print($"NAV_WINDOW_FRAME tick={_tick} at={position.Integer} hold={view.State.Control.PlayerHold} control_ticked={view.Host.PlayerControlTicked} window={view.Host.WindowsOpen} movement={movement} action={action ?? "none"}");
                await Step(action);
            }
            await Step(null);
            int destination = timed ? 101 : baseline ? 102 : 125;
            if (_loop.FieldId != destination || !baseline && (!movedWithLabel || !timed && !reached))
                throw new InvalidOperationException($"Unexpected destination {_loop.FieldId}/{_loop.FieldEntry}; goal={reached}, movedWithLabel={movedWithLabel}.");
            if (timed && (applied != 180 || _tick != 301 ||
                (view.Host.ActorPosition(view.Host.ControlledActor).Z >> 16) < -1524))
                throw new InvalidOperationException($"Timed movement paused: applied={applied}, tick={_tick}.");
            for (int frame = 0; frame < 1200 && (!IsInstanceValid(_loop.DiscField) || _loop.DiscField!.FieldId != destination || _loop.DiscField.Host.SceneData == null); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            for (int frame = 0; frame < 120; frame++) await Step(null);
            if (!before.AsSpan().SequenceEqual(File.ReadAllBytes(card))) throw new InvalidOperationException("Source card changed.");
            GD.Print($"NAV_WINDOW_PASS baseline={baseline} timed={timed} applied={applied} field={_loop.FieldId} entry={_loop.FieldEntry} goal={reached} moved_with_label={movedWithLabel} card_unchanged=1 constructed_analysis_only=1");
            status = 0;
        }
        catch (Exception error) { GD.PrintErr("NAV_WINDOW_ERROR " + error); }
        if (_held != null) RouteBattlePlayer.PressInput(_held, false);
        GetTree().Quit(status);
    }
}
