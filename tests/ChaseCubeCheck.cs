// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// Field 510's catch battle (formation 15: two Security Cubes, enemy set 33 type 2) played by the route battle player
/// with Fei and Elly on the New Game campaign. Reports each cube's HP, defence (+59h) and ether defence (+5ch) whenever
/// they change: the cube's AI writes them (command 28h, 8007b3b0 -> 80079ed8): its turn program sets 255 / 0 once, its
/// end-of-turn program sets 0 / 255 after an ether hit (byte 9 = descriptor byte 20h = 10h). Ends at victory or defeat.
/// usage: --party=1 (fe 18 joins; -id leaves) --card=FILE (a native memory card block instead of New Game) --ticks=N
/// </summary>
public partial class ChaseCubeCheck : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1; string? held = null;
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            string party = args.FirstOrDefault(a => a.StartsWith("--party="))?[8..] ?? "1";
            int ticks = int.Parse(args.FirstOrDefault(a => a.StartsWith("--ticks="))?[8..] ?? "30000");
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            string card = args.FirstOrDefault(a => a.StartsWith("--card="))?[7..] ?? "";
            var campaign = loop.Campaign = card != "" ? TitleLoop.ReadCard(System.IO.File.ReadAllBytes(card), disc) : XenoNewGame.Create(disc);
            foreach (string op in party.Split('+', StringSplitOptions.RemoveEmptyEntries))
            {
                if (op.StartsWith('-')) { campaign.LeaveParty(int.Parse(op[1..])); continue; }
                int id = int.Parse(op); campaign.JoinParty(id); campaign.Roster.Get(id).Available = true; campaign.PartyFrameMask |= 1u << id;   // 1d32: present in the frame
            }
            loop.StartDiscBattle(new BattleHandoff(510, 15, false, new FieldDestination(510, 0), BattleEntryMode.Scripted));
            for (int frame = 0; frame < 120 && !IsInstanceValid(loop.DiscBattle) && loop.Failure == ""; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var view = loop.DiscBattle ?? throw new InvalidOperationException("The disc battle did not start: " + loop.Failure);
            var encounter = view.Encounter; var state = encounter.State;
            for (int slot = 0; slot < BattleState.SlotCount; slot++)
            {
                var p = state[slot]; if (!p.Filled) continue; var c = p.Character;
                GD.Print($"CUBE_SLOT slot={slot} {(slot < 3 ? $"character={c.Id} level={c.Level}" : $"enemy_type={p.EnemyType}")} hp={p.Hp}/{p.MaxHp} attack={c.CombatAttack} defence={c.CombatDefence} ether={c.CombatEther} ether_defence={c.CombatEtherDefence} ep={c.Ep}");
            }
            var player = new RouteBattlePlayer(message => GD.Print("CUBE_PLAYER " + message));
            var last = new string[BattleState.SlotCount]; long[] serial = new long[BattleState.SlotCount];
            int tick = 0;
            for (; tick < ticks; tick++)
            {
                if (loop.Failure != "") throw new Exception(loop.Failure);
                if (!IsInstanceValid(view) || loop.DiscBattle == null) { GD.Print($"CUBE_RETURNED tick={tick} field={loop.FieldId} campaign={(loop.Campaign == null ? "ended" : "kept")}"); break; }
                for (int slot = 3; slot < BattleState.SlotCount; slot++)
                {
                    var p = state[slot]; if (!p.Filled) continue; var c = p.Character;
                    var memory = state.Decisions.Enemies[slot - 3];
                    string now = $"hp={p.Hp} defence={c.CombatDefence} ether_defence={c.CombatEtherDefence} b1={memory.Bytes[1]} b2={memory.Bytes[2]} b9={memory.Bytes[9]:x}";
                    if (now != last[slot]) { last[slot] = now; GD.Print($"CUBE_STATE tick={tick} slot={slot} {now}"); }
                }
                for (int target = 0; target < BattleState.SlotCount; target++)
                {
                    ref readonly var popup = ref state.Displays[target];
                    if (popup.Serial <= serial[target]) continue;
                    serial[target] = popup.Serial;
                    var queue = state.Queue;
                    GD.Print($"CUBE_POPUP tick={tick} target={target} kind={popup.Kind} amount={popup.Amount} program={queue.Program} actor={(queue.Actor is { } a ? a.Slot : -1)}");
                }
                if (state.Phase is BattlePhase.Victory or BattlePhase.Defeat && view.ResultStage < 0 && tick % 600 == 0) GD.Print($"CUBE_PHASE tick={tick} phase={state.Phase}");
                string? want;
                if (view.ResultStage >= 0) want = tick % 4 < 2 ? "ui_accept" : null;
                else want = loop.Paused ? null : player.Step(encounter, view.PresentedAction);
                if (want != held) { if (held != null) RouteBattlePlayer.PressInput(held, false); if (want != null) RouteBattlePlayer.PressInput(want, true); held = want; }
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            GD.Print($"CUBE_END tick={tick} phase={state.Phase} turns={player.Turns} attacks={player.Attacks} ethers={player.Ethers} party_hp={string.Join(',', Enumerable.Range(0, 3).Where(s => state[s].Filled).Select(s => state[s].Hp))} enemy_hp={string.Join(',', Enumerable.Range(3, BattleState.SlotCount - 3).Where(s => state[s].Filled).Select(s => state[s].Hp))}");
            code = state.Phase == BattlePhase.Victory ? 0 : 2;
        }
        catch (Exception error) { GD.PrintErr("CUBE_ERROR " + error); }
        if (held != null) RouteBattlePlayer.PressInput(held, false);
        GetTree().Quit(code);
    }
}
