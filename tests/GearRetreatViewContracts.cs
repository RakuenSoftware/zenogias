// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;
using System.Linq;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>Normal-pad Gear retreat from an earned wounded card. Isolated battle entry, not campaign progression.</summary>
public partial class GearRetreatViewContracts : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1; string? held = null; double oldShare = RouteBattlePlayer.EscapeShare;
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            string card = args.First(a => a.StartsWith("--world-card="))[13..];
            string id = args.First(a => a.StartsWith("--battle="))[9..];
            bool blocked = args.Contains("--blocked");
            byte[] before = File.ReadAllBytes(card);
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            loop.Campaign = TitleLoop.ReadCard(before, DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            if (!loop.Campaign.Roster.Active.Any(c => c.Mounted && c.Gear.Hp < c.Gear.MaxHp))
                throw new Exception("Provide an earned wounded Gear party; the fixture does not alter its HP.");
            RouteBattlePlayer.EscapeShare = 1.0; // Exercise the configured threshold without changing resources.
            loop.StartDiscBattle(new BattleHandoff(int.Parse(id.Split('.')[0]), int.Parse(id.Split('.')[1]), false, null, BattleEntryMode.Scripted));
            for (int frame = 0; frame < 1800 && loop.DiscBattle == null && loop.Failure == ""; frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var view = loop.DiscBattle ?? throw new Exception("Battle missing: " + loop.Failure);
            var battle = view.Encounter;
            var player = new RouteBattlePlayer(message => GD.Print("GEAR_RETREAT " + message));
            int seen = 0, wantedSlots = 0;
            for (int slot = 0; slot < 3; slot++) if (battle.State[slot].Filled && battle.State[slot].Mounted) wantedSlots |= 1 << slot;
            if (wantedSlots == 0) throw new Exception("The formation has no mounted player turns to test.");
            for (int tick = 0; tick < 20000; tick++)
            {
                if (loop.Failure != "") throw new Exception(loop.Failure);
                var state = battle.State;
                if (state.Phase == BattlePhase.Escaped)
                {
                    if (blocked || player.Escapes == 0) throw new Exception("Unexpected escape state.");
                    GD.Print($"GEAR_RETREAT_PASS battle={id} native_escape=1 attempts={player.Escapes} tick={tick}"); code = 0; break;
                }
                if (state.Cycle.Stage == TurnStage.Finished) throw new Exception("Battle ended before the retreat check: " + state.Phase);
                int turns = player.Turns;
                string? want = loop.Paused ? null : player.Step(battle);
                if (player.Turns != turns)
                {
                    var actor = state[state.Cycle.Slot];
                    bool disabled = (actor.CommandTable & 0x80) != 0;
                    if (disabled != blocked) throw new Exception($"Original Escape availability differs from fixture expectation: {actor.CommandTable:x}.");
                    seen |= 1 << actor.Slot;
                }
                if (want != held)
                {
                    if (held != null) RouteBattlePlayer.PressInput(held, false);
                    if (want != null) RouteBattlePlayer.PressInput(want, true);
                    held = want;
                }
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (blocked && seen == wantedSlots)
                {
                    if (player.Escapes != 0) throw new Exception("A disabled Gear Escape was selected.");
                    GD.Print($"GEAR_RETREAT_PASS battle={id} native_disabled=1 gear_turns={player.Turns} tick={tick}"); code = 0; break;
                }
            }
            if (code != 0) throw new Exception("Retreat tick limit reached.");
            if (!before.AsSpan().SequenceEqual(File.ReadAllBytes(card))) throw new Exception("The earned card changed.");
        }
        catch (Exception error) { code = 1; GD.PrintErr("GEAR_RETREAT_ERROR " + error); }
        if (held != null) RouteBattlePlayer.PressInput(held, false);
        RouteBattlePlayer.EscapeShare = oldShare;
        GetTree().Quit(code);
    }
}
