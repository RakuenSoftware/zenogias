// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>Analysis-only original child conversation. Initial prerequisite/pose construction precedes normal pad input;
/// no earned quest, campaign traversal or save is claimed.</summary>
public partial class FieldTalkDrainViewContracts : Node
{
    private TitleLoop _loop = null!;
    private DiscFieldView _view = null!;
    private string? _held;
    private int _tick;
    private long _executed;
    private int _traceActor = 41;

    private async Task Step(string? action = null, int frames = 1)
    {
        if (action != _held)
        {
            if (_held != null) RouteBattlePlayer.PressInput(_held, false);
            if (action != null) RouteBattlePlayer.PressInput(action, true);
            _held = action;
        }
        for (int i = 0; i < frames; i++)
        {
            _loop._PhysicsProcess(1.0 / 60);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _tick++;
            if (_loop.Failure != "") throw new InvalidOperationException(_loop.Failure);
            var vm = _view.Interpreter;
            if (vm.Executed == _executed) continue;
            _executed = vm.Executed;
            var entity = vm.Entities[_traceActor];
            bool active = entity.Slots.Any(s => !s.IsFree && s.Script == 2 && s.Priority == 3);
            string slots = string.Join(';', entity.Slots.Select((s, n) => $"{n}:{s.Script}/{s.Priority}/{s.Pc:x4}/{s.IsFree}"));
            string windows = string.Join(';', _view.Host.DialogueWindows.Windows.Select((w, n) => $"{n}:{w.Owner}/{w.Closing}/{w.Choice}/{w.Transition}"));
            GD.Print($"TALK_DRAIN_FRAME tick={_tick} actor={_traceActor} pressed={_view.State.Input.FramePressed:x} hold={_view.State.Control.PlayerHold} active={active} f4={entity.Flags4:x} pc={entity.Pc:x4} clue={vm.Get(0x82):x} slots={slots} windows={windows}");
        }
    }

    private async Task Tap(string action)
    {
        await Step(action, 4);
        await Step(null, 4);
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int exit = 1;
        string card = "";
        byte[] before = [];
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            bool baseline = args.Contains("--baseline");
            bool lastAnswer = args.Contains("--last-answer");
            bool well = args.Contains("--well-call");
            bool movementBaseline = args.Contains("--movement-baseline");
            bool delegated = false;
            int target = well ? 44 : 41;
            _traceActor = target;
            card = args.Single(a => a.StartsWith("--world-card="))[13..];
            before = File.ReadAllBytes(card);
            _loop = GetNode<TitleLoop>("/root/TitleLoop");
            _loop.SetPhysicsProcess(false);
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            _loop.Campaign = TitleLoop.ReadCard(before, disc);
            // Source-qualified pre-child phase: the original old-man/well prerequisite has already run in C74.
            // These explicit initial method-test inputs are never written into a campaign card.
            _loop.Campaign.Variables.Write(0, 62);
            _loop.Campaign.Variables.Write(0x82, well ? 3 | 64 : 3 | 8 | 64);
            _loop.Campaign.Variables.Write(0x88, 0);
            _loop.ChangeField(102, 0);
            for (int i = 0; i < 1200 && (!IsInstanceValid(_loop.DiscField) || _loop.DiscField!.Host.SceneData == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _view = _loop.DiscField ?? throw new InvalidOperationException("No field102.");
            for (int i = 0; i < 120; i++) await Step();
            _view.Host.SetActorLayer(_view.Host.ControlledActor, well ? 1 : 0);
            _view.Host.PlaceActor(_view.Host.ControlledActor, well ? 1337 : -1069, well ? 147 : 1233);
            var ways = new Dictionary<string, (double X, double Z)>();
            ValidateDiscOpening.CameraWays(_view, ways);
            string face = ways.OrderByDescending(p => (p.Value.X * (well ? 28 : 31) + p.Value.Z * (well ? -60 : 24)) /
                Math.Sqrt(p.Value.X * p.Value.X + p.Value.Z * p.Value.Z)).First().Key;
            await Step(face, 6);
            await Step(null, 8);
            GD.Print($"TALK_DRAIN_STAGE analysis=62/823/826 baseline={baseline} pose={_view.Host.ActorPosition(_view.Host.ControlledActor).Integer} face={face}");

            var receipt = new RouteFieldInteraction();
            var staleCallback = new RouteFieldInteraction();
            var reading = new RouteDialogueReadPause();
            var answers = new Queue<int>(lastAnswer ? [1] : [1, 1]); // A future answer, when present, must survive.
            int choices = 0, arrived = 0, confirmAge = 0;
            bool complete = false, callbackGapLogged = false;
            for (int outer = 0; outer < 6000; outer++)
            {
                if (well && delegated && staleCallback.Observe(_view.Interpreter, 2, 42, _loop.DiscMenuOpen || _loop.MainMenu.IsOpen))
                    throw new InvalidOperationException("Delegated script5/window falsely admitted a fresh actor42 Talk2.");
                if (well && receipt.Started && !callbackGapLogged &&
                    !_view.Interpreter.Entities[target].Slots.Any(slot => !slot.IsFree && slot.Script == 2 && slot.Priority == 3) &&
                    _view.Host.DialogueWindows.Find(target) < 0 && !_view.Host.PlayerControlHeld)
                {
                    callbackGapLogged = true;
                    GD.Print($"WELL_SLOT_END_BEFORE_CALLBACK tick={_tick} flags82={_view.Interpreter.Get(0x82):x} callback_pc={_view.Interpreter.Entities[42].Pc:x4} windows={string.Join(',', _view.Host.DialogueWindows.Windows.Where(w => w.Closing == 0).Select(w => w.Owner))}");
                }
                if (well && movementBaseline && delegated && outer >= 1200)
                { complete = false; break; }
                if (well && delegated && (_view.Interpreter.Get(0x82) & 8) != 0 && !_view.Host.WindowsOpen)
                {
                    complete = true;
                    GD.Print($"WELL_DELEGATE_COMPLETE tick={_tick} flags82={_view.Interpreter.Get(0x82):x}");
                    break;
                }
                if (receipt.Observe(_view.Interpreter, delegated ? 1 : 0, target, _loop.DiscMenuOpen || _loop.MainMenu.IsOpen))
                {
                    complete = true;
                    GD.Print($"TALK_DRAIN_RECEIPT target={target} tick={_tick} choices={choices} remaining={answers.Count} flags82={_view.Interpreter.Get(0x82):x}");
                    if (well && !delegated)
                    {
                        delegated = true; target = 41; complete = false; receipt.Reset();
                        continue;
                    }
                    break;
                }
                if (well && _view.Host.DialogueWindows.Windows.Any(w => w.Closing == 0))
                    GD.Print($"WELL_CALL tick={_tick} flags82={_view.Interpreter.Get(0x82):x} target_started={receipt.Started} owner={_view.Host.DialogueWindows.Windows.First(w => w.Closing == 0).Owner}");
                bool movementOwns = well && delegated && RouteDialogueReadPause.MovementOwnsInput(
                    _view.Host.DialogueWindows, true, !_view.Host.PlayerControlHeld,
                    receipt.Started || !movementBaseline, _view.Host.PlayerControlTicked); // actual next goal is explicit actor Talk.
                bool draining = reading.ObserveClosed(_view.Host.DialogueWindows, _view.Host.DialogueFrames);
                if (!baseline && draining && !movementOwns)
                {
                    confirmAge = 0;
                    await Step();
                    continue;
                }
                var foreground = _view.Host.DialogueWindows.Windows.FirstOrDefault(w => w.Closing == 0 && w.Age == 0);
                if (foreground is { Choice: 0 } && answers.Count > 0)
                {
                    reading.Observe(foreground);
                    confirmAge = 0;
                    if (foreground.Transition != 0) { await Step(); continue; }
                    await Step(null, 4);
                    int answer = answers.Peek();
                    for (int n = 0; foreground.ChoiceCursor != answer && n < foreground.ChoiceCount; n++) await Tap("ui_down");
                    if (foreground.ChoiceCursor != answer) throw new InvalidOperationException("Choice cursor did not reach No Thanks.");
                    choices++;
                    GD.Print($"TALK_DRAIN_CHOICE tick={_tick} number={choices} row={answer}");
                    await Tap("ui_accept");
                    answers.Dequeue();
                    if (baseline && choices == 2) break;
                    continue;
                }
                int pause = reading.Observe(foreground);
                if (answers.Count > 0 && pause != 0 && !movementOwns)
                {
                    confirmAge = 0;
                    await Step(null, pause == 2 ? Math.Max(2, _view.FrameVblanks) * 2 : 1);
                    continue;
                }
                string? want = null;
                if (well && delegated && (!_view.Host.WindowsOpen || movementOwns) && !_view.Host.PlayerControlHeld)
                    want = "ui_left"; // prospective next actor lies far away; prior callback window must still be read.
                else if (!receipt.Started && !_view.Host.WindowsOpen && !_view.Host.PlayerControlHeld)
                {
                    RouteFieldInteraction.AwaitUnobservedTalk(true, ref arrived);
                    if (arrived % 12 < 4) want = "ui_accept";
                }
                else if (confirmAge++ % 12 < 4) want = "ui_accept";
                await Step(want);
            }
            await Step();
            bool clue = (_view.Interpreter.Get(0x82) & (well ? 8 : 16)) != 0;
            if (well ? movementBaseline ? complete || choices != 0 || clue : !complete || choices != 0 || !clue : baseline ? complete || choices != 2 : !complete || choices != 1 || answers.Count != (lastAnswer ? 0 : 1) || !clue)
                throw new InvalidOperationException($"Unexpected result complete={complete}, choices={choices}, remaining={answers.Count}, clue={clue}.");
            if (!before.AsSpan().SequenceEqual(File.ReadAllBytes(card))) throw new InvalidOperationException("Source card changed.");
            GD.Print($"FIELD_TALK_DRAIN_VIEW_PASS baseline={baseline} movement_baseline={movementBaseline} complete={complete} choices={choices} remaining={answers.Count} clue={clue} card_unchanged=1");
            exit = 0;
        }
        catch (Exception error) { GD.PrintErr("FIELD_TALK_DRAIN_VIEW_ERROR " + error); }
        if (_held != null) RouteBattlePlayer.PressInput(_held, false);
        GetTree().Quit(exit);
    }
}
