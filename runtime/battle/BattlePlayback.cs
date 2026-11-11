using System;
using System.Collections.Generic;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>
/// The action playback the encounter waits on, run by the battle effect interpreter: each combatant's battle sprite is
/// a <see cref="BattleEffectTask"/> with its animation sets (party: battle sprite +48 and the attack bundle +4c, 800b9a48;
/// enemy: its roster bank), and each queued action starts its drawing the way the battle's action reader does
/// (800aa7dc). A drawing's cycle callback (+68, called by 80/81/82/d4) ends it; then the receipt is acknowledged.
/// </summary>
public sealed class BattlePlayback : IBattleEffectHost
{
    private readonly BattleEncounter _encounter;
    private readonly Func<int> _random;
    public BattleEffectVm Vm { get; }
    public readonly BattleEffectTask?[] Sprites = new BattleEffectTask?[BattleState.SlotCount];
    private long _receipt = -1;
    private BattleEffectTask? _drawing;
    private bool _cycled;
    private int _delay;
    /// <summary>Drawings started, frames run and instructions' tasks, for the report.</summary>
    public int Drawings { get; private set; }
    public long Frames { get; private set; }
    /// <summary>Interface actions (attack name shown/hidden, queued camera) for the presentation; null when headless.</summary>
    public Action<BattleAction>? Interface;
    /// <summary>The presentation (renderer) the drawings report to; null when headless.</summary>
    public Action<BattleEffectTask>? Presentation;

    public BattlePlayback(BattleEncounter encounter, XenoDisc disc, int enemySet, Func<int> random)
    {
        _encounter = encounter; _random = random; Vm = new BattleEffectVm(this);
        var state = encounter.State;
        EnemySpriteRoster? roster = null;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            var participant = state[slot]; if (!participant.Filled || participant.Mounted) continue;
            SpriteBank primary, alternate;
            if (slot < 3) { primary = BattleSprites.Party(disc, participant.Character.Id); alternate = BattleEffectBanks.PartyAttacks(disc, participant.Character.Id); }
            else { roster ??= EnemySpriteRoster.Load(disc, enemySet); primary = alternate = roster.Drawing(participant.EnemyType).Bank; }
            var task = new BattleEffectTask { Name = $"slot {slot}" }; task.Slot = slot;
            // 800245d8: animation n from the primary set (+48), ~n from the alternate set (+4c).
            task.Animations = animation => animation >= 0 ? (primary.Data, primary.AnimationHeader(animation)) : (alternate.Data, alternate.AnimationHeader(~animation));
            task.AliasTable = primary.AnimationTable + (primary.AnimationCount + 1) * 2;
            task.Set32(0x3c, 1);                    // a sprite drawing (+3c mode 1)
            task.SpeedWord = 0x100u << 7;            // time factor 1
            task.Set16(0x82, 0x1000);                // speed scale 1
            task.Set8(0xb0, 0xff);                   // no default animation to fall back to
            if (slot < 3) task.SoundSet = alternate;  // the attack bundle carries the member's seds/wds
            Sprites[slot] = task; Vm.Tasks.Add(task);
        }
    }

    public int Random() => _random();
    /// <summary>800c4928 is set only by the Combo handler 8008c4a8 (8008c570) and cleared at the end of the command phase
    /// (80080ac0); the encounter does not model the Combo command phase yet.</summary>
    public bool ComboActive => throw new BattleEffectException("Battle effect f8 kind 8 reads the Combo flag 800c4928, which the encounter does not model yet.");
    public int ActionResult(BattleEffectTask task)
    {
        var playback = _encounter.State.Queue.Playback;
        if (!playback.AwaitingPlayback) throw new BattleEffectException($"Battle effect f8 on {task.Name} reads the action result outside an action.");
        ref readonly var action = ref playback.Current;
        var target = task.Target ?? throw new BattleEffectException($"Battle effect f8 on {task.Name} has no target task (+74).");
        return action.Impact[target.Slot].Type;
    }
    public void Drew(BattleEffectTask task) => Presentation?.Invoke(task);
    /// <summary>Screen fader and camera tremor requests for the presentation.</summary>
    public Action<int, int, int, int, int>? Fader;
    public Action<int, int, int, int>? Tremor;
    public void Fade(int mode, int red, int green, int blue, int duration) => Fader?.Invoke(mode, red, green, blue, duration);
    public void Shake(int x, int y, int z, int duration) => Tremor?.Invoke(x, y, z, duration);
    /// <summary>Sounds the drawings asked for (set, number), for the presentation's sound player.</summary>
    public Action<BattleEffectTask, object, int, uint>? Sounds;
    public void Sound(BattleEffectTask task, object soundSet, int sound, uint routine) => Sounds?.Invoke(task, soundSet, sound, routine);
    public void Spawned(BattleEffectTask child) => Presentation?.Invoke(child);
    public void Released(BattleEffectTask task) => Presentation?.Invoke(task);

    /// <summary>One battle frame of the playback: start the current action's drawing, run the effect tasks, and
    /// acknowledge the receipt when the drawing has ended.</summary>
    public void Frame()
    {
        var state = _encounter.State; var playback = state.Queue.Playback;
        Frames++;
        if (playback.AwaitingPlayback && playback.Requested != _receipt)
        {
            _receipt = playback.Requested; _drawing = null; _cycled = false; _delay = 0;
            Begin(state, playback.Current);
        }
        Vm.Frame();
        if (!playback.AwaitingPlayback || _receipt != playback.Requested) return;
        bool finished = _drawing == null ? _delay <= 0 : _cycled || _drawing.Cursor < 0;
        if (_drawing == null && _delay > 0) _delay--;
        if (!finished) return;
        if (_drawing != null) _drawing.Cycle = null;
        if (!_encounter.CompletePlayback(_receipt)) throw new InvalidOperationException("The drawing no longer owns this playback receipt.");
    }

    private void Begin(BattleState state, in BattleAction action)
    {
        var actor = state.Queue.Actor ?? throw new InvalidOperationException("A playback action has no acting combatant.");
        switch (action.Kind)
        {
            case BattleActionKind.Attack:
            {
                var task = Sprites[actor.Slot] ?? throw new BattleEffectException($"Slot {actor.Slot} has no battle sprite task (a mounted body runs the Gear program interpreter).");
                // 800b9a7c: a party attack below 16 starts negated, drawn from the attack bundle (+4c); an enemy attack is
                // its bank's animation (80078998 -> 800aa7dc).
                int animation = actor.Slot < 3 ? ~action.Animation : action.Animation;
                task.Cycle = ended => { if (ReferenceEquals(ended, _drawing)) _cycled = true; };
                task.Target = Sprites[action.Target];
                Vm.StartAnimation(task, animation); _drawing = task; Drawings++;
                break;
            }
            case BattleActionKind.Delay: _delay = action.Delay; break;
            // The calculation already moved the formation membership; the action draws nothing.
            case BattleActionKind.Relocate: break;
            // The attack name, its removal and the queued camera selection belong to the battle interface and camera,
            // which the presentation draws (Interface); they run no effect program.
            case BattleActionKind.ShowName: case BattleActionKind.HideName: case BattleActionKind.Camera: Interface?.Invoke(action); break;
            case BattleActionKind.DefaultAnimation:
            {
                if ((action.Argument & ~0xff) != 0) throw new BattleEffectException($"Battle playback DefaultAnimation with flags {action.Argument:x} is not modelled.");
                var task = Sprites[actor.Slot] ?? throw new BattleEffectException($"Slot {actor.Slot} has no battle sprite task.");
                task.Set8(0xb0, action.Argument);
                break;
            }
            case BattleActionKind.Approach: case BattleActionKind.Return:
                throw new BattleEffectException($"Battle playback {action.Kind} of slot {actor.Slot}: the sprite travels under its walk/jump program (animations 2/3/4) while the battle's distance task (800bf7c8 / 800bf73c) and the per-frame motion integration move it; neither is ported yet.");
            default:
                throw new BattleEffectException($"Battle playback action {action.Kind} (animation {action.Animation}) of slot {actor.Slot} has no drawing yet.");
        }
    }
}
