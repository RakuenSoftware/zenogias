// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Xeno.Disc;

// Install-copy proof: copies both of the user's discs, verifies every checksum, and compares every installed entry
// with an independent sector-by-sector read of the image (a separate, deliberately plain reader, not XenoDiscImage).
// Usage: XenoDiscTests <disc1.bin|cue> <disc2.bin|cue> <scratch folder> [--reuse]   (--reuse skips the copy if present)
static class XenoDiscTests
{
    static int failures;
    static void Check(bool condition, string message)
    {
        if (condition) return;
        failures++; Console.WriteLine("FAIL " + message);
    }
    static void Throws<T>(Action action, string message) where T : Exception
    {
        try { action(); failures++; Console.WriteLine("FAIL (no exception) " + message); }
        catch (T) { }
    }

    static int Main(string[] args)
    {
        if (args.Length < 3) { Console.WriteLine("usage: XenoDiscTests disc1 disc2 scratch [--reuse]"); return 2; }
        string disc1 = Path.GetFullPath(args[0]), disc2 = Path.GetFullPath(args[1]), scratch = Path.GetFullPath(args[2]);
        string root = Path.Combine(scratch, "install");
        bool reuse = args.Contains("--reuse");

        // Wrong order is rejected before anything is written.
        Throws<InvalidDataException>(() => XenoDiscSet.Install(disc2, disc1, Path.Combine(scratch, "wrong-order")), "Disc 2 offered as Disc 1");
        Check(!Directory.Exists(Path.Combine(scratch, "wrong-order")), "wrong-order install wrote files");

        // CUE input resolves to its BIN; non-raw tracks are rejected.
        Directory.CreateDirectory(scratch);
        string cue = Path.Combine(scratch, "disc1.cue"), badCue = Path.Combine(scratch, "bad.cue");
        File.WriteAllText(cue, $"FILE \"{disc1}\" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n");
        File.WriteAllText(badCue, $"FILE \"{disc1}\" BINARY\n  TRACK 01 MODE1/2048\n    INDEX 01 00:00:00\n");
        using (var viaCue = new XenoDiscImage(cue)) Check(viaCue.Identifier == "DS01_XENOGEARS" && viaCue.Path == disc1, "CUE resolves to disc 1 BIN");
        Throws<InvalidDataException>(() => new XenoDiscImage(badCue).Dispose(), "MODE1/2048 CUE");
        string relativeCue = Path.Combine(Path.GetDirectoryName(disc1)!, "disc1.cue");
        if (File.Exists(relativeCue)) using (var viaRelative = new XenoDiscImage(relativeCue)) Check(viaRelative.Identifier == "DS01_XENOGEARS", "user's own disc1.cue opens");

        var clock = Stopwatch.StartNew();
        if (!(reuse && XenoDiscSet.IsInstalled(root)))
        {
            long lastReport = 0;
            XenoDiscSet.Install(cue, disc2, root, progress =>
            {
                if (progress.Done - lastReport > 256L << 20 || progress.Done < lastReport) { lastReport = progress.Done; Console.WriteLine($"  disc {progress.Disc} {progress.Phase} {progress.Done >> 20}/{progress.Total >> 20} MiB"); }
            });
            Console.WriteLine($"install (copy both discs + SHA-256 verify) took {clock.Elapsed.TotalSeconds:F1} s");
        }
        long installedBytes = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        int installedFiles = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Count();
        Console.WriteLine($"installed {installedFiles} files, {installedBytes} bytes under {root}");

        clock.Restart();
        using (var set = XenoDiscSet.Open(root, XenoDiscVerification.Hashes)) Console.WriteLine($"full SHA-256 verify of both discs: {clock.Elapsed.TotalSeconds:F1} s");

        string[] images = [disc1, disc2];
        for (int disc = 1; disc <= 2; disc++) CompareWithImage(disc, images[disc - 1], XenoDiscSet.DiscFolder(root, disc));

        TamperChecks(root);
        SetChecks(root);

        Console.WriteLine(failures == 0 ? "XenoDiscTests: all checks passed" : $"XenoDiscTests: {failures} failures");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Plain reference: entry bytes straight from the image, user data of each 2352-byte sector.</summary>
    static void CompareWithImage(int disc, string imagePath, string folder)
    {
        using var image = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        long sectorsOnImage = image.Length / 2352;
        byte[] Sector(long number) { var raw = new byte[2352]; image.Position = number * 2352; image.ReadExactly(raw); return raw; }
        byte[] UserData(long sector, int size)
        {
            var result = new byte[size];
            for (int at = 0; at < size; at += 2048) Array.Copy(Sector(sector + at / 2048), 24, result, at, Math.Min(2048, size - at));
            return result;
        }
        var table = UserData(24, 32768);
        var entries = new List<(int Sector, int Size)>();
        for (int at = 0; at + 7 <= table.Length; at += 7) entries.Add((table[at] | table[at + 1] << 8 | table[at + 2] << 16, BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(at + 3))));
        var dirs = UserData(40, 122);
        int movieStart = BinaryPrimitives.ReadInt16LittleEndian(dirs.AsSpan(25 * 2));
        int movieCount = -entries[movieStart - 1].Size;   // directory record before the first movie: -(entries in the directory)

        using var installed = XenoDisc.OpenInstalled(folder, XenoDiscVerification.None);
        Check(installed.Entries.SequenceEqual(entries), $"disc {disc} installed file table equals image table");

        // Every form-2 or real-time sector on the image, and which entries hold them.
        var owner = new Dictionary<long, int>();
        int empty = 0, negative = 0, data = 0, streams = 0, duplicate = 0;
        var seen = new Dictionary<(int, int), int>();
        long dataBytes = 0, streamBytes = 0;
        var streamLines = new List<string>();
        for (int index = 0; index < entries.Count; index++)
        {
            var (sector, size) = entries[index];
            if (size < 0) negative++;
            if (size <= 0 || sector is 0 or 0xffffff) { empty++; Check(installed.File(index).Length == 0, $"disc {disc} empty entry {index} reads empty"); continue; }
            if (!seen.TryAdd((sector, size), index)) duplicate++;
            bool realTime = (Sector(sector)[18] & 0x40) != 0;
            Check(installed.IsStream(index) == realTime, $"disc {disc} entry {index} stream classification");
            if (realTime)
            {
                streams++;
                Check(size % 2336 == 0, $"disc {disc} stream {index} size {size} multiple of 2336");
                int count = size / 2336;
                image.Position = (long)sector * 2352; var expected = new byte[count * 2352]; image.ReadExactly(expected);
                var actual = installed.RawStream(index);
                Check(actual.AsSpan().SequenceEqual(expected), $"disc {disc} stream {index} raw sectors equal image");
                Check(index >= movieStart && index < movieStart + movieCount, $"disc {disc} stream {index} lies in movie directory 25 ({movieStart}..{movieStart + movieCount - 1})");
                int audio = 0;
                for (int at = 0; at < count; at++) if ((expected[at * 2352 + 18] & 0x24) == 0x24) audio++;
                streamLines.Add($"{index}@{sector}+{count}s(xa-audio {audio})");
                for (long at = 0; at < count; at++) owner[sector + at] = index;
                streamBytes += actual.Length;
                Check(Throws(() => installed.File(index)), $"disc {disc} File() on stream {index} throws");
            }
            else
            {
                data++;
                var actual = installed.File(index);
                Check(actual.AsSpan().SequenceEqual(UserData(sector, size)), $"disc {disc} entry {index} equals image");
                for (long at = 0; at < (size + 2047) / 2048; at++) owner.TryAdd(sector + at, index);
                dataBytes += actual.Length;
            }
        }
        // Any XA (form-2) or real-time sector outside the stream entries?
        var stray = new List<string>();
        for (long sector = 0; sector < sectorsOnImage; sector++)
        {
            image.Position = sector * 2352 + 18; int submode = image.ReadByte();
            if ((submode & 0x60) == 0) continue;
            if (!owner.TryGetValue(sector, out int index) || !installed.IsStream(index)) stray.Add($"{sector}:{submode:x2}{(owner.TryGetValue(sector, out int o) ? $" in data entry {o}" : " outside the table")}");
        }
        Check(stray.All(s => s.EndsWith("outside the table")), $"disc {disc} form-2/real-time sectors inside data entries: {string.Join(", ", stray.Where(s => !s.EndsWith("outside the table")).Take(10))}");
        Check(streams == movieCount, $"disc {disc} streams {streams} == movie directory count {movieCount}");
        var exe = installed.Executable();
        Check(exe.AsSpan(0, 8).SequenceEqual("PS-X EXE"u8), $"disc {disc} executable header");
        Console.WriteLine($"disc {disc}: {entries.Count} table records; {data} data entries ({dataBytes} bytes), {streams} stream entries ({streamBytes} raw bytes), {empty} empty ({negative} directory records), {duplicate} duplicate (sector,size); executable {exe.Length} bytes sha256 {Convert.ToHexStringLower(SHA256.HashData(exe))[..16]}");
        Console.WriteLine($"disc {disc}: movie directory 25 = entries {movieStart}..{movieStart + movieCount - 1}; streams {string.Join(" ", streamLines)}");
        Console.WriteLine($"disc {disc}: form-2/real-time sectors outside the stream entries: {(stray.Count == 0 ? "none" : string.Join(", ", stray))}");
    }

    static bool Throws(Action action) { try { action(); return false; } catch (InvalidDataException) { return true; } }

    static void TamperChecks(string root)
    {
        string folder = XenoDiscSet.DiscFolder(root, 1);
        using var install = new XenoDiscInstall(folder, XenoDiscVerification.None);
        var (name, (bytes, _)) = install.Files.Where(file => file.Value.Bytes > 0).OrderBy(file => file.Value.Bytes).First();
        string path = Path.Combine(folder, name);
        var original = File.ReadAllBytes(path);
        // An install opened without the up-front pass (the game's start) still rejects the file when it is read.
        int entry = name.StartsWith("files/", StringComparison.Ordinal) ? int.Parse(name.AsSpan(6, 5)) : -1;
        bool ReadFails() { using var opened = new XenoDiscInstall(folder, XenoDiscVerification.None); return Throws(() => _ = entry < 0 ? opened.Executable() : name.EndsWith(".str", StringComparison.Ordinal) ? opened.RawStream(entry) : opened.File(entry)); }
        try
        {
            var changed = (byte[])original.Clone(); changed[0] ^= 0xff; File.WriteAllBytes(path, changed);
            new XenoDiscInstall(folder, XenoDiscVerification.Sizes).Dispose();
            Check(Throws(() => new XenoDiscInstall(folder, XenoDiscVerification.Hashes)), $"changed byte in {name} fails the hash check");
            File.WriteAllBytes(path, original.AsSpan(0, original.Length - 1).ToArray());
            Check(Throws(() => new XenoDiscInstall(folder, XenoDiscVerification.Sizes)), $"truncated {name} fails the size check");
            Check(ReadFails(), $"truncated {name} fails its read");
            File.Delete(path);
            Check(Throws(() => new XenoDiscInstall(folder, XenoDiscVerification.Sizes)), $"missing {name} fails the size check");
            Check(ReadFails(), $"missing {name} fails its read");
        }
        finally { File.WriteAllBytes(path, original); }
        new XenoDiscInstall(folder, XenoDiscVerification.Hashes).Dispose();
        Console.WriteLine($"tamper checks on {name} ({bytes} bytes): hash, size and missing-file detection, up front and on read");
    }

    static void SetChecks(string root)
    {
        using var set = XenoDiscSet.Open(root, XenoDiscVerification.Sizes, cacheLimit: 8L << 20);
        Check(set.Disc(1).DiscNumber == 1 && set.Disc(2).DiscNumber == 2, "set disc numbers");
        // Field archives (directory 4) hold LZSS components at the offsets in their header; unpack, cache, read from many threads.
        int Component(int archive) => BinaryPrimitives.ReadInt32LittleEndian(set.File(1, archive));
        int index = set.Disc(1).Directories[XenoDisc.FileTableDirectory] + 182;
        var reference = XenoDisc.Unpack(set.File(1, index).AsSpan(Component(index)));
        var first = set.Unpacked(1, index, Component(index));
        Check(first.Span.SequenceEqual(reference), "unpacked equals direct unpack");
        Check(set.Unpacked(1, index, Component(index)).Equals(first), "second Unpacked call is served from the cache");
        var dataEntries = Enumerable.Range(0, set.Disc(2).Entries.Count).Where(i => !XenoDisc.IsEmpty(set.Disc(2).Entries[i]) && !set.Disc(2).IsStream(i)).Take(400).ToArray();
        var hashes = dataEntries.ToDictionary(i => i, i => Convert.ToHexStringLower(SHA256.HashData(set.File(2, i))));
        int directory = set.Disc(1).Directories[XenoDisc.FileTableDirectory];
        var archives = Enumerable.Range(0, 60).Select(field => directory + 182 + field * 2)
            .Where(archive => set.File(1, archive).Length >= 4 && Component(archive) > 0 && Component(archive) < set.File(1, archive).Length && Throws(() => XenoDisc.Unpack(set.File(1, archive).AsSpan(Component(archive)))) == false)
            .ToDictionary(archive => archive, archive => XenoDisc.Unpack(set.File(1, archive).AsSpan(Component(archive))));
        int mismatches = 0;
        Parallel.ForEach(Enumerable.Range(0, 16), worker =>
        {
            foreach (int i in dataEntries.Skip(worker * 7 % 50))
            {
                if (Convert.ToHexStringLower(SHA256.HashData(set.File(2, i))) != hashes[i]) System.Threading.Interlocked.Increment(ref mismatches);
            }
            foreach (var (archive, unpacked) in archives)
                if (!set.Unpacked(1, archive, Component(archive)).Span.SequenceEqual(unpacked)) System.Threading.Interlocked.Increment(ref mismatches);
        });
        Check(mismatches == 0, $"concurrent reads: {mismatches} mismatches");
        Console.WriteLine($"set checks: cache limit {set.CacheLimit} bytes, 16 threads x ({dataEntries.Length} reads + {archives.Count} cached field components), unpacked field archive {reference.Length} bytes");
    }
}
