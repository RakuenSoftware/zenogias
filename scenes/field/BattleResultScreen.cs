// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.World;
using Xeno.Combat;

namespace Xeno;

/// <summary>
/// The victory result program (801e252c) over the result <see cref="BattleInterface"/>, shared by every battle scene: the
/// party summary with the EXP counting down (BattleRewards' display; a confirm press settles it), one progression window per
/// member who gained a level, one notice per learned ability, then the rewards window after the results are delivered
/// (<see cref="BattleEncounter.DeliverResults"/>); the next confirm press ends it. Confirm = buttons 0xb0.
/// </summary>
public sealed class BattleResultScreen
{
    private static readonly string[] SummaryKeys = ["battle.result.summary.0", "battle.result.summary.1", "battle.result.summary.2"];
    private readonly FieldScene _field;
    private readonly BattleInterface _face;
    private int _stage, _slot, _notice;

    public BattleResultScreen(FieldScene field, BattleInterface face) { _field = field; _face = face; }
    /// <summary>0 before the summary, 1 summary / progression, 2 notices, 3 rewards.</summary>
    public int Stage => _stage;

    /// <summary>One frame with the buttons <paramref name="pressed"/> this frame; <paramref name="consumed"/>: the press was
    /// taken (the caller clears it). True once the player has closed the rewards window.</summary>
    public bool Advance(BattleEncounter encounter, int pressed, out bool consumed)
    {
        var state = encounter.State; consumed = false;
        if (_stage == 0)
        {
            var prepared = encounter.PrepareResults(); if (!prepared.Succeeded) throw new InvalidOperationException(prepared.Error);
            state.Rewards.BeginExperienceDisplay(state);
            DrawSummaries(state, settled: false);
            _stage = 1; consumed = true; return false;
        }
        if (_stage == 1 && state.Rewards.CountingExperience)
        {
            state.Rewards.AdvanceExperienceDisplay(state, (pressed & 0xb0) != 0); consumed = true;
            DrawSummaries(state, settled: !state.Rewards.CountingExperience);
            return false;
        }
        if ((pressed & 0xb0) == 0) return false;
        consumed = true;
        if (_stage == 1)
        {
            while (_slot < state.Cycle.Party.Length)
            {
                int slot = _slot++; var actor = state[slot].Character; var growth = state.Rewards.Growth[actor.Id];
                if (growth.PhysicalLevels == 0 && growth.EtherLevels == 0) continue;
                if (_face.DrawProgression("battle.result.progression", slot, actor, growth) != Error.Ok) throw new InvalidOperationException("Cannot draw the original result progression.");
                return false;
            }
            _stage = 2; _field.HideScreenQuads("battle.result.progression");
        }
        if (_stage == 2)
        {
            if (_notice < state.Rewards.Notices.Count)
            {
                if (_face.DrawNotice("battle.result.notice", state.Rewards.Notices[_notice++]) != Error.Ok) throw new InvalidOperationException("Cannot draw the original learned-ability notice.");
                return false;
            }
            var delivery = encounter.DeliverResults(); if (!delivery.Succeeded) throw new InvalidOperationException(delivery.Error);
            _field.HideScreenQuads("battle.result.notice");
            if (_face.DrawRewards("battle.result.rewards", state.Rewards.Items, state.Rewards.Gold, encounter.World.Gold) != Error.Ok) throw new InvalidOperationException("Cannot draw the original rewards.");
            _stage = 3; return false;
        }
        return true;
    }

    private void DrawSummaries(BattleState state, bool settled)
    {
        for (int slot = 0; slot < state.Cycle.Party.Length; slot++)
        {
            var actor = state[slot].Character;
            if (_face.DrawSummary(SummaryKeys[slot], slot, actor, unchecked(actor.PhysicalExp - state.Rewards.PhysicalRemaining[slot]), state.Rewards.PhysicalRemaining[slot], state.Rewards.Growth[actor.Id], settled) != Error.Ok) throw new InvalidOperationException("Cannot draw the original result summary.");
        }
    }
}
