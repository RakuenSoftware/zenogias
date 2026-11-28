// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using Xeno.Disc;

namespace Xeno.Battle;

/// <summary>A sprite bank whose animation programs run on the battle effect VM.</summary>
public sealed record EffectBank(string Name, SpriteBank Bank)
{
    /// <summary>Every animation header of the bank (section 1: u16 count & 3f, u16 offsets).</summary>
    public IEnumerable<int> Headers() { for (int animation = 0; animation < Bank.AnimationCount; animation++) yield return Bank.AnimationHeader(animation); }
}

/// <summary>
/// Where the battle effect programs live: the sprite banks the battle loads and runs on 800c11cc.
/// <list type="bullet">
/// <item>party battle sprites: directory 45, the loader table's first file per character (<see cref="BattleSprites"/>);</item>
/// <item>party attack bundles: directory 45 file (loader table entry + 17): the
/// file 801e95bc + 8n + 4 names (a sprite bank whose five sections end with its seds and wds), which 800ba568 / 800b8b48 load at turn start and 800b9a48 installs as the sprite's
/// alternate set;</item>
/// <item>enemy sprites: directory 13 file 2s+1, each on-foot roster entry's control offset (<see cref="EnemySpriteRoster"/>);</item>
/// <item>the common effect bank: directory 44 file 0 (bd spawns its animations);</item>
/// <item>ability effects: directory 14 file 2a + 20h (setCurrentDirectory(0ch, 2), readFile(22h + 2a));</item>
/// <item>Gear auxiliary effect bundles: directory 42 file n, part 0 of part 1 (a Gear effect record with its auxiliary
/// flag, +12h, draws from the bundle its rig names).</item>
/// </list>
/// </summary>
public static class BattleEffectBanks
{
    public const int PartyDirectory = 45, EnemyDirectory = 13, CommonDirectory = 44, AbilityDirectory = 14, GearBundleDirectory = 42;
    private static readonly int[] PartyFiles = [1, 2, 4, 3, 5, 6, 7, 8, 9, 10, 11];

    /// <summary>The files of a directory: up to the next directory start above its own (the table is not in disc order:
    /// directory 14 starts after 32..35, so the next entry in the table is no bound).</summary>
    public static int DirectorySize(XenoDisc disc, int directory)
    {
        int start = disc.Directories[directory], end = int.MaxValue;
        if (start < 0) throw new System.ArgumentException($"Directory {directory} is not on the disc.");
        foreach (int other in disc.Directories) if (other > start && other < end) end = other;
        return end == int.MaxValue ? throw new System.ArgumentException($"Directory {directory} is the last one; its size is not bounded by the table.") : end - start;
    }

    /// <summary>The directory 45 file number of a character's attack bundle (the loader table entry + 17).</summary>
    public static int PartyAttackFile(int character) => PartyFiles[character] + 15;

    public static SpriteBank PartyAttacks(XenoDisc disc, int character)
    {
        var data = disc.DirectoryFile(PartyDirectory, PartyAttackFile(character));
        int parts = ResourceContainer.Split(data).Length;
        if (parts != 5) throw new InvalidDataException($"Party attack bundle of character {character} has {parts} parts; five expected (bank sections, seds, wds).");
        return new SpriteBank(data);
    }

    public static SpriteBank Common(XenoDisc disc) => new(disc.DirectoryFile(CommonDirectory, 0));
    /// <summary>Resident battle pictures: native directory 2ch file 1 (logical index -1), a packed 1100h/1101h LoadImage
    /// list. The loader uploads it at 801e6dc8; c3 37 asks 800bf9ec to restore it after an ability overwrote VRAM.
    /// Both call 8002dde4 with all placement modes and origins zero.</summary>
    public static void UploadCommonPictures(XenoDisc disc, PsxVram vram) =>
        ModelTextures.Upload(vram, disc.DirectoryFile(CommonDirectory, -1), relocate: false);
    public static SpriteBank Ability(XenoDisc disc, int ability) => new(disc.DirectoryFile(AbilityDirectory, ability * 2 + 0x20));
    /// <summary>A battle event's choreography (801e7914): asset n of the event directory's resource file loaded at 801f9c38
    /// (801e5198..801e51d0: the directory's file 3, the engine's file 1 of directory 32), unpacked by 80032e88: a sprite bank
    /// whose programs are camera/effect controllers.</summary>
    public static SpriteBank Choreography(XenoDisc disc, int asset)
    {
        var parts = ResourceContainer.Split(disc.DirectoryFile(ChoreographyDirectory, 1));
        if ((uint)asset >= (uint)parts.Length || parts[asset].Length == 0) throw new InvalidDataException($"Battle event choreography asset {asset} lies outside the {parts.Length} parts of the event resource (801f9c38).");
        return new SpriteBank(XenoDisc.Unpack(parts[asset]));
    }
    public const int ChoreographyDirectory = 32;
    /// <summary>The battle modules 800beb04 loads at 801fc000: retail directory 0x0c file module + 2, the engine's directory 14
    /// file module (the ability banks follow at 2a + 20h).</summary>
    public const int ModuleDirectory = AbilityDirectory;
    public static SpriteBank GearBundle(XenoDisc disc, int file) => new(ResourceContainer.Split(ResourceContainer.Split(disc.DirectoryFile(GearBundleDirectory, file))[1])[0]);

    /// <summary>Every effect bank of the disc (enemy rosters of <paramref name="enemySets"/>, the sets battles load); a slot that holds no bank is reported through <paramref name="refused"/>.</summary>
    public static IEnumerable<EffectBank> All(XenoDisc disc, IEnumerable<int> enemySets, Action<string, string>? refused = null)
    {
        var banks = new List<EffectBank>();
        void Try(string name, Func<SpriteBank> load)
        {
            try { var bank = load(); if (bank.AnimationCount > 0) banks.Add(new(name, bank)); }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or IndexOutOfRangeException) { refused?.Invoke(name, error.Message); }
        }
        for (int character = 0; character < PartyFiles.Length; character++)
        {
            int c = character;
            Try($"party.{c}", () => BattleSprites.Party(disc, c));
            Try($"attacks.{c}", () => PartyAttacks(disc, c));
        }
        foreach (int set in enemySets)
        {
            EnemySpriteRoster roster;
            try { roster = EnemySpriteRoster.Load(disc, set); }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or IndexOutOfRangeException) { refused?.Invoke($"enemy.{set}", error.Message); continue; }
            foreach (var entry in roster.Entries) if (!entry.Gear) { int s = set, type = entry.Index; Try($"enemy.{s}.{type}", () => roster.Drawing(type).Bank); }
        }
        Try("common", () => Common(disc));
        int abilities = (DirectorySize(disc, AbilityDirectory) - 0x20) / 2;
        for (int ability = 0; ability < abilities; ability++) { int a = ability; Try($"ability.{a}", () => Ability(disc, a)); }
        int choreographies = ResourceContainer.Split(disc.DirectoryFile(ChoreographyDirectory, 1)).Length;
        for (int asset = 0; asset < choreographies; asset++) { int a = asset; Try($"choreography.{a}", () => Choreography(disc, a)); }
        int bundles = DirectorySize(disc, GearBundleDirectory);
        for (int file = 0; file < bundles; file++) { int f = file; Try($"gearfx.{f}", () => GearBundle(disc, f)); }
        return banks;
    }
}
