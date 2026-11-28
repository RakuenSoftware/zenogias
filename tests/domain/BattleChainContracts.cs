// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

/// <summary>Event OP24 (801e7700) and the main loop's next mode after a battle (8001b75c..8001b828).</summary>
internal static class BattleChainContracts
{
    private static void Require(bool condition,string name) { if(!condition)throw new Exception("Battle chain contract failed: "+name); }
    public static void Run()
    {
        int cases=0;
        // 174:14 (event 46, closing routine 1: 24 0d 80 00 80) queues formation 13 with entry mode 0.
        var first=new BattleHandoff(174,14,true,null,BattleEntryMode.Scripted);
        var queued=ChainedBattle.Queue(13,0);
        foreach(var exit in new[]{BattleExit.Victory,BattleExit.Escape,BattleExit.ScriptedDefeat})
        {
            var next=ChainedBattle.Next(first,queued,exit);
            Require(next is { Field:174,Formation:13,Resume:true,Return:null,Entry:BattleEntryMode.Encounter },"end byte 1/0x21/0x40 selects the battle mode again: "+exit);cases++;
        }
        Require(ChainedBattle.Next(first,queued,BattleExit.GameOver)==null,"a plain defeat (0x81) leaves for game over");cases++;
        Require(ChainedBattle.Next(first,null,BattleExit.Victory)==null,"nothing queued returns to the field");cases++;
        // A terminal battle keeps its destination; the queued mode is the chained battle's entry (8005954c).
        var terminal=new BattleHandoff(2,2,false,new FieldDestination(3,0,0));
        Require(ChainedBattle.Next(terminal,ChainedBattle.Queue(0,4),BattleExit.Victory) is { Formation:0,Resume:false,Entry:BattleEntryMode.Fade,Return:{ Field:3 } },"terminal chain");cases++;
        // The chained battle's own state starts without a queue: one OP24 runs one formation once (8007104c).
        Require(new BattleCinematicState().Chain==null,"a battle starts with an empty queue");cases++;
        foreach(var (formation,entry) in new[]{(16L,0L),(-1L,0L),(13L,6L)})
        {
            bool rejected=false;try { ChainedBattle.Queue(formation,entry); } catch(ArgumentOutOfRangeException) { rejected=true; }
            Require(rejected,$"invalid queue {formation}/{entry}");cases++;
        }
        Console.WriteLine($"XENO_BATTLE_CHAIN_CONTRACTS_PASS cases={cases} chain_after_victory_escape_scripted_defeat=1 game_over_ends=1 entry_mode_queued=1");
    }
}
