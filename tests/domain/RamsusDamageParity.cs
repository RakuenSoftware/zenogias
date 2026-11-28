// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Security.Cryptography;
using Xeno.Combat;
using Xeno.Disc;
namespace Xeno.Tests.Domain;
/// <summary>Isolated original earned-card record fixtures, never a playing campaign or replacement save.</summary>
internal static class RamsusDamageParity
{
    public static void Export(string output,string card,string image)
    {
        Directory.CreateDirectory(output);byte[] before=File.ReadAllBytes(card),saved=new byte[XenoMemoryCard.RecordSize];XenoMemoryCard.Unpack(before,saved);
        File.WriteAllText(Path.Combine(output,"fixture.json"),JsonSerializer.Serialize(new{method_only=true,card,card_sha256=Convert.ToHexString(SHA256.HashData(before)).ToLowerInvariant(),card_name=Path.GetFileName(card),record_file="card-record.raw",actor_character=3,image,
            description="Read-only supplied earned card; explicit original CountRow1 Ramsus350/400/loadout9 and stance0/FF fixture. Manual calculation records do not prove UI Deathblow triggers."}));
        File.WriteAllBytes(Path.Combine(output,"card-record.raw"),saved);
        using var disc=XenoDisc.OpenImage(image);var bank=new BattleBank(disc);byte[] attacks=bank.CharacterAttacks(3);
        var records=new List<object>();foreach(int record in new[]{0,1,2,7,23})records.Add(new{record,raw=Convert.ToHexString(attacks.AsSpan(record*40,40))});
        File.WriteAllText(Path.Combine(output,"records.json"),JsonSerializer.Serialize(records));
        var cases=new List<object>();
        foreach(int record in new[]{0,1,2,7,23})foreach(uint seed in new uint[]{0,1,2,3,17,42,99,123456})foreach(bool stance in new[]{false,true})
        {
            var world=XenoNewGame.Campaign(saved);var fight=BattleEncounter.FromDisc(world,disc,152,13);var b=fight.State;
            if(b[0].Character.Id!=3)throw new InvalidDataException("The fixture needs an actual Bart-led pre-escape card; no actor substitution is performed.");
            // METHOD ONLY: exactly the original Ramsus CountRow1 initializer, not a live campaign write.
            b[4].Character.Hp=350;b[4].Character.MaxHp=400;b[4].Character.CommandLoadout=9;
            b.Decisions.Enemies[1].Bytes[1]=(byte)(stance?255:0);b.Decisions.Enemies[1].Words[7]=1;
            world.RandomSeed=seed;b.Records.BeginTurn();
            var plan=new List<BattleAction>{new(BattleActionKind.Attack,DamageRecord:record,TargetMask:16)};
            var q=b.Queue;q.Actor=b[0];q.Program=record==23?BattleProgram.PlayerTechnique:BattleProgram.PlayerAttack;
            q.Requested=q.Running=q.PlanRequested=1;q.Playback.Begin(ref plan);
            var result=fight.Calculate(0);if(!result.Succeeded)throw new Exception(result.Error);
            var action=q.Playback.Preparation[0];var actor=b[0].Character;var target=b[4].Character;
            cases.Add(new{record,seed,stance,deathblows_triggered=b.DeathblowsTriggered,kind=action.Impact[4].Type,amount=action.Impact[4].Amount,finalseed=world.RandomSeed,
                actor=new{actor.WeaponId,actor.Accessories,actor.Abilities0,actor.Attack,actor.AttackBonus,actor.CombatAttack,actor.PowerTrait0,actor.WeaponTrait0,actor.Defence,actor.DefenceBonus,actor.Armour,actor.CombatHit,actor.CombatEther,actor.CombatDefence},
                target=new{target.Defence,target.CombatDefence,target.CombatEvade,target.CombatEtherDefence,target.Status34,target.Status7c},
                plan=q.Playback.Preparation.ToArray().Select(x=>new{kind=x.Kind.ToString(),x.DamageRecord,x.Animation,x.Owner,x.TargetMask}).ToArray()});
            world.EndBattle();
        }
        File.WriteAllText(Path.Combine(output,"typed.json"),JsonSerializer.Serialize(cases,new JsonSerializerOptions{WriteIndented=true}));
        if(!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Read-only supplied card changed.");
        Console.WriteLine($"RAMSUS_DAMAGE_TYPED_EXPORT cases={cases.Count} card_unchanged=true method_only=true");
    }
}
