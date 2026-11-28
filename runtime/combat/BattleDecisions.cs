// SPDX-License-Identifier: AGPL-3.0-only
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Wol.Engine.Combat;

namespace Xeno.Combat;

/// <summary>The action kinds of a plan. <see cref="FollowUp"/>: context type 5 (80078d48), which names the slots of the follow-up turns (800d39e0 = the
/// row's word +6, <see cref="BattleAction.TargetMask"/>) when the plan is played; it draws nothing.</summary>
public enum BattleActionKind : byte { End, Attack, Approach, Animation, CopyEnemy, ShowName, Delay, Camera, HideName, Relocate, Return, Item, DefaultAnimation, CastPrepare, PrepareAbility, FollowUp }
public enum TargetRow : byte { Any, Same, Other }

[InlineArray(BattleState.SlotCount)]
public struct DamagePackets { private DamagePacket _first; }

public record struct BattleAction(BattleActionKind Kind, int DamageRecord = 0, int Animation = 0, int Name = 0, int Argument = 0, int TargetMask = 0, int Delay = 0)
{
    public int Target;
    public BattleItem Item;
    public Vector3 StartHome, Home;
    public BattleWaypoint[]? Route;
    public DamagePackets Impact;
    /// <summary>The record's +172h for a name row (fah, 80078658: the label the name was rendered into, 800c3e8c before it
    /// counts on) or a hide row (f8h, 8007887c: 800c3e8c - 1, the label rendered last); -1 when 80078658 found the counter at 9
    /// (no label).</summary>
    public int Label;
    public ushort DefeatedMask;
    /// <summary>Slot + 1 of the combatant that queued this action when it is not the sequence actor (an enemy reaction, 800793f0); zero for the actor.</summary>
    public int Owner;
}

/// <summary>Retail 800d2ca4..a8: the four descriptor bytes 20h..23h of an attack record and the record index.</summary>
public record struct AttackInput(byte Kind,byte Byte21,byte Element,byte Byte23,byte Record);

public readonly record struct BattleWaypoint(Vector3 Position,int Animation);

/// <summary>One installed button choice for one participant. Costs and drawings do not select another battle loop.</summary>
public readonly record struct BattlePlayerAttack(int DamageRecord,int Animation,int ActionPoints,int Fuel,int NextChain,bool Relocate);
/// <summary>One of a party Gear's fifteen attack records: three basic attacks, nine tier Deathblows and three mode-4 records.</summary>
public readonly record struct BattleGearAttack(int DamageRecord,int Animation,int Fuel,bool Installed);

public sealed partial class AttackProfile
{
    public int Character = -1, Gear = -1;
    public CommandStep<XenoWorld, CombatCommand>[][][] Records { get; init; } = [];
    /// <summary>Bytes 20h..23h of each original record, published to enemy reaction inputs (retail 80099fb0).</summary>
    public uint[] Descriptors { get; init; } = [];
    /// <summary>Ether records' +14h cast bonus for the cast roll 80096824 (on-foot status and status-clear records, every
    /// flag-100h Gear record: 80094310 / 8009c28c); -1 for records without that roll.</summary>
    public int[] EtherCastBonuses { get; init; } = [];
}

public enum BattleProgram : byte { None, Turn, EndTurn, Reaction, PlayerApproach, PlayerAttack, PlayerMove, PlayerReturn, PlayerItem, PlayerTechnique, PlayerCombo }

public sealed class BattleActionQueue
{
    public CommandSequence<BattleAction> Playback { get; } = new();
    public BattleParticipant? Actor, ExpectedActor;
    public BattleProgram Program, ExpectedProgram;
    public long Requested, Running, Completed, PlanRequested, PlanCompleted;
    public bool NameNext;
}

public enum TurnStage : byte { Start, Initialized, Check, Time, Selected, Status, Active, PostWait, Post, Finish, Reloaded, Finished, Poses, FollowUp }
public enum BattlePhase : byte { Initializing, Waiting, Player, Enemy, PlayerEnd, Defeat, Victory, Escaped }

/// <summary>How the selected combatant's turn plays (80071b94): a party member's command phase (80080160), the turn the
/// game plays for it (80080c94, entity +80h bit 2000h) or no turn at all (entity +7ch &amp; 2080h or +80h &amp; 1000h).</summary>
public enum TurnKind : byte { Command, Automatic, Skipped }

public sealed class TurnCycle
{
    public TurnStage Stage;
    /// <summary>The kind of the current turn, decided once after its status expiry (80099890).</summary>
    public TurnKind Kind;
    public BattlePhase Result;
    public int Slot = -1, PostIndex;
    public long TimeSeen, Requested, Completed;
    public int[] Party { get; init; } = [0, 1, 2];
    public int[] Enemies { get; init; } = [3, 4, 5, 6, 7, 8, 9, 10];
}

/// <summary>The source enemy program has sixteen byte and eight word variables.</summary>
public sealed class EnemyMemory
{
    public int[] Fixed { get; } = new int[4];
    public byte[] Bytes { get; } = new byte[16];
    public ushort[] Words { get; } = new ushort[8];
}

public sealed class EnemyDecisions
{
    /// <summary>The battle's enemy AI runner, reused by every decision (EnemyAiInterpreter.Decide).</summary>
    internal EnemyAiInterpreter? Runner;
    public byte[,] Contexts { get; } = new byte[32, 8];
    /// <summary>800d39e0: the slots whose follow-up turns the main loop plays instead of its normal turn while nonzero
    /// (800723e0 -> 80072324). Written only by context type 5 (80078d48); the loader clears it (801e48e0).</summary>
    public int FollowUpMask;
    public EnemyMemory[] Enemies { get; } = [new(), new(), new(), new(), new(), new(), new(), new()];
    public List<BattleAction> Plan = new(32);
    public int ReadySlot = -1, TurnSlot = -1, ReactionSlot = -1, EndTurnSlot = -1;
    public uint Quotient;
    public BattleProgram ReadyProgram;
    /// <summary>Entity 11 (800ccce8 + 11*0x170): the zeroed record after the eleven combatants that 80079e7c returns for
    /// an empty mask. Enemy AI property reads and stores through an empty mask reach it.</summary>
    public CharacterState Sentinel { get; } = new(-1);
    /// <summary>Retail 80079ab0 returns 1 when its reaction program executed opcode 62 (80079bb0).</summary>
    public bool ReactionEndsTurn;
}

public sealed class TargetNavigation
{
    public int Current, Direction, Selected;
    public int[] Order { get; set; } = new int[BattleState.SlotCount];
    public long Requested, Completed;
}

public sealed class TargetPriority
{
    public int[] Entries { get; } = new int[12];
    public bool[] SameRows { get; } = new bool[12];
    public int Count, Default;
    public long Requested, Completed;
}
