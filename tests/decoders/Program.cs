using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xeno.Disc;

namespace Xeno.Decoders.Tests;

public static partial class Program
{
    public static int Main(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("usage: scan <disc.bin> [sprites|rigs|text|all] | dump-sprite <disc.bin> <source> <out-dir> | dump-rig <disc.bin> <resource> <out> | dump-text <disc.bin> <field> <out>"); return 2; }
        using var disc = XenoDisc.OpenImage(args[1]);
        switch (args[0])
        {
            case "scan":
                string what = args.Length > 2 ? args[2] : "all";
                int failures = 0;
                if (what is "sprites" or "all") failures += ScanSprites(disc);
                if (what is "rigs" or "all") failures += ScanRigs(disc);
                if (what is "text" or "all") failures += ScanText(disc);
                return 0;
            case "dump-sprite": DumpSprite(disc, args[2], args[3]); return 0;
            case "dump-rig": DumpRig(disc, int.Parse(args[2]), args[3]); return 0;
            case "dump-text": DumpText(disc, int.Parse(args[2]), args[3]); return 0;
            default: Console.Error.WriteLine("unknown command"); return 2;
        }
    }

    /// <summary>Field archive slots: directory 4 from entry 182, two entries per field, below the special-animation family (entry
    /// 0x778). Scan tool only; <see cref="HasArchive"/> tells a field archive from an empty or stub slot.</summary>
    public static int FieldCount(XenoDisc disc) => (0x778 - 182) / 2;

    /// <summary>A slot holds a field archive when its header (sections up to 0x150) fits and every section offset lies inside it.</summary>
    public static bool HasArchive(byte[] archive)
    {
        if (archive.Length < 0x150) return false;
        for (int offset = 0x130; offset < 0x150; offset += 4) if (BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(offset)) >= archive.Length) return false;
        return true;
    }

    /// <summary>TEMPORARY until lane fieldvm's FieldArchive lands: field archive section at header offset (LZSS packed).</summary>
    public static byte[] FieldSection(byte[] archive, int headerOffset) => XenoDisc.Unpack(archive.AsSpan((int)BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(headerOffset))));

    /// <summary>The members of a u32-count, u32-offset container.</summary>
    public static (int Start, int End)[] Members(byte[] data)
    {
        if (data.Length < 4) throw new InvalidDataException($"Container of {data.Length} bytes has no count.");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (count > 4096 || 4 + count * 4 > data.Length) throw new InvalidDataException("Invalid container.");
        var offsets = new int[count + 1];
        for (int index = 0; index < count; index++) offsets[index] = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4 + index * 4));
        offsets[count] = data.Length;
        var result = new (int, int)[count];
        for (int index = 0; index < count; index++) result[index] = (offsets[index], offsets[index + 1]);
        return result;
    }

    public sealed record SpriteSource(string Name, string Kind, Func<byte[]> Data, SpriteHost Host, Func<SpriteSheet>? Sheet = null);

    /// <summary>Every sprite bank the disc's loaders address (see HANDOFF.md for the retail addresses).</summary>
    public static IEnumerable<SpriteSource> SpriteSources(XenoDisc disc, Dictionary<int, VramWords>? vramCache = null)
    {
        // Party on-foot drawings: directory 4, identity + 5 one-based (0x8001ad4c / 0x8008a7dc), packed.
        for (int identity = 0; identity < 12; identity++) { int id = identity; yield return new($"party-{id}", "field-party", () => XenoDisc.Unpack(disc.DirectoryFile(4, id + 3)), SpriteHost.Field); }
        // Field Gear drawings: directory 4, Gear + 0x13, packed; the next file family starts where a file is no bank.
        for (int gear = 0; gear < 64; gear++)
        {
            byte[] raw = disc.DirectoryFile(4, gear + 0x13); byte[] bank;
            try { bank = XenoDisc.Unpack(raw); _ = new SpriteBank(bank); } catch { break; }
            int id = gear; yield return new($"gear-{id}", "field-gear", () => XenoDisc.Unpack(disc.DirectoryFile(4, id + 0x13)), SpriteHost.Field);
        }
        // Special animations (fe 4c/4d resource): directory 4, 0x778 + resource, raw.
        for (int resource = 0; 0x778 + resource < 0x7fb; resource++)
        {
            int id = resource; byte[] raw = disc.DirectoryFile(4, 0x778 + id);
            if (raw.Length == 0) continue;
            yield return new($"special-{id}", "field-special", () => disc.DirectoryFile(4, 0x778 + id), SpriteHost.Field);
        }
        // Field archive sprite banks: section 0x13c, origin (s16 x, y) per bank at archive offset bank*8.
        int fields = FieldCount(disc);
        for (int field = 0; field < fields; field++)
        {
            byte[] archive = disc.Field(field);
            if (!HasArchive(archive)) continue;
            byte[] banks = []; (int Start, int End)[] members = []; Exception? failure = null;
            try { banks = FieldSection(archive, 0x13c); members = banks.Length == 0 ? [] : Members(banks); }
            catch (Exception error) { failure = error; }
            if (failure != null) { int f0 = field; var thrown = failure; yield return new($"field-{f0}", "field-archive", () => throw thrown, SpriteHost.Field); continue; }
            for (int bank = 0; bank < members.Length; bank++)
            {
                int f = field, b = bank; var (start, end) = members[bank];
                var origin = (BinaryPrimitives.ReadInt16LittleEndian(archive.AsSpan(b * 8)), BinaryPrimitives.ReadInt16LittleEndian(archive.AsSpan(b * 8 + 2)));
                yield return new($"field-{f}-{b}", "field-archive", () => banks[start..end], SpriteHost.Field, () =>
                {
                    VramWords? vram = null;
                    if (vramCache == null || !vramCache.TryGetValue(f, out vram)) { vram = FieldVramAdapter.Load(disc, f); if (vramCache != null) { vramCache.Clear(); vramCache[f] = vram; } }
                    return new SpriteSheet(vram!, origin);
                });
            }
        }
        // Battle party drawings: directory 45, files 1,2,4,3,5..11 (Noah battleSpriteLoader), raw.
        foreach (int file in new[] { 1, 2, 4, 3, 5, 6, 7, 8, 9, 10, 11 })
        {
            int id = file; yield return new($"battle-party-file{id}", "battle-party", () => disc.DirectoryFile(45, id - 2), SpriteHost.Battle);
        }
        // World map drawings: directory 0x24 file 0 (Fei), 1..10 (party), Gear + 0x11.
        for (int number = 0; number <= 10; number++)
        {
            int id = number; if (disc.DirectoryFile(0x24, id).Length == 0) continue;
            yield return new($"worldmap-{id}", "worldmap", () => disc.DirectoryFile(0x24, id), SpriteHost.Battle);
        }
        for (int gear = 0; gear <= 35 - 0x13; gear++)
        {
            int id = gear; if (disc.DirectoryFile(0x24, id + 0x11).Length == 0) continue;
            yield return new($"worldmap-gear-{id}", "worldmap-gear", () => disc.DirectoryFile(0x24, id + 0x11), SpriteHost.Battle);
        }
    }

    /// <summary>Failure reasons grouped by feature: numbers and offsets removed.</summary>
    public static string Feature(Exception error) => FeatureRegex().Replace(error.Message, match => match.Groups[1].Success ? match.Value : "#");
    [GeneratedRegex(@"((?:opcode|command|control|kind|op) 0x[0-9a-f]+)|0x[0-9a-f]+|\b\d+\b|\(bank offset [^)]*\)|following [0-9a-f]+")]
    private static partial Regex FeatureRegex();

    static int ScanSprites(XenoDisc disc)
    {
        var bankFailures = new Dictionary<string, int>(); var frameFailures = new Dictionary<string, int>(); var clipFailures = new Dictionary<string, int>();
        var perKind = new SortedDictionary<string, int[]>(); // banks, banks failed, frames, frames failed, clips, clips failed, children
        var cache = new Dictionary<int, VramWords>();
        foreach (var source in SpriteSources(disc, cache))
        {
            if (!perKind.TryGetValue(source.Kind, out var counts)) perKind[source.Kind] = counts = new int[7];
            counts[0]++;
            SpriteBank bank;
            try { bank = new SpriteBank(source.Data()); }
            catch (Exception error) { counts[1]++; Add(bankFailures, $"{source.Kind}: {Feature(error)}", source.Name); continue; }
            SpriteSheet? sheet = null;
            if (bank.SheetPictures)
            {
                try { sheet = source.Sheet?.Invoke(); } catch (Exception error) { counts[1]++; Add(bankFailures, $"{source.Kind}: VRAM: {Feature(error)}", source.Name); continue; }
            }
            for (int frame = 1; frame <= bank.FrameCount; frame++)
            {
                counts[2]++;
                for (int variant = 0; variant <= (bank.SheetPictures ? 0 : bank.PaletteVariants); variant++)
                {
                    try { bank.Frame(frame, sheet, variant); }
                    catch (Exception error) { counts[3]++; Add(frameFailures, $"{source.Kind}: {Feature(error)}", $"{source.Name}/{frame}"); break; }
                }
            }
            var animations = new SpriteAnimations(bank, source.Host); var children = new List<SpriteModelChild>();
            for (int animation = 0; animation < bank.AnimationCount; animation++)
                for (int direction = 0; direction < SpriteAnimations.Views; direction++)
                {
                    counts[4]++;
                    try { animations.Decode(animation, direction, children); }
                    catch (Exception error) { counts[5]++; Add(clipFailures, $"{source.Kind}: {Feature(error)}", $"{source.Name}/{animation}.{direction}"); }
                }
            counts[6] += children.Count;
        }
        Console.WriteLine("SPRITES kind: banks (failed) frames (failed) clips (failed) modeled-children");
        int[] total = new int[7];
        foreach (var (kind, counts) in perKind) { Console.WriteLine($"  {kind,-14} {counts[0],5} ({counts[1]}) {counts[2],6} ({counts[3]}) {counts[4],6} ({counts[5]}) {counts[6]}"); for (int i = 0; i < 7; i++) total[i] += counts[i]; }
        Console.WriteLine($"  {"TOTAL",-14} {total[0],5} ({total[1]}) {total[2],6} ({total[3]}) {total[4],6} ({total[5]}) {total[6]}");
        Report("bank failures", bankFailures); Report("frame failures", frameFailures); Report("clip failures", clipFailures);
        return total[1] + total[3] + total[5];
    }

    static readonly Dictionary<string, List<string>> Examples = new();
    static void Add(Dictionary<string, int> counts, string feature, string example)
    {
        counts[feature] = counts.GetValueOrDefault(feature) + 1;
        if (!Examples.TryGetValue(feature, out var list)) Examples[feature] = list = new();
        if (list.Count < 4) list.Add(example);
    }
    static void Report(string title, Dictionary<string, int> counts)
    {
        Console.WriteLine($"{title}: {counts.Values.Sum()}");
        foreach (var (feature, count) in counts.OrderByDescending(item => item.Value)) Console.WriteLine($"  {count,6}  {feature}   e.g. {string.Join(", ", Examples[feature])}");
    }
}
