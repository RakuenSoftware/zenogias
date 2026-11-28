// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Text;
using Xeno.Combat;
using Xeno.Disc;
namespace Xeno.Tests.Domain;
/// <summary>
/// Route progression planning data from the disc and a supplied earned card (read only, never a playing campaign):
/// encounter tables of listed fields (formation rows, enemy stats, exp, gold, weights), every merchant's and Gear
/// merchant's stock with prices, the Result growth and experience tables, the card party's stats projected to higher
/// levels by the retail level routine (Result 801e308c, <see cref="CombatOperation.ApplyLevels"/>), and fight tables:
/// the typed damage calculation (80094310 / 8009c198) of each party record against each enemy and of each record the
/// enemies' AI names against each party member, at chosen levels, equipment and Gear parts.
/// Args: --progression-export=OUT --disc-image=IMG --damage-card=CARD [--progression-fields=F,F..]
/// [--progression-growth=ID+ID:LEVELS] [--progression-fight=F.B[;F.B..]] [--progression-party=A+B+C]
/// [--progression-levels=ID:LEVEL,..] [--progression-equip=ID:ROW:ITEM,..] [--progression-gear=ID:e|a|f:ITEM,..]
/// [--progression-mounted].
/// </summary>
internal static class ProgressionData
{
    static string Arg(string[] args,string name,string fallback="")=>args.FirstOrDefault(a=>a.StartsWith(name))?[name.Length..]??fallback;

    public static void Run(string[] args)
    {
        string output=Arg(args,"--progression-export="),image=Arg(args,"--disc-image="),card=Arg(args,"--damage-card=");
        Directory.CreateDirectory(output);
        byte[] before=File.ReadAllBytes(card),saved=new byte[XenoMemoryCard.RecordSize];XenoMemoryCard.Unpack(before,saved);
        using var disc=XenoDisc.OpenImage(image);
        var menus=DiscMenuCatalogs.For(disc);
        string fields=Arg(args,"--progression-fields=");
        if(fields!="")Encounters(Path.Combine(output,"encounters.txt"),disc,fields.Split(',').Select(int.Parse));
        Merchants(Path.Combine(output,"merchants.txt"),menus);
        var party=Arg(args,"--progression-party=");
        var levels=Arg(args,"--progression-levels=").Split(',',StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Split(':')).ToDictionary(p=>int.Parse(p[0]),p=>int.Parse(p[1]));
        var equip=Arg(args,"--progression-equip=").Split(',',StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Split(':')).Select(p=>(int.Parse(p[0]),int.Parse(p[1]),int.Parse(p[2]))).ToArray();
        var gear=Arg(args,"--progression-gear=").Split(',',StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Split(':')).Select(p=>(int.Parse(p[0]),p[1],int.Parse(p[2]))).ToArray();
        bool mounted=args.Contains("--progression-mounted");
        string growth=Arg(args,"--progression-growth=");
        if(growth!="")Growth(Path.Combine(output,"growth.txt"),disc,saved,growth);
        foreach(string fight in Arg(args,"--progression-fight=").Split(';',StringSplitOptions.RemoveEmptyEntries))
            Fight(Path.Combine(output,$"fight-{fight}.txt"),disc,menus,saved,fight,party,levels,equip,gear,mounted);
        if(!before.AsSpan().SequenceEqual(File.ReadAllBytes(card)))throw new Exception("Read-only supplied card changed.");
        Console.WriteLine($"PROGRESSION_EXPORT {output} card_unchanged=true");
    }

    /// <summary>A world from the card; listed party in order (Available), levels raised by the retail routine.</summary>
    static XenoWorld World(XenoDisc disc,byte[] saved,string party,IReadOnlyDictionary<int,int> levels,int field,int formation)
    {
        var world=XenoNewGame.Campaign(saved);
        if(party!="")
        {
            foreach(var member in world.Roster.Active.ToArray())world.LeaveParty(member.Id);
            foreach(string id in party.Split('+')){world.Roster.Get(int.Parse(id)).Available=true;world.JoinParty(int.Parse(id));}
        }
        if(levels.Count>0)Train(world,disc,levels,field,formation);
        return world;
    }

    public static void Train(XenoWorld world,XenoDisc disc,IReadOnlyDictionary<int,int> levels,int field,int formation)=>Xeno.Tests.AnalysisLevels.Train(world,disc,levels,field,formation);

    static void Encounters(string path,XenoDisc disc,IEnumerable<int> fields)
    {
        using var o=new StreamWriter(path);
        foreach(int field in fields)
        {
            byte[] block;try{block=FieldArchive.Load(disc,field).Encounters;}catch(Exception e){o.WriteLine($"field {field} error {e.Message}");continue;}
            if(block.Length<0x210){o.WriteLine($"field {field} no encounter block ({block.Length} bytes)");continue;}
            o.WriteLine($"field {field} weights {string.Join(' ',block.AsSpan(0x200,16).ToArray())}");
            for(int b=0;b<16;b++)
            {
                var f=new BattleFormation(BattleArenaSource.Formation(block,b));if(Enumerable.Range(0,8).All(i=>!f.HasEnemy(i)))continue;
                EnemyRecord[] set;try{set=EnemyRecord.ReadSet(disc.DirectoryFile(BattleSource.EnemyDirectory,f.EnemySet*2));}catch(Exception e){o.WriteLine($"  F{b} set {f.EnemySet} error {e.Message}");continue;}
                long exp=0,gold=0;var parts=new List<string>();
                for(int i=0;i<8;i++)if(f.HasEnemy(i))
                {
                    var e=set[f.EnemyType(i)];var c=e.Character;var g=e.Gear;
                    exp+=e.Exp;gold+=e.Gold;
                    string body=f.EnemyMounted(i)?$"GEAR hp {BinaryPrimitives.ReadUInt32LittleEndian(g[0x60..])} armour {BinaryPrimitives.ReadUInt16LittleEndian(g[0x70..])} edef {BinaryPrimitives.ReadUInt16LittleEndian(g[0x72..])} out {g[0x3c]} scale {g[0x3f]} agi {g[0x98]}":
                        $"hp {BinaryPrimitives.ReadUInt16LittleEndian(c[0x4c..])}";
                    parts.Add($"t{f.EnemyType(i)}{(f.EnemyHidden(i)?"(hidden)":"")} {body} atk {c[0x58]} def {c[0x59]} eth {c[0x5b]} edef {c[0x5c]} hit {c[0x5e]} eva {c[0x5f]} agi {c[0x5a]} lv {c[0x62]} exp {e.Exp} gold {e.Gold}");
                }
                o.WriteLine($"  F{b} set {f.EnemySet} flags {f.Flags:x2} arena {f.Arena} event {f.Event} total_exp {exp} total_gold {gold}{((f.Flags&0x80)!=0?" NO-ESCAPE":"")}");
                foreach(var p in parts)o.WriteLine("    "+p);
            }
        }
    }

    static void Merchants(string path,DiscMenuCatalogs menus)
    {
        using var o=new StreamWriter(path);var equipment=menus.MainMenu.Equipment;
        for(int m=0;m<menus.Merchants.Length;m++)
        {
            o.WriteLine($"merchant {m}");
            foreach(var row in menus.Merchants[m].Stock)
            {
                int bank=row.Item>>8,item=row.Item&255;
                if(bank==1){var w=equipment.Weapons[item];o.WriteLine($"  weapon {item} '{w.Name}' mask {w.Mask:x3} power {w.Power} price {row.Price}");}
                else if(bank==2){var a=equipment.Accessories[item];o.WriteLine($"  accessory {item} '{a.Name}' mask {a.Mask:x3} armour {a.Armour} amount {a.Amount}/sel{a.Select:x2} effect {a.Effect}:{a.Value:x} group {a.Group} price {row.Price}");}
                else o.WriteLine($"  item {item} price {row.Price}");
            }
        }
        var g=menus.GearEquipment;
        foreach(var merchant in menus.GearMerchants)
        {
            o.WriteLine($"gear merchant {merchant.Merchant}");
            foreach(var e in merchant.Stock)
            {
                string d=e.Kind switch
                {
                    GearPartKind.Frame=>$"'{g.Frames[e.Item].Name}' maxhp {g.Frames[e.Item].MaxHp} weight {g.Frames[e.Item].Weight} agility {g.Frames[e.Item].Agility} price {g.Frames[e.Item].Price}",
                    GearPartKind.Engine=>$"'{g.Engines[e.Item].Name}' output {g.Engines[e.Item].Output} fuel {g.Engines[e.Item].MaxFuel} scale {g.Engines[e.Item].Scale} price {g.Engines[e.Item].Price}",
                    GearPartKind.Armour=>$"'{g.Armour[e.Item].Name}' defence {g.Armour[e.Item].Defence} edef {g.Armour[e.Item].EtherDefence} price {g.Armour[e.Item].Price}",
                    GearPartKind.Accessory=>$"'{g.Accessories[e.Item].Name}' def {g.Accessories[e.Item].Defence} edef {g.Accessories[e.Item].EtherDefence} power {g.Accessories[e.Item].Power} effect {g.Accessories[e.Item].Effect}:{g.Accessories[e.Item].EffectValue} weight {g.Accessories[e.Item].Weight} price {g.Accessories[e.Item].Price}",
                    GearPartKind.Weapon=>$"'{g.Weapons[e.Item].Name}' power {g.Weapons[e.Item].PowerTrait} compat {g.Weapons[e.Item].Compatibility:x} price {g.Weapons[e.Item].Price}",
                    _=>""
                };
                o.WriteLine($"  {e.Kind} {e.Item} {d}");
            }
        }
    }

    /// <summary>ID+ID:LEVELS: each character's stats at each listed level (8 seeds' worlds, mean), from the card.</summary>
    static void Growth(string path,XenoDisc disc,byte[] saved,string spec)
    {
        using var o=new StreamWriter(path);
        var ids=spec.Split(':')[0].Split('+').Select(int.Parse).ToArray();var targets=spec.Split(':')[1].Split('/').Select(int.Parse).ToArray();
        var probe=XenoNewGame.Campaign(saved);
        var thresholds=BattleEncounter.FromDisc(probe,disc,607,3).State.Rewards.Thresholds;probe.EndBattle();
        o.WriteLine("thresholds "+string.Join(' ',thresholds.Take(100)));
        foreach(int id in ids)
        {
            var c=probe.Roster.Get(id);
            o.WriteLine($"char {id} now level {c.Level} exp {c.PhysicalExp} remaining {c.PhysicalExpRemaining} hp {c.MaxHp} ep {c.MaxEp} atk {c.Attack} def {c.Defence} hit {c.Hit} eva {c.Evade} eth {c.Ether} edef {c.EtherDefence} etherlevel {c.EtherLevel} abil1 {c.Abilities1:x4} ap {c.ApPerTurn}");
            foreach(int target in targets)
            {
                if(target<=c.Level)continue;
                long need=c.PhysicalExpRemaining;for(int k=c.Level+1;k<target;k++)need+=thresholds[k];
                double hp=0,ep=0,atk=0,def=0,hit=0,eva=0,eth=0,edef=0;int n=8;int abil=0,ap=0;
                for(int s=0;s<n;s++)
                {
                    var w=XenoNewGame.Campaign(saved);w.RandomSeed=(uint)(s*7919+1);
                    // The trainer needs the character in the party for unlocks; join for the projection.
                    w.Roster.Get(id).Available=true;if(!w.Roster.Active.Any(m=>m.Id==id)){if(w.Roster.Active.Count()>=3)w.LeaveParty(w.Roster.Active.Last().Id);w.JoinParty(id);}
                    Train(w,disc,new Dictionary<int,int>{[id]=target},607,3);
                    var x=w.Roster.Get(id);hp+=x.MaxHp;ep+=x.MaxEp;atk+=x.Attack;def+=x.Defence;hit+=x.Hit;eva+=x.Evade;eth+=x.Ether;edef+=x.EtherDefence;abil=x.Abilities1;ap=x.ApPerTurn;
                }
                o.WriteLine($"  level {target} exp_needed {need} hp {hp/n:0} ep {ep/n:0} atk {atk/n:0.0} def {def/n:0.0} hit {hit/n:0.0} eva {eva/n:0.0} eth {eth/n:0.0} edef {edef/n:0.0} abil1 {abil:x4} ap {ap}");
            }
        }
    }

    static void Fight(string path,XenoDisc disc,DiscMenuCatalogs menus,byte[] saved,string battle,string party,IReadOnlyDictionary<int,int> levels,(int,int,int)[] equip,(int,string,int)[] gear,bool mounted)
    {
        int field=int.Parse(battle.Split('.')[0]),formation=int.Parse(battle.Split('.')[1]);
        var equipment=menus.MainMenu.Equipment;
        XenoWorld Make(uint seed)
        {
            var w=World(disc,saved,party,levels,field,formation);
            foreach(var (id,row,item) in equip)
            {
                var c=w.Roster.Get(id);if(row==0)c.WeaponId=item;else if(row==4)c.Ammunition[0]=item;else c.Accessories[row-1]=item;
                equipment.Recalculate(c);
            }
            foreach(var (id,kind,item) in gear)
            {
                var c=w.Roster.Get(id);
                if(kind=="e")c.Gear.EngineId=item;else if(kind=="a")c.Gear.ArmourId=item;else c.Gear.FrameId=item;
                menus.GearEquipment.InitializeEquipment(c.Gear);menus.GearEquipment.Recalculate(c);c.Gear.Hp=c.Gear.MaxHp;c.Gear.Fuel=c.Gear.MaxFuel;
            }
            foreach(var m in w.Roster.Active){if(mounted){m.Mounted=true;menus.GearEquipment.InitializeEquipment(m.Gear);menus.GearEquipment.Recalculate(m);m.Gear.Hp=m.Gear.MaxHp;m.Gear.Fuel=m.Gear.MaxFuel;}m.Hp=m.MaxHp;m.Ep=m.MaxEp;}
            w.RandomSeed=seed;return w;
        }
        using var o=new StreamWriter(path);
        var probe=Make(0);var first=BattleEncounter.FromDisc(probe,disc,field,formation);var fb=first.State;
        var bank=new BattleBank(disc);
        o.WriteLine($"fight {battle} party {string.Join('+',probe.Roster.Active.Select(m=>m.Id))} mounted {mounted} gold {probe.Gold}");
        for(int slot=0;slot<BattleState.SlotCount;slot++)if(fb[slot].Filled)
        {
            var c=fb[slot].Character;
            string g=fb[slot].Mounted?$" GEAR hp {c.Gear.Hp}/{c.Gear.MaxHp} fuel {c.Gear.Fuel} armour {c.Gear.Armour}+{c.Gear.ArmourBonus} out {c.Gear.EngineOutput} frame {c.Gear.FrameId} engine {c.Gear.EngineId} armourid {c.Gear.ArmourId}":"";
            o.WriteLine($"slot {slot} id {c.Id} lv {c.Level} hp {c.Hp}/{c.CombatMaxHp} ep {c.Ep}/{c.MaxEp} atk {c.CombatAttack} def {c.CombatDefence} armour {c.Armour} hit {c.CombatHit} eva {c.CombatEvade} eth {c.CombatEther} edef {c.CombatEtherDefence} agi {c.Agility} weapon {c.WeaponId} acc {string.Join(',',c.Accessories.ToArray())} abil0 {c.Abilities0:x4} abil1 {c.Abilities1:x4} ap {c.ApPerTurn}{g}");
        }
        probe.EndBattle();
        uint[] seeds=[0,1,2,3,17,42,99,123456,7,11,13,19,23,29,31,37];
        void Case(int actorSlot,int record,int targetSlot)
        {
            var amounts=new List<long>();var kinds=new SortedDictionary<int,int>();string? err=null;
            foreach(uint seed in seeds)
            {
                var world=Make(seed);var fight=BattleEncounter.FromDisc(world,disc,field,formation);var b=fight.State;
                world.RandomSeed=seed;b.Records.BeginTurn();
                var plan=new List<BattleAction>{new(BattleActionKind.Attack,DamageRecord:record,TargetMask:1<<targetSlot)};
                var q=b.Queue;q.Actor=b[actorSlot];q.Program=actorSlot<3?(record>=22&&!b[actorSlot].Mounted?BattleProgram.PlayerTechnique:BattleProgram.PlayerAttack):BattleProgram.Turn;
                q.Requested=q.Running=q.PlanRequested=1;q.Playback.Begin(ref plan);
                var result=fight.Calculate(actorSlot);
                if(!result.Succeeded){err=result.Error;world.EndBattle();break;}
                var action=q.Playback.Preparation[0];int kind=action.Impact[targetSlot].Type;
                kinds[kind]=kinds.GetValueOrDefault(kind)+1;amounts.Add(action.Impact[targetSlot].Amount);
                world.EndBattle();
            }
            if(err!=null){o.WriteLine($"  a{actorSlot} r{record} -> t{targetSlot}: error {err}");return;}
            o.WriteLine($"  a{actorSlot} r{record} -> t{targetSlot}: mean {amounts.Average():0} max {amounts.Max()} min {amounts.Min()} kinds {string.Join(' ',kinds.Select(k=>$"{k.Key}x{k.Value}"))}");
        }
        var w0=Make(0);var f0=BattleEncounter.FromDisc(w0,disc,field,formation);var s0=f0.State;
        var partySlots=Enumerable.Range(0,3).Where(s=>s0[s].Filled).ToArray();var enemySlots=Enumerable.Range(3,BattleState.SlotCount-3).Where(s=>s0[s].Filled).ToArray();
        var learned=partySlots.ToDictionary(s=>s,s=>(s0[s].Character.Abilities0,s0[s].Character.Abilities1,s0[s].Mounted,s0[s].Character.Id));
        w0.EndBattle();
        o.WriteLine("party -> enemies (records 0..2 = attack inputs, 7+ deathblows, 22+ ethers)");
        foreach(int slot in partySlots)
        {
            var (a0,a1,isMounted,id)=learned[slot];
            var recs=new List<int>{0,1,2};
            for(int row=0;row<15;row++)if((a0&(0x8000>>row))!=0)recs.Add(7+row);
            for(int ab=0;ab<16;ab++)if((a1&(0x8000>>ab))!=0)recs.Add(22+ab);
            foreach(int rec in recs)foreach(int t in enemySlots)Case(slot,rec,t);
        }
        var named=new SortedSet<int>();
        for(uint seed=0;seed<64;seed++)
        {
            var world=Make(seed*7919);var fight=BattleEncounter.FromDisc(world,disc,field,formation);var b=fight.State;
            foreach(int slot in enemySlots)
            {
                b.Decisions.Plan.Clear();var decided=fight.Decide(slot,BattleProgram.Turn);
                if(!decided.Succeeded)continue;
                foreach(var row in b.Decisions.Plan)if(row.Kind==BattleActionKind.Attack)named.Add(row.DamageRecord*16+slot);
            }
            world.EndBattle();
        }
        // The AI's choices over six successive turns (no damage applied), as is and with each other enemy fallen.
        o.WriteLine("enemy AI turn sequences (record per turn; - = no attack; phase after)");
        foreach(int dead in new[]{-1}.Concat(enemySlots))
        {
            var seqs=new SortedDictionary<string,int>();
            for(uint seed=0;seed<24;seed++)
            {
                var world=Make(seed*104729+5);var fight=BattleEncounter.FromDisc(world,disc,field,formation);var b=fight.State;
                if(dead>=0){b[dead].Character.Hp=0;b[dead].Character.Status7c|=0x8000;}
                foreach(int slot in enemySlots)
                {
                    if(slot==dead)continue;var seq=new List<string>();
                    for(int turn=0;turn<6;turn++)
                    {
                        b.Decisions.Plan.Clear();var decided=fight.Decide(slot,BattleProgram.Turn);
                        if(!decided.Succeeded){seq.Add("E:"+decided.Error);break;}
                        var atk=new List<string>();foreach(var r in b.Decisions.Plan)if(r.Kind==BattleActionKind.Attack)atk.Add(r.DamageRecord.ToString());
                        seq.Add(atk.Count==0?"-":string.Join('+',atk));
                    }
                    string key=$"slot{slot} dead{dead}: {string.Join(' ',seq)} phase {b.Phase}";seqs[key]=seqs.GetValueOrDefault(key)+1;
                }
                world.EndBattle();
            }
            foreach(var (k,v) in seqs)o.WriteLine($"  {k}  x{v}");
        }
        o.WriteLine("enemies -> party (AI-named records)");
        foreach(int code in named)foreach(int t in partySlots)Case(code%16,code/16,t);
    }
}
