// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// Runs the typed level-up path itself (<see cref="CombatOperation.ApplyLevels"/> on a campaign loaded from a card, inside a
/// disc encounter) on the cases tests/battlevm/retail_level_growth_typed.py ran through retail Result 801e308c, and compares
/// every record field the original writes (+3c/+40 experience, +44/+48 remaining, +62/+63 levels, +4e max HP, +52 max EP,
/// +58 +59 +5e +5f physical stats, +5b +5c Ether stats) and the random seed (8005a1fc).
/// Args: --level-growth-cases=CASES.json --disc-image=IMG --damage-card=CARD
/// </summary>
internal static class LevelGrowthCases
{
    static readonly (string Name, int Offset, int Width)[] Fields =
    [
        ("physical_exp", 0x3c, 4), ("ether_exp", 0x40, 4), ("physical_remaining", 0x44, 4), ("ether_remaining", 0x48, 4),
        ("max_hp", 0x4e, 2), ("max_ep", 0x52, 2), ("attack", 0x58, 1), ("defence", 0x59, 1), ("agility", 0x5a, 1),
        ("ether", 0x5b, 1), ("ether_defence", 0x5c, 1), ("hit", 0x5e, 1), ("evade", 0x5f, 1), ("level", 0x62, 1), ("ether_level", 0x63, 1),
    ];

    static long Read(ReadOnlySpan<byte> r, int offset, int width) => width switch { 1 => r[offset], 2 => BinaryPrimitives.ReadUInt16LittleEndian(r[offset..]), _ => BinaryPrimitives.ReadUInt32LittleEndian(r[offset..]) };

    /// <summary>New Game: the typed campaign of the disc's initial image (16/1) written back, field by field against the image.</summary>
    public static void NewGame(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var kernel = XenoNewGame.StateImage(disc); var world = XenoNewGame.Create(disc); var written = XenoSaveRecord.Write(world);
        int bad = 0;
        for (int character = 0; character < 11; character++)
        {
            int at = XenoWorld.CharacterRecords + character * XenoWorld.CharacterRecordSize;
            ReadOnlySpan<byte> k = kernel.AsSpan(at, 0xa4), w = written.AsSpan(at, 0xa4);
            var c = world.Roster.Get(character);
            Console.WriteLine($"NEW_GAME ch{character} level {c.Level}/{c.EtherLevel} hp {c.Hp}/{c.MaxHp} ep {c.Ep}/{c.MaxEp} atk {c.Attack} def {c.Defence} agi {c.Agility} eth {c.Ether} edef {c.EtherDefence} hit {c.Hit} eva {c.Evade} exp {c.PhysicalExp} remaining {c.PhysicalExpRemaining} loadout {c.CommandLoadout} | disc hp {BinaryPrimitives.ReadUInt16LittleEndian(k[0x4c..])}/{BinaryPrimitives.ReadUInt16LittleEndian(k[0x4e..])} level {k[0x62]}");
            for (int offset = 0; offset < 0xa4; offset++) if (k[offset] != w[offset]) { bad++; Console.WriteLine($"  NEW_GAME_DIFF ch{character} +{offset:x2} disc {k[offset]:x2} typed {w[offset]:x2}"); }
        }
        Console.WriteLine($"NEW_GAME_RECORDS characters 11 differing_bytes {bad}");
        var accessories = DiscMenuCatalogs.For(disc).MainMenu.Equipment.Accessories;
        for (int id = 0; id < accessories.Length; id++) if (accessories[id].Effect is 8 or 9) Console.WriteLine($"HP_ACCESSORY {id} {accessories[id].Name} effect {accessories[id].Effect} value {accessories[id].Value} ({accessories[id].Value * 5}% max HP in battle) mask {accessories[id].Mask:x}");
    }

    public static void Run(string cases, string image, string cardPath)
    {
        byte[] card = File.ReadAllBytes(cardPath), saved = new byte[XenoMemoryCard.RecordSize]; XenoMemoryCard.Unpack(card, saved);
        using var disc = XenoDisc.OpenImage(image);
        using var document = JsonDocument.Parse(File.ReadAllText(cases));
        int total = 0, failed = 0; var perField = Fields.ToDictionary(f => f.Name, _ => 0);
        foreach (var entry in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            int character = entry.GetProperty("character").GetInt32();
            byte[] input = Convert.FromHexString(entry.GetProperty("record").GetString()!), retail = Convert.FromHexString(entry.GetProperty("retail").GetString()!);
            var image2 = (byte[])saved.Clone(); input.CopyTo(image2, XenoWorld.CharacterRecords + character * XenoWorld.CharacterRecordSize);
            var world = XenoNewGame.Campaign(image2); world.RecordCarried = (byte[])image2.Clone();
            var fight = BattleEncounter.FromDisc(world, disc, 607, 3); var results = fight.State.Rewards;
            results.StandardProgression = entry.GetProperty("standard").GetBoolean();
            results.Gains[character] = new ExperienceAward { Physical = entry.GetProperty("physical").GetUInt32(), Ether = entry.GetProperty("ether").GetUInt32(), Eligible = true };
            world.RandomSeed = entry.GetProperty("seed").GetUInt32();
            var applied = fight.Commands.ExecuteImmediate(world, new CombatCommand(CombatOperation.ApplyLevels));
            uint seed = world.RandomSeed; world.EndBattle();
            if (!applied.Succeeded) throw new InvalidOperationException($"ApplyLevels failed: {applied.Error}");
            var written = XenoSaveRecord.Write(world).AsSpan(XenoWorld.CharacterRecords + character * XenoWorld.CharacterRecordSize, XenoWorld.CharacterRecordSize);
            total++; var bad = new System.Collections.Generic.List<string>();
            foreach (var (name, offset, width) in Fields)
            {
                long r = Read(retail, offset, width), t = Read(written, offset, width);
                if (r != t) { bad.Add($"{name} retail {r} typed {t}"); perField[name]++; }
            }
            uint retailSeed = entry.GetProperty("retail_seed").GetUInt32();
            if (retailSeed != seed) bad.Add($"seed retail {retailSeed:x8} typed {seed:x8}");
            if (bad.Count > 0)
            {
                failed++;
                if (failed <= 40) Console.WriteLine($"MISMATCH ch{character} {entry.GetProperty("variant").GetString()} seed {entry.GetProperty("seed").GetUInt32()} std {entry.GetProperty("standard").GetBoolean()}: {string.Join("; ", bad)}");
            }
        }
        Console.WriteLine($"LEVEL_GROWTH_TYPED cases {total} mismatches {failed} by_field {string.Join(' ', perField.Where(p => p.Value > 0).Select(p => p.Key + "=" + p.Value))}");
    }
}
