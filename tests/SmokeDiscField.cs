// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;

namespace Xeno.Tests;

/// <summary>
/// Diagnostic smoke run (not a validator): a disc field started directly (as <see cref="TraceDiscField"/>), stepped
/// one field frame at a time with circle toggling every P frames, until the frame count runs out, the field fails, a
/// frame throws, or the field leaves (field change, battle, world map, another game mode). One summary line:
/// "SMOKE field=N entry=E result=ok|failure|exception|left frames=K detail=...".
/// Args: --field=N [--entry=E] [--frames=K] [--confirm=P] [--set=VAR:VALUE] (hex, before the startup scripts)
/// [--watch=VAR,...] (hex: those variables before each frame) [--party=OPS] (clear empties, -id leaves, id joins the New Game party).
/// </summary>
public partial class SmokeDiscField : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int field = 0, entry = 0, frames = 600, period = 8;
        var sets = new System.Collections.Generic.List<(int Variable, int Value)>(); int[] watch = Array.Empty<int>();
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
            else if (arg.StartsWith("--entry=", StringComparison.Ordinal)) entry = int.Parse(arg[8..]);
            else if (arg.StartsWith("--frames=", StringComparison.Ordinal)) frames = int.Parse(arg[9..]);
            else if (arg.StartsWith("--confirm=", StringComparison.Ordinal)) period = int.Parse(arg[10..]);
            else if (arg.StartsWith("--watch=", StringComparison.Ordinal)) watch = Array.ConvertAll(arg[8..].Split(','), x => Convert.ToInt32(x, 16));
            else if (arg.StartsWith("--set=", StringComparison.Ordinal)) { var parts = arg[6..].Split(':'); sets.Add((Convert.ToInt32(parts[0], 16), Convert.ToInt32(parts[1], 16))); }
        }
        string result = "ok", detail = ""; int frame = 0;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            bool prepared = false;
            if (sets.Count > 0) DiscFieldView.InterpreterCreated = vm => { if (prepared) return; prepared = true; foreach (var (variable, value) in sets) vm.Set(variable, value); };
            loop.Campaign = null;
            // --party=OPS (as ValidateDiscBattle): -id leaves, id joins, on the New Game campaign (the story's party at the field).
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--party=", StringComparison.Ordinal))
            {
                var campaign = loop.Campaign = XenoNewGame.Create(DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
                foreach (string op in arg[8..].Split('+'))
                {
                    if (op == "clear") { while (campaign.PartyCount > 0 && campaign.LeaveParty(campaign.PartyIdentity(0))) { } GD.Print($"SMOKE_PARTY cleared count={campaign.PartyCount}"); continue; }
                    if (op.StartsWith('-')) { campaign.LeaveParty(int.Parse(op[1..])); continue; }
                    int id = int.Parse(op); campaign.JoinParty(id); campaign.Roster.Get(id).Available = true;
                }
            }
            loop.ChangeField(field, entry);
            for (int wait = 0; wait < 2000 && !IsInstanceValid(loop.DiscField) && loop.Failure == ""; wait++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            if (!IsInstanceValid(loop.DiscField)) { result = "failure"; detail = "start: " + loop.Failure; }
            else
            {
                loop.Paused = true;
                var view = loop.DiscField!;
                for (frame = 1; frame <= frames; frame++)
                {
                    int pad = period > 0 && (frame / period) % 2 == 0 ? 0x20 : 0;
                    if (watch.Length > 0) GD.Print($"WATCH f{frame} " + string.Join(' ', Array.ConvertAll(watch, v => $"{v:x}={view.Interpreter.Get(v):x}")));
                    try { view.Tick(pad); }
                    catch (Exception error) { result = "exception"; detail = error.ToString(); break; }
                    if (loop.Failure != "") { result = "failure"; detail = loop.Failure; break; }
                    if (loop.DiscMenuOpen) { result = "left"; detail = $"menu {view.State.Menus.Request:x2}"; break; }
                    var transition = view.State.Transition;
                    if (loop.DiscBattleRequest is { } battle) { result = "left"; detail = $"battle {battle.Field}.{battle.Formation}"; break; }
                    if (loop.FieldChange != null || transition.Phase == FieldTransitionPhase.Ready) { result = "left"; detail = $"field {transition.Destination.Field & 0x3fff}:{transition.Destination.Entry}"; break; }
                    if (loop.DiscField != view) { result = "left"; detail = $"mode field={loop.FieldId}"; break; }
                    if (frame % 60 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                if (frame > frames) frame = frames;
            }
        }
        catch (Exception error) { result = "exception"; detail = error.ToString(); }
        GD.Print($"SMOKE field={field} entry={entry} result={result} frames={frame} detail={detail.Replace('\n', '|')}");
        GetTree().Quit(0);
    }
}
