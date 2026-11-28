// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.Domain;

internal static class RewardContracts
{
    public static void Run(string file)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(file)); int cases = 0, assertions = 0;
        var executor = new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules());
        if(fixture.RootElement.TryGetProperty("gear_returns",out var returns))
        {
            long allocated=0;
            foreach(var test in returns.EnumerateArray())
            {
                var world=new XenoWorld();var pilot=new CharacterState(0){Hp=123,MaxHp=127,Ep=20,MaxEp=22,Mounted=test.GetProperty("mounted").GetBoolean()};
                world.Roster.AddInactive(pilot);world.Roster.SetActive(new[]{0});foreach(var fielded in world.Roster.Active)fielded.Available=true;var gear=pilot.Gear;
                gear.Id=test.GetProperty("gear").GetInt32();gear.MaxHp=test.GetProperty("max_hp").GetInt64();gear.MaxFuel=test.GetProperty("max_fuel").GetInt64();
                var conditions=test.GetProperty("conditions");
                gear.Status7c=conditions[0].GetInt32();gear.Status7e=conditions[1].GetInt32();gear.Status80=conditions[2].GetInt32();gear.Status82=conditions[3].GetInt32();gear.Status84=conditions[4].GetInt32();gear.Status86=conditions[5].GetInt32();
                var battle=world.BeginBattle();battle.Phase=test.GetProperty("victory").GetBoolean()?BattlePhase.Victory:BattlePhase.Escaped;
                gear.Hp=test.GetProperty("hp").GetInt64();gear.Fuel=test.GetProperty("fuel").GetInt64();conditions=test.GetProperty("live_conditions");
                gear.Status7c=conditions[0].GetInt32();gear.Status7e=conditions[1].GetInt32();gear.Status80=conditions[2].GetInt32();gear.Status82=conditions[3].GetInt32();gear.Status84=conditions[4].GetInt32();gear.Status86=conditions[5].GetInt32();
                long before=GC.GetAllocatedBytesForCurrentThread();
                var result=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinalizeResults));
                var repeated=executor.ExecuteImmediate(world,new CombatCommand(CombatOperation.FinalizeResults));
                allocated+=GC.GetAllocatedBytesForCurrentThread()-before;
                if(!result.Succeeded || !repeated.Succeeded)throw new Exception("Gear finalization failed.");
                if(gear.Hp!=test.GetProperty("expected_hp").GetInt64() || gear.Fuel!=test.GetProperty("expected_fuel").GetInt64())throw new Exception($"Gear return differs: case={cases}, hp={gear.Hp}, fuel={gear.Fuel}.");
                conditions=test.GetProperty("expected_conditions");
                if(gear.Status7c!=conditions[0].GetInt32() || gear.Status7e!=conditions[1].GetInt32() || gear.Status80!=conditions[2].GetInt32() || gear.Status82!=conditions[3].GetInt32() || gear.Status84!=conditions[4].GetInt32() || gear.Status86!=conditions[5].GetInt32())throw new Exception("Gear battle conditions leaked into field state.");
                if(!ReferenceEquals(pilot,world.Roster.Active[0]) || !ReferenceEquals(gear,battle[0].Character.Gear))throw new Exception("Gear finalization replaced the canonical record.");
                world.EndBattle();cases++;assertions+=10;
            }
            if(allocated!=0)throw new Exception("Gear finalization allocated "+allocated+" bytes.");
            Console.WriteLine($"XENO_GEAR_RETURN_PASS cases={cases} assertions={assertions} runtime_bytes={allocated} canonical_roster=1 idempotent=1");return;
        }

        var options = new JsonSerializerOptions { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        Span<int> active = stackalloc int[3];
        foreach (var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            if(test.GetProperty("name").GetString()!.StartsWith("retail_result_countup_",StringComparison.Ordinal))
            {
                var counterSource=test.GetProperty("world");var counterInput=counterSource.GetProperty("battle").GetProperty("results");
                var counterWorld=new XenoWorld();counterWorld.Roster.AddInactive(new CharacterState(0));counterWorld.Roster.AddInactive(new CharacterState(2));counterWorld.Roster.SetActive(new[]{0,2});foreach(var fielded in counterWorld.Roster.Active)fielded.Available=true;
                var counterBattle=counterWorld.BeginBattle();var counterResults=counterBattle.Rewards;counterResults.StandardProgression=counterInput.GetProperty("standard_progression").GetBoolean();counterResults.CountingExperience=true;
                foreach(var row in counterInput.GetProperty("display").EnumerateObject())
                {
                    int slot=int.Parse(row.Name);var display=row.Value;if(!display.GetProperty("filled").GetBoolean())continue;
                    var actor=counterBattle[slot].Character;var record=counterSource.GetProperty("battle_slots").GetProperty(row.Name);
                    actor.PhysicalExp=record.GetProperty("physical_exp").GetUInt32();actor.EtherExp=record.GetProperty("ether_exp").GetUInt32();
                    counterResults.PhysicalRemaining[slot]=display.GetProperty("physical_gain").GetUInt32();counterResults.EtherRemaining[slot]=display.GetProperty("ether_gain").GetUInt32();
                    if(display.GetProperty("physical_done").GetBoolean())counterResults.PhysicalDisplayDone|=(byte)(1<<slot);
                    if(display.GetProperty("ether_done").GetBoolean())counterResults.EtherDisplayDone|=(byte)(1<<slot);
                }
                counterResults.AdvanceExperienceDisplay(counterBattle,counterInput.GetProperty("countup_skip").GetBoolean());
                foreach(var expected in test.GetProperty("expected").EnumerateArray())
                {
                    var path=expected.GetProperty("path");var value=expected.GetProperty("value");bool matches;
                    if(path.GetArrayLength()==3)matches=(path[2].GetString()=="countup_running"?counterResults.CountingExperience:!counterResults.CountingExperience)==value.GetBoolean();
                    else
                    {
                        int slot=int.Parse(path[3].GetString()!);uint actual=path[4].GetString() switch
                        {
                            "physical_exp"=>unchecked(counterBattle[slot].Character.PhysicalExp-counterResults.PhysicalRemaining[slot]),
                            "ether_exp"=>unchecked(counterBattle[slot].Character.EtherExp-counterResults.EtherRemaining[slot]),
                            "physical_gain"=>counterResults.PhysicalRemaining[slot],"ether_gain"=>counterResults.EtherRemaining[slot],_=>throw new Exception("Unknown retail counter assertion.")
                        };
                        matches=actual==value.GetUInt32();
                    }
                    if(!matches)throw new Exception("Original Result counter differs: "+test.GetProperty("name").GetString()+" "+path);
                    assertions++;
                }
                long before=GC.GetAllocatedBytesForCurrentThread();
                for(int iteration=0;iteration<10000;iteration++){counterResults.BeginExperienceDisplay(counterBattle);counterResults.AdvanceExperienceDisplay(counterBattle,false);}
                if(GC.GetAllocatedBytesForCurrentThread()!=before)throw new Exception("Result display counters allocate managed objects.");
                cases++;continue;
            }
            if (!test.TryGetProperty("catalog_id", out var identifier)) continue;
            string kind = identifier.GetString()!;
            if (kind is not ("awards" or "levels" or "drops" or "ap" or "unlocks" or "delivery")) continue;
            var source = test.GetProperty("world"); var input = source.GetProperty("battle").GetProperty("results");
            var world = new XenoWorld { RandomSeed = source.TryGetProperty("random_seed", out var seed) ? seed.GetUInt32() : 0, Gold = source.TryGetProperty("gold", out var gold) ? gold.GetUInt32() : 0 };
            var battle = world.BeginBattle();
            // Fixture import binds raw authoring values once. Game execution below sees only concrete records.
            int activeCount = 0;
            foreach (string section in new[] { "actors", "battle_slots" })
            {
                if (!source.TryGetProperty(section, out var records)) continue;
                foreach (var entry in records.EnumerateObject())
                {
                    int slot = int.Parse(entry.Name); if (slot >= 11) continue;
                    bool filled = !entry.Value.TryGetProperty("filled", out var present) || present.GetBoolean();
                    if (!filled)
                    {
                        // Drop definitions belong to encounter slots, including slots outside the live enemy mask.
                        if (entry.Value.TryGetProperty("primary_drop_class", out var primaryDrop))
                        {
                            battle[slot].PrimaryDrop = new(primaryDrop.GetInt32(), entry.Value.GetProperty("primary_drop_item").GetInt32(), entry.Value.GetProperty("primary_drop_chance").GetInt32());
                            battle[slot].SecondaryDrop = new(entry.Value.GetProperty("secondary_drop_class").GetInt32(), entry.Value.GetProperty("secondary_drop_item").GetInt32(), entry.Value.GetProperty("secondary_drop_chance").GetInt32());
                        }
                        continue;
                    }
                    int character = entry.Value.TryGetProperty("character", out var identity) ? identity.GetInt32() : slot;
                    var actor = section == "actors" || slot < 3 ? world.Roster.TryGet(character, out var member) ? member : new CharacterState(character) : new CharacterState(character);
                    foreach (var field in entry.Value.EnumerateObject())
                    {
                        if (field.Name.StartsWith("proficiency_", StringComparison.Ordinal)) { actor.Proficiency[int.Parse(field.Name[12..])] = field.Value.GetInt32(); continue; }
                        if (field.Name == "gear_id") { actor.Gear.Id = field.Value.GetInt32(); continue; }
                        string name = string.Concat(field.Name.Split('_').Select(static word => char.ToUpperInvariant(word[0]) + word[1..]));
                        if (typeof(CharacterState).GetField(name) is { } target && target.FieldType.IsPrimitive)
                            target.SetValue(actor, target.FieldType == typeof(long) ? (object)field.Value.GetInt64() : target.FieldType == typeof(uint) ? (object)field.Value.GetUInt32() : target.FieldType == typeof(bool) ? (object)field.Value.GetBoolean() : field.Value.GetInt32());
                        else if (typeof(CharacterState).GetProperty(name) is { CanWrite: true } property && property.PropertyType == typeof(int)) property.SetValue(actor, field.Value.GetInt32());
                    }
                    if (section == "actors" || slot < 3)
                    {
                        if (!world.Roster.TryGet(character, out _)) world.Roster.AddInactive(actor);
                        if (section == "battle_slots") active[activeCount++] = character;
                    }
                    if (section != "battle_slots") continue;
                    if (slot >= 3) battle[slot].SetEnemy(actor);
                    foreach (var field in entry.Value.EnumerateObject())
                    {
                        string name = string.Concat(field.Name.Split('_').Select(static word => char.ToUpperInvariant(word[0]) + word[1..]));
                        if (typeof(BattleParticipant).GetField(name) is { } target && target.FieldType.IsPrimitive)
                            target.SetValue(battle[slot], target.FieldType == typeof(bool) ? (object)field.Value.GetBoolean() : target.FieldType == typeof(uint) ? (object)field.Value.GetUInt32() : field.Value.GetInt32());
                    }
                    if (entry.Value.TryGetProperty("primary_drop_class", out var primary))
                    {
                        battle[slot].PrimaryDrop = new(primary.GetInt32(), entry.Value.GetProperty("primary_drop_item").GetInt32(), entry.Value.GetProperty("primary_drop_chance").GetInt32());
                        battle[slot].SecondaryDrop = new(entry.Value.GetProperty("secondary_drop_class").GetInt32(), entry.Value.GetProperty("secondary_drop_item").GetInt32(), entry.Value.GetProperty("secondary_drop_chance").GetInt32());
                    }
                }
            }
            world.Roster.SetActive(active[..activeCount]);foreach(var fielded in world.Roster.Active)fielded.Available=true;
            if (source.TryGetProperty("battle_slots", out var partyRecords))
                foreach (var entry in partyRecords.EnumerateObject())
                {
                    int slot = int.Parse(entry.Name);
                    if (slot < 3 && (!entry.Value.TryGetProperty("filled", out var present) || present.GetBoolean())) battle[slot].BindParty(entry.Value.TryGetProperty("character", out var identity) ? identity.GetInt32() : slot);
                }
            GrowthProfile[] growth = []; int[] thresholds = []; int[][] ap = [];
            var unlocks = new UnlockProfile?[11];
            if (input.TryGetProperty("growth_profiles", out var growthSource))
            {
                growth = new GrowthProfile[growthSource.EnumerateObject().Max(static entry => int.Parse(entry.Name)) + 1];
                foreach (var entry in growthSource.EnumerateObject())
                {
                    var p = entry.Value;
                    growth[int.Parse(entry.Name)] = new() {
                        Below = new(p.GetProperty("max_hp_below").GetInt32(), p.GetProperty("attack_below").GetInt32(), p.GetProperty("defence_below").GetInt32(), p.GetProperty("hit_below").GetInt32(), p.GetProperty("evade_below").GetInt32(), p.GetProperty("max_ep_below").GetInt32(), p.GetProperty("ether_below").GetInt32(), p.GetProperty("ether_defence_below").GetInt32()),
                        Above = new(p.GetProperty("max_hp_above").GetInt32(), p.GetProperty("attack_above").GetInt32(), p.GetProperty("defence_above").GetInt32(), p.GetProperty("hit_above").GetInt32(), p.GetProperty("evade_above").GetInt32(), p.GetProperty("max_ep_above").GetInt32(), p.GetProperty("ether_above").GetInt32(), p.GetProperty("ether_defence_above").GetInt32()) };
                }
                var table = input.GetProperty("thresholds"); thresholds = new int[table.EnumerateObject().Max(static entry => int.Parse(entry.Name)) + 1];
                foreach (var entry in table.EnumerateObject()) thresholds[int.Parse(entry.Name)] = entry.Value.GetInt32();
            }
            if (input.TryGetProperty("ap_thresholds", out var apSource))
            {
                ap = new int[11][]; foreach (var entry in apSource.EnumerateObject()) ap[int.Parse(entry.Name)] = entry.Value.Deserialize<int[]>()!;
            }
            if (input.TryGetProperty("unlock_profiles", out var unlockSource))
                foreach (var entry in unlockSource.EnumerateObject()) unlocks[int.Parse(entry.Name)] = entry.Value.Deserialize<UnlockProfile>(options);
            var results = new BattleRewards { GrowthProfiles = growth, Thresholds = thresholds, ApThresholds = ap, UnlockProfiles = unlocks }; battle.Rewards = results;
            foreach (var field in input.EnumerateObject())
            {
                string name = string.Concat(field.Name.Split('_').Select(static word => char.ToUpperInvariant(word[0]) + word[1..]));
                if (typeof(BattleRewards).GetField(name) is { } target && target.FieldType.IsPrimitive)
                    target.SetValue(results, target.FieldType == typeof(bool) ? (object)field.Value.GetBoolean() : target.FieldType == typeof(uint) ? (object)field.Value.GetUInt32() : field.Value.GetInt32());
            }
            // Bit 0x4000 of [8005a39c]+22b6 is campaign state (field fe d1), not an installed battle rule.
            if (input.TryGetProperty("advanced_deathblows", out var advancedDeathblows)) world.AdvancedDeathblows = advancedDeathblows.GetBoolean();
            if (kind == "drops" && source.TryGetProperty("battle_slots", out var scratchSlots))
                foreach (var entry in scratchSlots.EnumerateObject())
                    if (int.Parse(entry.Name) < 3 && entry.Value.TryGetProperty("filled", out var filled) && !filled.GetBoolean() && (entry.Value.GetProperty("status32").GetInt32() & 0x800) != 0)
                        // Retail probes all three scratch slots. Compile unused-slot flags into the reward policy,
                        // rather than inventing a live character or a second character-stat record for that slot.
                        results.TraderCard = true;
            if (input.TryGetProperty("gains", out var gains))
                foreach (var entry in gains.EnumerateObject()) results.Gains[int.Parse(entry.Name)] = entry.Value.Deserialize<ExperienceAward>(options);
            if (input.TryGetProperty("drops", out var drops))
                foreach (var entry in drops.EnumerateObject()) results.Drops[int.Parse(entry.Name)] = new(entry.Value.GetProperty("class").GetInt32(), entry.Value.GetProperty("item").GetInt32(), 0);
            if (source.TryGetProperty("inventory_slots", out var slots))
            {
                world.Inventory.Categories = new ItemStack[slots.EnumerateObject().Max(static entry => int.Parse(entry.Name)) + 1][];
                foreach (var category in slots.EnumerateObject())
                {
                    var bank = new ItemStack[category.Value.GetArrayLength()]; world.Inventory.Categories[int.Parse(category.Name)] = bank;
                    int index = 0; foreach (var item in category.Value.EnumerateArray())
                    {
                        int encoded = item.GetInt32();
                        if (encoded >= 0) bank[index] = new() { Item = encoded & 255, Quantity = source.GetProperty("inventory").GetProperty(encoded.ToString()).GetInt32() };
                        index++;
                    }
                }
            }
            var operation = kind switch { "awards" => CombatOperation.AwardResults, "levels" => CombatOperation.ApplyLevels, "drops" => CombatOperation.RollDrops, "ap" => CombatOperation.ApplyApLevels, "unlocks" => CombatOperation.ApplyUnlocks, _ => CombatOperation.DeliverResults };
            var command = new CombatCommand(operation, Categories: new[] { 1, 2, 0, 3, 4 });
            var result = executor.ExecuteImmediate(world, command); if (!result.Succeeded) throw new Exception(test.GetProperty("name").GetString() + ": " + result.Error);
            foreach (var expected in test.GetProperty("expected").EnumerateArray())
            {
                var path = expected.GetProperty("path"); string section = path[0].GetString()!; object actual;
                if (section == "random_seed") actual = world.RandomSeed;
                else if (section == "gold") actual = world.Gold;
                else if (section is "actors" or "battle_slots")
                {
                    int index = int.Parse(path[1].GetString()!); var actor = section == "actors" ? world.Roster.Get(index) : battle[index].Character;
                    string key = path[2].GetString()!; string name = string.Concat(key.Split('_').Select(static word => char.ToUpperInvariant(word[0]) + word[1..]));
                    if (key.StartsWith("gear.", StringComparison.Ordinal)) { string member = string.Concat(key[5..].Split('_').Select(static word => char.ToUpperInvariant(word[0]) + word[1..])); actual = typeof(GearState).GetField(member)!.GetValue(actor.Gear)!; }
                    else actual = key.StartsWith("proficiency_", StringComparison.Ordinal) ? actor.Proficiency[int.Parse(key[12..])] : typeof(CharacterState).GetField(name) is { } field ? field.GetValue(actor)! : typeof(CharacterState).GetProperty(name)!.GetValue(actor)!;
                }
                else if (section == "inventory_slots")
                {
                    int category = int.Parse(path[1].GetString()!); var item = world.Inventory.Categories[category][int.Parse(path[2].GetString()!)]; actual = item.Item == 0 ? -1 : category * 256 + item.Item;
                }
                else if (section == "inventory")
                {
                    int encoded = int.Parse(path[1].GetString()!); int quantity = 0;
                    foreach (var item in world.Inventory.Categories[encoded / 256]) if (item.Item == encoded % 256) { quantity = item.Quantity; break; }
                    actual = quantity;
                }
                else if (path[2].GetString() == "gains")
                {
                    var gain = results.Gains[int.Parse(path[3].GetString()!)]; actual = path[4].GetString() == "physical" ? gain.Physical : gain.Ether;
                }
                else if (path[2].GetString() == "drops")
                {
                    var drop = results.Drops[int.Parse(path[3].GetString()!)]; actual = path[4].GetString() == "class" ? drop.Class : drop.Item;
                }
                else if (path[2].GetString() == "unlocks")
                {
                    var notice = results.Unlocks[int.Parse(path[3].GetString()!)]; actual = path[4].GetString() == "physical" ? notice.Physical : notice.Ether;
                }
                else
                {
                    string name = string.Concat(path[2].GetString()!.Split('_').Select(static word => char.ToUpperInvariant(word[0]) + word[1..]));
                    actual = typeof(BattleRewards).GetField(name)!.GetValue(results)!;
                }
                var value = expected.GetProperty("value");
                bool matches = value.ValueKind is JsonValueKind.True or JsonValueKind.False ? Convert.ToBoolean(actual) == value.GetBoolean() : Convert.ToInt64(actual) == value.GetInt64();
                if (!matches) throw new Exception($"{test.GetProperty("name").GetString()} {path}: expected {value}, actual {actual}.");
                assertions++;
            }
            cases++;
        }
        if (cases != 701) throw new Exception("Reward fixture coverage changed; review the typed arithmetic selection.");
        Console.WriteLine($"XENO_TYPED_REWARDS_PASS cases={cases} assertions={assertions} original_exp_countup=64 remaining_lifecycle_pending=1");
    }
}
