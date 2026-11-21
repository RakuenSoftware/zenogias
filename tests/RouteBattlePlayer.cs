using System;
using System.Collections.Generic;
using Xeno.Combat;

namespace Xeno.Tests;

/// <summary>
/// The validator's battle player: it plays a disc battle with the pad only, as a player does, from what the screen shows
/// (the command ring's highlighted command, the HP and EP numbers, the AP gauge, the item and Ether lists, the Deathblow
/// list with its inputs). Nothing is written into the battle: every action is a button press the battle's own input code
/// accepts or refuses.
/// On each turn: a member under 40% HP is healed (an HP item from the Item list, or an Ether that restores HP; with neither,
/// the low member runs: Escape, once under 30%), else the
/// foot actor alternates physical attacks with learned, affordable opponent-only damaging Ether, reserving one healing
/// Ether when available. Two completed casts without positive visible damage retire that ability for this encounter.
/// On physical turns it attacks: the strongest learned Deathblow the turn's AP can input (its listed inputs, then the 3-AP button), else a
/// combo that spends the AP (smaller inputs first, the 3-AP input last, so the turn's combo practises the Deathblow inputs).
/// A Gear's turn is GearPlayer's (one Gear player for every check). The ring is learned by pressing directions and seeing which command
/// lights up. Outside the player's turn (event dialogue, results) confirm is tapped.
/// Buttons (pad word): circle 0x20 ui_accept (3-AP input, confirm), triangle 0x10 battle_medium (2 AP), square 0x80
/// field_jump (1 AP), cross 0x40 ui_cancel (end the combo / cancel), directions ui_*.
/// </summary>
public sealed partial class RouteBattlePlayer
{
    private static readonly string[] Ring = ["ui_right", "ui_down", "ui_left", "ui_up"];
    private readonly Action<string> _log;
    private readonly GearPlayer.Feedback _gearFeedback=new();
    private readonly RouteFootEtherPolicy _footEther = new();
    private readonly RouteFootStatusPolicy _footStatus = new();
    private readonly RouteFootGuardPolicy _footGuard = new();
    private readonly RouteTargetNavigation _targetNavigation=new();
    private BattleEncounter? _guardReceiptEncounter;
    private CharacterState? _guardActor;
    private long _guardTurn;
    private int _guardTarget;
    private long _openingQueue=-1;
    private int _openingTarget;
    private CharacterState? _openingIdentity;
    private readonly Dictionary<(int Menu, int Direction), int> _ring = new();
    private string? _button; private int _hold, _rest, _tapAge;
    // The turn's intent: what the player decided when the turn came.
    private long _turn = -1; private int _turnSlot = -1, _listed;
    private enum Intent { Attack, HealItem, HealEpItem, ReviveItem, HealEther, OffensiveEther, AccuracyEther, Guard, Combo, Escape }
    /// <summary>The HP share under which a member with nothing to heal it runs (--escape-share, default 0.3).</summary>
    public static double EscapeShare = 0.3;
    /// <summary>The HP share under which a member is healed (--heal-share, default 0.4), and an absolute HP under which a
    /// member is healed whatever its share (--heal-below, default 0: a boss whose single hits take more than the share leaves).</summary>
    public static double HealShare = 0.4;
    public static bool NoOffensiveEther;
    public static int HealBelow;
    public static bool EscapeAll;
    /// <summary>How many of the cheapest learned HP cure an actor keeps in EP before casting damaging or accuracy-down
    /// Ether (--ether-reserve-heals, default 1); a party with no EP recovery in reach saves its cures.</summary>
    public static int EtherReserveHeals = 1;
    private Intent _intent; private int _wantIndex = -1, _wantTarget = -1, _listTries, _targetTries, _goalTries, _moves;
    private readonly List<int> _plan = new(); private int _planStep;
    // The last press, to see whether the battle took it.
    private int _pressedMenu = -1, _pressedDirection = -1, _pressedCost; private long _pressedQueue; private int _pressedAp; private int _refusedCosts;
    public int Turns, Attacks, Deathblows, Items, Ethers, Escapes, Ends;

    /// <summary>Ticks a confirm tap is held while the party cannot act (event windows, result screens): at least as long as
    /// the longest drawn battle frame (the title loop reads the buttons once per frame, TitleLoop -> DiscBattleView.Tick per
    /// FrameVblanks; a frame lasts its elapsed blanks + 1, at most 5), so every tap is read whatever the frame cadence. A
    /// 2-tick tap in a 12-tick cycle fell between the reads of 3- and 4-blank frames every time when the cycle's phase met
    /// them so (battle 2.1's first window never closed in one run); a player's press lasts longer.</summary>
    public const int Tap = 6;

    public RouteBattlePlayer(Action<string> log) { _log = log; }

    /// <summary>The button held this frame (null: none).</summary>
    public string? Step(BattleEncounter encounter,BattlePresentedAction presentedAction=default)
    {
        if(!ReferenceEquals(_guardReceiptEncounter,encounter))
        {_guardReceiptEncounter=encounter;_guardActor=null;_openingQueue=-1;_openingIdentity=null;}
        var observed=encounter.State.Queue;
        // Retire the preceding physical commitment before a later enemy recovery can open another window.
        if(_openingQueue>=0 && observed.Completed>=_openingQueue)
        {
            if(_openingIdentity!=null)_footGuard.PhysicalCommitted(_openingTarget,_openingIdentity);
            _openingQueue=-1;_openingIdentity=null;
        }
        _footGuard.Observe(encounter,presentedAction);
        if(_openingQueue<0 && (observed.Program is BattleProgram.PlayerAttack or BattleProgram.PlayerCombo) && observed.Actor is {Slot:>=0 and <3,Mounted:false} &&
           observed.Playback.Phase==Wol.Engine.Combat.SequencePhase.Playing && observed.Playback.Current.Kind==BattleActionKind.Attack && observed.Playback.Current.Owner==0)
        {
            int mask=observed.Playback.Current.TargetMask;
            if(mask!=0 && (mask&(mask-1))==0)
                for(int target=3;target<BattleState.SlotCount;target++)
                    if(mask==(1<<target) && _footGuard.RecoveryOpening(target))
                    {_openingQueue=observed.Running;_openingTarget=target;_openingIdentity=encounter.State[target].Character;break;}
        }
        // The ordinary Defend confirm completed this actual own command phase and set its native guard stance.
        // Navigation, intent and repeated button retries never count as completed Defend commands.
        if(_guardActor!=null && encounter.State.Cycle.Completed>=_guardTurn)
        {
            if((_guardActor.EntityFlags&1)!=0)
            { _log($"guard committed turn={_guardTurn} target={_guardTarget}"); }
            _guardActor=null;
        }
        _footStatus.Observe(encounter,presentedAction);
        _footEther.Observe(encounter);
        int known=_gearFeedback.ZeroTargets;_gearFeedback.Observe(encounter);if(known!=_gearFeedback.ZeroTargets)_log($"Gear basic zero observed targets=0x{_gearFeedback.ZeroTargets:x}");
        // A command's animation can finish between host input samples. Confirm taps while it plays can
        // remain held across that boundary and swallow the next deliberate strong-input edge.
        // Release only the player's transport here; retain the accepted-input receipt and plan progress.
        var cycle = encounter.State.Cycle;
        if (!encounter.PlayerCanAct && encounter.State.Script is not { CombatActive: false } &&
            encounter.State.Phase == BattlePhase.Player && cycle.Stage == TurnStage.Active &&
            cycle.Kind == TurnKind.Command && cycle.Slot is >= 0 and < 3 && cycle.Requested != cycle.Completed)
        {
            _button = null; _hold = _rest = _tapAge = 0;
            return null;
        }
        if (_hold > 0) { _hold--; return _button; }
        if (_rest > 0) { _rest--; return null; }
        if (!encounter.PlayerCanAct) { _tapAge++; return _tapAge % 12 < Tap ? "ui_accept" : null; }
        _tapAge = 0;
        var state = encounter.State; var actor = state[state.Cycle.Slot]; var controls = state.Controls;
        Observe(encounter);
        if (state.Cycle.Requested != _turn || state.Cycle.Slot != _turnSlot) Decide(encounter);
        // A Gear's turn: the Gear page as GearPlayer plays it (attack levels, learned Deathblows, Charge, Booster).
        if (actor.Mounted && _intent != Intent.Escape) { int mask = GearPlayer.Command(encounter, booster: true, feedback: _gearFeedback); return mask == 0 ? null : Press(Action(mask)); }
        var selection = state.Selection;
        if (selection.Stage == BattleSelectionStage.List)
        {
            _targetNavigation.Reset();
            if(selection.Kind==BattleSelectionKind.Combo)return ComboInput(encounter);
            if (_intent is not (Intent.HealItem or Intent.HealEpItem or Intent.ReviveItem or Intent.HealEther or Intent.OffensiveEther or Intent.AccuracyEther) || ++_listTries > 40) { _intent = Intent.Attack; return Press("ui_cancel"); }
            int index = selection.Scroll * 2 + selection.Cursor, delta = _wantIndex - index;
            if (delta == 0) return Press("ui_accept");
            return Press(delta >= 2 ? "ui_down" : delta == 1 ? "ui_right" : delta <= -2 ? "ui_up" : "ui_left");
        }
        if (selection.Stage == BattleSelectionStage.Targeting)
        {
            if(_intent==Intent.Combo)
            {
                int mask=(selection.Descriptor&7)!=0?state.AbilityTargets.Mask:1<<selection.Target;
                if(RouteFootEtherPolicy.ValidTarget(selection.Target,mask) && selection.Target==_wantTarget && mask==(1<<_wantTarget))return Press("ui_accept");
                return TargetInput(selection.Target,_wantTarget,state.AbilityTargets.Mask);
            }
            if (_intent is Intent.OffensiveEther or Intent.AccuracyEther)
            {
                int mask = (selection.Descriptor & 7) != 0 ? state.AbilityTargets.Mask : 1 << selection.Target;
                if (RouteFootEtherPolicy.ValidTarget(selection.Target, mask) && (_intent!=Intent.AccuracyEther || selection.Target==_wantTarget && mask==(1<<_wantTarget))) return Press("ui_accept");
                if (_intent==Intent.OffensiveEther && ++_targetTries > 8) { _intent = Intent.Attack; return Press("ui_cancel"); }
                return _intent==Intent.AccuracyEther?TargetInput(selection.Target,_wantTarget,state.AbilityTargets.Mask):Press("ui_right");
            }
            if(_intent==Intent.ReviveItem)
            {
                int mask=(selection.Descriptor&7)!=0?state.AbilityTargets.Mask:1<<selection.Target;
                if(RouteFootRevivalPolicy.ExactDeadTarget(encounter,_wantTarget,selection.Target,mask))return Press("ui_accept");
                return TargetInput(selection.Target,_wantTarget,state.AbilityTargets.Mask);
            }
            if(_intent==Intent.HealEpItem)
            {
                int mask=(selection.Descriptor&7)!=0?state.AbilityTargets.Mask:1<<selection.Target;
                if(RouteFootHealingPolicy.ExactHealerTarget(_wantTarget,selection.Target,mask))return Press("ui_accept");
                return TargetInput(selection.Target,_wantTarget,state.AbilityTargets.Mask);
            }
            if(selection.Target==_wantTarget || (selection.Descriptor&7)!=0 && (state.AbilityTargets.Mask&~7)==0 && (state.AbilityTargets.Mask&(1<<_wantTarget))!=0)return Press("ui_accept");
            return TargetInput(selection.Target,_wantTarget,state.AbilityTargets.Mask);
        }
        int goal = _intent switch { Intent.HealItem or Intent.HealEpItem or Intent.ReviveItem => 2, Intent.HealEther or Intent.OffensiveEther or Intent.AccuracyEther => 4, Intent.Guard => 3, Intent.Combo => 7, Intent.Escape => actor.Mounted ? 0x17 : 9, _ => 1 };
        if (_intent == Intent.Attack && controls.AttackPage) return AttackInput(encounter);
        if (controls.Menu == goal)
        {
            // A command the battle does not take (a refused escape, an empty list) is given up after a few presses.
            if (++_goalTries > 4) { _log($"command {goal:x} refused: attack"); _intent = Intent.Attack; _goalTries = 0; return null; }
            if(_intent==Intent.Guard && controls.GuardCommand)
            { _guardActor=actor.Character;_guardTurn=state.Cycle.Requested;_guardTarget=_wantTarget; }
            return Press("ui_accept");
        }
        if (++_moves > 24) { _log($"command {goal:x} not found on the ring: attack"); _intent = Intent.Attack; _moves = 0; return null; }
        int direction = Route(controls.Menu, goal);
        if (direction < 0)
        {
            // The command cannot be reached from here (disabled on this ring): attack instead, or confirm what is lit.
            if (_intent != Intent.Attack) { _log($"cannot reach command {goal:x} from {controls.Menu:x}: attack"); _intent = Intent.Attack; return null; }
            return Press("ui_accept");
        }
        _pressedMenu = controls.Menu; _pressedDirection = direction;
        return Press(Ring[direction]);
    }

    /// <summary>The pad bit of a held action (TitleLoop.SourceButtons' layout).</summary>
    public static int Mask(string action) => action switch { "ui_accept" => 0x20, "ui_cancel" => 0x40, "field_jump" => 0x80, "battle_medium" => 0x10, "ui_up" => 0x1000, "ui_right" => 0x2000, "ui_down" => 0x4000, "ui_left" => 0x8000, _ => throw new ArgumentException("No pad bit for " + action) };
    private static string Action(int mask) => mask switch { 0x20 => "ui_accept", 0x40 => "ui_cancel", 0x80 => "field_jump", 0x10 => "battle_medium", 0x1000 => "ui_up", 0x2000 => "ui_right", 0x4000 => "ui_down", 0x8000 => "ui_left", _ => throw new ArgumentException($"No action for pad 0x{mask:x}") };

    private string Press(string button) { _button = button; _hold = Tap - 1; _rest = 3; return button; }

    /// <summary>What the last press did: a ring move (learned), or an attack input the battle took or refused.</summary>
    private void Observe(BattleEncounter encounter)
    {
        var state = encounter.State;
        if (_pressedDirection >= 0) { _ring[(_pressedMenu, _pressedDirection)] = state.Controls.Menu; _pressedDirection = -1; }
        if (_pressedCost != 0)
        {
            if (state.Queue.Requested == _pressedQueue && state.RemainingAp == _pressedAp) _refusedCosts |= 1 << _pressedCost;
            else { _refusedCosts = 0; _planStep++; }
            _pressedCost = 0;
        }
    }

    private void Decide(BattleEncounter encounter)
    {
        var state = encounter.State; var actor = state[state.Cycle.Slot];
        _footEther.Disarm(); _footStatus.Disarm();
        _turn = state.Cycle.Requested; _turnSlot = state.Cycle.Slot; Turns++;
        _targetNavigation.Reset();
        _plan.Clear(); _planStep = 0; _refusedCosts = 0; _wantIndex = _wantTarget = -1; _listTries = _targetTries = _goalTries = _moves = 0; _intent = Intent.Attack;
        if ((_listed & (1 << actor.Slot)) == 0)
        {
            // What the Ether list shows this member (once a battle).
            _listed |= 1 << actor.Slot; var list = encounter.Techniques; var shown = new List<string>();
            for (int ability = 0; ability < list.Length; ability++) if (list[ability] is { } t) shown.Add($"{ability}:cost{t.Cost}/desc{t.Descriptor:x}/{(encounter.TechniqueAvailable(ability) ? "usable" : "not")}");
            _log($"ethers slot={actor.Slot} character={actor.Character.Id} learned=0x{(actor.Mounted ? actor.Character.Abilities3 : actor.Character.Abilities1):x4} deathblows=0x{actor.Character.Abilities0:x4} {string.Join(" ", shown)}");
        }
        string who = $"slot={actor.Slot} hp={actor.Hp}/{actor.MaxHp} ep={actor.Character.Ep}/{actor.Character.CombatMaxEp} ap={state.RemainingAp}{(actor.Mounted ? $" fuel={actor.Character.Gear.Fuel}" : "")}";
        // The opponents' remaining HP, so a lost boss shows how close the party came.
        var foes = new List<string>();
        for (int slot = 3; slot < BattleState.SlotCount; slot++) { var foe = state[slot]; if (foe.Filled && foe.MaxHp > 0) foes.Add($"{slot}:{foe.Hp}/{foe.MaxHp}"); }
        if (foes.Count > 0) who += $" foes=[{string.Join(" ", foes)}]";
        // --escape-all: a player walking back to town runs from every battle whose formation leaves Escape enabled
        // (formation flag 80h sets the command-table bit 80h and greys it out, e.g. bosses).
        // A member under the escape share is cured first: refused escapes give the opponents free rounds, and walking
        // the next legs at a few HP loses the party to the next encounter.
        bool escapeAll = EscapeAll && !actor.Mounted && (actor.Character.CommandsEnabled & 0x80) == 0;
        // The member to heal: the lowest HP share among those under the heal share or under the absolute floor.
        int low = -1; double share = Math.Max(HealShare, EscapeShare), lowest = double.MaxValue;
        for (int slot = 0; slot < 3; slot++)
        {
            var member = state[slot]; if (!member.Filled || member.Hidden || member.Hp <= 0 || member.MaxHp <= 0) continue;
            double s = member.Hp / (double)member.MaxHp;
            if ((s < Math.Max(HealShare, EscapeShare) || member.Hp < HealBelow) && s < lowest) { lowest = s; low = slot; }
        }
        if (low >= 0) share = lowest;
        if (escapeAll && (low < 0 || share >= EscapeShare)) { _intent = Intent.Escape; Escapes++; _log($"turn {who}: escape (escape-all)"); return; }
        if (low >= 0 && !actor.Mounted)
        {
            // An Ether that restores HP (the Ether list: its target is the party and its record heals) ...
            var techniques = encounter.Techniques;
            for (int ability = 0; ability < techniques.Length && _intent == Intent.Attack; ability++)
                if (techniques[ability] is { } technique && encounter.TechniqueAvailable(ability) && HealingEther(technique) && encounter.TechniqueRestoresHp(ability))
                { _intent = Intent.HealEther; _wantIndex = ability; }
            // ... else an HP item from the Item list.
            if (_intent == Intent.Attack && state.Controls.ItemsEnabled && (actor.Character.CommandsEnabled & 0x10) == 0)
            {
                // The list as the Item command shows it: the item bag's stocked consumables in bag order.
                var bag = encounter.World.Inventory.Categories.Length > 0 ? encounter.World.Inventory.Categories[0] : [];
                for (int slot = 0, index = 0; slot < bag.Length && index < 48; slot++)
                {
                    int item = bag[slot].Item; if (item <= 0 || bag[slot].Quantity <= 0 || item > 48) continue;
                    var definition = encounter.ItemDefinition(item);
                    if (definition.Supported && (definition.Flags & 0x8000) != 0) { _intent = Intent.HealItem; _wantIndex = index; break; }
                    index++;
                }
            }
            // With no direct HP recovery available, replenish an actual party healer's otherwise usable learned HP cure.
            // The Item command consumes the real stock and restores EP; the next turn re-evaluates the ordinary cure.
            if(_intent==Intent.Attack && RouteFootHealingPolicy.TrySelect(encounter,low,out int epItem,out int healer))
            {
                _intent=Intent.HealEpItem;_wantIndex=epItem;_wantTarget=healer;Items++;
                _log($"turn {who}: restore EP to healer slot {healer} with item #{epItem} for HP crisis slot {low}");return;
            }
            if (_intent == Intent.Attack)
            {
                var bag = encounter.World.Inventory.Categories.Length > 0 ? encounter.World.Inventory.Categories[0] : [];
                var shown = new List<string>();
                foreach (var stock in bag) if (stock.Item > 0 && stock.Quantity > 0) shown.Add($"{stock.Item}x{stock.Quantity}/flags{encounter.ItemDefinition(stock.Item).Flags:x}");
                for (int ability = 0; ability < techniques.Length; ability++) if (techniques[ability] is { } t) shown.Add($"ether{ability}:cost{t.Cost}/desc{t.Descriptor:x}/{(encounter.TechniqueAvailable(ability) ? "ok" : "no")}");
                _log($"turn {who}: slot {low} low, no heal on the lists (learned ethers 0x{actor.Character.Abilities1:x4}; {string.Join(" ", shown)})");
            }
            // Nothing heals: the actor runs (the ring's Escape), as a player with no recovery does.
            // Above that share it still fights: an escape is a coin flip (XenogearsCombatRules: roll < 50) and each
            // refused one gives the opponents a free round, so a nearly won battle is better finished.
            if (_intent == Intent.Attack && (escapeAll || actor.Slot == low && share < EscapeShare)) { _intent = Intent.Escape; Escapes++; _log($"turn {who}: escape"); return; }
            if (_intent != Intent.Attack) { _wantTarget = low; _log($"turn {who}: heal slot {low} ({state[low].Hp}/{state[low].MaxHp}) with {(_intent == Intent.HealEther ? "ether" : "item")} #{_wantIndex}"); if (_intent == Intent.HealEther) Ethers++; else Items++; return; }
        }
        // The native Gear ring has its own Escape page. Respect the same retreat threshold when it is
        // enabled; a grey command (formation flag 0x80) retains the normal Gear battle policy.
        if (actor.Mounted && actor.Slot == low && share < EscapeShare && (actor.CommandTable & 0x80) == 0)
        {
            _intent = Intent.Escape; Escapes++; _log($"turn {who}: escape"); return;
        }
        if (actor.Mounted) { _log($"turn {who}: gear page abilities={actor.Character.Abilities0:x4}/{actor.Character.Abilities1:x4}/{actor.Character.Abilities2:x4}/{actor.Character.Abilities3:x4} level={actor.AttackLevel}/{actor.MaxAttackLevel} latched={state.GearTurnLevel} step={state.GearStep} tier={state.GearTier}"); return; }
        // Living-party recovery and retreat decisions above take priority; revive only an actual KO party body.
        if(RouteFootRevivalPolicy.TrySelect(encounter,out int revival,out int fallen))
        {
            _intent=Intent.ReviveItem;_wantIndex=revival;_wantTarget=fallen;Items++;
            _log($"turn {who}: revive slot {fallen} with item #{revival}");return;
        }
        // A selected enemy's actually presented, completed named nonattacking pose calls for bounded caution.
        // The native foot Defend command is selected with ordinary ring inputs, before committing any attack.
        if(!state.FormationCommitted && _footGuard.AvoidPhysical(state.SelectedTarget))
        { _intent=Intent.Guard;_wantTarget=state.SelectedTarget;_log($"turn {who}: defend against visible stance target={_wantTarget}");return; }
        bool physicalOpening=_footGuard.RecoveryOpening(state.SelectedTarget);
        // An affordable learned accuracy-down Ether is attempted once per selected enemy, across the party.
        // Only actual completed native casts consume the attempt; no enemy stats or success flags are inspected.
        if (!physicalOpening && (actor.CommandTable & 0x20)==0 && _footStatus.Allowed(state.SelectedTarget))
        {
            int reserve=int.MaxValue,best=-1;var techniques=encounter.Techniques;
            for(int ability=0;ability<techniques.Length;ability++)
                if(techniques[ability] is { } t && encounter.TechniqueAvailable(ability) && HealingEther(t) && encounter.TechniqueRestoresHp(ability))reserve=Math.Min(reserve,t.Cost);
            reserve=reserve==int.MaxValue?0:reserve*EtherReserveHeals;
            for(int ability=0;ability<techniques.Length;ability++)
                if(techniques[ability] is { } t && encounter.TechniqueAvailable(ability) && encounter.TechniqueLowersPhysicalAccuracy(ability) &&
                   (t.Descriptor&7)==0 && RouteFootEtherPolicy.OpponentSelectable(t.Descriptor) && RouteFootEtherPolicy.Affordable(actor.Character.Ep,t.Cost,reserve) &&
                   (best<0 || t.Cost<techniques[best]!.Value.Cost))best=ability;
            if(best>=0)
            {
                _intent=Intent.AccuracyEther;_wantIndex=best;_wantTarget=state.SelectedTarget;Ethers++;
                _footStatus.Arm(actor,techniques[best]!.Value.Record,_wantTarget);
                _log($"turn {who}: accuracy-down ether #{best} target={_wantTarget} reserve={reserve}");return;
            }
        }
        if(TryCombo(encounter,actor))return;
        Span<int> physicalPlan = stackalloc int[7];
        var (bestRow, length) = PlanFootAttack(encounter, actor, state.RemainingAp, physicalPlan);
        _footEther.PreparePhysicalPlan(actor.Slot, actor.Character, actor.Character.Abilities0, state.RemainingAp, physicalPlan[..length]);
        // --no-offensive-ether: every on-foot turn is physical, keeping EP for healing Ethers (a foe that shrugs off Ether).
        if (!NoOffensiveEther && !physicalOpening && _footEther.EtherTurn(actor.Slot) && (actor.CommandTable & 0x20) == 0)
        {
            int reserve = 0, cheapest = int.MaxValue;
            var techniques = encounter.Techniques;
            for (int ability = 0; ability < techniques.Length; ability++)
                if (techniques[ability] is { } healing && encounter.TechniqueAvailable(ability) && HealingEther(healing) && encounter.TechniqueRestoresHp(ability)) cheapest = Math.Min(cheapest, healing.Cost);
            if (cheapest != int.MaxValue) reserve = cheapest * EtherReserveHeals;
            int best = -1;
            for (int ability = 0; ability < techniques.Length; ability++)
                if (techniques[ability] is { } damage && encounter.TechniqueAvailable(ability) &&
                    RouteFootEtherPolicy.OpponentSelectable(damage.Descriptor) && encounter.TechniqueDealsEtherDamage(ability) &&
                    RouteFootEtherPolicy.Affordable(actor.Character.Ep, damage.Cost, reserve) && _footEther.Allowed(actor.Slot, ability) &&
                    (best < 0 || damage.Cost < techniques[best]!.Value.Cost)) best = ability;
            if (best >= 0 && ((techniques[best]!.Value.Descriptor & 7) != 0 || _footEther.TryOffense(actor.Slot, state.SelectedTarget, best)))
            {
                _intent = Intent.OffensiveEther; _wantIndex = best; Ethers++;
                _footEther.Arm(actor.Slot, best, techniques[best]!.Value.Record);
                _log($"turn {who}: offensive ether #{best} reserve={reserve}"); return;
            }
        }
        if(physicalOpening)_log($"turn {who}: physical recovery opening target={state.SelectedTarget}");
        foreach (int cost in physicalPlan[..length]) _plan.Add(cost);
        if (bestRow >= 0) Deathblows++;
        _log($"turn {who}: attack {(bestRow >= 0 ? $"deathblow row {bestRow} " : "")}inputs {string.Join(" ", _plan)}");
    }

    private static (int Row,int Length) PlanFootAttack(BattleEncounter encounter, BattleParticipant actor, int ap, Span<int> plan)
    {
        // The strongest learned Deathblow the AP allows: its inputs, then the 3-AP input with at least 3 AP left.
        int bestCost = -1, bestRow = -1, count = 0; Span<byte> codes = stackalloc byte[FootDeathblowPatterns.Width];
        if (encounter.FootPatterns is { } patterns)
            for (int row = 0; row < 7; row++)
            {
                if ((actor.Character.Abilities0 & (0x8000 >> row)) == 0 || !encounter.FootDeathblowInstalled(actor.Slot, row)) continue;
                int length = patterns.Inputs(row, codes), cost = 0;
                for (int k = 0; k < length; k++) cost += Cost(codes[k]);
                if (length > 0 && cost + 3 <= ap && cost > bestCost) { bestCost = cost; bestRow = row; }
            }
        if (bestRow >= 0)
        {
            int length = encounter.FootPatterns!.Inputs(bestRow, codes);
            for (int k = 0; k < length; k++) plan[count++] = Cost(codes[k]);
            plan[count++] = 3;
        }
        else
        {
            // A combo spending the AP: 1- and 2-AP inputs first, then the 3-AP input when 3 are left.
            int left = ap;
            while (left > 3) { int c = left - 3 >= 2 ? 2 : 1; plan[count++] = c; left -= c; }
            if (left == 3) plan[count++] = 3; else if (left > 0) plan[count++] = left;
        }
        return (bestRow,count);
    }

    private static int Cost(byte code) => code switch { 2 => 1, 3 => 2, _ => 3 };

    /// <summary>An Ether whose target is the party (not the opponents, not revival): the HP-restoring ones the list shows.</summary>
    private static bool HealingEther(BattleTechnique technique) => (technique.Descriptor & 0x9000) == 0;

    private string? AttackInput(BattleEncounter encounter)
    {
        var state = encounter.State; int ap = state.RemainingAp;
        int want = _planStep < _plan.Count ? _plan[_planStep] : 3;
        if (want > ap) want = ap;
        // A refused input: the next smaller one; none left, the combo ends (cross).
        while (want > 0 && (_refusedCosts & (1 << want)) != 0) want--;
        if (want <= 0 || ap <= 0)
        {
            if (ap > 0 && state.RemainingAp != state[state.Cycle.Slot].Character.ApPerTurn) { Ends++; _refusedCosts = 0; return Press("ui_cancel"); }
            _refusedCosts = 0; return null;
        }
        _pressedCost = want; _pressedQueue = state.Queue.Requested; _pressedAp = ap; Attacks++;
        return Press(want == 3 ? "ui_accept" : want == 2 ? "battle_medium" : "field_jump");
    }

    private string TargetInput(int current,int wanted,int mask)
    {
        int direction=_targetNavigation.Next(current,wanted,mask);
        if(direction>=0)return Press(Ring[direction]);
        _log($"target {wanted} not reachable from cursor {current}: cancel selection");
        _intent=Intent.Attack;return Press("ui_cancel");
    }

    /// <summary>The first direction of a known way from one ring command to another, else an untried direction here.</summary>
    private int Route(int from, int to)
    {
        var first = new Dictionary<int, int> { [from] = -1 }; var queue = new Queue<int>(); queue.Enqueue(from);
        while (queue.Count > 0)
        {
            int menu = queue.Dequeue();
            for (int direction = 0; direction < 4; direction++)
                if (_ring.TryGetValue((menu, direction), out int next) && !first.ContainsKey(next))
                {
                    first[next] = menu == from ? direction : first[menu];
                    if (next == to) return first[next];
                    queue.Enqueue(next);
                }
        }
        // Unknown: try a direction not pressed yet from a command already reached (here first).
        for (int direction = 0; direction < 4; direction++) if (!_ring.ContainsKey((from, direction))) return direction;
        foreach (var (menu, way) in first)
            for (int direction = 0; direction < 4; direction++) if (!_ring.ContainsKey((menu, direction)) && menu != from) return way;
        return -1;
    }
}
