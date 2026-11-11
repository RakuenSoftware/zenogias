using System;
using System.Collections.Generic;
using Wol.Engine.Combat;
using Xeno.Disc;

namespace Xeno.Combat;

/// <summary>
/// The owner of enemy decisions: the enemy AI interpreter, which runs an enemy type's programs from its enemy set
/// (turn, reaction, end of turn; 801e4870, interpreter 8007ef6c). The encounter asks it once per filled enemy slot and
/// program, at construction, and calls the returned decision whenever retail would run that program
/// (<see cref="BattleEncounter.Decide"/>). A null result means the type has no such program.
/// </summary>
public interface IEnemyDecider
{
    Func<XenoWorld,CommandResult>? Program(BattleState state,int slot,int enemyType,BattleProgram program);
}

/// <summary>
/// Stands in for the enemy AI interpreter until it lands (lane battlevm): it locates each program in the enemy set
/// (<see cref="EnemyPrograms"/>) and refuses at the first decision with the program's identity, so a disc battle runs
/// up to the first enemy turn and stops there precisely.
/// </summary>
public sealed class PendingEnemyDecider(int enemySet,byte[] setFile) : IEnemyDecider
{
    public Func<XenoWorld,CommandResult>? Program(BattleState state,int slot,int enemyType,BattleProgram program)
    {
        int selector=program switch { BattleProgram.Turn=>EnemyPrograms.Turn,BattleProgram.Reaction=>EnemyPrograms.Reaction,BattleProgram.EndTurn=>EnemyPrograms.EndTurn,_=>throw new ArgumentException("Not an enemy program.") };
        int offset=EnemyPrograms.Offset(setFile,enemyType,selector);
        if (offset<0) return null;
        string message=$"Enemy AI interpreter missing: enemy set {enemySet} type {enemyType} (slot {slot}) program {selector} ({program}) at set offset 0x{offset:x}, first instruction {setFile[offset]:x2} {setFile[offset+1]:x2} {setFile[offset+2]:x2} {setFile[offset+3]:x2}.";
        return _=>new CommandResult(false,message);
    }
}

public sealed partial class BattleEncounter
{
    /// <summary>The fighters the battle loader seats from the live campaign: the packed party (801e53dc,
    /// <see cref="XenoWorld.BattlePartyMember"/>), each in the body its party slot's mount byte gives (801e40d4, as
    /// <see cref="BattleState"/> seats them); formation flag 10h seats party slot 0 alone, mounted (801e5384).</summary>
    public static List<BattleFighter> LiveFighters(XenoWorld world,bool escort)
    {
        var fighters=new List<BattleFighter>();
        if (escort)
        {
            var leader=world.PartyRecord(0)??throw new InvalidOperationException("A guest-Gear formation needs a member in party slot 0.");
            fighters.Add(new(leader.Id,leader.Gear.Id,true));return fighters;
        }
        for (int slot=0;slot<3;slot++) if (world.BattlePartyMember(slot) is { } member) fighters.Add(new(member.Id,member.Gear.Id,world.PartyRecord(slot) is { Mounted:true }));
        if (fighters.Count==0) throw new InvalidOperationException("The live party has no fighter for the battle.");
        return fighters;
    }

    /// <summary>An encounter decoded from the disc at load time: formation, enemies, arena layout and every battle table
    /// (<see cref="BattleEncounterSource"/>) with the live campaign's party, its enemy decisions from <paramref name="decider"/>.</summary>
    public static BattleEncounter FromDisc(XenoWorld world,XenoDisc disc,int field,int formation,IEnemyDecider? decider=null,CommandExecutor<XenoWorld,CombatCommand>? commands=null)
    {
        var row=BattleArenaSource.Formation(FieldArchive.Load(disc,field).Encounters,formation);var source=new BattleFormation(row);
        decider??=new PendingEnemyDecider(source.EnemySet,disc.DirectoryFile(BattleSource.EnemyDirectory,source.EnemySet*2));
        using var document=BattleEncounterSource.Build(disc,field,formation,LiveFighters(world,(source.Flags&BattleEncounterSource.EscortFlag)!=0));
        return new BattleEncounter(world,document.RootElement,commands??new(new XenogearsCombatRules()),decider);
    }
}
