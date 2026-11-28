// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// Diagnostic (not a validator): field 510's robot chase played through its catches. The field is stepped one field
/// frame at a time with a scripted pad (as TraceDiscField: --pad=HEX@K, K counted in field frames only); when the robot
/// catches the player (a5 entry 4: v0404 + 1, 71 formation 15) the battle is played by the route battle player and the
/// field resumes. Every 10 field frames and at each catch the player (actor 1) and robot (actor 5) x are logged.
/// Args: --card=FILE (a native memory card block; default New Game) --party=OPS (fe 18 joins, -id leaves)
/// --set=VAR:VALUE (hex, before the startup scripts) --confirm=P (circle held P frames, released P, until a pad word starts)
/// --pad=HEX@K,... --frames=N (field frames).
/// </summary>
public partial class ChaseRunCheck : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1; string? held = null;
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            string card = "", party = ""; int frames = 4000, period = 0, routeFrom = int.MaxValue;
            var route = new System.Collections.Generic.List<string[]>();
            var pads = new System.Collections.Generic.List<(int Word, int From)>();
            var sets = new System.Collections.Generic.List<(int Variable, int Value)>();
            foreach (string arg in args)
            {
                if (arg.StartsWith("--card=", StringComparison.Ordinal)) card = arg[7..];
                else if (arg.StartsWith("--party=", StringComparison.Ordinal)) party = arg[8..];
                else if (arg.StartsWith("--frames=", StringComparison.Ordinal)) frames = int.Parse(arg[9..]);
                else if (arg.StartsWith("--confirm=", StringComparison.Ordinal)) period = int.Parse(arg[10..]);
                else if (arg.StartsWith("--set=", StringComparison.Ordinal)) { var parts = arg[6..].Split(':'); sets.Add((Convert.ToInt32(parts[0], 16), Convert.ToInt32(parts[1], 16))); }
                else if (arg.StartsWith("--route-from=", StringComparison.Ordinal)) routeFrom = int.Parse(arg[13..]);
                // The route driver's battle settings (validate_disc_opening's options of the same names).
                else if (arg.StartsWith("--heal-share=", StringComparison.Ordinal)) RouteBattlePlayer.HealShare = double.Parse(arg[13..], System.Globalization.CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--heal-below=", StringComparison.Ordinal)) RouteBattlePlayer.HealBelow = int.Parse(arg[13..]);
                else if (arg.StartsWith("--ether-reserve-heals=", StringComparison.Ordinal)) RouteBattlePlayer.EtherReserveHeals = int.Parse(arg[22..]);
                // Driver route steps (the field prefix is optional): X:Z[:j][:tolNN] runs (Cross held) straight at the point;
                // :j presses jump (0x80) whenever the run stalls on the way; aN:c steers at actor N until the field changes;
                // pad:ACTION:FRAMES holds up/down/left/right/cancel/jump for that many field frames.
                else if (arg.StartsWith("--route=", StringComparison.Ordinal))
                    foreach (string item in arg[8..].Split(',', StringSplitOptions.RemoveEmptyEntries)) { var parts = item.Split(':'); route.Add(parts[0] == "510" ? parts[1..] : parts); }
                else if (arg.StartsWith("--pad=", StringComparison.Ordinal))
                    foreach (string item in arg[6..].Split(',')) { var parts = item.Split('@'); pads.Add((Convert.ToInt32(parts[0], 16), int.Parse(parts[1]))); }
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            var campaign = loop.Campaign = card != "" ? TitleLoop.ReadCard(System.IO.File.ReadAllBytes(card), disc) : XenoNewGame.Create(disc);
            foreach (string op in party.Split('+', StringSplitOptions.RemoveEmptyEntries))
            {
                if (op.StartsWith('-')) { campaign.LeaveParty(int.Parse(op[1..])); continue; }
                int id = int.Parse(op); campaign.JoinParty(id); campaign.Roster.Get(id).Available = true; campaign.PartyFrameMask |= 1u << id;   // 1d32: present in the frame
            }
            bool prepared = false;
            if (sets.Count > 0) DiscFieldView.InterpreterCreated = vm => { if (prepared) return; prepared = true; foreach (var (variable, value) in sets) vm.Set(variable, value); };
            loop.ChangeField(510, 0);
            for (int wait = 0; wait < 2000 && !IsInstanceValid(loop.DiscField) && loop.Failure == ""; wait++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            if (!IsInstanceValid(loop.DiscField)) throw new InvalidOperationException("The field did not start: " + loop.Failure);
            loop.Paused = true;
            var view = loop.DiscField!;
            int frame = 0, battles = 0, minLead = int.MaxValue;
            string Positions(DiscFieldView v) { var p = v.Host.ActorPosition(1); var r = v.Host.ActorPosition(5); return $"player=({p.X >> 16},{p.Y >> 16},{p.Z >> 16}) robot=({r.X >> 16},{r.Y >> 16},{r.Z >> 16}) lead={(r.X >> 16) - (p.X >> 16)} v0404={v.Interpreter.Get(0x404)}"; }
            GD.Print("CHASE_PARTY " + string.Join(' ', Enumerable.Range(0, 3).Select(s => campaign.PartyRecord(s)).Where(c => c != null).Select(c => $"{c!.Id}:lv{c.Level}:atk{c.Attack}:eth{c.Ether}:hp{c.Hp}")));
            while (frame < frames)
            {
                if (loop.Failure != "") throw new Exception(loop.Failure);
                frame++;
                int pad = period > 0 && (frame / period) % 2 == 0 ? 0x20 : 0;
                foreach (var (word, from) in pads) if (frame >= from) pad = word;
                // The route runs while the player has control (a7 ran last frame, 800adb68); otherwise the confirm pulses
                // carry the scene's dialogue on.
                if (frame >= routeFrom && view.Host.PlayerControlTicked) pad = Steer(view, route, frame);
                view.Tick(pad);
                if (loop.FieldChange != null)
                {
                    var d = view.State.Transition.Destination;
                    GD.Print($"CHASE_LEFT frame={frame} to={d.Field & 0x3fff}.{d.Entry} battles={battles} {Positions(view)}");
                    code = (d.Field & 0x3fff) == 543 ? 0 : 3; break;
                }
                if (!IsInstanceValid(loop.DiscField) || loop.DiscField != view || loop.DiscBattle != null)
                {
                    battles++;
                    GD.Print($"CHASE_CAUGHT frame={frame} battle={battles}");
                    for (int wait = 0; wait < 600 && loop.DiscBattle == null && loop.Failure == ""; wait++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                    var battle = loop.DiscBattle ?? throw new Exception("The field left without a battle: " + loop.Failure);
                    var state = battle.Encounter.State; var player = new RouteBattlePlayer(message => GD.Print("CHASE_PLAYER " + message));
                    int ticks = 0;
                    for (; ticks < 40000 && IsInstanceValid(battle) && loop.DiscBattle != null && loop.Failure == ""; ticks++)
                    {
                        string? want = battle.ResultStage >= 0 ? (ticks % 4 < 2 ? "ui_accept" : null) : player.Step(battle.Encounter, battle.PresentedAction);
                        if (want != held) { if (held != null) RouteBattlePlayer.PressInput(held, false); if (want != null) RouteBattlePlayer.PressInput(want, true); held = want; }
                        loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    }
                    if (held != null) { RouteBattlePlayer.PressInput(held, false); held = null; }
                    GD.Print($"CHASE_BATTLE battle={battles} ticks={ticks} phase={state.Phase} turns={player.Turns} attacks={player.Attacks} ethers={player.Ethers} party_hp={string.Join(',', Enumerable.Range(0, 3).Where(s => state[s].Filled).Select(s => state[s].Hp))}");
                    if (state.Phase != BattlePhase.Victory) { code = 4; break; }
                    for (int wait = 0; wait < 2000 && !IsInstanceValid(loop.DiscField) && loop.Failure == ""; wait++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                    if (!IsInstanceValid(loop.DiscField)) throw new Exception("The field did not resume: " + loop.Failure);
                    loop.Paused = true; view = loop.DiscField!; _stall = 0; _last = null;
                    GD.Print($"CHASE_RESUMED frame={frame} {Positions(view)}");
                    continue;
                }
                var at = view.Host.ActorPosition(1); var robot = view.Host.ActorPosition(5);
                int lead = (robot.X >> 16) - (at.X >> 16);
                if (frame > 300 && lead < minLead) minLead = lead;
                if (frame % 10 == 0) GD.Print($"CHASE f{frame} {Positions(view)}");
            }
            GD.Print($"CHASE_END frame={frame} battles={battles} code={code}");
        }
        catch (Exception error) { GD.PrintErr("CHASE_ERROR " + error); }
        if (held != null) RouteBattlePlayer.PressInput(held, false);
        GetTree().Quit(code);
    }

    private int _step, _stall, _cooldown, _held;
    private (int X, int Z)? _last;

    /// <summary>One field frame of the route: the pad word for the current step (camera view 400h: up = -x, down = +x,
    /// right = +z, left = -z).</summary>
    private int Steer(DiscFieldView view, System.Collections.Generic.List<string[]> route, int frame)
    {
        var at = view.Host.ActorPosition(1); int px = at.X >> 16, pz = at.Z >> 16;
        if ((view.Host.Camera.ViewHeading & 0xfff) != 0x400 && frame % 30 == 0) GD.Print($"CHASE_VIEW f{frame} view={view.Host.Camera.ViewHeading & 0xfff:x} (steering assumes 400)");
        bool moved = _last is not { } l || Math.Abs(l.X - px) + Math.Abs(l.Z - pz) >= 3; _last = (px, pz);
        _stall = moved ? 0 : _stall + 1; if (_cooldown > 0) _cooldown--;
        while (_step < route.Count)
        {
            var s = route[_step];
            if (s[0] == "pad")
            {
                if (_held++ < int.Parse(s[2])) return Pad(s[1]);
                _held = 0; _step++; GD.Print($"CHASE_STEP {_step} f{frame} at=({px},{at.Y >> 16},{pz}) layer={view.Host.ActorLayer(1)}"); continue;
            }
            int tx, tz; bool contact = s[0].StartsWith('a');
            if (contact) { var t = view.Host.ActorPosition(int.Parse(s[0][1..])); tx = t.X >> 16; tz = t.Z >> 16; }
            else { tx = int.Parse(s[0]); tz = int.Parse(s[1]); }
            int tolerance = 24; foreach (string part in s) if (part.StartsWith("tol")) tolerance = int.Parse(part[3..]);
            int dx = tx - px, dz = tz - pz;
            if (!contact && dx * dx + dz * dz < tolerance * tolerance) { _step++; GD.Print($"CHASE_STEP {_step} f{frame} at=({px},{at.Y >> 16},{pz}) layer={view.Host.ActorLayer(1)}"); continue; }
            int pad = 0x40;
            double ax = Math.Abs(dx), az = Math.Abs(dz);
            if (ax >= az * 0.414) pad |= dx < 0 ? 0x1000 : 0x4000;
            if (az >= ax * 0.414) pad |= dz > 0 ? 0x2000 : 0x8000;
            if (Array.IndexOf(s, "j") >= 0 && _stall >= 2 && _cooldown == 0) { pad |= 0x80; _cooldown = 20; GD.Print($"CHASE_JUMP f{frame} at=({px},{at.Y >> 16},{pz}) to=({tx},{tz})"); }
            if (_stall == 60) GD.Print($"CHASE_STUCK f{frame} step={_step} at=({px},{at.Y >> 16},{pz}) to=({tx},{tz})");
            return pad;
        }
        return 0;
    }

    private static int Pad(string action)
    {
        int pad = 0;
        foreach (string a in action.Split('+')) pad |= a switch { "up" => 0x1000, "right" => 0x2000, "down" => 0x4000, "left" => 0x8000, "cancel" => 0x40, "jump" => 0x80, "none" => 0, _ => throw new ArgumentException("pad action " + a) };
        return pad;
    }
}
