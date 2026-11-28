// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Xeno.Combat;
using Xeno.Disc;
namespace Xeno.Tests.Domain;
/// <summary>
/// Isolated on-foot damage fixtures from a supplied earned card, never a playing campaign: the card's party (or the
/// listed identities, in order) against a disc formation. Every learned physical record (inputs 0..6, Deathblows 7..21)
/// of each party member against the first enemy, and every common enemy record a formation member's AI can name,
/// against each party member, over several seeds. tests/battlevm/retail_foot_damage_cases.py runs the original
/// calculation 80094310 on the same card and enemy bytes and compares kind, amount and final seed.
/// Args: --foot-damage-export=OUT --damage-card=CARD --disc-image=IMG --damage-battle=F.B [--damage-party=A+B+C]
/// [--damage-enemy-records=R,R..].
/// </summary>
internal static class FootDamageParity
{
    public static void Export(string output,string card,string image,string battle,string party,string enemyRecords)
    {
        Directory.CreateDirectory(output);byte[] before=File.ReadAllBytes(card),saved=new byte[XenoMemoryCard.RecordSize];XenoMemoryCard.Unpack(before,saved);
        File.WriteAllBytes(Path.Combine(output,"card-record.raw"),saved);
        int field=int.Parse(battle.Split('.')[0]),formation=int.Parse(battle.Split('.')[1]);
        using var disc=XenoDisc.OpenImage(image);var bank=new BattleBank(disc);
        XenoWorld World()
        {
            var world=XenoNewGame.Campaign(saved);
            if(party!="")
            {
                foreach(var member in world.Roster.Active.ToArray())world.LeaveParty(member.Id);
                foreach(string id in party.Split('+')){world.Roster.Get(int.Parse(id)).Available=true;world.JoinParty(int.Parse(id));}
            }
            // FOOT_DAMAGE_STATS=ID:attack+N:defence+N:armour+N[,..] (environment): a what-if party for planning, typed only
            // (the retail oracle reads the card, so its comparison is meaningless while this is set).
            foreach(string entry in (Environment.GetEnvironmentVariable("FOOT_DAMAGE_STATS")??"").Split(',',StringSplitOptions.RemoveEmptyEntries))
            {
                var parts=entry.Split(':');var member=world.Roster.Get(int.Parse(parts[0]));
                foreach(string change in parts.Skip(1))
                {
                    var kv=change.Split('+');int add=int.Parse(kv[1]);
                    switch(kv[0]){case "attack":member.Attack+=add;break;case "defence":member.Defence+=add;break;case "armour":member.Armour+=add;break;case "hp":member.MaxHp+=add;member.Hp+=add;break;default:throw new ArgumentException("FOOT_DAMAGE_STATS names attack, defence, armour or hp.");}
                }
            }
            return world;
        }
        var probe=World();var members=probe.Roster.Active.Select(m=>m.Id).ToArray();
        var common=bank.CommonAttacks;
        int[] enemyList=enemyRecords==""?[]:enemyRecords.Split(',').Select(int.Parse).ToArray();
        var cases=new List<object>();var records=new Dictionary<string,string>();
        uint[] seeds=[0,1,2,3,17,42,99,123456];
        var first=BattleEncounter.FromDisc(probe,disc,field,formation);var fb=first.State;
        var enemies=new List<object>();
        for(int slot=3;slot<BattleState.SlotCount;slot++)if(fb[slot].Filled)
        {var c=fb[slot].Character;enemies.Add(new{slot,type=fb[slot].EnemyType,hp=c.Hp,attack=c.CombatAttack,defence=c.CombatDefence,armour=c.Armour,hit=c.CombatHit,evade=c.CombatEvade,ether=c.CombatEther,ether_defence=c.CombatEtherDefence,c.PowerTrait0,c.Status32,c.Status38,c.Status84,c.Status88,c.Status8c});}
        var partyStats=new List<object>();
        for(int slot=0;slot<3;slot++)if(fb[slot].Filled)
        {var c=fb[slot].Character;partyStats.Add(new{slot,id=c.Id,c.Level,hp=c.Hp,max_hp=c.CombatMaxHp,attack=c.CombatAttack,defence=c.CombatDefence,armour=c.Armour,hit=c.CombatHit,evade=c.CombatEvade,ether=c.CombatEther,ether_defence=c.CombatEtherDefence,c.WeaponId,c.PowerTrait0,accessories=c.Accessories.ToArray(),c.Abilities0,c.CommandLoadout,c.ApPerTurn});}
        probe.EndBattle();
        // What the party wears and what every merchant sells for them (weapon power +0ch, accessory armour +8 and the
        // stat it adds +0ch/+0dh), for the route's shopping list.
        var menus=DiscMenuCatalogs.For(disc);var equipment=menus.MainMenu.Equipment;
        using(var shops=new StreamWriter(Path.Combine(output,"equipment.txt")))
        {
            foreach(var member in probe.Roster.Active.Concat(probe.Roster.Inactive))
            {
                var w=equipment.Weapons[member.WeaponId];
                shops.WriteLine($"character {member.Id} level {member.Level} weapon {member.WeaponId} '{w.Name}' power {w.Power} accessories {string.Join(", ",member.Accessories.Select(a=>$"{a} '{equipment.Accessories[a].Name}' armour {equipment.Accessories[a].Armour} amount {equipment.Accessories[a].Amount}/sel{equipment.Accessories[a].Select:x2} effect {equipment.Accessories[a].Effect}:{equipment.Accessories[a].Value:x}"))}");
            }
            for(int m=0;m<menus.Merchants.Length;m++)
            {
                shops.WriteLine($"merchant {m}");
                foreach(var row in menus.Merchants[m].Stock)
                {
                    int bankId=row.Item>>8,item=row.Item&255;
                    if(bankId==1){var w=equipment.Weapons[item];shops.WriteLine($"  weapon {item} '{w.Name}' mask {w.Mask:x3} power {w.Power} price {row.Price}");}
                    else if(bankId==2){var a=equipment.Accessories[item];shops.WriteLine($"  accessory {item} '{a.Name}' mask {a.Mask:x3} armour {a.Armour} amount {a.Amount}/sel{a.Select:x2} effect {a.Effect}:{a.Value:x} group {a.Group} price {row.Price}");}
                    else shops.WriteLine($"  item {item} price {row.Price}");
                }
            }
        }
        File.WriteAllText(Path.Combine(output,"fixture.json"),JsonSerializer.Serialize(new{method_only=true,card,image,field,formation,party=members,record_file="card-record.raw",enemy_set=new BattleFormation(BattleArenaSource.Formation(FieldArchive.Load(disc,field).Encounters,formation)).EnemySet,
            enemies,party_stats=partyStats},new JsonSerializerOptions{WriteIndented=true}));
        // The +84h status word's bits on the attacker or the target (two seeds each): every bit the overlay's
        // calculation might read (8000h..800h the timed group-5 bits, 100h, 40h, 20h and the rest), so a status
        // the typed rules ignore or misread shows as a difference against 80094310.
        int[] statusBits=[0x8000,0x4000,0x2000,0x1000,0x800,0x400,0x200,0x100,0x80,0x40,0x20,0x10,0x8,0x4,0x2,0x1];
        var variants=new List<(uint Seed,int Actor84,int Target84)>();
        foreach(uint seed in seeds)variants.Add((seed,0,0));
        foreach(int bit in statusBits)foreach(uint seed in seeds.Take(2)){variants.Add((seed,bit,0));variants.Add((seed,0,bit));}
        void Case(int actorSlot,int record,int targetSlot,byte[] raw)
        {
            foreach(var (seed,actor84,target84) in variants)
            {
                var world=World();var fight=BattleEncounter.FromDisc(world,disc,field,formation);var b=fight.State;
                if(actor84!=0)b[actorSlot].Character.Status84=actor84;
                if(target84!=0)b[targetSlot].Character.Status84=target84;
                world.RandomSeed=seed;b.Records.BeginTurn();
                var plan=new List<BattleAction>{new(BattleActionKind.Attack,DamageRecord:record,TargetMask:1<<targetSlot)};
                var q=b.Queue;q.Actor=b[actorSlot];q.Program=actorSlot<3?BattleProgram.PlayerAttack:BattleProgram.Turn;
                q.Requested=q.Running=q.PlanRequested=1;q.Playback.Begin(ref plan);
                var result=fight.Calculate(actorSlot);
                if(!result.Succeeded){cases.Add(new{actor=actorSlot,record,target=targetSlot,seed,actor84,target84,error=result.Error});world.EndBattle();continue;}
                var action=q.Playback.Preparation[0];
                cases.Add(new{actor=actorSlot,record,target=targetSlot,seed,actor84,target84,kind=action.Impact[targetSlot].Type,amount=action.Impact[targetSlot].Amount,finalseed=world.RandomSeed});
                world.EndBattle();
            }
            records[$"{actorSlot}:{record}"]=Convert.ToHexString(raw);
        }
        int target=-1;for(int slot=3;slot<BattleState.SlotCount;slot++)if(fb[slot].Filled){target=slot;break;}
        // FOOT_DAMAGE_TARGET=SLOT (environment): the party's records against that enemy slot instead of the first.
        if(int.TryParse(Environment.GetEnvironmentVariable("FOOT_DAMAGE_TARGET"),out int chosen))target=chosen;
        for(int slot=0;slot<members.Length;slot++)
        {
            var attacks=bank.CharacterAttacks(members[slot]);var actor=probe.Roster.Get(members[slot]);
            for(int record=0;record<3;record++)Case(slot,record,target,attacks[(record*40)..(record*40+40)]);
            // The Deathblow records the character has learned (word 0 bit 8000h >> n is Deathblow n, record 7+n).
            for(int row=0;row<15;row++)if((actor.Abilities0&(0x8000>>row))!=0 && 7+row<attacks.Length/40)Case(slot,7+row,target,attacks[((7+row)*40)..((7+row)*40+40)]);
            // The learned Ethers (word 1 bit 8000h >> n is ability n, record 22+n; 8008b28c / 8008ae68).
            for(int ability=0;ability<16;ability++)if((actor.Abilities1&(0x8000>>ability))!=0 && 22+ability<attacks.Length/40)Case(slot,22+ability,target,attacks[((22+ability)*40)..((22+ability)*40+40)]);
        }
        if(enemyList.Length==0)
        {
            // The records the formation's AI names: each enemy's turn program decided over many seeds (no damage applied).
            var named=new SortedSet<int>();var counts=new SortedDictionary<string,int>();
            for(uint seed=0;seed<64;seed++)
            {
                var world=World();var fight=BattleEncounter.FromDisc(world,disc,field,formation);var b=fight.State;world.RandomSeed=seed*7919;
                for(int slot=3;slot<BattleState.SlotCount;slot++)if(b[slot].Filled)
                {
                    b.Decisions.Plan.Clear();var decided=fight.Decide(slot,BattleProgram.Turn);
                    if(!decided.Succeeded){Console.WriteLine($"FOOT_DAMAGE_DECIDE slot={slot} error={decided.Error}");continue;}
                    foreach(var row in b.Decisions.Plan)if(row.Kind==BattleActionKind.Attack){named.Add(row.DamageRecord);string key=$"slot{slot}:rec{row.DamageRecord}:mask{row.TargetMask:x}";counts[key]=counts.GetValueOrDefault(key)+1;}
                }
                world.EndBattle();
            }
            enemyList=named.ToArray();Console.WriteLine($"FOOT_DAMAGE_ENEMY_RECORDS {string.Join(',',enemyList)} first-turn choices over 64 seeds: {string.Join(' ',counts.Select(kv=>$"{kv.Key}={kv.Value}"))}");
        }
        foreach(int record in enemyList)for(int slot=0;slot<members.Length;slot++)Case(target,record,slot,common[(record*40)..(record*40+40)]);
        File.WriteAllText(Path.Combine(output,"records.json"),JsonSerializer.Serialize(records));
        File.WriteAllText(Path.Combine(output,"typed.json"),JsonSerializer.Serialize(cases,new JsonSerializerOptions{WriteIndented=true}));
        if(!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Read-only supplied card changed.");
        Console.WriteLine($"FOOT_DAMAGE_TYPED_EXPORT cases={cases.Count} party={string.Join('+',members)} method_only=true");
    }
}
