using System;
using System.Numerics;
using Wol.Engine.Party;

namespace Xeno.Combat;

/// <summary>Placement belongs to an encounter. A party slot resolves the authoritative active roster.</summary>
public sealed class BattleParticipant
{
    private readonly Roster<int, CharacterState>? _roster;
    private readonly int _slot;
    private CharacterState? _character;
    public int Slot => _slot;
    public CharacterState Character => _character ?? throw new InvalidOperationException("An empty encounter slot has no character.");
    public bool Filled => _character != null;
    public bool Hidden,SourceMirror;
    public bool Mounted => Filled && Character.Mounted;
    public long Hp => Mounted ? Character.Gear.Hp : Character.Hp;
    public long MaxHp => Mounted ? Character.Gear.MaxHp : Character.MaxHp;
    public int Status7c => Mounted ? Character.Gear.Status7c : Character.Status7c;
    public int Row, Member,CurrentTarget = -1;
    public int SourceScale=8192;
    public string ActorId { get; }
    public int EnemyType = -1;
    public readonly int[] AbilityTargets=new int[38];
    public int Readiness, ReadinessSaved, ReadinessHalf, ReadinessReady, ActionModifier;
    private Vector3 _position;
    public Func<Vector3>? ReadPosition;
    public Action<Vector3>? WritePosition;
    public Vector3 Position
    {
        get=>ReadPosition is { } read?read():_position;
        set { if (WritePosition is { } write) write(value);else _position=value; }
    }
    public Vector3 Home;
    public bool RewardExcluded, RewardVisualExcluded;
    public uint ExpReward, GoldReward, PhysicalExpWeight, EtherExpWeight;
    public EnemyDrop PrimaryDrop, SecondaryDrop;

    internal BattleParticipant(Roster<int, CharacterState> roster, int slot,CharacterState? character)
    {
        _roster = roster; _slot = slot;ActorId=slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _character=character;if(character!=null)character.BeginEncounter();
    }
    internal BattleParticipant(int slot) { _slot = slot;ActorId=slot.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    public void BindParty(int character)
    {
        if (_roster == null) throw new InvalidOperationException("An enemy slot cannot bind a party member.");
        var record = _roster.Get(character);
        var active = _roster.Active;
        for (int index = 0; index < active.Count; index++)
            if (ReferenceEquals(active[index], record)) { _character = record; record.BeginEncounter(); return; }
        throw new InvalidOperationException("An encounter cannot use an inactive party member.");
    }
    public void SetEnemy(CharacterState enemy)
    {
        ArgumentNullException.ThrowIfNull(enemy);
        if (_roster != null || _character != null) throw new InvalidOperationException("This slot already has an owner.");
        _character = enemy; enemy.BeginEncounter();
    }
    public int ScaleFrameBound(int sourceHeader)
    {
        if((uint)sourceHeader>255)throw new ArgumentOutOfRangeException(nameof(sourceHeader),"An original drawing bound is one unsigned byte.");
        return unchecked((ushort)(unchecked(sourceHeader*SourceScale)/4096));
    }
}

public struct DamagePacket
{
    public int Type;
    public long Amount;
}

public struct FormationRow
{
    public int Count, MemberMask;
}

public sealed class StatusExpiration
{
    public BattleParticipant? Target;
    public int ExpiredMask;
    public long Requested, Completed;
}

public sealed class BattleTiming
{
    public BattleParticipant? ReloadTarget;
    public bool Enabled;
    public long Requested, Completed, SelectRequested, SelectCompleted, InitializeRequested, InitializeCompleted;
    public int[] Order { get; } = new int[BattleState.SlotCount];
    public int Cursor, ActiveSlot = -1, ReloadValue, ReloadCompletedSlot = -1;
}

public sealed class BattleState
{
    public const int SlotCount = 11;
    private readonly BattleParticipant[] _participants = new BattleParticipant[SlotCount];
    public DamagePacket[] Damage { get; } = new DamagePacket[SlotCount];
    public bool[] HpChanged { get; } = new bool[SlotCount];
    public FormationRow[] Formations { get; } = new FormationRow[32];
    public StatusExpiration StatusExpiration { get; } = new();
    public BattleTiming Timing { get; } = new();
    public BattleControls Controls { get; } = new();
    public BattleItems Items { get; } = new();
    public AbilityTargets AbilityTargets { get; } = new();
    public BattleDamageDisplays Displays { get; } = new();
    public EnemyDecisions Decisions { get; } = new();
    public TargetNavigation Navigation { get; } = new();
    public TargetPriority Priority { get; } = new();
    public bool[,] AccessibleRows { get; } = new bool[4, 4];
    public int SentinelRow;
    public BattlePhase Phase;
    public TurnCycle Cycle { get; set; } = new();
    public BattleActionQueue Queue { get; } = new();
    public System.Collections.Generic.List<BattleAction> PlayerPlan = new(32);
    public Vector3[][] RowPositions { get; set; } = [];
    public Vector3[,] GearPositions { get; } = new Vector3[8,2];
    public BattleWaypoint[][][] Routes { get; set; } = [];
    public int RemainingAp, Chain, PlayerHitMask, SelectedTarget = -1;
    public bool FormationCommitted;
    public int EscapeRoll;
    public bool EscapeSucceeded;
    public BattleRewards Rewards { get; set; } = new();
    public bool HealBaseStats;
    public int DamageResultMask;
    public BattleParticipant this[int slot] => _participants[slot];

    internal BattleState(XenoWorld world)
    {
        for (int slot = 0; slot < SlotCount; slot++)
        {
            _participants[slot] = slot < 3 ? new(world.Roster,slot,world.BattlePartyMember(slot)) : new(slot);
            Damage[slot].Type = -1;
        }
    }
}

public enum CombatOperation : byte { Physical, Drain, PostAttack, ApplyDamage, StatusDuration, ExpireStatus, TickReadiness, SelectReady, ReloadReadiness, InitializeReadiness, BeginDecision, AppendAction, ChooseTarget, ChooseHiddenEnemy, ChooseMatchingLoadout, CountRow, NavigateTarget, PrioritizeTargets, BeginSequence, AdvanceSequence, FinishSequence, CalculatePlan, AdvanceTurn, AwardResults, PublishNotices, CommitRewardGold, RollDrops, DeliverResults, FinalizeResults, ApplyLevels, ApplyApLevels, ApplyUnlocks, AttemptEscape, ItemEffect, ConsumeItem, SelectAbilityTargets, BuildItemInventory, ItemTransaction }

/// <summary>Concrete, load-bound request parameters; participant references never contain stat copies.</summary>
public readonly record struct CombatCommand(
    CombatOperation Operation,
    BattleParticipant? Attacker = null,
    BattleParticipant? Target = null,
    int Power = 0,
    int HitModifier = 0,
    int AttackFlags = 0,
    int PowerComponents = 0,
    int PowerMode = 0,
    bool Party = false,
    bool Distinct = false,
    int StatSelector = 0,
    int AccuracyMode = 0,
    int Accuracy = 0,
    int Group = 0,
    int Mask = 0,
    int Duration = 0,
    BattleParticipant? ModifierTarget = null,
    StatusExpiration? Completion = null,
    int Cursor = 0,
    BattleActionKind ActionKind = BattleActionKind.End,
    int Variable = 0,
    int WordVariable = 0,
    TargetRow TargetRow = TargetRow.Any,
    bool Mounted = false,
    bool AllowProtected = false,
    BattleParticipant[]? Targets = null,
    AttackProfile[]? Profiles = null,
    int[]? Categories = null,
    BattleItem Item = default);
