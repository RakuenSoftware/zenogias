// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Combat;

/// <summary>Original immutable 16-byte consumable definition, decoded during installation.</summary>
public readonly record struct BattleItem(int Descriptor,int Factor,int Flags,int StatusMask,int Effect)
{
    public bool Supported=>Flags!=0 && ((Flags&0xc000)!=0 || (Flags&~0x3f38)==0 && ((Flags&8)==0 || Factor<6));
}

/// <summary>Selector identities and calculation results; quantities belong only to InventoryState.</summary>
public enum BattleSelectionStage : byte { Idle,List,Targeting,Committed }
public enum BattleSelectionKind : byte { Items,Techniques,SpecialOptions,Combo }

/// <summary>The current player's one list and target cursor, shared by Items and Chi/Ether.</summary>
public sealed class BattleSelection
{
    public BattleSelectionKind Kind;
    public BattleSelectionStage Stage;
    public int Cursor,Scroll,Pointer=4,Counter,Target=-1,Descriptor,CommittedMask,Technique;
    public long Revision;
    public void AdvanceTick()
    {
        if(Stage!=BattleSelectionStage.List)return;
        if(++Counter>=3){Counter=0;Pointer=Pointer==0?4:Pointer-1;Revision++;}
    }
}

public readonly record struct BattleTechnique(int Record,int Animation,int Cost,int Descriptor,int PrepareAnimation);

public sealed class BattleItems
{
    public int ResultMask,Message,Item,EffectId;
    public long ConsumeRequested,ConsumeCompleted;
    public bool ConsumeFailed;
    public readonly int[] Order=new int[48];
    public readonly bool[] Presentable=new bool[48];
    public BattleItems(){System.Array.Fill(Presentable,true); }
    public int Count;
}

public sealed class AbilityTargets
{
    private readonly XenoWorld _world;
    internal AbilityTargets(XenoWorld world) { _world=world; }
    public readonly int[] Order=new int[BattleState.SlotCount];
    public int Count,CandidateCount,Default=-1;
    /// <summary>800c3d64, the last ability selection's target mask (<see cref="XenoWorld.AbilityTargetMask"/>).</summary>
    public int Mask { get=>_world.AbilityTargetMask; set=>_world.AbilityTargetMask=value&0xffff; }
    /// <summary>
    /// 80085100..800851a4: the slots a selection whose cursor is on <paramref name="target"/> takes, by the descriptor's low
    /// nibble: 0 the cursor target, 1 every candidate (800c3d64), 2 the candidates whose row byte (800c3eb4) is the cursor
    /// target's (80084d28). <see cref="XenogearsCombatRules"/> refuses any other scope when the selection opens.
    /// </summary>
    public int Scope(BattleState battle,int descriptor,int target)
    {
        if((uint)target>=BattleState.SlotCount)return 0;
        switch(descriptor&0xf)
        {
            case 1:return Mask;
            case 2:
                int mask=0,row=battle[target].Row;
                for(int slot=0;slot<BattleState.SlotCount;slot++)if((Mask&(1<<slot))!=0 && battle[slot].Row==row)mask|=1<<slot;
                return mask;
            default:return 1<<target;
        }
    }
    public bool Candidate(BattleParticipant actor,bool revival)=>actor.Filled && !actor.Hidden && (revival || ((actor.Mounted?actor.Character.Gear.Status7c:actor.Character.Status7c)&0xc001)==0);
}
