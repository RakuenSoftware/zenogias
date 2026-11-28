// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Tests;

/// <summary>
/// Random battles and the world map on the disc path, played like a player with real input (Godot input actions the
/// title loop reads into the pad word). Start: New Game's campaign from the kernel image (no story variables, wins,
/// positions or damage are set), field F at entry E, run by its own scripts. The player holds the directions of --walk
/// (DIR:TICKS,..., the last entry repeats; --cycle repeats the whole list) while no dialogue is up and taps confirm while
/// one is; in a battle confirm is tapped (attack) until the battle returns.
/// Stages: a field random encounter (80079288) is fought and must return to its field with rewards from the disc battle
/// data; with --map the field's world-map exit (56) is walked into, the map is walked (--map-walk) until its random
/// battle (8007528c / 80075e7c) starts through TitleLoop.StartDiscBattle, is fought and returns to the map at the same
/// place; then --exit-walk leads to a map exit, entered with confirm (or by contact), which must arrive in a field through
/// the map's entry table. Args: --disc-root=PATH --field=F --entry=E --walk=... [--map --map-walk=... --exit-walk=...
/// --exit-field=N] [--capture=PREFIX] [--ticks=N] [--field-battles=N] [--map-menu (ValidateDiscWorldMap.Menu.cs)].
/// A later configuration starts from a campaign earned by real play (--world=SAVE, a campaign written by a route
/// validator) entering the map as a field's 56 does (--map-arrival=POSITION:MODE[:HEADING], the save record's +0x231e,
/// +0x2320 and +0x231c; heading -1 is the camera heading 0 + 0x800): nothing in the campaign is changed, except the travel
/// word +0x1834 a leaving field's fe bc writes just before its 56 (--travel-flags=HEX).
/// </summary>
public partial class ValidateDiscWorldMap : Node
{
    private static readonly Dictionary<string, string> Directions = new() { ["up"] = "ui_up", ["down"] = "ui_down", ["left"] = "ui_left", ["right"] = "ui_right" };
    /// <summary>Buttons a walk step may hold besides the directions: cross (cancel) and the shoulder buttons L1 / R1.</summary>
    private static readonly Dictionary<string, string> Buttons = new() { ["confirm"] = "ui_accept", ["cancel"] = "ui_cancel", ["l1"] = "field_camera_left", ["r1"] = "field_camera_right", ["l2r2"] = "field_l2+field_r2", ["start"] = "field_start", ["select"] = "field_select" };
    private string _capture = ""; private int _captures;
    private string? _held;
    private int _dismountTick = -1, _boardTick = -1, _objectCaptures, _spinCaptures;
    /// <summary>The map's start pause as a player sees it: when it began, the play time and party place it found.</summary>
    private int _pauseTick = -1, _pauses; private uint _pausePlayTime; private (int X, int Z) _pausePlace;

    private static List<(string? Action, int Ticks)> Walk(string text)
    {
        var walk = new List<(string?, int)>();
        foreach (string step in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = step.Split(':');
            if (parts.Length != 2 || !(parts[0] == "none" || Buttons.ContainsKey(parts[0]) || Directions.ContainsKey(parts[0])) || !int.TryParse(parts[1], out int count) || count <= 0) throw new ArgumentException("Bad walk step: " + step);
            walk.Add((parts[0] == "none" ? null : Buttons.TryGetValue(parts[0], out var button) ? button : Directions[parts[0]], count));
        }
        return walk;
    }

    /// <summary>Holds the actions of <paramref name="action"/> ("a" or "a+b", a diagonal) and releases the others.</summary>
    private void Hold(string? action)
    {
        if (action == _held) return;
        var now = action?.Split('+') ?? []; var before = _held?.Split('+') ?? [];
        foreach (string a in before) if (Array.IndexOf(now, a) < 0) Input.ParseInputEvent(new InputEventAction { Action = a, Pressed = false });
        foreach (string a in now) if (Array.IndexOf(before, a) < 0) Input.ParseInputEvent(new InputEventAction { Action = a, Pressed = true });
        _held = action;
    }

    /// <summary>
    /// Goal-directed walking as a player steers: in each scene the player first learns where each direction button moves
    /// the party (12 frames per button), then holds the button or diagonal that best closes on the next point.
    /// </summary>
    private sealed class Steering(List<(double X, double Z)> points, string what)
    {
        private static readonly string[] Buttons = ["ui_up", "ui_right", "ui_down", "ui_left"];
        private readonly Dictionary<string, (double X, double Z)> _learned = new();
        private int _learnTick, _index, _stuck; private (double X, double Z) _from; private double _best = double.MaxValue;
        public bool Done => _index >= points.Count;
        public void Relearn() { _learnTick = 0; _learned.Clear(); }
        public string? Want((double X, double Z) me, int tick)
        {
            if (Done) return null;
            if (_learned.Count < 8)
            {
                int phase = _learnTick / 12;
                if (_learnTick % 12 == 2) _from = me;
                if (_learnTick % 12 == 11) _learned[Buttons[phase]] = (me.X - _from.X, me.Z - _from.Z);
                if (++_learnTick == 48)
                {
                    foreach (var (a, b) in new[] { (0, 1), (1, 2), (2, 3), (3, 0) }) _learned[Buttons[a] + "+" + Buttons[b]] = (_learned[Buttons[a]].X + _learned[Buttons[b]].X, _learned[Buttons[a]].Z + _learned[Buttons[b]].Z);
                    GD.Print($"DISC_WORLDMAP {what} learned " + string.Join(" ", System.Linq.Enumerable.Select(_learned, pair => $"{pair.Key}=({pair.Value.X:0.#},{pair.Value.Z:0.#})")));
                }
                return Buttons[Math.Min(phase, 3)];
            }
            var (px, pz) = points[_index]; double gx = px - me.X, gz = pz - me.Z, distance = Math.Sqrt(gx * gx + gz * gz);
            if (distance < _best - 1) { _best = distance; _stuck = 0; } else _stuck++;
            if (distance < 12 || _stuck > 720)
            {
                GD.Print($"DISC_WORLDMAP {what} {(_stuck > 720 ? "gave up" : "reached")} point={_index} ({px},{pz}) at=({me.X:0},{me.Z:0}) tick={tick}");
                _index++; _best = double.MaxValue; _stuck = 0; return Done ? null : Want(me, tick);
            }
            // Held against something (a person, a corner): side-step for a while, as a player does, then aim again.
            if (_stuck > 45 && _stuck % 90 < 40) return Buttons[(_stuck / 90 + _index) % 4];
            string? want = null; double bestScore = double.MinValue;
            foreach (var (button, way) in _learned)
            {
                double length = Math.Sqrt(way.X * way.X + way.Z * way.Z); if (length < 1e-6) continue;
                double score = (way.X * gx + way.Z * gz) / length;
                if (score > bestScore) { bestScore = score; want = button; }
            }
            return want;
        }
    }

    private static List<(double X, double Z)> Points(string text)
    {
        var points = new List<(double, double)>();
        foreach (string point in text.Split(',', StringSplitOptions.RemoveEmptyEntries)) { var p = point.Split(':'); points.Add((double.Parse(p[0]), double.Parse(p[1]))); }
        return points;
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int field = 15, entry = 0, ticks = 30000, fieldBattles = 1, exitField = -1; bool map = false, cycle = false;
            string worldFile = "", cardFile = ""; WorldMapArrival? arrival = null; int arrivalPosition = 0; int? travelFlags = null;
            Steering? fieldRoute = null, mapRoute = null, exitRoute = null;
            var walk = Walk("up:90,right:90,down:90,left:90"); List<(string?, int)> mapWalk = Walk("up:60,left:60,down:60,right:60"), exitWalk = new();
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
                else if (arg.StartsWith("--entry=", StringComparison.Ordinal)) entry = int.Parse(arg[8..]);
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
                else if (arg.StartsWith("--field-battles=", StringComparison.Ordinal)) fieldBattles = int.Parse(arg[16..]);
                else if (arg.StartsWith("--exit-field=", StringComparison.Ordinal)) exitField = int.Parse(arg[13..]);
                else if (arg.StartsWith("--walk=", StringComparison.Ordinal)) walk = Walk(arg[7..]);
                else if (arg.StartsWith("--map-walk=", StringComparison.Ordinal)) mapWalk = Walk(arg[11..]);
                else if (arg.StartsWith("--exit-walk=", StringComparison.Ordinal)) exitWalk = Walk(arg[12..]);
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) _capture = arg[10..];
                else if (arg.StartsWith("--route=", StringComparison.Ordinal)) fieldRoute = new Steering(Points(arg[8..]), "field route");
                else if (arg.StartsWith("--map-route=", StringComparison.Ordinal)) mapRoute = new Steering(Points(arg[12..]), "map route");
                else if (arg.StartsWith("--exit-route=", StringComparison.Ordinal)) exitRoute = new Steering(Points(arg[13..]), "exit route");
                else if (arg.StartsWith("--world=", StringComparison.Ordinal)) worldFile = arg[8..];
                else if (arg.StartsWith("--card=", StringComparison.Ordinal)) cardFile = arg[7..];
                else if (arg.StartsWith("--travel-flags=", StringComparison.Ordinal)) travelFlags = Convert.ToInt32(arg[15..], 16);
                else if (arg.StartsWith("--map-arrival=", StringComparison.Ordinal))
                {
                    var parts = arg[14..].Split(':'); arrivalPosition = int.Parse(parts[0]);
                    int heading = parts.Length > 2 ? int.Parse(parts[2]) : -1;
                    arrival = new WorldMapArrival(((heading & 0xffff) == 0xffff ? 0 : heading) + 0x800 & 0xfff, parts.Length > 1 ? int.Parse(parts[1]) : 1);
                }
                else if (arg == "--map") map = true;
                else if (arg == "--cycle") cycle = true;
                else if (arg == "--map-menu") _mapMenu = true;
                else if (arg.StartsWith("--return-captures=", StringComparison.Ordinal)) _returnCaptures = int.Parse(arg[18..]);
                else if (arg.StartsWith("--map-gear-menu=", StringComparison.Ordinal)) foreach (string visit in arg[16..].Split(';')) { var parts = visit.Split('@'); _gearMenus.Add((parts[0].Split(',').Select(int.Parse).ToArray(), parts.Length > 1 ? int.Parse(parts[1]) : 200)); }
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.Campaign = null;
            if (worldFile != "")
            {
                using var saved = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(worldFile));
                loop.Campaign = XenoWorld.ReadSave(saved.RootElement.TryGetProperty("world", out var inner) ? inner : saved.RootElement);
                GD.Print($"DISC_WORLDMAP campaign {worldFile} progress={loop.Campaign.Variables.Read(0, false)} flags={loop.Campaign.WorldMap.Flags:x4} party={loop.Campaign.PartyIdentity(0)},{loop.Campaign.PartyIdentity(1)},{loop.Campaign.PartyIdentity(2)}");
            }
            if (cardFile != "")
            {
                // Continue on an earned memory-card block (801cb304): a record saved on the map resumes there (fe 83 game mode
                // 3 from the resume words, as TitleLoop.LeaveFieldMode).
                var world = loop.Campaign = TitleLoop.ReadCard(System.IO.File.ReadAllBytes(cardFile), DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
                GD.Print($"DISC_WORLDMAP card {cardFile} progress={world.Variables.Read(0, false)} resume={world.Resume.Field}:{world.Resume.Entry} position={world.Resume.Position} camera={world.Resume.Camera:x}");
                if ((world.Resume.Field & 0x3fff) == TitleLoop.WorldMapField && arrival == null) { arrival = new WorldMapArrival(world.Resume.Camera, world.Resume.Entry); arrivalPosition = world.Resume.Position; }
                else if (arrival == null) { field = world.Resume.Field; entry = world.Resume.Entry; }
            }
            // The travel word +0x1834 as the leaving field's fe bc writes it before its 56 (198 a8 / a10: fe bb into 0x40e, 35 sets it
            // to 1, 3b clears bits 13 and 14, fe bc writes 0x0001 back: on foot), for an arrival started from a record saved earlier.
            if (travelFlags is int flags && loop.Campaign is { } traveller) { traveller.WorldMap.Flags = (ushort)flags; GD.Print($"DISC_WORLDMAP travel flags {flags:x4}"); }
            if (arrival is { } start) { map = true; field = TitleLoop.WorldMapField; entry = arrivalPosition; loop.ChangeField(TitleLoop.WorldMapField, arrivalPosition, start); }
            else loop.ChangeField(field, entry);
            // stage: 0 field walk, 1 map walk to a battle, 2 map walk to an exit, 3 arrived in a field
            int stage = 0, step = 0, left = walk[0].Item2, battles = 0, fieldWins = 0, mapWins = 0, mapTicks = 0, confirmAge = 0;
            List<(string?, int)> schedule = walk; int lastField = -1; bool inBattle = false; uint goldBefore = 0; long expBefore = 0; int mapX = 0, mapZ = 0, battleField = -1; WorldMapEncounters? mapOwner = null;
            string summary = "";var gearFeedback=new GearPlayer.Feedback();
            for (int tick = 0; tick < ticks; tick++)
            {
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                var world = loop.Campaign;
                bool battle = IsInstanceValid(loop.DiscBattle) || loop.DiscBattleRequest != null;
                if (battle)
                {
                    if (!inBattle)
                    {
                        inBattle = true; battles++; battleField = lastField; var request = loop.DiscBattleRequest!.Value;
                        goldBefore = world!.Gold; expBefore = world.Roster.Get(0).PhysicalExpRemaining;
                        GD.Print($"DISC_WORLDMAP battle start tick={tick} from={(battleField == TitleLoop.WorldMapField ? "map" : "field")} field={request.Field} formation={request.Formation} entry={request.Entry} resume={request.Resume} map_block={(request.Encounters != null ? 1 : 0)} in_gear={string.Join(',', Enumerable.Range(0, 3).Select(slot => WorldMapEncounters.InGear(world, slot) ? 1 : 0))} gold={goldBefore} fei_exp_to_next={expBefore}");
                    }
                    if (IsInstanceValid(loop.DiscBattle) && loop.DiscBattle!.Field.Visible && (tick % 900 == 300)) await Capture("battle");
                    if(IsInstanceValid(loop.DiscBattle))gearFeedback.Observe(loop.DiscBattle!.Encounter);
                    // A player confirms the ring's command; on the attack page on foot they press the attack buttons the
                    // remaining AP buys (AttackStrings), in a Gear they play the Gear page (GearPlayer).
                    confirmAge++;
                    string press = "ui_accept";
                    if (IsInstanceValid(loop.DiscBattle) && loop.DiscBattle!.Encounter is { PlayerCanAct: true } fighting)
                    {
                        var acting = fighting.State; int buttons = acting[acting.Cycle.Slot].Mounted ? GearPlayer.Command(fighting, booster: true, feedback:gearFeedback) : acting.Controls.AttackPage ? AttackStrings.Button(acting) : 0x20;
                        press = PadAction(buttons) ?? "ui_accept";
                    }
                    Hold(confirmAge % 12 < 2 ? press : null);
                    if (IsInstanceValid(loop.DiscBattle) && tick % 300 == 0)
                    {
                        var encounter = loop.DiscBattle!.Encounter; var state = encounter.State; int actor = state.Cycle.Slot;
                        GD.Print($"DISC_WORLDMAP battle state tick={tick} phase={state.Phase} stage={state.Cycle.Stage} slot={actor} can_act={encounter.PlayerCanAct} menu={state.Controls.Menu:x} attack_page={state.Controls.AttackPage} selection={state.Selection.Stage} target={state.SelectedTarget} ap={state.RemainingAp} chain={state.Chain} inputs={state.InputCount} hp=[{string.Join(',', System.Linq.Enumerable.Range(0, 11).Where(slot => state[slot].Filled).Select(slot => $"{slot}:{state[slot].Hp}{(state[slot].Mounted ? "m" : "")}"))}]");
                    }
                    loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    continue;
                }
                if (inBattle)
                {
                    if (loop.Paused) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
                    inBattle = false; Hold(null);
                    // A lost battle ends the campaign (game over): the title takes over.
                    if (world == null) throw new InvalidOperationException($"The battle was lost at tick {tick}: the campaign ended (game over), field {loop.FieldId}.");
                    var result = (Combat.BattleExit)world!.Variables.Read(Combat.BattleEncounter.FieldResultVariable, false);
                    long exp = world.Roster.Get(0).PhysicalExpRemaining;
                    GD.Print($"DISC_WORLDMAP battle end tick={tick} result={result} back_in={loop.FieldId} gold={goldBefore}->{world.Gold} fei_exp_to_next={expBefore}->{exp}");
                    if (loop.FieldId != battleField) throw new InvalidOperationException($"The battle returned to {loop.FieldId}, not {battleField}.");
                    if (result != Combat.BattleExit.Victory) throw new InvalidOperationException("The battle was not won: " + result);
                    if (world.Gold <= goldBefore && exp >= expBefore) throw new InvalidOperationException("The victory awarded neither gold nor experience.");
                    if (battleField != TitleLoop.WorldMapField) { fieldWins++; summary += $" field_battle={battleField}:won gold+{world.Gold - goldBefore} exp+{expBefore - exp}"; }
                    else
                    {
                        mapWins++; var owner = loop.WorldMapView!.State!.WorldMap!;
                        summary += $" map_battle=won gold+{world.Gold - goldBefore} exp+{expBefore - exp}";
                        if (owner.X != mapX || owner.Z != mapZ) throw new InvalidOperationException($"The map did not resume where its battle started: ({owner.X >> 12},{owner.Z >> 12}) after, ({mapX >> 12},{mapZ >> 12}) before.");
                        await Capture("map-after-battle");
                        // --return-captures=N: N pictures 16 ticks (8 map frames) apart while the return's fade runs, the pad idle.
                        for (int shot = 0; shot < _returnCaptures; shot++)
                        {
                            Hold(null);
                            for (int wait = 0; wait < 16; wait++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                            GD.Print($"DISC_WORLDMAP return frame shot={shot} fade_level={owner.FadeLevel} fade_frames={owner.FadeFrames}");
                            await Capture($"return-{shot:00}");
                        }
                        if (_mapMenu && !_mapMenuDone) { await MapMenu(loop); summary += " map_menu=ok"; }
                        stage = 2; schedule = exitWalk.Count > 0 ? exitWalk : mapWalk; step = 0; left = schedule[0].Item2;
                        GD.Print($"DISC_WORLDMAP map resumed at ({owner.X >> 12},{owner.Z >> 12}) battle at ({mapX >> 12},{mapZ >> 12}) enabled={owner.Enabled}");
                    }
                }
                if (loop.FieldId != lastField && !loop.Paused)
                {
                    GD.Print($"DISC_WORLDMAP scene field={loop.FieldId} entry={loop.FieldEntry} tick={tick}");
                    if (loop.FieldId == TitleLoop.WorldMapField)
                    {
                        if (stage == 0) { stage = 1; schedule = mapWalk; step = 0; left = schedule[0].Item2; summary += $" entered_map_from={lastField} arrival_entry={loop.FieldEntry}"; }
                        if (IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.State?.WorldMap?.Arrival is { } placed)
                        {
                            summary += $" arrival={placed.Source}:{placed.X >> 12},{placed.Z >> 12}:h{placed.Heading} configuration={loop.WorldMapConfiguration}";
                            GD.Print($"DISC_WORLDMAP arrival source={placed.Source} at=({placed.X >> 12},{placed.Z >> 12}) heading={placed.Heading} configuration={loop.WorldMapConfiguration} travel_mode={loop.Campaign!.WorldMap.EntryTravelMode(loop.Campaign.PartyRecord(0)?.Mounted == true)}");
                        }
                        mapTicks = 0;
                    }
                    else if (stage == 2)
                    {
                        summary += $" left_map_to={loop.FieldId}:{loop.FieldEntry}";
                        if (exitField >= 0 && loop.FieldId != exitField) throw new InvalidOperationException($"The map exit arrived in {loop.FieldId}, not {exitField}.");
                        stage = 3; mapTicks = 0; fieldWins = 0; schedule = walk; step = 0; left = schedule[0].Item2;
                    }
                    lastField = loop.FieldId;
                }
                if (stage == 0 && fieldWins >= fieldBattles && !map) { code = 0; break; }
                if (stage == 3)
                {
                    if (IsInstanceValid(loop.DiscField) && loop.DiscField!.Interpreter.Executed > 0 && ++mapTicks == 120) await Capture("field-after-map");
                    if (mapTicks >= 120 && fieldWins >= fieldBattles) { code = 0; break; }
                }
                bool window = IsInstanceValid(loop.DiscField) && loop.DiscField!.Host.WindowsOpen;
                bool control = IsInstanceValid(loop.DiscField) ? loop.DiscField!.State.Control.PlayerHold == 0 : IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.Tasks != null;
                if (IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.Tasks != null)
                {
                    mapTicks++;
                    if (mapTicks == 90 || mapTicks % 300 == 0 && loop.WorldMapView.Tasks.Cutscene == null && loop.WorldMapView.State?.WorldMap?.Packets.Count > 0) await Capture("map");
                    // A cutscene mode (8..18) runs its own tasks on the pad; leaving it is the map's exit (stage 2).
                    if (loop.WorldMapView.Tasks.Cutscene is { } cutscene)
                    {
                        if (stage == 1) { stage = 2; summary += $" cutscene_mode={cutscene.Mode} record={loop.WorldMapConfiguration} routine={cutscene.Routines.Update:x8}"; }
                        if (mapTicks % 120 == 60 && !cutscene.Ended) await Capture($"cutscene{cutscene.Mode}");
                        if (tick % 30 == 0) GD.Print($"DISC_WORLDMAP cutscene tick={tick} frame={cutscene.Frame} pitch={cutscene.Pitch} yaw={cutscene.Yaw} fade={cutscene.FadeLevel} held={cutscene.Held:x4} enabled={cutscene.Enabled} camera=[{string.Join(',', cutscene.Camera)}] particles={cutscene.Effects?.Live ?? -1} packets={cutscene.Packets.Count}");
                        if (tick % 120 == 0 && loop.WorldMapView.Field.Actors.TryGetValue("100", out var body))
                        {
                            var view = body.GetChildCount() > 0 ? body.GetChild(0) as Node3D : null;
                            GD.Print($"DISC_WORLDMAP cutscene landmark 0 node={body.GlobalPosition} visible={body.IsVisibleInTree()} view={view?.GlobalPosition} instance=({(cutscene.Instances.Length > 0 ? $"{cutscene.Instances[0].X},{cutscene.Instances[0].Y},{cutscene.Instances[0].Z}" : "none")}) eye={loop.WorldMapView.Field.Camera.GlobalPosition}");
                        }
                    }
                    var owner = loop.WorldMapView.State!.WorldMap!;
                    // --map-gear-menu: the main menu's Gear entry once the map is under control, before its battle.
                    if (_gearMenus.Count > 0 && stage == 1 && mapTicks >= _gearMenus[0].Tick && loop.WorldMapView.Tasks.Cutscene == null && owner.Trail != null && !loop.MainMenu.IsOpen)
                    {
                        var slots = _gearMenus[0].Slots; _gearMenus.RemoveAt(0); await MapGearMenu(loop, slots); summary += $" gear_menu=[{string.Join(',', slots)}]:in_gear={string.Join(',', Enumerable.Range(0, 3).Select(slot => WorldMapEncounters.InGear(world!, slot) ? 1 : 0))}";
                        mapOwner = owner; continue;
                    }
                    // 8007634c: start pauses the map; nothing moves and the play time stands until start again.
                    if (loop.WorldMapView.Tasks.Paused && _pauseTick < 0) { _pauseTick = tick; _pausePlayTime = world!.PlayTime; _pausePlace = (owner.X, owner.Z); GD.Print($"DISC_WORLDMAP paused tick={tick} play_time={world.PlayTime} at=({owner.X >> 12},{owner.Z >> 12})"); }
                    if (_pauseTick >= 0 && loop.WorldMapView.Tasks.Paused && tick - _pauseTick == 30) await Capture("paused");
                    if (_pauseTick >= 0 && !loop.WorldMapView.Tasks.Paused)
                    {
                        bool kept = world!.PlayTime - _pausePlayTime <= 2 && (owner.X, owner.Z) == _pausePlace; _pauses++;
                        GD.Print($"DISC_WORLDMAP resumed tick={tick} paused_ticks={tick - _pauseTick} play_time={_pausePlayTime}->{world.PlayTime} at=({owner.X >> 12},{owner.Z >> 12}) kept={kept}");
                        if (!kept) throw new InvalidOperationException("The map moved or the play time ran during its pause.");
                        summary += $" paused={tick - _pauseTick}ticks:kept"; _pauseTick = -1;
                    }
                    if (owner.Gear == null && owner.Mounted == 0 && summary.Contains(" gear_seen=1") && !summary.Contains(" dismounted=")) { summary += $" dismounted=({owner.X >> 12},{owner.Z >> 12})"; _dismountTick = tick; }
                    if (_dismountTick >= 0 && (tick - _dismountTick) is 20 or 200) { var p = Position(loop); GD.Print($"DISC_WORLDMAP on foot tick={tick} at=({p?.X:0},{p?.Z:0}) mounted={owner.Mounted}"); await Capture("on-foot"); }
                    if (owner.Gear != null && !summary.Contains(" gear_seen=1")) summary += " gear_seen=1";
                    // 80075d4c: L2+R2 on foot seats the party in its parked Gears again (+0x183c keeps the bytes before).
                    if (owner.Gear != null && summary.Contains(" dismounted=") && !summary.Contains(" boarded="))
                    {
                        summary += $" boarded=({owner.Gear.X >> 12},{owner.Gear.Z >> 12}):copy={string.Join(',', world!.WorldMap.GearCopy)}:words={world.Variables.Read(0x2a, false):x}";
                        GD.Print($"DISC_WORLDMAP boarded tick={tick} gear=({owner.Gear.X >> 12},{owner.Gear.Z >> 12}) followers={(owner.Followers[0] != null ? 1 : 0)},{(owner.Followers[1] != null ? 1 : 0)} copy={string.Join(',', world.WorldMap.GearCopy)}");
                        _boardTick = tick;
                    }
                    if (_boardTick >= 0 && tick - _boardTick is 30 or 240) { GD.Print($"DISC_WORLDMAP in Gear tick={tick} gear=({owner.Gear?.X >> 12},{owner.Gear?.Z >> 12}) state={owner.Gear?.State}"); await Capture("boarded"); }
                    if (tick % 120 == 0) GD.Print($"DISC_WORLDMAP map tick={tick} gear={owner.Gear?.State ?? -1} ship={owner.Ship?.State ?? -1} group={owner.ExitGroup} at=({owner.X >> 12},{owner.Z >> 12}) region={owner.Package.EncounterRegion(owner.X, owner.Z)} steps={owner.Steps} countdown={owner.Countdown} timer={owner.Timers[0]} period={owner.Period} enabled={owner.Enabled} particles={owner.Effects?.Live ?? -1} packets={owner.Packets.Count} configuration={owner.Package.Configuration} groups=[{string.Join(',', (owner.Effects?.GroupsOn() ?? []).Select(g => g.ToString("x")))}] camera=({owner.Camera?.Yaw ?? -1},{owner.Camera?.Pitch ?? 0},{(owner.Camera?.Distance ?? 0) >> 12},{owner.Camera?.Index ?? -1}) prompt=\"{(loop.WorldMapView.Field.InputPrompt.Visible ? loop.WorldMapView.Field.InputPrompt.Text : "")}\" shadows=[{string.Join(' ', loop.WorldMapView.Tasks!.ShadowQuads.Select(q => $"{q.Depth >> 4}:{q.X0},{q.Y0}/{q.X3},{q.Y3}"))}]");
                    // Slot 8's turning instances 2 and 3 (actors 102 / 103) on the hull and slot 11's screen centre: logged every 30
                    // ticks while the hull's parts spin, captured once at full spin and once while spinning up or down.
                    if (owner.Ship is { } hullShip && owner.ShipParts is { } spin && (tick % 120 == 0 || spin.State is 1 or 2 && tick % 30 == 0))
                    {
                        var eye = loop.WorldMapView.GetViewport().GetCamera3D(); var screen = loop.WorldMapView.GetViewport().GetVisibleRect();
                        string Part(string id) => loop.WorldMapView.Field.Actors.TryGetValue(id, out var node) ? $"{id}:{(node.Visible ? "shown" : "hidden")}:({node.GlobalPosition.X:0.00},{node.GlobalPosition.Y:0.00},{node.GlobalPosition.Z:0.00}):screen={(eye != null && !eye.IsPositionBehind(node.GlobalPosition) ? eye.UnprojectPosition(node.GlobalPosition).ToString("0") : "behind")}" : id + ":none";
                        GD.Print($"DISC_WORLDMAP parts tick={tick} ship=({hullShip.X >> 12},{hullShip.Z >> 12}) state={hullShip.State} riders={hullShip.Riders} spin={spin.State}:{spin.AngleTwo & 0xfff},{spin.AngleThree & 0xfff}:{spin.SpeedTwo},{spin.SpeedThree} centre={owner.ScreenOffset?.CentreY ?? -1} {Part("100")} {Part("102")} {Part("103")} view={screen.Size}");
                        if (!hullShip.PartsHidden && (spin.State == 1 && spin.SpeedTwo >= 0x40 && _spinCaptures == 0 || spin.State == 3 && _spinCaptures == 1)) { _spinCaptures++; await Capture("spin"); }
                    }
                    // The object tasks' instances (WorldMapSeaObjectSet.Owned) as the scene draws them: shown, and where on the screen.
                    if (tick % 120 == 0 && owner.SeaObjects is { } seaObjects)
                    {
                        var eye = loop.WorldMapView.GetViewport().GetCamera3D(); var screen = loop.WorldMapView.GetViewport().GetVisibleRect();
                        string Drawn(int index)
                        {
                            if (!loop.WorldMapView.Field.Actors.TryGetValue((100 + index).ToString(System.Globalization.CultureInfo.InvariantCulture), out var node)) return $"{index}:no_actor";
                            var at = node.GlobalPosition; bool behind = eye.IsPositionBehind(at); var p = eye.UnprojectPosition(at);
                            // The drawn meshes' corners on the screen (their box, clipped to nothing when behind the eye).
                            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                            foreach (var mesh in node.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                            {
                                var box = mesh.GetAabb();
                                for (int corner = 0; corner < 8; corner++)
                                {
                                    var world = mesh.GlobalTransform * box.GetEndpoint(corner); if (eye.IsPositionBehind(world)) continue;
                                    var q = eye.UnprojectPosition(world); x0 = Math.Min(x0, q.X); y0 = Math.Min(y0, q.Y); x1 = Math.Max(x1, q.X); y1 = Math.Max(y1, q.Y);
                                }
                            }
                            string extent = x0 <= x1 ? $":box=({x0:0},{y0:0})-({x1:0},{y1:0})" : ":box=none";
                            return $"{index}:{(node.IsVisibleInTree() ? "shown" : "hidden")}:{(behind ? "behind" : screen.HasPoint(p) ? $"on_screen({p.X:0},{p.Y:0})" : $"off_screen({p.X:0},{p.Y:0})")}{extent}:turn={seaObjects.Instances[index].Rotation.M01}:{Handedness(seaObjects.Instances[index], at)}";
                        }
                        // Handedness: the instance's place through retail's view 8009c808 (rows of the draw task's matrix over the
                        // draw-space place: x and y relative to the target 8009be28 / absolute, z = -(z - target z) as 800848f4 forms it) against the scene camera's view of the drawn node.
                        // Both are the horizontal tangent x / depth; the same sign is the same side of the screen as retail.
                        string Handedness(WorldMapLandmarkInstance instance, Vector3 drawn)
                        {
                            var camera = owner.Camera!; var v = camera.View;
                            long px = instance.X - (camera.Target[0] >> 12), py = instance.Y, pz = -(instance.Z - (camera.Target[2] >> 12));   // 800848f4: z negated (80084a38, 80084be4)
                            double vx = (v.M00 * px + v.M01 * py + v.M02 * pz) / 4096.0 + v.Tx, vz = (v.M20 * px + v.M21 * py + v.M22 * pz) / 4096.0 + v.Tz;
                            var local = eye.GetCameraTransform().AffineInverse() * drawn; var p2 = eye.UnprojectPosition(drawn);
                            double ours = (p2.X - screen.Size.X / 2) / (screen.Size.Y / 2) * Math.Tan(eye.Fov * Math.PI / 360);
                            return $"retail_tan={vx / vz:0.000}:scene_tan={ours:0.000}:camera_local_x={local.X:0.00}";
                        }
                        GD.Print($"DISC_WORLDMAP objects tick={tick} configuration={owner.Package.Configuration} tasks=[{string.Join(',', seaObjects.Tasks.Select(t => $"{t.SlotIndex}:{t.ListedInit:x8}"))}] instances=[{string.Join(' ', seaObjects.Owned.Select(Drawn))}]");
                        // The first frames whose object instances lie wholly on the screen are captured at that same frame.
                        if (_objectCaptures < 2 && seaObjects.Owned.Count > 0 && seaObjects.Owned.All(index => Drawn(index) is var line && line.Contains("box=(") && !line.Contains("box=(-") && Inside(line))) { _objectCaptures++; await Capture("objects"); }
                        bool Inside(string line)
                        {
                            var box = line[(line.IndexOf("box=(", StringComparison.Ordinal) + 5)..]; var numbers = System.Text.RegularExpressions.Regex.Matches(box, "-?[0-9]+").Take(4).Select(m => float.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                            return numbers.Length == 4 && numbers[0] >= 0 && numbers[1] >= 0 && numbers[2] <= screen.Size.X && numbers[3] <= screen.Size.Y;
                        }
                    }
                    // A shown exit name (stage 2): confirm enters it as a player does.
                    if (stage == 2 && loop.WorldMapView.Field.InputPrompt.Visible && exitRoute is null or { Done: true }) { confirmAge++; Hold(confirmAge % 12 < 2 ? "ui_accept" : null); loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); continue; }
                }
                if (window || !control) { confirmAge++; Hold(window && confirmAge % 12 < 2 ? "ui_accept" : null); }
                else if ((stage == 0 ? fieldRoute : stage == 1 ? mapRoute : stage == 2 ? exitRoute : null) is { Done: false } route && Position(loop) is { } me)
                {
                    confirmAge = 0; Hold(route.Want(me, tick));
                }
                else
                {
                    confirmAge = 0; Hold(schedule[step].Item1);
                    if (--left <= 0 && (step < schedule.Count - 1 || cycle)) { step = (step + 1) % schedule.Count; left = schedule[step].Item2; }
                }
                if (tick % 120 == 0 && IsInstanceValid(loop.DiscField))
                {
                    var view = loop.DiscField!; var enc = view.Host.Encounters; var at = Position(loop) ?? (0, 0);
                    GD.Print($"DISC_WORLDMAP field tick={tick} field={view.FieldId} at=({at.Item1:0},{at.Item2:0}) held={_held} executed={view.Interpreter.Executed} hold={view.State.Control.PlayerHold} period={enc.Period} countdown={enc.Countdown}");
                }
                loop._PhysicsProcess(1.0 / 60);
                // Where the party stands after the frame (the frame that chose a battle moved it first).
                // The map owner keeps the party's place (20.12) of the frame that chose a battle.
                if (mapOwner != null) { mapX = mapOwner.X; mapZ = mapOwner.Z; }
                mapOwner = IsInstanceValid(loop.WorldMapView) ? loop.WorldMapView!.State?.WorldMap : null;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Hold(null);
            if (code == 0) GD.Print($"DISC_WORLDMAP_PASS start={field}:{entry} battles={battles} field_wins={fieldWins} map_wins={mapWins}{summary}");
            else GD.Print($"DISC_WORLDMAP incomplete stage={stage} field={loop.FieldId} battles={battles}{summary}");
        }
        catch (Exception error) { GD.PrintErr("DISC_WORLDMAP error " + error); await Capture("error"); }
        Hold(null);
        GetTree().Quit(code);
    }

    /// <summary>The Godot actions that stand for a pad word (TitleLoop.SourceButtons), joined as Hold takes them.</summary>
    private static string? PadAction(int buttons)
    {
        var actions = new List<string>();
        foreach (var (bit, action) in new[] { (0x10, "battle_medium"), (0x20, "ui_accept"), (0x40, "ui_cancel"), (0x80, "field_jump"), (0x4, "field_camera_left"), (0x8, "field_camera_right"), (0x1000, "ui_up"), (0x2000, "ui_right"), (0x4000, "ui_down"), (0x8000, "ui_left") })
            if ((buttons & bit) != 0) actions.Add(action);
        return actions.Count == 0 ? null : string.Join('+', actions);
    }

    /// <summary>The controlled party member's place: field units (the interpreter's actor words) in a field, map units on the map.</summary>
    private static (double X, double Z)? Position(TitleLoop loop)
    {
        if (IsInstanceValid(loop.DiscField) && loop.DiscField!.Host.TryActorPosition(loop.DiscField.Host.ControlledActor, out var me)) return (me.X / 65536.0, me.Z / 65536.0);
        if (IsInstanceValid(loop.WorldMapView) && loop.WorldMapView!.State?.WorldMap is { } owner) return (owner.X / 4096.0, owner.Z / 4096.0);
        return null;
    }

    private async System.Threading.Tasks.Task Capture(string what)
    {
        if (_capture == "" || DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        string path = $"{_capture}-{++_captures:d2}-{what}.png";
        image.SavePng(path); GD.Print("DISC_WORLDMAP capture " + path);
    }
}
