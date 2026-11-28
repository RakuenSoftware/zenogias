// SPDX-License-Identifier: AGPL-3.0-only
using System.Collections.Generic;

namespace Xeno.Combat;

public readonly record struct EnemyDrop(int Class, int Item, int Chance);
public struct BattleGrowthDelta
{
    public int MaxHp,MaxEp,Attack,Defence,Hit,Evade,Ether,EtherDefence,Agility,PhysicalLevels,EtherLevels;
}

public struct ExperienceAward { public uint Physical, Ether; public bool Eligible; }
public readonly record struct AbilityNotice(int Slot, int Kind, int Ability, int Character);
public record struct RewardItem(int Category, int Item, int Quantity);
public struct UnlockNotice { public int Physical, Ether; }
public readonly record struct GrowthTargets(int MaxHp, int Attack, int Defence, int Hit, int Evade, int MaxEp, int Ether, int EtherDefence);
public sealed class GrowthProfile { public GrowthTargets Below, Above; }
public sealed class UnlockProfile
{
    public int[][] Primary { get; init; } = [];
    public int[] Levels { get; init; } = [];
    public int[] Secondary { get; init; } = [];
    public int[] DerivedPhysical { get; init; } = [];
    public int[] DerivedEther { get; init; } = [];
    public UnlockRoutines Routines { get; init; } = new();
}
/// <summary>The unlock routines Result 801e3a18 runs for one character (dispatch on entity +56h, 801e3a78..801e3ba8).</summary>
public sealed class UnlockRoutines
{
    public bool Primary { get; init; } = true;
    public bool Secondary { get; init; } = true;
    public bool DerivedPhysical { get; init; } = true;
    public bool DerivedEther { get; init; } = true;
    /// <summary>801e3ea4: level thresholds of the derived physical table teach ability word 2 bits 1000h&gt;&gt;i (Maria).</summary>
    public bool GearDeathblowLevels { get; init; }
    /// <summary>801e3fb0: the Gear record rebuilt from the fighter's max HP and attack (Chu-Chu, Gear 7); -1 for none.</summary>
    public int ScaledGear { get; init; } = -1;
}

/// <summary>Encounter awards and display receipts, never alternate copies of character stats or inventory.</summary>
public sealed partial class BattleRewards
{
    public uint Exp, Gold, GoldAfter, AdjustedExp, ActiveShare, BenchShare;
    public int EnemyMask, Adjustment, Survivors, QuarterStep, ResultCode, ExitMode, DropRoll, DropQuotient;
    public bool Cancelled, SilentResult, StandardProgression, TraderCard;
    public bool Ready, NoticesReady, DropsReady, GoldCommitted, Delivered, Finalized, LevelsApplied, ApLevelsApplied, UnlocksApplied;
    public BattleGrowthDelta[] Growth { get; } = new BattleGrowthDelta[11];
    public ExperienceAward[] Gains { get; } = new ExperienceAward[11];
    public EnemyDrop[] Drops { get; } = new EnemyDrop[8];
    public List<AbilityNotice> Notices { get; } = new(96);
    public List<RewardItem> Items { get; } = new(8);
    public UnlockNotice[] Unlocks { get; } = new UnlockNotice[3];
    // Presentation deltas only. Current EXP always comes from the actual character record.
    public readonly uint[] PhysicalRemaining=new uint[3], EtherRemaining=new uint[3];
    public byte PhysicalDisplayDone, EtherDisplayDone;
    public bool CountingExperience;
    public void BeginExperienceDisplay(BattleState battle)
    {
        PhysicalDisplayDone=EtherDisplayDone=0;CountingExperience=true;
        for(int slot=0;slot<3;slot++)
        {
            var actor=battle[slot];var gain=actor.Filled?Gains[actor.Character.Id]:default;
            PhysicalRemaining[slot]=gain.Physical;EtherRemaining[slot]=gain.Ether;
        }
    }
    /// <summary>Original Result counters advance once per source update; confirm settles to authoritative EXP.</summary>
    public void AdvanceExperienceDisplay(BattleState battle,bool skip)
    {
        if(!CountingExperience)return;
        bool finished=true;
        if(!skip)for(int slot=0;slot<3;slot++)
        {
            if(!battle[slot].Filled)continue;byte bit=(byte)(1<<slot);
            if((PhysicalDisplayDone&bit)==0) {if(PhysicalRemaining[slot]==0)PhysicalDisplayDone|=bit;else PhysicalRemaining[slot]--;}
            if((EtherDisplayDone&bit)==0) {if(EtherRemaining[slot]==0)EtherDisplayDone|=bit;else EtherRemaining[slot]--;}
            if((PhysicalDisplayDone&bit)==0 || !StandardProgression && (EtherDisplayDone&bit)==0)finished=false;
        }
        if(skip || finished)
        {
            for(int slot=0;slot<3;slot++)if(battle[slot].Filled)PhysicalRemaining[slot]=EtherRemaining[slot]=0;
            CountingExperience=false;
        }
    }
    public GrowthProfile[] GrowthProfiles { get; init; } = [];
    public int[] Thresholds { get; init; } = [];
    public int[][] ApThresholds { get; init; } = [];
    public UnlockProfile?[] UnlockProfiles { get; init; } = new UnlockProfile?[11];
}
