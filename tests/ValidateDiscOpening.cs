using Godot;
using System;
using System.Collections.Generic;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// New Game on the disc path: the title as installed, then the fields loaded from the copied disc
/// and run by the field interpreter at 30 Hz, driven like a player with real input (Godot input actions that the title
/// loop reads into the pad word): confirm is tapped while a dialogue window is up, and the held directions of
/// <c>--walk</c> are pressed while none is. Prints the windows, field changes, a summary of where every actor's script
/// waits when nothing changes for a while, and the first stop (an opcode not yet implemented names itself).
/// Args: --disc-root=PATH --ticks=N [--capture=PATH (a .png per window, field and stop: PATH-NN.png)]
/// [--walk=DIR:TICKS,... (DIR up/down/left/right/none; the schedule runs while no window is up, the last entry repeats)]
/// [--play (no --walk: hold up/right/down/left in turn, three seconds each, repeating)]. A battle the field starts (an
/// encounter, 71 / fe 84) is reported and ends the run. Presses go through Input.ParseInputEvent (events and held state).
/// </summary>
public partial class ValidateDiscOpening : Node
{
    private static readonly Dictionary<string, string> Directions = new() { ["up"] = "ui_up", ["down"] = "ui_down", ["left"] = "ui_left", ["right"] = "ui_right" };
    private string _capture = ""; private int _captures;

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            // --route=FIELD:X:Z[:t],...: goal-directed walking as a player steers. In each field the player first learns which
            // way each direction button walks (12 ticks each), then holds the button (or pair) whose walk points most toward
            // the next point of that field; ":t" taps circle on arrival (talk / examine). A field change moves on to the next
            // point named for the new field.
            var route = new List<(int Field, int X, int Z, bool Talk)>(); int routeIndexStart = 0; var resumeOnly = new HashSet<int>(); int traceFrom = -1, traceActor = 10, traceEvery = 30, traceField = -1; int routeIndex = 0, learnField = -1, learnTick = 0, arrivedTicks = 0, facing = 0; var jumps = new HashSet<int>(); bool jumpHeld = false, jumpWant = false;
            var learned = new Dictionary<string, (double X, double Z)>(); Fixed3 learnFrom = default; double bestDistance = double.MaxValue; int stuck = 0;
            string[] buttons = ["ui_up", "ui_right", "ui_down", "ui_left"];
            int ticks = 1800; var walk = new List<(string? Action, int Ticks)>(); string[] skips = []; bool battles = false, inBattle = false; int battleStart = 0;
            // Campaign saves the run earns (--save-dir=DIR, never the player's user://saves): a route step FIELD:save writes the
            // next memory-card slot there once the player has control in that field. --continue=N starts from slot N instead of
            // New Game, chosen on the title's load screen (Continue, the slot list) as a player loads it, and the route resumes
            // after its N-th save step.
            string saveDir = ""; int continueSlot = 0, saves = 0;
            // --end-after-route: the run ends 300 frames after its last route step (a final capture of where it stands).
            bool endAfterRoute = false; int routeDoneTick = -1;
            bool heals = true; int healRetry = 0, saveTries = 0, confirmTicks = 4;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) _capture = arg[10..];
                else if (arg.StartsWith("--skip=", StringComparison.Ordinal)) skips = arg[7..].Split(',');
                else if (arg == "--battles") battles = true;
                else if (arg == "--end-after-route") endAfterRoute = true;
                else if (arg == "--no-menu-heal") heals = false;
                // --confirm-ticks=N: how many 60 Hz ticks each confirm tap is held (4 by default, as a player's press).
                else if (arg.StartsWith("--confirm-ticks=", StringComparison.Ordinal)) confirmTicks = int.Parse(arg[16..]);
                else if (arg.StartsWith("--escape-share=", StringComparison.Ordinal)) RouteBattlePlayer.EscapeShare = double.Parse(arg[15..], System.Globalization.CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--save-dir=", StringComparison.Ordinal)) saveDir = arg[11..];
                else if (arg.StartsWith("--continue=", StringComparison.Ordinal)) continueSlot = int.Parse(arg[11..]);
                else if (arg.StartsWith("--trace-from=", StringComparison.Ordinal)) traceFrom = int.Parse(arg[13..]);
                else if (arg.StartsWith("--trace-field=", StringComparison.Ordinal)) traceField = int.Parse(arg[14..]);
                else if (arg.StartsWith("--trace-actor=", StringComparison.Ordinal)) traceActor = int.Parse(arg[14..]);
                else if (arg.StartsWith("--trace-every=", StringComparison.Ordinal)) traceEvery = int.Parse(arg[14..]);
                else if (arg.StartsWith("--route=", StringComparison.Ordinal))
                    foreach (string step in arg[8..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = step.Split(':');
                        // FIELD:save:aN saves at the field's save point, actor N, as a player does: walks up to it and talks
                        // (its script raises the main menu with Save listed: fe 99 00, fe 55), then File / Save to the first
                        // free block. FIELD:save on the world map opens the menu with the menu button (saving is offered there).
                        if (parts[1] == "save")
                        {
                            if (parts.Length > 2 && parts[2].StartsWith('a')) route.Add((int.Parse(parts[0]), int.MinValue + int.Parse(parts[2][1..]), 0, true));
                            route.Add((int.Parse(parts[0]), SaveStep, 0, false)); continue;
                        }
                        if (parts[1] == "pass") { route.Add((int.Parse(parts[0]), PassStep, 0, false)); continue; }
                        // FIELD:aN[:t] steers to actor N (where it stands) instead of a fixed point.
                        if (parts[1].StartsWith('a')) route.Add((int.Parse(parts[0]), int.MinValue + int.Parse(parts[1][1..]), 0, parts.Length > 2 && parts[2] == "t"));
                        else route.Add((int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), parts.Length > 3 && parts[3] == "t"));
                        // FIELD:X:Z:j jumps (field_jump, pad 0x80) while steering the last stretch to the point: a gap the walk cannot cross.
                        if (Array.IndexOf(parts, "j", 3) >= 0) jumps.Add(route.Count - 1);
                        // FIELD:X:Z:r is walked only by a run continued from the save before it (a load resumes at the save
                        // record's entry, not where the run that saved stood).
                        if (Array.IndexOf(parts, "r", 3) >= 0) resumeOnly.Add(route.Count - 1);
                    }
                else if (arg.StartsWith("--walk=", StringComparison.Ordinal))
                    foreach (string step in arg[7..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = step.Split(':');
                        if (parts.Length != 2 || !(parts[0] == "none" || Directions.ContainsKey(parts[0])) || !int.TryParse(parts[1], out int count) || count <= 0) throw new ArgumentException("Bad --walk step: " + step);
                        walk.Add((parts[0] == "none" ? null : Directions[parts[0]], count));
                    }
            }
            if ((continueSlot > 0 || route.Exists(step => step.X == SaveStep)) && saveDir == "") throw new ArgumentException("Saves and --continue need --save-dir (the player's own saves are never used).");
            if (continueSlot is < 0 or > TitleLoop.SaveSlots) throw new ArgumentException("--continue names a slot 1.." + TitleLoop.SaveSlots);
            if (continueSlot > 0)
            {
                int marks = 0;
                while (routeIndexStart < route.Count && marks < continueSlot) if (route[routeIndexStart++].X == SaveStep) marks++;
                if (marks < continueSlot) throw new ArgumentException($"--continue={continueSlot}: the route has only {marks} save steps.");
                saves = continueSlot;
            }
            bool cycle = false;
            if (walk.Count == 0 && Array.Exists(OS.GetCmdlineUserArgs(), a => a == "--play")) { cycle = true; foreach (var d in new[] { "ui_up", "ui_right", "ui_down", "ui_left" }) walk.Add((d, 90)); }
            static void Press(string action, bool pressed) { foreach (var part in action.Split('+')) Input.ParseInputEvent(new InputEventAction { Action = part, Pressed = pressed }); }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            if (saveDir != "") { System.IO.Directory.CreateDirectory(saveDir); loop.SaveRoot = saveDir; }
            // Analysis only: --skip=NAME,... advances over those unimplemented (other lanes') opcodes and reports each count;
            // a run with skips is not a route result.
            var skipped = new SortedDictionary<string, int>();
            if (skips.Length > 0)
                DiscFieldView.InterpreterCreated = vm =>
                {
                    foreach (var info in Xeno.Field.FieldOpcodes.All)
                        if (Array.IndexOf(skips, info.Name) >= 0 && !vm.IsImplemented(info.Code) && info.Flow == Xeno.Field.OpcodeFlow.Next)
                        {
                            string name = info.Name;
                            vm.Register(info.Code, machine => { if (!skipped.ContainsKey(name)) GD.Print($"DISC_OPENING skip first {name} field={loop.FieldId}"); skipped[name] = skipped.GetValueOrDefault(name) + 1; machine.Advance(Xeno.Field.FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length); });
                        }
                };
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.ReturnToTitle(); bool selected = false; int screenTicks = 0;
            for (int tick = 0; tick < 3600 && !selected; tick++)
            {
                // The disc title (field 490): confirm until its script raises the load screen, then New Game there (the
                // cursor up to it, confirm), as a player does; the run starts once field 4 is entered.
                if (loop.DiscLoadScreenOpen)
                {
                    screenTicks++;
                    if (screenTicks == 1) { Input.ActionRelease("ui_accept"); GD.Print("DISC_OPENING load_screen open"); }
                    if (continueSlot > 0)
                    {
                        // Continue (the focused button), then the slot list: down to slot N, confirm.
                        int step = screenTicks / 20, phase = screenTicks % 20;
                        string? key = step == 1 ? "ui_accept" : step >= 2 && step < continueSlot + 1 ? "ui_down" : step == continueSlot + 1 ? "ui_accept" : null;
                        if (key != null && phase == 0) Press(key, true);
                        if (key != null && phase == 2) Press(key, false);
                    }
                    else
                    {
                    if (screenTicks % 40 == 20) Press(screenTicks == 20 ? "ui_up" : "ui_accept", true);
                    if (screenTicks % 40 == 22) Press(screenTicks == 22 ? "ui_up" : "ui_accept", false);
                    }
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }
                if (continueSlot > 0 ? loop.FieldId != TitleLoop.TitleField && loop.FieldId >= 0 && (IsInstanceValid(loop.DiscField) || IsInstanceValid(loop.WorldMapView)) : loop.FieldId == 4 && IsInstanceValid(loop.DiscField)) { selected = true; break; }
                if (continueSlot > 0 && screenTicks > 0 && !loop.DiscLoadScreenOpen) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); loop._PhysicsProcess(1.0 / 60); continue; }
                if (GetTree().Paused) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
                if (tick % 16 < 2) Input.ActionPress("ui_accept"); else Input.ActionRelease("ui_accept");
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            if (!selected) throw new InvalidOperationException("New Game was not reached on the title.");
            // The title field (490) plays the opening movie after New Game (fe 60 / fe 61) and leaves through fe 83: confirm
            // taps skip the movie, as a player does.
            for (int tick = 0; tick < 36000 && loop.FieldId == TitleLoop.TitleField && loop.Failure == ""; tick++)
            {
                if (tick % 16 < 2) Input.ActionPress("ui_accept"); else Input.ActionRelease("ui_accept");
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            GD.Print(continueSlot > 0 ? $"DISC_OPENING continued slot={continueSlot} field={loop.FieldId} entry={loop.FieldEntry} route_step={routeIndexStart}" : "DISC_OPENING new_game selected");
            routeIndex = routeIndexStart;
            DiscFieldView? lastView = null; string shown = "", pending = ""; int settled = 0; int confirmAge = 0, walkStep = 0, walkLeft = walk.Count > 0 ? walk[0].Ticks : 0, quiet = 0;
            string? held = null; long lastSignature = 0; RouteBattlePlayer? battlePlayer = null; long lastProgress = -1; Xeno.Combat.BattleEncounter? battleOf = null;
            for (int tick = 0; tick < ticks; tick++)
            {
                if (loop.DiscBattle != null || loop.DiscBattleFormation >= 0 && !IsInstanceValid(loop.DiscField))
                {
                    if (!battles) { GD.Print($"DISC_OPENING battle field={loop.FieldId} formation={loop.DiscBattleFormation} tick={tick}"); break; }
                    // --battles: the battle plays with the same player (confirm taps), as the battle lanes' host runs it.
                    if (!inBattle)
                    {
                        inBattle = true; battleStart = tick; GD.Print($"DISC_OPENING battle field={loop.FieldId} formation={loop.DiscBattleFormation} tick={tick}");
                        // The party the battle starts from: each member's HP and, mounted, its Gear's HP and fuel.
                        if (loop.Campaign != null)
                            for (int k = 0; k < loop.Campaign.PartyCount; k++)
                                if (loop.Campaign.PartyRecord(k) is { } member)
                                    GD.Print($"DISC_OPENING battle_party slot={k} character={member.Id} hp={member.Hp}/{member.MaxHp} ep={member.Ep}/{member.MaxEp} level={member.Level} mounted={member.Mounted} gear={member.Gear.Id} gear_hp={member.Gear.Hp}/{member.Gear.MaxHp} fuel={member.Gear.Fuel}/{member.Gear.MaxFuel}");
                    }
                    if ((tick - battleStart) % 600 == 300) await Capture("battle");
                    if (loop.Failure != "") { GD.Print("DISC_OPENING stop battle reason=" + loop.Failure.Split('\n')[0]); await Capture("stop"); break; }
                    // The battle player (RouteBattlePlayer): the ring's commands, heals, Deathblows, by pad presses only.
                    string? tap;
                    if (IsInstanceValid(loop.DiscBattle) && loop.DiscBattle!.Encounter is { } encounter)
                    {
                        if (battlePlayer == null || battleOf != encounter) { battlePlayer = new RouteBattlePlayer(line => GD.Print($"DISC_OPENING battle_player tick={tick} {line}")); battleOf = encounter; }
                        tap = battlePlayer.Step(encounter);
                    }
                    else { confirmAge++; tap = confirmAge % 12 < 2 ? "ui_accept" : null; }
                    if (tap != held) { if (held != null) Press(held, false); if (tap != null) Press(tap, true); held = tap; }
                    if (tick % 60 == 0) GD.Print($"DISC_OPENING tick={tick} battle formation={loop.DiscBattleFormation}");
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }
                if (inBattle)
                {
                    inBattle = false;
                    if (loop.Campaign != null) GD.Print($"DISC_OPENING battle_result field={loop.FieldId} progress={loop.Campaign.Variables.Read(0, false)} " + string.Join(" ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, loop.Campaign.PartyCount), k => loop.Campaign.PartyRecord(k) is { } c ? $"{c.Id}:{c.Hp}/{c.MaxHp}{(c.Mounted ? $" gear {c.Gear.Hp}/{c.Gear.MaxHp}" : "")}" : "-")));
                    string party = loop.Campaign == null ? "" : string.Join(" ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, loop.Campaign.PartyCount), k => loop.Campaign.PartyRecord(k) is { } c ? $"{c.Hp}/{c.MaxHp}" : "-"));
                    GD.Print($"DISC_OPENING battle end tick={tick} field={loop.FieldId} party={party}" + (battlePlayer == null ? "" : $" turns={battlePlayer.Turns} inputs={battlePlayer.Attacks} deathblows={battlePlayer.Deathblows} items={battlePlayer.Items} ethers={battlePlayer.Ethers} escapes={battlePlayer.Escapes} combo_ends={battlePlayer.Ends}"));
                    battlePlayer = null; battleOf = null;
                    if (loop.FieldId < 0 || loop.FieldId == TitleLoop.TitleField) { GD.Print($"DISC_OPENING game_over tick={tick}"); await Capture("game-over"); break; }
                }
                // The main menu up on the field or the map: at a save step (or the talk to the save point before it) the
                // player saves (File / Save); a menu nothing on the route asked for is cancelled out of.
                if (loop.MainMenu.IsOpen && loop.Failure == "")
                {
                    if (held != null) { Press(held, false); held = null; }
                    bool saving = routeIndex < route.Count && (route[routeIndex].X == SaveStep || routeIndex + 1 < route.Count && route[routeIndex + 1].X == SaveStep && route[routeIndex].X < int.MinValue + 256);
                    if (!saving) { GD.Print($"DISC_OPENING menu opened off the route field={loop.FieldId} tick={tick}: cancelled"); for (int tap = 0; tap < 10 && loop.MainMenu.IsOpen; tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); } continue; }
                    if (route[routeIndex].X != SaveStep) routeIndex++;
                    var before = new HashSet<int>(); for (int slot = 0; slot < TitleLoop.SaveSlots; slot++) if (loop.Occupied(slot)) before.Add(slot);
                    string result = await MenuSave(loop);
                    int written = -1; for (int slot = 0; slot < TitleLoop.SaveSlots && written < 0; slot++) if (loop.Occupied(slot) && !before.Contains(slot)) written = slot;
                    if (written < 0) throw new InvalidOperationException($"Route save {saves + 1} failed in field {loop.FieldId}: {result} (menu status \"{loop.MainMenu.Status}\")");
                    saves++; saveTries = 0;
                    GD.Print($"DISC_OPENING save slot={written + 1} save={saves} field={loop.FieldId} entry={loop.FieldEntry} progress={loop.Campaign?.Variables.Read(0, false)} tick={tick} ({result})");
                    routeIndex++; learnField = -1; arrivedTicks = 0; facing = 0;
                    while (resumeOnly.Contains(routeIndex)) routeIndex++;
                    continue;
                }
                if (loop.Failure != "")
                {
                    GD.Print("DISC_OPENING stop field=" + loop.FieldId + " executed=" + (IsInstanceValid(loop.DiscField) ? loop.DiscField!.Interpreter.Executed : 0) + " reason=" + loop.Failure.Split('\n')[0]);
                    await Capture("stop");
                    break;
                }
                bool window = false;
                // Story progress (campaign variable 0, the word every field's scripts test): each change, as the story moves.
                if (loop.Campaign != null && loop.Campaign.Variables.Read(0, false) is var progress && progress != lastProgress)
                { GD.Print($"DISC_OPENING progress {lastProgress}->{progress} field={loop.FieldId} tick={tick}"); lastProgress = progress; }
                if (IsInstanceValid(loop.DiscField))
                {
                    var view = loop.DiscField!;
                    if (view != lastView)
                    {
                        lastView = view; shown = ""; quiet = 0;
                        // A field entered: the route moves on to the next step named for it (a scene can pass through fields
                        // without giving control, and a FIELD:pass step marks such a field so later steps are not walked again).
                        if (routeIndex < route.Count && route[routeIndex].Field != view.FieldId)
                            for (int next = routeIndex + 1; next < route.Count; next++) if (route[next].Field == view.FieldId) { routeIndex = next; learnField = -1; break; }
                        while (routeIndex < route.Count && route[routeIndex].Field == view.FieldId && route[routeIndex].X == PassStep) routeIndex++;
                        GD.Print($"DISC_OPENING field={view.FieldId} entry={loop.FieldEntry} actors={view.Interpreter.Entities.Length} startup_executed={view.Interpreter.Executed} tick={tick}");
                    }
                    if (tick % traceEvery == 0 && (traceFrom >= 0 && tick >= traceFrom || view.FieldId == traceField))
                        foreach (int traced in new[] { view.Host.ControlledActor, traceActor })
                        {
                            if ((uint)traced >= (uint)view.Interpreter.Entities.Length) continue;
                            var e = view.Interpreter.Entities[traced]; var w = view.Host.Actor(traced);
                            view.Host.TryActorPosition(traced, out var tp);
                            GD.Print($"DISC_OPENING trace tick={tick} actor={traced} at=({tp.X >> 16},{tp.Y >> 16},{tp.Z >> 16}) f0={e.Flags0:x8} f4={e.Flags4:x8} obj={e.ObjectFlags:x4} dir={w.Direction:x4} d106={w.Direction106:x4} vel=({w.Velocity.X:x},{w.Velocity.Z:x}) motion40=({w.Motion40.X:x},{w.Motion40.Z:x}) speed18={w.ModelSpeed:x} anim={w.Animation} walkanim={w.WalkAnimation} idle={w.IdleAnimation} spd76={w.AnimationSpeed:x} mat={w.Material:x} r={w.Radius} wd={w.Width}x{w.Depth} fwd=({w.ForwardX},{w.ForwardZ}) pc={e.Pc:x4} pad={view.State.Input.Buttons:x} layer={view.Host.ActorLayer(traced)} tri=[{string.Join(",", w.Triangles)}] ground={w.Ground} mask={view.State.Input.MoveMask:x} carrier={w.Carrier:x}");
                        }
                    if (tick % 600 == 0)
                    {
                        var at = new List<string>();
                        for (int actor = 0; actor < view.Interpreter.Entities.Length; actor++) if (view.Host.TryActorPosition(actor, out var q)) at.Add($"{actor}:({q.X >> 16},{q.Z >> 16})@{view.Interpreter.Entities[actor].Pc:x4}");
                        GD.Print($"DISC_OPENING actors tick={tick} field={view.FieldId} " + string.Join(" ", at));
                    }
                    if (tick % 60 == 0) GD.Print($"DISC_OPENING tick={tick} field={view.FieldId} executed={view.Interpreter.Executed} player={view.Host.ControlledActor}:{(view.Host.TryActorPosition(view.Host.ControlledActor, out var me0) ? $"({me0.X >> 16},{me0.Y >> 16},{me0.Z >> 16})" : "-")} paused={loop.Paused}/{GetTree().Paused} menu={loop.DiscMenuOpen} hold={view.State.Control.PlayerHold} held=0x{view.State.Input.Buttons:x} camera mode={view.State.Camera.Mode} actor={view.State.Camera.Actor} eye={view.State.Camera.EyeDrawn.Integer} target={view.State.Camera.TargetDrawn.Integer} goal={view.State.Camera.TargetGoal.Integer} pitch={view.State.Camera.Pitch} distance={view.State.Camera.Distance} heading={view.State.Camera.Heading} area=({view.State.Camera.AreaX},{view.State.Camera.AreaZ},{view.State.Camera.AreaWidth},{view.State.Camera.AreaDepth})");
                    window = view.Host.WindowsOpen;
                    // The dialogue windows (8009c5a8 -> the window model -> the presenter): once their text has stood still for 20
                    // frames (typed out, waiting for the player), what they show, with a capture.
                    var texts = new List<string>();
                    foreach (var (index, text, box) in view.Host.OpenWindows()) texts.Add($"window{index} text=\"{text.Replace("\n", " ")}\" box=({box.X}, {box.Y})/({box.Width}, {box.Height})");
                    string now = string.Join(" | ", texts);
                    if (now != pending)
                    {
                        // A window confirmed away before its text stood still for 20 frames is still logged, with the text it
                        // had last when it closed.
                        if (pending != "" && pending != shown && !pending.Contains("text=\"\"", StringComparison.Ordinal) && now == "")
                        { shown = pending; GD.Print($"DISC_OPENING dialogue tick={tick} field={view.FieldId} {pending} (closed)"); }
                        pending = now; settled = 0;
                    }
                    else if (++settled == 20 && window && now != shown && !now.Contains("text=\"\"", StringComparison.Ordinal))
                    {
                        shown = now; GD.Print($"DISC_OPENING dialogue tick={tick} field={view.FieldId} {now}");
                        await Capture("window");
                    }
                    // Where the scripts wait: a summary when the state signature has not changed for 300 frames.
                    long signature = Signature(view);
                    if (signature != lastSignature) { lastSignature = signature; quiet = 0; }
                    else if (++quiet == 300) { GD.Print($"DISC_OPENING waiting tick={tick} field={view.FieldId} window={window} {Waits(view)}"); await Capture("waiting"); }
                }
                // The player: tap confirm while a window is up (two frames down, then up), else follow the walk schedule.
                string? want = null;
                // A player taps confirm through windows and scenes that wait for a button; with control and a walk
                // schedule, the schedule's direction is held instead.
                bool onMap = !IsInstanceValid(loop.DiscField) && IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.Tasks != null;
                bool control = !window && (IsInstanceValid(loop.DiscField) && loop.DiscField!.State.Control.PlayerHold == 0 || onMap);
                // A scene took control away: the camera may have turned, so the player learns the buttons again.
                if (!control && IsInstanceValid(loop.DiscField) && loop.DiscField!.State.Control.PlayerHold != 0) learnField = -1;
                bool walking = control && walk.Count > 0;
                // Between battles a player eats from the bag what the main menu's Items can use on the field (Hob-Jerky and
                // the like: availability 0x80, HP flag 0x8000) once the leader is under three quarters of its HP: the menu button, Items, the
                // stack, confirm twice, confirm on the member, then cancel out (MenuHeal).
                if (control && !onMap && heals && learnField == loop.FieldId && !loop.DiscField!.State.MenuDisabled && loop.Campaign?.PartyRecord(0) is { } leader && leader.Hp * 4 < leader.MaxHp * 3 && tick >= healRetry)
                {
                    if (held != null) { Press(held, false); held = null; }
                    long before = leader.Hp; string used = await MenuHeal(loop, leader);
                    GD.Print($"DISC_OPENING menu_heal tick={tick} field={loop.FieldId} {used} hp={before}->{leader.Hp}/{leader.MaxHp}");
                    healRetry = leader.Hp * 4 < leader.MaxHp * 3 ? tick + 3600 : 0;
                    continue;
                }
                if (control && routeIndex < route.Count)
                {
                    // The scene the player walks: a disc field (the controlled actor), or the world map (field 0x400: the party's
                    // map position, 4096 to a unit, the world-map owner's).
                    var view = IsInstanceValid(loop.DiscField) ? loop.DiscField : null; int field = view?.FieldId ?? TitleLoop.WorldMapField;
                    Fixed3 me = default; bool located = view != null ? view.Host.TryActorPosition(view.Host.ControlledActor, out me)
                        : loop.WorldMapView!.State?.WorldMap is { } map && (me = new Fixed3((int)(map.X * 16L), 0, (int)(map.Z * 16L))) == me;
                    if (route[routeIndex].Field != field)
                        for (int next = routeIndex + 1; next < route.Count; next++) if (route[next].Field == field) { routeIndex = next; learnField = -1; break; }
                    if (route[routeIndex].Field == field && located && route[routeIndex].X == SaveStep)
                    {
                        // The section ends here. In a field the talk to the save point before this step should have raised
                        // the menu (handled above when it opens): it did not, so the player walks up and talks again. On the
                        // world map the menu button opens the menu, where Save is listed.
                        if (held != null) { Press(held, false); held = null; }
                        if (++saveTries > 6) throw new InvalidOperationException($"Route save {saves + 1}: the menu with Save did not open in field {field}.");
                        if (view != null) { routeIndex--; arrivedTicks = 0; facing = 0; bestDistance = double.MaxValue; stuck = 0; GD.Print($"DISC_OPENING save point talk again field={field} tick={tick}"); }
                        else
                        {
                            await Tap(loop, "battle_medium");
                            for (int frame = 0; frame < 120 && !loop.MainMenu.IsOpen; frame++) await Step(loop);
                        }
                        continue;
                    }
                    else if (route[routeIndex].Field == field && located)
                    {
                        walking = false; confirmAge = 0;
                        if (learnField != field)
                        {
                            if (learnTick == 0) { learned.Clear(); GD.Print($"DISC_OPENING route learn field={field} tick={tick}"); }
                            int phase = learnTick / 6; want = buttons[phase];
                            if (learnTick % 6 == 1) learnFrom = me;
                            if (learnTick % 6 == 5)
                            {
                                // The way the character faces while the button is held (its walk direction +0x104, as a player
                                // sees it turn), so a step slid along a wall does not mislead the learning; the distance
                                // moved when it stands.
                                int heading = view?.Host.Actor(view.Host.ControlledActor).Direction ?? 0x8000;
                                learned[buttons[phase]] = (heading & 0x8000) == 0
                                    ? (10 * Math.Cos((heading & 0xfff) * Math.PI / 2048), -10 * Math.Sin((heading & 0xfff) * Math.PI / 2048))
                                    : ((me.X - learnFrom.X) / 65536.0, (me.Z - learnFrom.Z) / 65536.0);
                            }
                            if (++learnTick == 24)
                            {
                                // A sample taken across a jump of the position (the scene still placing the body), or one in which
                                // the body did not turn or move (the field still paused at its entry), is no walk: learn again.
                                if (System.Linq.Enumerable.Any(learned.Values, way => way.X * way.X + way.Z * way.Z > 200 * 200 || way.X * way.X + way.Z * way.Z < 0.25)) { learnTick = 0; GD.Print($"DISC_OPENING route relearn field={field} tick={tick}"); goto Learned; }
                                learnField = field; learnTick = 0; bestDistance = double.MaxValue; stuck = 0;
                                foreach (var (a, b) in new[] { (0, 1), (1, 2), (2, 3), (3, 0) }) learned[buttons[a] + "+" + buttons[b]] = (learned[buttons[a]].X + learned[buttons[b]].X, learned[buttons[a]].Z + learned[buttons[b]].Z);
                                GD.Print($"DISC_OPENING route learned field={field} " + string.Join(" ", System.Linq.Enumerable.Select(learned, pair => $"{pair.Key}=({pair.Value.X:0.#},{pair.Value.Z:0.#})")));
                            }
                            Learned:;
                        }
                        else
                        {
                            var (_, gx0, gz0, talk) = route[routeIndex];
                            if (gx0 < int.MinValue + 256 && view != null && view.Host.TryActorPosition(gx0 - int.MinValue, out var target))
                            {
                                // The actor's talk point (its position plus its forward words +0x60 / +0x64, 8008399c): where a
                                // player faces a door or a person to talk.
                                var words = view.Host.Actor(gx0 - int.MinValue);
                                gx0 = (target.X >> 16) + words.ForwardX; gz0 = (target.Z >> 16) + words.ForwardZ;
                            }
                            double gx = gx0 - me.X / 65536.0, gz = gz0 - me.Z / 65536.0, distance = Math.Sqrt(gx * gx + gz * gz);
                            if (distance < bestDistance - 1) { bestDistance = distance; stuck = 0; } else if (++stuck == 240) { GD.Print($"DISC_OPENING route stuck field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) distance={distance:0} tick={tick}"); await Capture("stuck"); }
                            // An actor to talk to: within reach, the player still walks at it for a few frames so the character
                            // turns to face it (the talk check looks in front of the character), as a player does.
                            bool actorTarget = route[routeIndex].X < int.MinValue + 256;
                            if (actorTarget && distance < 56 && facing < 8) { facing++; distance = 56; }
                            if (distance < (actorTarget ? 56 : field == TitleLoop.WorldMapField ? 12 : 8) || stuck > 1200)
                            {
                                if (talk && ++arrivedTicks < 60) want = arrivedTicks % 12 < confirmTicks ? "ui_accept" : null;
                                else { GD.Print($"DISC_OPENING route {(stuck > 1200 ? "gave up" : "reached")} field={field} point={routeIndex} at=({me.X >> 16},{me.Z >> 16}) tick={tick}"); routeIndex++; arrivedTicks = 0; facing = 0; bestDistance = double.MaxValue; stuck = 0; }
                            }
                            else
                            {
                                // Held against something for 4 s (an actor standing in the way), the player steps aside for a
                                // moment, one side then the other on later stalls, before heading for the point again.
                                double aimX = gx, aimZ = gz;
                                if (stuck >= 240 && stuck % 240 < 40) { int side = (stuck / 240) % 2 == 1 ? 1 : -1; aimX = -gz * side + gx * 0.2; aimZ = gx * side + gz * 0.2; }
                                double best = double.MinValue;
                                foreach (var (button, way) in learned)
                                {
                                    double length = Math.Sqrt(way.X * way.X + way.Z * way.Z); if (length < 1e-6) continue;
                                    double score = (way.X * aimX + way.Z * aimZ) / length;
                                    if (score > best) { best = score; want = button; }
                                }
                                jumpWant = jumps.Contains(routeIndex) && distance < 130 && tick % 6 < 3;
                            }
                        }
                    }
                }
                if (walking)
                {
                    confirmAge = 0; want = walk[walkStep].Action;
                    if (--walkLeft <= 0 && (walkStep < walk.Count - 1 || cycle)) { walkStep = (walkStep + 1) % walk.Count; walkLeft = walk[walkStep].Ticks; GD.Print($"DISC_OPENING walk step={walkStep} {walk[walkStep].Action ?? "none"} tick={tick}"); }
                }
                // A field frame lasts 2 + d6-mode vblanks and reads the pad once (800c2694): a confirm held 4 ticks spans a read
                // at d6 mode 1 (3 vblanks), where a 2-tick tap in a 12-tick cycle can fall between reads every time.
                else if (want == null && !(control && routeIndex < route.Count && route[routeIndex].Field == (IsInstanceValid(loop.DiscField) ? loop.DiscField!.FieldId : TitleLoop.WorldMapField))) { confirmAge++; if (confirmAge % 12 < confirmTicks) want = "ui_accept"; }
                if (want != held) { if (held != null) Press(held, false); if (want != null) Press(want, true); held = want; }
                if (endAfterRoute && route.Count > 0 && routeIndex >= route.Count)
                {
                    if (routeDoneTick < 0) { routeDoneTick = tick; GD.Print($"DISC_OPENING route done tick={tick} field={loop.FieldId} progress={loop.Campaign?.Variables.Read(0, false)}"); }
                    else if (tick - routeDoneTick >= 300) break;
                }
                if (jumpWant != jumpHeld) { Press("field_jump", jumpWant); jumpHeld = jumpWant; }
                jumpWant = false;
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (held != null) Press(held, false);
            if (IsInstanceValid(loop.DiscField)) GD.Print($"DISC_OPENING end field={loop.DiscField!.FieldId} {Waits(loop.DiscField)}");
            if (skipped.Count > 0) GD.Print("DISC_OPENING skipped (analysis only) " + string.Join(" ", System.Linq.Enumerable.Select(skipped, pair => $"{pair.Key}x{pair.Value}")));
            await Capture("end");
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("DISC_OPENING error " + error); }
        GetTree().Quit(code);
    }

    private const int SaveStep = int.MaxValue, PassStep = int.MaxValue - 1;

    /// <summary>One frame of the run while a macro presses buttons (the title loop at 60 Hz, as the main loop drives it).</summary>
    private async System.Threading.Tasks.Task Step(TitleLoop loop, int frames = 1)
    {
        for (int frame = 0; frame < frames; frame++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    }
    private async System.Threading.Tasks.Task Tap(TitleLoop loop, string action)
    {
        // The menu's openings and closings (top level, an entry's build and slide, its close) act on no press: wait them out.
        var menu = loop.MainMenu;
        for (int frame = 0; frame < 900 && menu.IsOpen && (menu.Opening || menu.Entering || menu.Closing); frame++) await Step(loop);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true }); await Step(loop, 4);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false }); await Step(loop, 4);
    }

    /// <summary>
    /// The main menu's Items as a player uses it on the field: the menu button (pad 0x10), the cursor up to Items, confirm;
    /// on the bag (two cells a row: right +1, down +2) the first stack the screen can use that restores HP, confirm to mark
    /// it and again to use it, confirm on the member (the leader, where targeting starts) until the leader is over 90% or
    /// the stack is gone; then cancel out. Returns what was used.
    /// </summary>
    private async System.Threading.Tasks.Task<string> MenuHeal(TitleLoop loop, CharacterState leader)
    {
        var menu = loop.MainMenu; string used = "nothing";
        await Tap(loop, "battle_medium");
        for (int frame = 0; frame < 120 && !menu.IsOpen; frame++) await Step(loop);
        if (!menu.IsOpen) return "menu did not open";
        for (int frame = 0; frame < 900 && menu.Opening; frame++) await Step(loop);
        for (int tap = 0; tap < 10 && menu.State.Cursor != (int)MainMenuEntry.Items; tap++) await Tap(loop, "ui_up");
        await Tap(loop, "ui_accept");
        for (int frame = 0; frame < 120 && menu.Items == null; frame++) await Step(loop);
        if (menu.Items is { } items)
        {
            int target = -1;
            for (int index = 0; index < loop.Campaign!.Inventory.Categories[ItemsScreenState.Bank].Length && target < 0; index++)
                if (items.Stack(index).Quantity > 0 && items.Usable(index) && (items.Item(index).Flags & 0x8000) != 0) target = index;
            if (target >= 0)
            {
                used = items.Item(target).Name;
                for (int tap = 0; tap < 200 && items.Index != target; tap++)
                    await Tap(loop, target - items.Index >= 2 ? "ui_down" : target > items.Index ? "ui_right" : items.Index - target >= 2 ? "ui_up" : "ui_left");
                await Tap(loop, "ui_accept"); await Tap(loop, "ui_accept");
                for (int tap = 0; tap < 12 && items.Targeting && leader.Hp * 10 < leader.MaxHp * 9 && items.Stack(target).Quantity > 0; tap++) { await Tap(loop, "ui_accept"); await Step(loop, 20); }
            }
        }
        for (int tap = 0; tap < 10 && menu.IsOpen; tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); }
        for (int frame = 0; frame < 120 && menu.IsOpen; frame++) await Step(loop);
        return used;
    }

    /// <summary>
    /// File / Save on the open main menu as a player saves: the cursor to File, confirm (Save is listed and preselected
    /// while the fe 99 word or the world map offers it), confirm; on the blocks down to the first free one, confirm, Left
    /// (Yes) on the question, confirm; "Finished" closes by itself; then cancel out of the menu. Returns what happened.
    /// </summary>
    private async System.Threading.Tasks.Task<string> MenuSave(TitleLoop loop)
    {
        var menu = loop.MainMenu; string outcome = "";
        for (int frame = 0; frame < 900 && menu.Opening; frame++) await Step(loop);
        for (int tap = 0; tap < 10 && menu.State.Cursor != (int)MainMenuEntry.File; tap++) await Tap(loop, "ui_up");
        await Tap(loop, "ui_accept");
        for (int frame = 0; frame < 120 && menu.FileScreen == null; frame++) await Step(loop);
        if (menu.FileScreen is not { } file) outcome = "File did not open";
        else if (file.Option != FileOption.Save) outcome = "Save is not listed";
        else
        {
            await Tap(loop, "ui_accept");
            for (int frame = 0; frame < 120 && menu.SaveChoice == null; frame++) await Step(loop);
            if (menu.SaveChoice is not { } save) outcome = "the blocks did not open";
            else
            {
                for (int tap = 0; tap < FileSaveChoice.Positions && save.Stage == FileSaveStage.Blocks && save.ChosenFile != FileSaveChoice.Free; tap++) await Tap(loop, "ui_down");
                await Tap(loop, "ui_accept");
                for (int frame = 0; frame < 60 && !save.MessageOpen; frame++) await Step(loop);
                await Tap(loop, "ui_left");
                await Tap(loop, "ui_accept");
                for (int frame = 0; frame < 600 && menu.SaveChoice != null; frame++) await Step(loop);
                outcome = menu.SaveChoice == null ? "saved: " + menu.Status : "the save did not finish (stage " + save.Stage + ")";
            }
        }
        for (int tap = 0; tap < 10 && menu.IsOpen; tap++) { await Tap(loop, "ui_cancel"); await Step(loop, 10); }
        for (int frame = 0; frame < 120 && menu.IsOpen; frame++) await Step(loop);
        return outcome;
    }

    private static long Signature(DiscFieldView view)
    {
        long hash = System.Linq.Enumerable.Count(view.Host.OpenWindows());
        foreach (var entity in view.Interpreter.Entities) hash = hash * 31 + entity.Pc * 7 + entity.CurrentSlot;
        return hash;
    }

    /// <summary>Each scheduled actor's running slot and the opcode at its PC.</summary>
    private static string Waits(DiscFieldView view)
    {
        var parts = new List<string>(); var code = view.Interpreter.Code;
        for (int actor = 0; actor < view.Interpreter.Entities.Length; actor++)
        {
            var entity = view.Interpreter.Entities[actor];
            if ((entity.ObjectFlags & 0xf00) == 0 || (entity.Flags4 & 0x100000) != 0 || entity.Pc >= code.Length) continue;
            var info = FieldOpcodes.At(code, entity.Pc);
            parts.Add($"a{actor}:s{entity.CurrentSlot}@{entity.Pc:x4}={(info.Code >= 0x100 ? "fe" + (info.Code & 0xff).ToString("x2") : info.Code.ToString("x2"))}");
        }
        return string.Join(" ", parts);
    }

    private async System.Threading.Tasks.Task Capture(string what)
    {
        if (_capture == "" || DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        string path = _capture.EndsWith(".png", StringComparison.Ordinal) ? _capture[..^4] : _capture;
        path = $"{path}-{++_captures:d2}-{what}.png";
        image.SavePng(path); GD.Print("DISC_OPENING capture " + path);
    }
}
