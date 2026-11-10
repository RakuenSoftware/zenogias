using System;
using Godot;

namespace Xeno.Tests;

/// <summary>
/// How a route walker answers a random battle that starts on its way: through the battle's own command ring, like a
/// player holding a pad. It attacks with the combo the remaining AP affords, and when the acting member is down to a
/// third of its HP (and on foot) it picks the original Escape command instead. Nothing is written into the battle:
/// the outcome, rewards and any defeat are the battle's own. One instance follows one walk and counts what it met.
/// </summary>
internal sealed class MapBattlePlayer
{
    public int Battles { get; private set; }
    public int Inputs { get; private set; }
    public int Escapes { get; private set; }
    public int Victories { get; private set; }
    private bool _inBattle, _escaping, _won;

    /// <summary>Call on every walker tick. Returns true while a battle owns the frame (the walker must not move).</summary>
    public bool Drive(TitleLoop loop, int tick, string label)
    {
        if (loop.NativeBattle is not { } request)
        {
            if (_inBattle)
            {
                _inBattle = false; if (_won) Victories++;
                GD.Print($"XENO_MAP_BATTLE_END label={label} formation_source={_source} won={(_won ? 1 : 0)} escaped={(_escaping && !_won ? 1 : 0)} hp={loop.Campaign?.Roster.Get(0).Hp}");
            }
            return false;
        }
        if (!_inBattle)
        {
            _inBattle = true; _escaping = false; _won = false; Battles++; _source = request.Field;
            GD.Print($"XENO_MAP_BATTLE_START label={label} source={request.Field} formation={request.Formation} hp={loop.Campaign?.Roster.Get(0).Hp}");
        }
        if (!GodotObject.IsInstanceValid(loop.FieldView)) return true;
        var view = loop.FieldView!; view.Field.SetPhysicsProcess(false);
        if (loop.Paused || view.Encounter is not { } encounter) return true;
        var state = encounter.State; _won |= state.Phase == Combat.BattlePhase.Victory;
        int buttons = 0;
        if ((tick & 1) == 0 && encounter.PlayerCanAct)
        {
            var controls = state.Controls; var actor = loop.Campaign!.Roster.Active[state.Cycle.Slot];
            bool weak = !actor.Mounted && actor.Hp * 3 <= actor.MaxHp;
            if (state.Selection.Stage is Combat.BattleSelectionStage.List or Combat.BattleSelectionStage.Targeting) buttons = 0x20;
            else if (weak && !controls.AttackPage) { _escaping = true; buttons = controls.EscapeCommand ? 0x20 : 0x8000; if (controls.EscapeCommand) Escapes++; }
            else if (controls.AttackPage) buttons = actor.Mounted ? 0x20 : state.RemainingAp >= 3 ? 0x20 : state.RemainingAp >= 2 ? 0x10 : 0x80;
            else buttons = 0x20; // each turn opens the ring on Attack (80080508), so circle approaches
            Inputs++;
        }
        else if (tick % 10 == 0 && state.Phase == Combat.BattlePhase.Victory) buttons = 0x20;
        view.SetSourceInput(buttons);
        return true;
    }
    private int _source;
}
