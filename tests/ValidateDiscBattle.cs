// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// A battle on the disc path: New Game's campaign from the kernel, then formation B of field F
/// started with StartDiscBattle and run on the title loop's battle clock (a tick is one vertical blank) with real (simulated) input. Prints the arena, the combatants (party =
/// live roster records) and their drawings, captures the first frame where the party may act, presses the confirm button
/// and prints the first stop. A formation with an event program runs it at the battle loop's calls: every engine routine
/// it calls is printed (DISC_BATTLE_EVENT), its dialogue windows are read and confirmed like a player (a press every 16
/// ticks while one is open) and the first one is captured (PNG with -dialogue). Args: --disc-root=PATH --battle=F.B
/// --capture=PNG --ticks=N.
/// </summary>
public partial class ValidateDiscBattle : Node
{
    /// <summary>Controller masks and the input actions TitleLoop.SourceButtons reads for them.</summary>
    private static readonly (int Mask, string Action)[] Buttons = [(0x20, "ui_accept"), (0x40, "ui_cancel"), (0x80, "field_jump"), (0x10, "battle_medium"), (0x1000, "ui_up"), (0x2000, "ui_right"), (0x4000, "ui_down"), (0x8000, "ui_left"), (0x04, "field_camera_left"), (0x08, "field_camera_right")];
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            string battle = "15.0", capture = ""; int ticks = 600; bool escape = false; string party = ""; int wait = 0; bool fight = false, acknowledge = false, gearPlayer = false; int gearOption = -1; bool optionCommitted = false; var ringSeen = new System.Collections.Generic.Dictionary<int, int>(); string worldSave = ""; System.Collections.Generic.HashSet<int> shots = new(); string lastFx = ""; string dumpShatter = ""; string traceSprites = ""; var traceTicks = new System.Collections.Generic.HashSet<int>(); var keys = new System.Collections.Generic.List<(int Tick, string Action)>(); var keyShots = new System.Collections.Generic.HashSet<int>();
            int readTicks = 0, readAge = 0, dialogueCaptureCount = 0; string readText = ""; Xeno.Tests.RouteBattlePlayer? routePlayer = null; string? routeHeld = null;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--battle=", StringComparison.Ordinal)) battle = arg[9..];
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
                else if (arg == "--escape") escape = true;
                else if (arg.StartsWith("--party=", StringComparison.Ordinal)) party = arg[8..];
                // --wait=N: the player waits N ticks at the first command before confirming (the camera frames the turn).
                else if (arg.StartsWith("--wait=", StringComparison.Ordinal)) wait = int.Parse(arg[7..]);
                // --read=N: read each event-dialogue page for N ticks after typing completes before confirming it.
                // Default 0 retains the fast confirm taps used by existing battle checks.
                else if (arg.StartsWith("--read=", StringComparison.Ordinal)) readTicks = int.Parse(arg[7..]);
                // --fight: the player confirms the ring's command at every turn and confirms through the result screen.
                else if (arg == "--fight") fight = true;
                // --gear-player: in a fight a mounted fighter's turn is played on the Gear pages with the controller buttons a
                // player would press (GearPlayer: Booster, Wild Smile, attack levels, Deathblows, Charge).
                else if (arg == "--gear-player") gearPlayer = true;
                // --route-player: in a fight every party turn (on foot and mounted) is the route's battle player's
                // (RouteBattlePlayer: heals, Gear repairs, Ethers, Deathblows, GearPlayer's Gear page), with its policy switches
                // (--heal-share, --gear-heal-share, --gear-tactics, ...; RouteBattlePlayer.Option).
                else if (arg == "--route-player") routePlayer = new Xeno.Tests.RouteBattlePlayer(line => GD.Print($"DISC_BATTLE_PLAYER {line}"));
                else if (Xeno.Tests.RouteBattlePlayer.Option(arg)) { }
                // --gear-option=N: with --gear-player, the first mounted party turn turns the ring to Special Options (page 18h),
                // picks option N and confirms its target; the pilots hold the option as learned (pilot word 8006ed0e bit
                // 8000h >> N, as a save that learned it would).
                else if (arg.StartsWith("--gear-option=", StringComparison.Ordinal)) gearOption = int.Parse(arg[14..]);
                // --world=SAVE: the campaign a save holds (a route save earned by play) instead of New Game.
                else if (arg.StartsWith("--world=", StringComparison.Ordinal)) worldSave = arg[8..];
                // --acknowledge: action receipts are acknowledged without drawings (DiscBattleView.AcknowledgePlayback).
                else if (arg == "--acknowledge") acknowledge = true;
                // --shots=T1,T2..: captures at those ticks (PNG with -tN), with the effect tasks drawn then.
                // --keys=T:action,..: the player presses the action at turn tick T (the tick the party's turn opened plus T) and
                // releases it two ticks later (a pad press, as a player would).
                else if (arg.StartsWith("--keys=", StringComparison.Ordinal)) foreach (var key in arg[7..].Split(',')) { var parts = key.Split(':'); keys.Add((int.Parse(parts[0]), parts[1])); }
                // --turn-shots=T1,..: captures at those ticks after the party's turn opened.
                else if (arg.StartsWith("--turn-shots=", StringComparison.Ordinal)) keyShots = arg[13..].Split(',').Select(int.Parse).ToHashSet();
                else if (arg.StartsWith("--shots=", StringComparison.Ordinal)) shots = arg[8..].Split(',').Select(int.Parse).ToHashSet();
                // --dump-shatter=FILE: the first frame a shatter draws, its inputs and the screen corners drawn (for
                // tests/battlefx/retail/retail_shatter_projection_check.py).
                else if (arg.StartsWith("--dump-shatter=", StringComparison.Ordinal)) dumpShatter = arg[15..];
                // --trace-sprites=FILE --trace-ticks=T1,T2..: every sprite draw (800bab0c / 80025258) of those ticks, its inputs
                // and the packets it linked (tests/battlefx/retail/retail_sprite_draw_cases.py runs retail's draw on them).
                else if (arg.StartsWith("--trace-sprites=", StringComparison.Ordinal)) traceSprites = arg[16..];
                else if (arg.StartsWith("--trace-ticks=", StringComparison.Ordinal)) traceTicks = arg[14..].Split(',').Select(int.Parse).ToHashSet();
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.Campaign = null;
            if (worldSave != "")
            {
                using var document = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(worldSave));
                loop.Campaign = XenoWorld.ReadSave(document.RootElement);
            }
            if (party != "")
            {
                // --party=OPS: the launching field's party instructions, which the disc path does not reach yet (fe 19 -id leaves,
                // fe 18 id joins, an m suffix boards the member's Gear like fe 41), on the New Game campaign.
                var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1); var campaign = loop.Campaign = XenoNewGame.Create(disc);
                foreach (string op in party.Split('+'))
                {
                    if (op.StartsWith('-')) { campaign.LeaveParty(int.Parse(op[1..])); continue; }
                    int id = int.Parse(op.TrimEnd('m')); campaign.JoinParty(id); campaign.Roster.Get(id).Available = true;
                    if (op.EndsWith('m')) campaign.Roster.Get(id).Mounted = true;
                }
            }
            int fieldId = int.Parse(battle.Split('.')[0]), formation = int.Parse(battle.Split('.')[1]);
            // --escape: the battle hands back to a field when it ends (a fe 84 / random-encounter request with a return field:
            // the field of the formation, entry 0); the player escapes and the field must be loaded.
            if (escape || fight) loop.StartDiscBattle(new BattleHandoff(fieldId, formation, false, new FieldDestination(fieldId, 0), escape ? BattleEntryMode.Encounter : BattleEntryMode.Scripted));
            else loop.StartDiscBattle(new BattleHandoff(fieldId, formation, false, null, BattleEntryMode.Scripted));
            for (int frame = 0; frame < 120 && !IsInstanceValid(loop.DiscBattle) && loop.Failure == ""; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
            if (loop.DiscBattle == null) throw new InvalidOperationException("The disc battle did not start.");
            var view = loop.DiscBattle ?? throw new InvalidOperationException("The disc battle did not start.");
            var state = view.Encounter.State; var world = loop.Campaign!;
            if (gearOption >= 0) foreach (var member in world.Roster.Active) member.GearCommandFlags |= 0x8000 >> gearOption;var gearFeedback=new GearPlayer.Feedback();
            view.AcknowledgePlayback = acknowledge; int resultShown = -1, resultTick = -1;
            GD.Print($"DISC_BATTLE_VIEW battle={battle} arena_actors={view.Field.Actors.Count} sprites={view.Field.SpriteStates.Count} hz={DiscBattleView.BattleHz}");
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var actor = state[slot]; if (!actor.Filled) continue;
                bool live = slot < 3 && ReferenceEquals(actor.Character, world.Roster.Get(actor.Character.Id));
                var body = view.Field.Actors[actor.ActorId];
                GD.Print($"  slot={slot} {(slot < 3 ? $"character={actor.Character.Id} live_record={live}" : $"enemy_type={actor.EnemyType}")} hp={actor.Hp}/{actor.MaxHp} drawing={view.Field.SpriteStates.ContainsKey(actor.ActorId)} rig={view.Field.Rigs.ContainsKey(actor.ActorId)} mounted={actor.Mounted} stance={view.Stances[slot]} at=({body.Position.X:0.##},{body.Position.Y:0.##},{body.Position.Z:0.##})");
            }
            int tick = 0, stage = 0, turnTick = -1, gearInputs = 0;
            // --gear-option: the ring turned toward page 18h (an unvisited neighbour first), the list cursor to the option, then confirm.
            int SpecialOption()
            {
                var selection = state.Selection; var controls = state.Controls;
                if (selection.Stage == BattleSelectionStage.Targeting) { optionCommitted = true; GD.Print($"DISC_BATTLE_GEAR_OPTION tick={tick} option={gearOption} slot={state.Cycle.Slot} target={selection.Target} fuel={state[state.Cycle.Slot].Character.Gear.Fuel}"); return 0x20; }
                if (selection.Stage == BattleSelectionStage.List && selection.Kind == BattleSelectionKind.SpecialOptions) return selection.Cursor < gearOption ? 0x4000 : selection.Cursor > gearOption ? 0x1000 : 0x20;
                if (selection.Stage != BattleSelectionStage.Idle) return 0x40;
                if (controls.SpecialCommand) return 0x20;
                int[] pads = [0x2000, 0x4000, 0x8000, 0x1000]; int best = -1;
                for (int d = 0; d < 4; d++)
                {
                    int to = view.Encounter.RingTarget(d); if (to == controls.Menu) continue;
                    if (to == 0x18) { best = d; break; }
                    if (best < 0 || ringSeen.GetValueOrDefault(to) < ringSeen.GetValueOrDefault(view.Encounter.RingTarget(best))) best = d;
                }
                if (best < 0) { optionCommitted = true; GD.Print($"DISC_BATTLE_GEAR_OPTION tick={tick} option={gearOption} unreachable from page {controls.Menu:x}"); return 0; }
                ringSeen[view.Encounter.RingTarget(best)] = ringSeen.GetValueOrDefault(view.Encounter.RingTarget(best)) + 1;
                return pads[best];
            }
            var spriteTraced = new System.Collections.Generic.List<object>();
            if (traceSprites != "")
            {
                static int[] Matrix(Xeno.Field.GteMatrix m) => [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.TX, m.TY, m.TZ];
                view.SpriteTrace = d =>
                {
                    if (!traceTicks.Contains(tick)) return;
                    spriteTraced.Add(new System.Collections.Generic.Dictionary<string, object?>
                    {
                        ["tick"] = tick, ["name"] = d.Name, ["routine"] = $"{d.Routine:x8}", ["record"] = Convert.ToHexString(d.Record), ["object"] = Convert.ToHexString(d.Object),
                        ["parts"] = Convert.ToHexString(d.Parts), ["table"] = d.Table == null ? null : Convert.ToHexString(d.Table), ["parent_entry"] = (int)d.ParentEntry,
                        ["note"] = d.Note, ["view"] = Matrix(d.Frame), ["offset"] = new[] { d.OffsetX, d.OffsetY }, ["frozen"] = d.Frozen,
                        ["packets"] = d.Packets.Select(p => (object)new System.Collections.Generic.Dictionary<string, object>
                        {
                            ["entry"] = p.Entry, ["xy"] = new[] { (int)p.Packet.X0, p.Packet.Y0, p.Packet.X1, p.Packet.Y1, p.Packet.X2, p.Packet.Y2, p.Packet.X3, p.Packet.Y3 },
                            ["uv"] = new[] { (int)p.Packet.U0, p.Packet.V0, p.Packet.U1, p.Packet.V1, p.Packet.U2, p.Packet.V2, p.Packet.U3, p.Packet.V3 },
                            ["colour"] = $"{p.Packet.Colour:x8}", ["page"] = (int)p.Packet.Page, ["clut"] = (int)p.Packet.Clut,
                        }).ToList(),
                    });
                    System.IO.File.WriteAllText(traceSprites, System.Text.Json.JsonSerializer.Serialize(spriteTraced));
                };
            } long lastRequest = -1; bool captured = false, pressed = false, returned = false, dialogueCaptured = false, windowShown = false, traceEvent = OS.GetEnvironment("XENO_TRACE_EVENT") != ""; string lastTrace = ""; int reported = 0, eventFrames = 0;
            var host = view.Host;
            GD.Print($"DISC_BATTLE_EVENT battle={battle} program={(view.Encounter.EventProgram != null ? $"actors={view.Encounter.EventProgram.ActorCount}" : "none")}");
            for (; tick < ticks && (loop.Failure == "" || escape && pressed || fight); tick++)
            {
                if(IsInstanceValid(view))gearFeedback.Observe(view.Encounter);
                for (; reported < host.Calls.Count; reported++) GD.Print($"DISC_BATTLE_EVENT tick={tick} {host.Calls[reported]}");
                if (turnTick >= 0) foreach (var (at, action) in keys) { if (tick == turnTick + at) Input.ActionPress(action); else if (tick == turnTick + at + 2) Input.ActionRelease(action); }
                if (IsInstanceValid(view) && view.Encounter.Event is { Calling: true }) eventFrames++;
                if (IsInstanceValid(view) && state.Queue.Playback is { AwaitingPlayback: true } current && current.Requested != lastRequest)
                {
                    lastRequest = current.Requested; var acting = state.Queue.Actor;
                    if (acting is { Mounted: true } && acting.Slot < 3) GD.Print($"DISC_BATTLE_GEAR_ACTION tick={tick} slot={acting.Slot} kind={current.Current.Kind} animation={current.Current.Animation} fuel={acting.Character.Gear.Fuel} level={acting.AttackLevel} enemy_hp={string.Join(',', Enumerable.Range(3, BattleState.SlotCount - 3).Where(e => state[e].Filled).Select(e => state[e].Hp))}");
                }
                if (IsInstanceValid(view))
                {
                    // The effect drawings this view presents beyond sprites: reported whenever their counts change.
                    string fx = $"primitives={view.PrimitivesDrawn} arena_hidden={view.Playback.Vm.ArenaHidden} tint={view.Playback.Vm.ArenaTint?.Shown ?? 0} models={view.ModelsDrawing} waves={view.WavesDrawing} shatter={view.ShatterFragmentsDrawing} stretches={view.StretchesDrawing} warp={view.WarpFramesDrawn}";
                    if (fx != lastFx) { GD.Print($"DISC_BATTLE_FX tick={tick} {fx}"); lastFx = fx; }
                }
                if (dumpShatter != "" && IsInstanceValid(view) && view.ShatterFragmentsDrawing > 0)
                {
                    var dumped = new Godot.Collections.Array();
                    foreach (var (shatter, frame, offset, corners) in view.ShatterProjections())
                        dumped.Add(new Godot.Collections.Dictionary
                        {
                            ["tick"] = tick, ["view"] = new Godot.Collections.Array { frame.M11, frame.M12, frame.M13, frame.M21, frame.M22, frame.M23, frame.M31, frame.M32, frame.M33, frame.TX, frame.TY, frame.TZ },
                            ["offset"] = new Godot.Collections.Array { offset.X, offset.Y }, ["matrix"] = Convert.ToHexString(shatter.Matrix), ["fragments"] = Convert.ToHexString(shatter.Fragments),
                            ["tmd"] = Convert.ToHexString(shatter.Model, shatter.ModelAt, shatter.Model.Length - shatter.ModelAt), ["count"] = shatter.Count,
                            ["corners"] = new Godot.Collections.Array(corners.Select(c => (Variant)new Godot.Collections.Array(c.Select(p => (Variant)new Godot.Collections.Array { p.X, p.Y })))),
                        });
                    System.IO.File.WriteAllText(dumpShatter, Json.Stringify(dumped)); GD.Print($"DISC_BATTLE_SHATTER_DUMP tick={tick} shatters={dumped.Count} file={dumpShatter}"); dumpShatter = "";
                }
                if ((shots.Contains(tick) || turnTick >= 0 && keyShots.Contains(tick - turnTick)) && IsInstanceValid(view) && capture != "")
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    GetViewport().GetTexture().GetImage().SavePng(capture.Replace(".png", $"-t{tick}.png"));
                    GD.Print($"DISC_BATTLE_SHOT tick={tick} tasks={view.Playback.Vm.Tasks.Count} effect_actors={view.EffectActorsDrawing} primitives={view.PrimitivesDrawn} arena_hidden={view.Playback.Vm.ArenaHidden} tint={view.Playback.Vm.ArenaTint?.Shown ?? 0} camera_mode={view.Camera.Mode} controllers={view.Camera.ControllerCount} playback=\"{view.Playback.Describe()}\"");
                }
                // XENO_TRACE_EVENT: each event actor's routine cursor and opcode whenever one changes (timing comparisons).
                if (traceEvent && IsInstanceValid(view) && view.Encounter.Event is { } traced)
                {
                    var parts = new System.Collections.Generic.List<string>();
                    for (int a = 0; a < traced.Program.ActorCount; a++) { var st = traced.Actors[a]; int pc = st.Pc[st.Current]; parts.Add(pc == 0xffff ? "-" : $"{pc:x4}:{(pc < traced.Code.Length ? traced.Code[pc] : 0):x2}{(st.Waiting ? "w" + st.WaitTicks : "")}"); }
                    string line = string.Join(' ', parts);
                    if (line != lastTrace) { GD.Print($"DISC_BATTLE_TRACE tick={tick} {line}"); lastTrace = line; }
                }
                // Every dialogue window's open and close tick (timing comparisons against footage).
                bool windowNow = IsInstanceValid(view) && view.Field.Dialogues.ContainsKey(DiscBattleEventHost.DialogueChannel);
                if (!windowNow) { readAge = 0; readText = ""; dialogueCaptured = false; }
                if (windowNow != windowShown) { GD.Print($"DISC_BATTLE_WINDOW tick={tick} frame={(IsInstanceValid(view) ? view.Clock.Frames : -1)} {(windowNow ? "open" : "close")}"); windowShown = windowNow; }
                if (IsInstanceValid(view) && view.Field.Dialogues.TryGetValue(DiscBattleEventHost.DialogueChannel, out var window))
                {
                    if (readText != window.Label.Text) { readText = window.Label.Text; readAge = 0; dialogueCaptured = false; }
                    if (window.Label.VisibleCharacters < 0 || window.Label.VisibleCharacters >= window.Label.GetTotalCharacterCount())
                    {
                        readAge++;
                        if (!dialogueCaptured && capture != "")
                        {
                            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                            dialogueCaptureCount++;
                            GetViewport().GetTexture().GetImage().SavePng(capture.Replace(".png", dialogueCaptureCount == 1 ? "-dialogue.png" : $"-dialogue{dialogueCaptureCount}.png"));
                        }
                        if (!dialogueCaptured) GD.Print($"DISC_BATTLE_EVENT dialogue tick={tick} text=\"{window.Label.Text.Replace("\n", " ")}\" box={window.Panel.Position}/{window.Panel.Size} captured={dialogueCaptured == false && capture != ""}");
                        dialogueCaptured = true;
                    }
                    else readAge = 0;
                    // A player reading the window: confirm every 16 ticks.
                    if (tick % 16 == 0 && readAge >= readTicks) Input.ActionPress("ui_accept");
                    else if (tick % 16 == 2 || readAge < readTicks) Input.ActionRelease("ui_accept");
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }
                if (!captured) Input.ActionRelease("ui_accept"); // a reader's confirm ends with its window
                if (!captured && view.Encounter.PlayerCanAct)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    if (capture != "")
                    {
                        GetViewport().GetTexture().GetImage().SavePng(capture);
                        // A second, close frame around the party (a fixed inspection camera, not the battle camera program).
                        var focus = view.Field.Actors[state[0].ActorId].Position;
                        view.Field.SnapCamera(Wol.Engine.World.CameraPart.Target, focus); view.Field.SnapCamera(Wol.Engine.World.CameraPart.Eye, focus + new Vector3(-6, 4, 6)); view.Field.Camera.LookAtFromPosition(focus + new Vector3(-6, 4, 6), focus);
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        GetViewport().GetTexture().GetImage().SavePng(capture.Replace(".png", "-close.png"));
                    }
                    GD.Print($"DISC_BATTLE_VIEW player_turn tick={tick} slot={state.Cycle.Slot} menu={state.Controls.Menu} target={state.SelectedTarget} captured={capture}");
                    captured = true; turnTick = tick;
                }
                if (captured && !pressed && tick < turnTick + wait)
                {
                    if (tick == turnTick + wait - 1 && capture != "")
                    {
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        GetViewport().GetTexture().GetImage().SavePng(capture.Replace(".png", "-framed.png"));
                        GD.Print($"DISC_BATTLE_VIEW framed tick={tick} captured={capture.Replace(".png", "-framed.png")}");
                    }
                    if ((tick - turnTick) % 16 == 0) GD.Print($"DISC_BATTLE_CAMERA tick={tick} mode={view.Camera.Mode} mask={view.Camera.Mask:x} eye={view.Camera.Eye} target={view.Camera.Target} eye_goal={view.Camera.EyeGoal} target_goal={view.Camera.TargetGoal} distance={view.Camera.Distance}");
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue;
                }
                // The player confirms the ring's command (circle) once the party may act: the first press and release. With
                // --escape the player first turns the ring left to the Escape page (menu 1 -> 3 -> 9), then confirms.
                if (fight && captured)
                {
                    if (loop.Failure != "" && IsInstanceValid(view) && loop.DiscBattle != null) break;
                    if (IsInstanceValid(view) && view.ResultStage >= 0 && resultTick < 0) resultTick = tick;
                    // The player first watches the EXP count for 40 ticks (captured at 30), then confirms through the windows.
                    bool watching = resultTick >= 0 && tick - resultTick < 40;
                    if (IsInstanceValid(view) && view.ResultStage >= 0 && (view.ResultStage != resultShown && !watching || tick == resultTick + 30))
                    {
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        string shot = capture.Replace(".png", $"-result{view.ResultStage}.png"); if (capture != "") GetViewport().GetTexture().GetImage().SavePng(shot);
                        GD.Print($"DISC_BATTLE_RESULT tick={tick} stage={view.ResultStage} gold={world.Gold} fei_exp={world.Roster.Get(0).PhysicalExp} fei_level={world.Roster.Get(0).Level} captured={shot}");
                        resultShown = view.ResultStage;
                    }
                    if (routePlayer != null && IsInstanceValid(view) && view.ResultStage < 0 && state.Cycle.Stage != Xeno.Combat.TurnStage.Finished)
                    {
                        // The route's player holds one action at a time (its own press and rest timing), as the route driver feeds it.
                        string? tap = routePlayer.Step(view.Encounter, view.PresentedAction);
                        if (tap != routeHeld) { if (routeHeld != null) Input.ActionRelease(routeHeld); if (tap != null) Input.ActionPress(tap); routeHeld = tap; }
                    }
                    else if (routeHeld != null) { Input.ActionRelease(routeHeld); routeHeld = null; }
                    else if (gearPlayer && IsInstanceValid(view) && view.ResultStage < 0 && state.Cycle.Stage != Xeno.Combat.TurnStage.Finished && view.Encounter.PlayerCanAct && state[state.Cycle.Slot].Mounted)
                    {
                        // Held for two frames, released for two: the battle reads one edge per press (DiscBattleView.Tick).
                        int buttons = tick % 4 != 0 ? 0 : gearOption >= 0 && !optionCommitted && view.Encounter.SpecialOptionListed(gearOption) ? SpecialOption() : Xeno.Tests.GearPlayer.Command(view.Encounter, booster: true, feedback:gearFeedback);
                        if (tick % 4 == 0) { foreach (var (mask, action) in Buttons) if ((buttons & mask) != 0) Input.ActionPress(action); if (buttons != 0) gearInputs++; }
                        else if (tick % 4 == 2) foreach (var (_, action) in Buttons) Input.ActionRelease(action);
                    }
                    else if (watching) Input.ActionRelease("ui_accept");
                    else if (tick % 4 == 0) Input.ActionPress("ui_accept"); else if (tick % 4 == 2) Input.ActionRelease("ui_accept");
                    if (!IsInstanceValid(view) || loop.DiscBattle == null)
                    {
                        for (int frame = 0; frame < 240 && !IsInstanceValid(loop.DiscField) && loop.Failure == ""; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        GD.Print($"DISC_BATTLE_VIEW returned tick={tick} exit={view.Exit} gear_inputs={gearInputs} field_id={loop.FieldId} field_scene={(IsInstanceValid(loop.DiscField) ? "running" : "stopped")} gold={world.Gold} fei_exp={world.Roster.Get(0).PhysicalExp} battle_cleared={loop.Campaign?.Battle == null} campaign={(loop.Campaign == null ? "ended" : "kept")} failure=\"{(loop.Failure == "" ? "" : loop.Failure.Split('\n')[0])}\" field_stop=\"{(loop.Failure == "" ? "" : loop.Failure.Split('\n')[0])}\"");
                        returned = true; break;
                    }
                }
                else if (captured && !pressed)
                {
                    if (escape && state.Controls.Menu != 9 && stage < 40) { if (stage++ % 2 == 0) Input.ActionPress("ui_left"); else Input.ActionRelease("ui_left"); }
                    else { Input.ActionPress("ui_accept"); pressed = true; }
                }
                else if (pressed && !escape)
                {
                    // Every later turn of the party: confirm the ring's command again (press, release) while the party may act.
                    if (Input.IsActionPressed("ui_accept")) Input.ActionRelease("ui_accept");
                    else if (view.Encounter.PlayerCanAct) Input.ActionPress("ui_accept");
                    if (state.Cycle.Stage == Xeno.Combat.TurnStage.Finished) { GD.Print($"DISC_BATTLE_VIEW finished tick={tick} phase={state.Phase} drawings={view.Playback.Drawings} hits={view.Playback.Hits}"); break; }
                }
                else if (pressed) Input.ActionRelease("ui_accept");
                if (escape && pressed && loop.DiscBattle == null && !IsInstanceValid(view))
                {
                    // The battle scene is gone: wait for the destination field's load (it runs or stops at its first missing opcode).
                    for (int frame = 0; frame < 240 && !IsInstanceValid(loop.DiscField) && loop.Failure == ""; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    GD.Print($"DISC_BATTLE_VIEW returned tick={tick} exit={view.Exit} field_id={loop.FieldId} field_scene={(IsInstanceValid(loop.DiscField) ? "running" : "stopped")} result_variable={loop.Campaign!.Variables.Read(Xeno.Combat.BattleEncounter.FieldResultVariable, false)} battle_cleared={loop.Campaign.Battle == null} party_record_live={ReferenceEquals(loop.Campaign.PartyRecord(0), world.Roster.Get(0))} field_stop=\"{(loop.Failure == "" ? "" : loop.Failure.Split('\n')[0])}\"");
                    returned = true; break;
                }
                if (IsInstanceValid(view) && (tick % 8 == 0 || tick < 8))
                {
                    var camera = view.Camera;
                    GD.Print($"DISC_BATTLE_CAMERA tick={tick} mode={camera.Mode} mask={camera.Mask:x} eye={camera.Eye} target={camera.Target} eye_goal={camera.EyeGoal} target_goal={camera.TargetGoal} distance={camera.Distance}");
                    if (tick == 2 && capture != "")
                    {
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                        GetViewport().GetTexture().GetImage().SavePng(capture.Replace(".png", "-opening.png"));
                    }
                }
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_accept");
            for (; reported < host.Calls.Count; reported++) GD.Print($"DISC_BATTLE_EVENT tick={tick} {host.Calls[reported]}");
            if (IsInstanceValid(view) && view.Encounter.Event is { } ev) GD.Print($"DISC_BATTLE_EVENT summary executed={ev.Executed} event_frames={eventFrames} calling={ev.Calling} halted={view.Encounter.State.Script!.Halted} camera_mode={view.Encounter.State.Script.CameraMode} closed={view.Closed} phase={view.Encounter.State.Phase}");
            GD.Print($"DISC_BATTLE_VIEW stop tick={tick} reason=\"{(loop.Failure == "" ? "tick budget" : loop.Failure.Split('\n')[0])}\"");
            // A screenshot taken before a runtime failure is not a successful capture run. Return-mode checks retain
            // their separate contract: the battle returned, even when the destination field stops at an unimplemented opcode.
            code = captured && (escape || fight ? returned : loop.Failure == "") ? 0 : 1;
        }
        catch (Exception error) { GD.PrintErr("DISC_BATTLE_VIEW error " + error); }
        GetTree().Quit(code);
    }
}
