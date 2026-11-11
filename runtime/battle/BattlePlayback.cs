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
    /// <summary>Prints the travelling sprite's motion each frame (diagnostics).</summary>
    public static bool Trace = Environment.GetEnvironmentVariable("BATTLEFX_TRACE") == "1";
    /// <summary>Interface actions (attack name shown/hidden, queued camera) for the presentation; null when headless.</summary>
    public Action<BattleAction>? Interface;
    /// <summary>The presentation (renderer) the drawings report to; null when headless.</summary>
    public Action<BattleEffectTask>? Presentation;

    /// <summary>The mounted combatants' Gear controllers, run by the Gear action interpreter; null when no one is mounted.</summary>
    public BattleGears? Gears { get; }

    public BattlePlayback(BattleEncounter encounter, XenoDisc disc, int enemySet, byte[] arenaConfiguration, Func<int> random)
    {
        _encounter = encounter; _random = random;
        Vm = new BattleEffectVm(this) { Arctangent = Xeno.Battling.BattlingArctangent.FromExecutable(disc.Executable()), Terrain = new BattleTerrain(arenaConfiguration), CommonBank = BattleEffectBanks.Common(disc) };
        var state = encounter.State;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
            if (state[slot].Filled && state[slot].Mounted) { Gears = new BattleGears(encounter, disc, enemySet, Vm.Terrain!, Vm.Arctangent!, random); break; }
        EnemySpriteRoster? roster = null;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            var participant = state[slot]; if (!participant.Filled || participant.Mounted) continue;
            SpriteBank primary, alternate;
            if (slot < 3) { primary = BattleSprites.Party(disc, participant.Character.Id); alternate = BattleEffectBanks.PartyAttacks(disc, participant.Character.Id); }
            else { roster ??= EnemySpriteRoster.Load(disc, enemySet); primary = alternate = roster.Drawing(participant.EnemyType).Bank; }
            var task = new BattleEffectTask { Name = $"slot {slot}", Primary = primary, Alternate = alternate }; task.Slot = slot;
            // 800245d8: animation n from the primary set (+48), ~n from the alternate set (+4c).
            task.Animations = animation => animation >= 0 ? (primary.Data, primary.AnimationHeader(animation)) : (alternate.Data, alternate.AnimationHeader(~animation));
            task.AliasTable = primary.AnimationTable + (primary.AnimationCount + 1) * 2;
            task.Set32(0x3c, 1);                    // a sprite drawing (+3c mode 1)
            task.SpeedWord = 0x100u << 7;            // time factor 1
            task.Set16(0x82, 0x1000);                // speed scale 1
            // +b0: the stance the sprite returns to (800b9c00 starts it on arrival): the party's animation 0, an enemy's
            // roster default.
            task.Set8(0xb0, slot < 3 ? 0 : roster!.Entries[participant.EnemyType].DefaultAnimation);
            // Position in retail units (16.16): the combatant's home.
            task.Set32(0, (int)Math.Round(participant.Position.X * 64) << 16); task.Set32(4, (int)Math.Round(-participant.Position.Y * 64) << 16); task.Set32(8, (int)Math.Round(participant.Position.Z * 64) << 16);
            task.Set32(0x78, -1);
            if (slot < 3) task.SoundSet = alternate;  // the attack bundle carries the member's seds/wds
            Sprites[slot] = task; Vm.Tasks.Add(task);
        }
    }

    public int Random() => _random();
    public int Character(int slot) => _encounter.State[slot].Filled ? _encounter.State[slot].Character.Id : 0xff;
    /// <summary>800c4928 is set only by the Combo handler 8008c4a8 (8008c570) and cleared at the end of the command phase
    /// (80080ac0); the encounter does not model the Combo command phase yet.</summary>
    public bool ComboActive => throw new BattleEffectException("Battle effect f8 kind 8 reads the Combo flag 800c4928, which the encounter does not model yet.");
    public int ActionResult(BattleEffectTask task)
    {
        // A battle event's sprite drawing (801e9430 sets 800c360c = 1): the result bytes of record 0, 800c3eb0 + 150h +
        // target = 800c4000 + target, which OP45 writes (EventResults).
        if (_eventDrawings.Contains(task) || task.Parent is { } parent && _eventDrawings.Contains(Root(parent)))
        {
            var aimed = task.Target ?? throw new BattleEffectException($"Battle effect f8 on {task.Name} has no target task (+74).");
            return EventResults[aimed.Slot];
        }
        var playback = _encounter.State.Queue.Playback;
        if (!playback.AwaitingPlayback) throw new BattleEffectException($"Battle effect f8 on {task.Name} reads the action result outside an action.");
        ref readonly var action = ref playback.Current;
        var target = task.Target ?? throw new BattleEffectException($"Battle effect f8 on {task.Name} has no target task (+74).");
        return action.Impact[target.Slot].Type;
    }
    public void Drew(BattleEffectTask task) => Presentation?.Invoke(task);
    /// <summary>8b: the current action's results show (BattleDamageDisplays.Dispatch is 800bd2e4's order and type-7 rule).</summary>
    public void HitCue(BattleEffectTask task)
    {
        var state = _encounter.State; var playback = state.Queue.Playback;
        if (_eventDrawings.Contains(Root(task)))
        {
            // A battle event's drawing (800c360c = 1): 800bd2e4 reads record 0, which OP45's 80085388 left with amount 0 and
            // type ff in every slot but the target's (EventResults); 800bd1fc shows each slot whose type is not ff.
            var packets = new DamagePacket[BattleState.SlotCount];
            for (int slot = 0; slot < packets.Length; slot++) packets[slot] = new DamagePacket { Type = EventResults[slot] == 0xff ? -1 : EventResults[slot], Amount = 0 };
            state.Displays.Dispatch(state, Root(task).Slot, packets); Hits++;
            return;
        }
        if (!playback.AwaitingPlayback) throw new BattleEffectException($"Battle effect 8b on {task.Name} shows results outside an action.");
        var actor = state.Queue.Actor ?? throw new BattleEffectException("A hit cue has no acting combatant.");
        state.Displays.Dispatch(state, actor.Slot, playback.Current.Impact); Hits++;
    }
    public int Hits { get; private set; }
    /// <summary>Screen fader and camera tremor requests for the presentation.</summary>
    public Action<int, int, int, int, int>? Fader;
    public Action<int, int, int, int>? Tremor;
    public void Fade(int mode, int red, int green, int blue, int duration) => Fader?.Invoke(mode, red, green, blue, duration);
    public void Shake(int x, int y, int z, int duration) => Tremor?.Invoke(x, y, z, duration);
    /// <summary>Sounds the drawings asked for (set, number), for the presentation's sound player.</summary>
    public Action<BattleEffectTask, object, int, uint>? Sounds;
    /// <summary>800b9a38 -> 800bf354: a party attack drawing starts and registers its member's attack bundle set (once until
    /// released); 800b8d04 -> 800bf3a4: the action retires and unregisters it (here: when no drawing awaits playback).</summary>
    public Action<int>? AttackBundleRegister;
    public Action? AttackBundleRelease;
    private bool _bundle;
    public void Sound(BattleEffectTask task, object soundSet, int sound, uint routine) => Sounds?.Invoke(task, soundSet, sound, routine);
    public void Spawned(BattleEffectTask child) => Presentation?.Invoke(child);
    public void Released(BattleEffectTask task) => Presentation?.Invoke(task);

    // ---- battle event sprite drawings (the event interpreter's 801e9430 / 801e950c / 801e9550 / 801e9894) ----------

    /// <summary>800c4000 + slot: the result byte of action record 0 a battle event's scripted attack reads (OP45 stores the
    /// damage type there every execution, after 80085388 cleared the pending records).</summary>
    public readonly int[] EventResults = [0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff];
    private readonly HashSet<BattleEffectTask> _eventDrawings = new();
    private static BattleEffectTask Root(BattleEffectTask task) { while (task.Parent is { } up) task = up; return task; }
    private BattleEffectTask EventSprite(int slot, string routine) =>
        (uint)slot < (uint)Sprites.Length && Sprites[slot] is { } task ? task : throw new BattleEffectException($"Battle event {routine}: slot {slot} has no battle sprite task (a mounted body runs the Gear program interpreter).");

    /// <summary>801e9430(slot, animation): 800c360c = 1, the sprite plays <paramref name="animation"/> (800245d8; negative =
    /// ~n from the alternate set) with <paramref name="ended"/> as its cycle callback (80021bf8 -> 801e93e8); +b0 is the
    /// animation when it is 1, else ff. <paramref name="target"/> is the slot the drawing acts on (801e9894's target), or -1.</summary>
    public void StartEventAnimation(int slot, int animation, int target, Action ended)
    {
        var task = EventSprite(slot, "801e9430");
        task.Target = target >= 0 ? EventSprite(target, "801e9894") : task.Target;
        task.Cycle = finished => { if (ReferenceEquals(finished, task)) { task.Cycle = null; ended(); } };   // 801e93e8 ends with 80021bf8(task, 0)
        Vm.StartAnimation(task, animation);
        task.Set8(0xb0, animation == 1 ? 1 : 0xff);
        _eventDrawings.Add(task);
    }
    /// <summary>
    /// 801e95e4 (walk) / 801e9694 (jump)(slot, x, y, z): the destination +a0/+a2/+a4 = (x, y, z). A walk faces it (800bef8c ->
    /// 80021fe0 heading, 800bef8c -> 800223b0 view), plays animation 2 and starts the distance task 800bf7c8(task, 8, 801e95b0),
    /// whose arrival plays the stance +b0 (1 when negative); a jump plays animation 3, whose program moves it. Both set the
    /// cycle callback 801e93e8 (<paramref name="ended"/>: the participant's busy byte clears at the first cycle's end).
    /// </summary>
    public void StartEventTravel(int slot, int x, int y, int z, bool walk, Action ended)
    {
        var task = EventSprite(slot, walk ? "801e95e4" : "801e9694");
        BattleEffectVm.SetDestination(task, x, y, z);
        if (walk)
        {
            Vm.SetHeading(task, Vm.Angle(task.S16(2), task.S16(0xa), task.S16(0xa0), task.S16(0xa4)));
            Vm.Direction(task, Vm.Angle(task.S16(2), task.S16(0xa), task.S16(0xa0), task.S16(0xa4)));
            Vm.StartAnimation(task, 2);
            Vm.WatchDistance(task, 8, arrived => { int stance = arrived.S8(0xb0); Vm.StartAnimation(arrived, stance < 0 ? 1 : stance); });
        }
        else Vm.StartAnimation(task, 3);
        task.Cycle = finished => { if (ReferenceEquals(finished, task)) { task.Cycle = null; ended(); } };   // 801e93e8 ends with 80021bf8(task, 0)
        _eventDrawings.Add(task);
    }

    /// <summary>801e950c: 800245d8 with the sprite's current animation (+af) again.</summary>
    public void RestartEventAnimation(int slot) { var task = EventSprite(slot, "801e950c"); Vm.StartAnimation(task, task.Animation); }
    /// <summary>801e9550: +9e (wait) and +34 (frame base) = 0, +40 &amp;= ~fc.</summary>
    public void ResetEventPlayback(int slot)
    {
        var task = EventSprite(slot, "801e9550");
        task.Wait = 0; task.Frame = 0; task.Set32(0x40, task.S32(0x40) & ~0xfc);
    }
    /// <summary>OP45 every execution: 80085388 clears the pending damage records ([800c3eac]+2da = 0, no action may be
    /// queued while the event has the frame) and 800c4000[target] = the damage type.</summary>
    public void PrepareEventDamage(int target, int damageType)
    {
        if (_encounter.State.Queue.Playback.AwaitingPlayback) throw new BattleEffectException("Battle event OP45 clears the pending damage records (80085388) while an action still awaits its drawing.");
        if ((uint)target >= (uint)EventResults.Length) throw new BattleEffectException($"Battle event OP45 names target {target}, outside the eleven result bytes 800c4000.");
        // 80085388 clears record [800c3eac]+2da (0 here): amounts 0, types ff in every slot; then the target's type.
        Array.Fill(EventResults, 0xff);
        EventResults[target] = damageType & 0xff;
    }

    /// <summary>One battle frame of the playback: start the current action's drawing, run the effect tasks, and
    /// acknowledge the receipt when the drawing has ended.</summary>
    public void Frame()
    {
        var state = _encounter.State; var playback = state.Queue.Playback;
        Frames++;
        if (playback.AwaitingPlayback && playback.Requested != _receipt)
        {
            _receipt = playback.Requested; _drawing = null; _cycled = false; _delay = 0; _travel = null; _gearAction = false;
            Begin(state, playback.Current);
        }
        Vm.Frame();
        Gears?.Frame();
        AdvanceTravel();
        if (Trace && _travel is { } traced && !traced.Arrived) Console.WriteLine($"TRACE frame {Frames} pos ({traced.Task.S32(0) >> 16},{traced.Task.S32(4) >> 16},{traced.Task.S32(8) >> 16}) v ({traced.Task.S32(0xc)},{traced.Task.S32(0x10)},{traced.Task.S32(0x14)}) g {traced.Task.S32(0x1c)} speed {traced.Task.S32(0x18)} anim {traced.Task.Animation} cursor 0x{traced.Task.Cursor:x} wait {traced.Task.Wait} ground {traced.Task.S16(0x84)}");
        Publish();
        _eventDrawings.RemoveWhere(task => task.Released || task.Cursor < 0);
        if (!playback.AwaitingPlayback && _bundle) { AttackBundleRelease?.Invoke(); _bundle = false; }
        if (!playback.AwaitingPlayback || _receipt != playback.Requested) return;
        bool finished = _gearAction ? Gears!.ActionEnded : _travel != null ? _travel.Arrived : _drawing == null ? _delay <= 0 : _cycled || _drawing.Cursor < 0;
        if (_drawing == null && _delay > 0) _delay--;
        if (!finished) return;
        if (_drawing != null) _drawing.Cycle = null;
        if (!_encounter.CompletePlayback(_receipt)) throw new InvalidOperationException("The drawing no longer owns this playback receipt.");
    }

    /// <summary>The playback's state for a report: the drawing task (animation, cursor, wait) or the travel leg.</summary>
    public string Describe()
    {
        if (_travel != null) return $"travel leg {_travel.Index}/{_travel.Route.Length} final={_travel.Final} at ({_travel.Task.S16(2)},{_travel.Task.S16(0xa)}) to ({_travel.Task.S16(0xa0)},{_travel.Task.S16(0xa4)}) distance {_travel.Distance} animation {_travel.Task.Animation} cursor 0x{_travel.Task.Cursor:x}";
        if (_drawing != null) return $"drawing {_drawing.Name} animation {_drawing.Animation} cursor 0x{_drawing.Cursor:x} wait {_drawing.Wait} cycled {_cycled}";
        return $"delay {_delay}";
    }

    private static int Retail(float engine) => (int)Math.Round(engine * 64);

    /// <summary>The approach in progress (the battle's action driver 800c3610: route index +2c, state +1c, distance +44).</summary>
    private sealed class TravelState(BattleEffectTask task, BattleEffectTask target, BattleWaypoint[] route)
    {
        public readonly BattleEffectTask Task = task, Target = target;
        public readonly BattleWaypoint[] Route = route;
        public int Index, Distance;
        /// <summary>False: walking to a route waypoint (state 6, then the next leg 800bf4f0); true: the final jump beside
        /// the target (state 2, then arrival 800b9c00).</summary>
        public bool Final, Arrived;
        /// <summary>800b9b30, the movement animation's cycle callback (+68): the state it ended in (+49), handled first
        /// in the next frame (800ba090: 2 arrival, 6 the next leg).</summary>
        public bool Cycled;
    }
    private TravelState? _travel;

    /// <summary>800bf0c4: the next route waypoint (x, z; jump flag -> animation 3, else walk 2) through 800bf1ec, or past the
    /// route's end the destination becomes the sprite's own place and the final leg begins (800bf4f0).</summary>
    private void RouteStep(TravelState travel)
    {
        var task = travel.Task;
        if (travel.Index >= travel.Route.Length) { BattleEffectVm.SetDestination(task, task.S16(2), 0, task.S16(0xa)); FinalLeg(travel); return; }
        var waypoint = travel.Route[travel.Index++];
        BattleEffectVm.SetDestination(task, Retail(waypoint.Position.X), 0, Retail(waypoint.Position.Z));
        Move(travel, waypoint.Animation);
    }

    /// <summary>800bf1ec: the planar distance to the destination (800c07cc) is kept, the sprite faces it (800bef8c ->
    /// 80021fe0, 800223b0) and plays the movement animation.</summary>
    private void Move(TravelState travel, int animation)
    {
        var task = travel.Task;
        travel.Distance = PlanarDistance(task);
        int heading = Vm.Angle(task.S16(2), task.S16(0xa), task.S16(0xa0), task.S16(0xa4));
        Vm.SetHeading(task, heading); Vm.Direction(task, heading);
        // 800b97a8 / 800b8c98: the approach's cycle callback (+68) is 800b9b30.
        task.Cycle = cycled => { if (ReferenceEquals(cycled, travel.Task)) travel.Cycled = true; };
        Vm.StartAnimation(task, animation); Drawings++;
    }

    /// <summary>800bf4f0: at the route's end the sprite is placed on its destination and jumps (animation 3) to the
    /// target's side, 50h short of it along x, at its z (arriving at once when already there); otherwise the next waypoint.</summary>
    private void FinalLeg(TravelState travel)
    {
        var task = travel.Task; var target = travel.Target;
        if (travel.Index < travel.Route.Length) { RouteStep(travel); return; }
        task.Set32(0, task.S16(0xa0) << 16); task.Set32(8, task.S16(0xa4) << 16);
        int tx = target.S16(2);
        BattleEffectVm.SetDestination(task, task.S16(2) < tx ? tx - 0x50 : tx + 0x50, 0, target.S16(0xa));
        if (task.S16(0xa0) == task.S16(2) && task.S16(0xa4) == task.S16(0xa)) { Arrive(travel); return; }
        travel.Final = true; Move(travel, 3);
    }

    /// <summary>800b9c00: placed on the destination, the stance (+b0) plays and the pair face each other (800b9b54).</summary>
    private void Arrive(TravelState travel)
    {
        var task = travel.Task;
        task.Set32(0, task.S16(0xa0) << 16); task.Set32(8, task.S16(0xa4) << 16);
        task.Cycle = null;
        Vm.StartAnimation(task, task.S8(0xb0));
        Face(task, travel.Target);
        travel.Arrived = true;
    }

    /// <summary>800b9b54: a faces b (800bef24 -> 800223b0, 80021fe0); b faces a unless it lies dead (animation 15h).</summary>
    public void Face(BattleEffectTask a, BattleEffectTask b)
    {
        if (ReferenceEquals(a, b)) return;
        int heading = Vm.Angle(a.S16(2), a.S16(0xa), b.S16(2), b.S16(0xa)); Vm.Direction(a, heading); Vm.SetHeading(a, heading);
        if (b.Animation == 0x15) return;
        heading = Vm.Angle(b.S16(2), b.S16(0xa), a.S16(2), a.S16(0xa)); Vm.Direction(b, heading); Vm.SetHeading(b, heading);
    }

    /// <summary>800c07cc: SquareRoot0 of the squared (s16) x and z differences to the destination.</summary>
    private static int PlanarDistance(BattleEffectTask task)
    {
        int dx = (short)(task.S16(2) - task.S16(0xa0)), dz = (short)(task.S16(0xa) - task.S16(0xa4));
        return Xeno.Battling.BattlingMath.SquareRoot0(unchecked(dx * dx + dz * dz));
    }

    /// <summary>States 6 and 2 of the action driver (800ba40c, 800ba38c): when the planar distance has grown the leg is
    /// over (the next leg 800bf4f0, or arrival 800b9c00); otherwise it is kept.</summary>
    private void AdvanceTravel()
    {
        var travel = _travel; if (travel == null || travel.Arrived) return;
        if (travel.Cycled)
        {
            travel.Cycled = false;
            if (travel.Final) Arrive(travel); else FinalLeg(travel);
            return;
        }
        int distance = PlanarDistance(travel.Task);
        if (travel.Distance < distance) { if (travel.Final) Arrive(travel); else FinalLeg(travel); }
        else travel.Distance = distance;
    }

    /// <summary>The sprites' places are the combatants' positions (engine units).</summary>
    private void Publish()
    {
        var state = _encounter.State;
        for (int slot = 0; slot < Sprites.Length; slot++)
        {
            var task = Sprites[slot]; if (task == null) continue;
            state[slot].Position = new System.Numerics.Vector3(task.S32(0) / 65536f / 64f, -task.S32(4) / 65536f / 64f, task.S32(8) / 65536f / 64f);
        }
    }

    /// <summary>The current action is a Gear program (it ends when the program's 02/03 end the action, 800b9258).</summary>
    private bool _gearAction;

    private void Begin(BattleState state, in BattleAction action)
    {
        var actor = state.Queue.Actor ?? throw new InvalidOperationException("A playback action has no acting combatant.");
        if (actor.Mounted && Gears != null && action.Kind is BattleActionKind.Attack or BattleActionKind.Animation or BattleActionKind.Approach or BattleActionKind.Return)
        {
            // The Gear action player 800b9c84: an action record's kind byte below f3h is the Gear animation it plays
            // (800b9f04: 800bee2c(slot, target +14e, kind)); fe returns (800b9d8c: 800bee2c(slot, target, 4)).
            int animation = action.Kind switch
            {
                BattleActionKind.Attack or BattleActionKind.Animation => action.Animation,
                BattleActionKind.Return => 4,
                _ => throw new BattleEffectException($"Battle playback {action.Kind} of mounted slot {actor.Slot}: the Gear action player's record kind for it is not traced."),
            };
            Gears.StartAction(actor.Slot, animation, action.Target);
            _gearAction = true; Drawings++;
            return;
        }
        switch (action.Kind)
        {
            case BattleActionKind.Attack:
            {
                var task = Sprites[actor.Slot] ?? throw new BattleEffectException($"Slot {actor.Slot} has no battle sprite task (a mounted body runs the Gear program interpreter).");
                // 800b9a7c: a party attack below 16 starts negated, drawn from the attack bundle (+4c); an enemy attack is
                // its bank's animation (80078998 -> 800aa7dc).
                int animation = actor.Slot < 3 ? ~action.Animation : action.Animation;
                if (actor.Slot < 3) { AttackBundleRegister?.Invoke(actor.Slot); _bundle = true; }
                Vm.VoicedMask = 0;   // 800b9904
                _eventDrawings.Remove(task); // the action's record (800c360c) is read from here on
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
            case BattleActionKind.Approach:
            {
                var task = Sprites[actor.Slot] ?? throw new BattleEffectException($"Slot {actor.Slot} has no battle sprite task (a mounted body runs the Gear program interpreter).");
                var target = Sprites[action.Target] ?? throw new BattleEffectException($"The approach target slot {action.Target} has no battle sprite task.");
                _travel = new TravelState(task, target, action.Route ?? []); RouteStep(_travel);
                break;
            }
            case BattleActionKind.Return:
            {
                // 800b96c0: at home the return is over (800b9b30); else the destination is home and animation 4 plays.
                var task = Sprites[actor.Slot] ?? throw new BattleEffectException($"Slot {actor.Slot} has no battle sprite task.");
                int x = Retail(action.Home.X), z = Retail(action.Home.Z);
                if (task.S16(2) == x && task.S16(0xa) == z) break;
                BattleEffectVm.SetDestination(task, x, 0, z);
                task.Cycle = ended => { if (ReferenceEquals(ended, _drawing)) _cycled = true; };
                Vm.StartAnimation(task, 4); _drawing = task; Drawings++;
                break;
            }
            default:
                throw new BattleEffectException($"Battle playback action {action.Kind} (animation {action.Animation}) of slot {actor.Slot} has no drawing yet.");
        }
    }
}
