using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xeno.Disc;

namespace Xeno.Tests.BattleData;

/// <summary>
/// Battle data decoded from the disc. encounter --disc=IMAGE --out=DIR F.B:FIGHTERS ... writes the encounter source
/// BattleEncounter reads (FIGHTERS: character/gear[/m] joined by '+', e.g. 70.15:0/0/m+3/4/m).
/// records --disc=IMAGE: decodes every record of every attack bank (on foot and mounted) and counts the reasons.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        string Option(string name, string fallback) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? fallback;
        string image = Option("--disc", "/home/virant/dev/wol/xeno/disc1.bin");
        var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        using var disc = XenoDisc.OpenImage(image);
        switch (positional.FirstOrDefault())
        {
            case "encounter":
            {
                string output = Option("--out", "."); System.IO.Directory.CreateDirectory(output);
                foreach (string spec in positional.Skip(1))
                {
                    var (battle, party) = (spec.Split(':')[0], spec.Split(':')[1]);
                    int field = int.Parse(battle.Split('.')[0], CultureInfo.InvariantCulture), formation = int.Parse(battle.Split('.')[1], CultureInfo.InvariantCulture);
                    var fighters = party.Split('+').Select(item => item.Split('/')).Select(parts => new BattleFighter(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture), parts.Length > 2 && parts[2] == "m")).ToList();
                    var started = DateTime.UtcNow;
                    using var document = BattleEncounterSource.Build(disc, field, formation, fighters);
                    using (var stream = System.IO.File.Create(System.IO.Path.Combine(output, battle + ".json"))) using (var w = new System.Text.Json.Utf8JsonWriter(stream)) document.WriteTo(w);
                    var root = document.RootElement;
                    Console.WriteLine($"BATTLEDATA_ENCOUNTER battle={battle} enemies={root.GetProperty("enemies").GetArrayLength()} kits={root.GetProperty("party_attacks").GetArrayLength()} enemy_records={root.GetProperty("enemy_attacks").GetArrayLength()} ms={(DateTime.UtcNow - started).TotalMilliseconds:0}");
                }
                return 0;
            }
            case "records":
            {
                var bank = new BattleBank(disc); var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal); int decoded = 0, total = 0;
                void Count(byte[] records, bool mounted)
                {
                    for (int index = 0; index + BattleAttackRecord.Size <= records.Length; index += BattleAttackRecord.Size)
                    {
                        total++; if (BattleAttackRecord.Decode(records.AsSpan(index, BattleAttackRecord.Size), mounted, out var reason) != null) decoded++; else { string key = System.Text.RegularExpressions.Regex.Replace(reason!, "kind [0-9]+", "kind N"); reasons[key] = reasons.GetValueOrDefault(key) + 1; }
                    }
                }
                Count(bank.CommonAttacks, false); Count(bank.CommonAttacks, true);
                for (int character = 0; character < 11; character++) Count(bank.CharacterAttacks(character), false);
                int gears = 0; for (int gear = 0; ; gear++) { try { Count(bank.GearAttacks(gear), true); gears++; } catch (System.IO.InvalidDataException) { break; } }
                Console.WriteLine($"BATTLEDATA_RECORDS disc={disc.DiscNumber} records={total} decoded={decoded} refused={total - decoded} gear_banks={gears}");
                foreach (var (reason, count) in reasons) Console.WriteLine($"  {count,5} {reason}");
                return 0;
            }
            default: Console.Error.WriteLine("modes: encounter, records"); return 2;
        }
    }
}
