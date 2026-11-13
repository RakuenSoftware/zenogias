using Godot;
using System;
using System.Linq;
using Xeno.Battling;

namespace Xeno.Tests;

/// <summary>
/// A Battling bout end to end on the disc path, played like a player from field 221's own start. No save reaches the
/// Kislev lobby yet (the route lanes' earned saves end at Blackmoon Forest, field 22), so the run starts field 221 at entry 0
/// as a fresh field on New Game's campaign from the kernel, with no variable written: the state it lacks is the story up to
/// the lobby (game progress, variable 0, is New Game's, not the 0x75 the lobby's gates at 0404 compare with; the lobby's
/// opening 0x402 unseen, so the opening 00a3.. plays). Everything is the pad: confirm through dialogues, walk (trying pad
/// directions and keeping the one that closes in) to the strip in front of the barker's counter (actor 7, a box actor:
/// talk volume x -1..91, z 119..391; the walkable strip ends at z 140), press circle to talk; a two-way choice of the
/// bout offer (a26 near 1638) is answered with its second line (1647 accepts), any other choice with its first. When
/// the lobby launches (fe bf) the Battling program runs with the pad driven like a player until it leaves; the kept field
/// restarts and reads the result (fe c0 into 0x404). Nothing is injected: no variable, result, position or damage.
/// Prints what the field did when the bout is never offered (the missing story state).
/// Args: --capture=&lt;prefix&gt; [--ticks=N] [--max-bout-frames=N].
/// </summary>
public partial class ValidateDiscBattling : Node
{
    const int Field = 221, Barker = 7, Flags = 0x246, Result = 0x404, Opening = 0x402;
    /// <summary>The eight pad directions as the actions held for them.</summary>
    static readonly string[][] Pads = [["ui_up"], ["ui_up", "ui_right"], ["ui_right"], ["ui_down", "ui_right"], ["ui_down"], ["ui_down", "ui_left"], ["ui_left"], ["ui_up", "ui_left"]];
    static void Hold(string[] actions, bool pressed) { foreach (string action in actions) Press(action, pressed); }
    static readonly string[] Directions = ["ui_up", "ui_right", "ui_down", "ui_left"];
    static readonly string[] Held = ["ui_up", "ui_right", "ui_down", "ui_left", "ui_accept", "battle_medium"];

    static void Press(string action, bool pressed) { if (pressed) Input.ActionPress(action); else Input.ActionRelease(action); }
    static void ReleaseAll() { foreach (string action in Held) Input.ActionRelease(action); }

    async System.Threading.Tasks.Task Capture(string prefix, string name)
    {
        if (prefix == "") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage(); image.SavePng($"{prefix}-{name}.png");
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1; string capture = ""; int ticks = 40000, maxBout = 30000;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
            else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
            else if (arg.StartsWith("--max-bout-frames=", StringComparison.Ordinal)) maxBout = int.Parse(arg[18..]);
        }
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            DiscFieldView.InterpreterCreated = vm => GD.Print($"DISC_BATTLING fresh field progress=0x{vm.Get(0):x} var246=0x{vm.Get(Flags):x4} var402={vm.Get(Opening)}");
            loop.Campaign = null; loop.ChangeField(Field, 0);
            bool talked = false, captured = false, pressedAtCounter = false; int phase = 0; int trial = 0, trialStart = 0, chosen = 0, escape = 0; long trialFrom = long.MaxValue, bestGain = 0; var random = new Random(7);
            byte boutResult = 0xff; int boutFrames = 0;
            for (int tick = 0; tick < ticks; tick++)
            {
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                if (loop.ActiveBattling is { } request)
                {
                    ReleaseAll();
                    GD.Print($"DISC_BATTLING request launch={request.Launch} rule={request.Rule} gears={request.PlayerGear}:{request.OpponentGear} rounds={request.Rounds} level={request.Level} tick={tick}");
                    BattlingMode? mode = null;
                    for (int wait = 0; wait < 600 && mode == null && loop.Failure == ""; wait++)
                    {
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        mode = GetTree().Root.FindChildren("*", "", true, false).OfType<BattlingMode>().FirstOrDefault(found => found.Match != null);
                    }
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                    if (mode == null) throw new InvalidOperationException("The Battling program did not start.");
                    mode.Driven = true; var match = mode.Match;
                    ushort[] masks = [0x1000, 0x2000, 0x4000, 0x8000, 0x3000, 0x6000, 0xc000, 0x9000];
                    int direction = 0, step = 0, start = 0, nearest = int.MaxValue; bool settled = false;
                    for (int frame = 0; frame < maxBout && !mode.Finished; frame++)
                    {
                        // The pad like a player: in a fight, try each stick direction for a while and keep the one that brought the
                        // opponent nearest; near it, press attack strings (triangle, triangle, circle); on the result table circle.
                        ushort held = 0;
                        if (match.Program == 1)
                        {
                            int distance = match.State.DistanceXZ;
                            if (distance > 0x1c0)
                            {
                                if (!settled && frame - start >= 20) { if (distance < nearest) { nearest = distance; direction = step; } step++; start = frame; if (step == masks.Length) { settled = true; step = direction; } }
                                held = masks[settled ? direction : step];
                                if (settled && frame % 240 == 0) { settled = false; step = 0; start = frame; nearest = int.MaxValue; }
                            }
                            else { int phaseOf = frame % 12; held = phaseOf is 0 or 4 ? (ushort)0x10 : phaseOf == 8 ? (ushort)0x20 : (ushort)0; }
                        }
                        else if (frame % 2 == 0) held = 0x20;
                        Press("ui_up", (held & 0x1000) != 0); Press("ui_right", (held & 0x2000) != 0); Press("ui_down", (held & 0x4000) != 0); Press("ui_left", (held & 0x8000) != 0);
                        Press("battle_medium", (held & 0x10) != 0); Press("ui_accept", (held & 0x20) != 0);
                        mode.Step(); boutFrames++;
                        if (frame == 900) await Capture(capture, "bout");
                        if (frame % 100 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    }
                    ReleaseAll();
                    if (!mode.Finished) throw new InvalidOperationException($"The bout did not finish within {maxBout} frames.");
                    boutResult = match.Result;
                    GD.Print($"DISC_BATTLING bout frames={boutFrames} wins={match.FirstWins}:{match.SecondWins} result=0x{boutResult:x2}");
                    for (int wait = 0; wait < 600 && !IsInstanceValid(loop.DiscField) && loop.Failure == ""; wait++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                    if (!IsInstanceValid(loop.DiscField)) throw new InvalidOperationException("The kept field did not resume.");
                    phase = 3; GD.Print($"DISC_BATTLING resumed field={loop.DiscField!.FieldId} var246=0x{loop.DiscField.Interpreter.Get(Flags):x4} var404=0x{loop.DiscField.Interpreter.Get(Result):x4}");
                    continue;
                }
                if (IsInstanceValid(loop.DiscField))
                {
                    var view = loop.DiscField!; var vm = view.Interpreter; var host = view.Host;
                    if (phase == 3)
                    {
                        // After the bout: the kept field's scripts read the result (actor 8 script 1: 046e clears bit 3, 04b1 fe c0).
                        if ((vm.Get(Flags) & 0x8) == 0 && vm.Get(Result) == boutResult)
                        {
                            await Capture(capture, "resumed");
                            GD.Print($"XENO_DISC_BATTLING_PASS field={view.FieldId} result=0x{boutResult:x2} var404=0x{vm.Get(Result):x4} var246=0x{vm.Get(Flags):x4} bout_frames={boutFrames} tick={tick}");
                            code = 0; break;
                        }
                        if (tick % 60 == 0) GD.Print($"DISC_BATTLING after tick={tick} var246=0x{vm.Get(Flags):x4} var404=0x{vm.Get(Result):x4}");
                    }
                    var windows = host.DialogueWindows.Windows;
                    var choosing = windows.FirstOrDefault(window => window.Choice == 0);
                    bool dialogue = view.Field.Dialogues.Count > 0 || windows.Any(window => window.State >= 0);
                    foreach (string action in Directions) Press(action, false);
                    if (choosing != null)
                    {
                        // The bout offer (a26 at 1638) is accepted with its second line (1647); any other choice takes its first.
                        int owner = choosing.Owner; int pc = owner is >= 0 and < 0x100 ? vm.Entities[owner].Pc : 0;
                        int target = choosing.ChoiceCount == 2 && owner == 26 && pc is >= 0x1620 and < 0x1660 ? 1 : 0;
                        if (choosing.ChoiceCursor < target) Press("ui_down", tick % 8 < 2); else Press("ui_accept", tick % 8 < 2);
                    }
                    else if (dialogue || !host.PlayerControlTicked)
                    {
                        // A dialogue that opens after circle was pressed at the counter is the barker's talk.
                        if (dialogue && pressedAtCounter) talked = true;
                        Press("ui_accept", tick % 12 < 2);
                    }
                    else if (talked && phase == 0)
                    {
                        // The talk ended with control back and no bout: the lobby's barker offers bouts only at game progress
                        // 0x75 (a7 slot 2, 0404: 86 75 -> 0409 calls a26's offer; any other progress goes on to 040d, the
                        // registration lines of a26 script 4).
                        GD.Print($"DISC_BATTLING the barker talked without offering a bout: game progress (variable 0) is 0x{vm.Get(0):x}, the offer needs 0x75 (a7 0404); var246=0x{vm.Get(Flags):x4}");
                        break;
                    }
                    else if (!talked)
                    {
                        Press("ui_accept", false);
                        var player = host.ActorPosition(host.ControlledActor); var barker = host.ActorPosition(Barker);
                        // The strip in front of the counter: the barker's x, 125 in front of him (his talk volume reaches z 119).
                        long tx = barker.X >> 16, tz = (barker.Z >> 16) - 125;
                        long dx = (player.X >> 16) - tx, dz = (player.Z >> 16) - tz; long distance = dx * dx + dz * dz;
                        if (!captured) { await Capture(capture, "lobby"); captured = true; }
                        if (distance < 12 * 12)
                        {
                            Hold(Pads[chosen], false); Press("ui_accept", tick % 12 < 4);   // a press held for a few frames, as a player's is
                            pressedAtCounter = true;
                        }
                        else
                        {
                            if (escape > 0) { escape--; Hold(Pads[chosen], true); }
                            else
                            {
                                if (tick - trialStart >= 12)
                                {
                                    long gain = trialFrom - distance;
                                    if (trial < Pads.Length) { if (gain > bestGain) { bestGain = gain; chosen = trial; } trial++; }
                                    else if (gain <= 0) trial = 0;
                                    if (trial == Pads.Length) { if (bestGain <= 0) { chosen = random.Next(Pads.Length); escape = 45; trial = 0; } else trial = Pads.Length + 1; bestGain = 0; }
                                    trialStart = tick; trialFrom = distance;
                                }
                                foreach (var pad in Pads) Hold(pad, false);
                                Hold(Pads[trial < Pads.Length ? trial : chosen], true);
                            }
                        }
                        if (tick % 120 == 0) GD.Print($"DISC_BATTLING approach tick={tick} player=({player.X >> 16},{player.Z >> 16}) target=({tx},{tz}) distance={Math.Sqrt(distance):F0}");
                    }
                    if (tick % 300 == 0 && dialogue)
                        GD.Print($"DISC_BATTLING dialogue tick={tick} windows=[{string.Join(' ', windows.Select(w => $"{w.State}/{w.Choice}/{w.Prompt}"))}] scripts=[{string.Join(' ', Enumerable.Range(0, vm.Entities.Length).Where(a => vm.Entities[a].Pc != 0).Select(a => $"{a}:{vm.Entities[a].Pc:x4}"))}]");
                    if (tick % 300 == 0) GD.Print($"DISC_BATTLING tick={tick} field={view.FieldId} control={host.PlayerControlTicked} dialogue={dialogue} choosing={choosing != null} talked={talked} var246=0x{vm.Get(Flags):x4}");
                }
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (code != 0) GD.Print("DISC_BATTLING the field did not read a bout result within the ticks");
        }
        catch (Exception error) { GD.PrintErr("DISC_BATTLING error " + error); }
        ReleaseAll();
        GetTree().Quit(code);
    }
}
