// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Combat;

/// <summary>Aggregate of a queue's actually presented name, default pose and attack events; never prepared future rows.</summary>
public readonly record struct BattlePresentedAction(long QueueId, BattleProgram Program, int ActorSlot,
    CharacterState? Actor, bool NameShown, bool PoseShown, bool AttackShown, bool ActorAttackShown, int AccuracyCleanseMask);
