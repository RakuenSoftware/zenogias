using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Xeno.Disc;

/// <summary>Where disc bytes come from: the user's raw image during install, the installed copy at runtime.</summary>
public interface IXenoDiscSource : IDisposable
{
    string Identifier { get; }
    /// <summary>Xenogears' private file table: (sector, byte size) per index; size &lt; 0 or sector 0/0xffffff = empty.</summary>
    IReadOnlyList<(int Sector, int Size)> Entries { get; }
    /// <summary>The 61 directory start indices (disc sector 40).</summary>
    IReadOnlyList<short> Directories { get; }
    byte[] File(int index);
    /// <summary>A movie entry as whole 2352-byte raw sectors (XA sectors keep their headers).</summary>
    byte[] RawMovie(int index);
    byte[] Executable();
}

/// <summary>The one disc reader the runtime uses. Every decoder and interpreter reads original files through it.</summary>
public sealed class XenoDisc : IDisposable
{
    public const int FileTableDirectory = 4, MovieDirectory = 25, KernelDirectory = 16;
    private readonly IXenoDiscSource _source;
    public XenoDisc(IXenoDiscSource source) { _source = source; }
    public static XenoDisc OpenImage(string path) => new(new XenoDiscImage(path));
    public static XenoDisc OpenInstalled(string folder) => new(new XenoDiscInstall(folder));

    public string Identifier => _source.Identifier;
    public int DiscNumber => Identifier == "DS02_XENOGEARS" ? 2 : 1;
    public IReadOnlyList<(int Sector, int Size)> Entries => _source.Entries;
    public IReadOnlyList<short> Directories => _source.Directories;
    public byte[] File(int index) => _source.File(index);
    /// <summary>File <paramref name="number"/> of directory <paramref name="directory"/>.</summary>
    public byte[] DirectoryFile(int directory, int number) => _source.File(Directories[directory] + number);
    /// <summary>Field archive <paramref name="index"/> (directory 4, two entries per field, from entry 182).</summary>
    public byte[] Field(int index) => _source.File(Directories[FileTableDirectory] + index * 2 + 182);
    public byte[] Executable() => _source.Executable();
    public byte[] Movie(int fileNumber) => _source.RawMovie(Directories[MovieDirectory] + fileNumber - 2);
    public void Dispose() => _source.Dispose();

    /// <summary>The disc's LZSS: u32 output size, then flag bytes; set bit = 12-bit offset / 4-bit length+3 backreference.</summary>
    public static byte[] Unpack(ReadOnlySpan<byte> packed)
    {
        if (packed.Length < 4) throw new InvalidDataException("Packed data has no size header.");
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(packed);
        if (size > 16_000_000) throw new InvalidDataException("Implausible unpacked size.");
        var output = new byte[size]; int written = 0, position = 4;
        byte Next(ReadOnlySpan<byte> data, ref int at) => at < data.Length ? data[at++] : (byte)0;
        while (written < size)
        {
            byte flags = Next(packed, ref position);
            for (int bit = 0; bit < 8 && written < size; bit++)
            {
                if ((flags & (1 << bit)) != 0)
                {
                    byte low = Next(packed, ref position), high = Next(packed, ref position);
                    int offset = low + ((high & 15) << 8), length = (high >> 4) + 3;
                    if (offset == 0 || offset > written) throw new InvalidDataException("Invalid backreference in packed data.");
                    for (int index = 0; index < length && written < size; index++, written++) output[written] = output[written - offset];
                }
                else output[written++] = Next(packed, ref position);
            }
        }
        return output;
    }
}

/// <summary>A raw single-track 2352-byte BIN (or its CUE). Used only by the installer.</summary>
public sealed class XenoDiscImage : IXenoDiscSource
{
    public const int RawSector = 2352, DataOffset = 24, DataSize = 2048, XaSector = 2336;
    private readonly FileStream _stream;
    private readonly List<(int, int)> _entries = new();
    private readonly short[] _directories = new short[61];
    public string Identifier { get; }
    public IReadOnlyList<(int Sector, int Size)> Entries => _entries;
    public IReadOnlyList<short> Directories => _directories;

    public XenoDiscImage(string path)
    {
        if (path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase))
        {
            var tracks = Regex.Matches(System.IO.File.ReadAllText(path), "^\\s*FILE\\s+\"([^\"\\n]+)\"\\s+BINARY\\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            if (tracks.Count != 1) throw new InvalidDataException("Provide a single-track raw BIN/CUE disc image.");
            path = Path.Combine(Path.GetDirectoryName(path) ?? ".", tracks[0].Groups[1].Value);
        }
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            Span<byte> sync = stackalloc byte[12]; _stream.ReadExactly(sync);
            if (!sync.SequenceEqual(Convert.FromHexString("00ffffffffffffffffffff00"))) throw new InvalidDataException("A raw 2352-byte BIN is required, including XA movie sectors.");
            if (_stream.Length % RawSector != 0) throw new InvalidDataException("Truncated raw disc: size is not a multiple of 2352.");
            var id = Read(23, 32); int end = Array.IndexOf(id, (byte)0);
            Identifier = Encoding.ASCII.GetString(id, 0, end < 0 ? id.Length : end);
            if (Identifier is not ("DS01_XENOGEARS" or "DS02_XENOGEARS")) throw new InvalidDataException("This is not a recognized Xenogears disc.");
            var table = Read(24, 32768);
            for (int at = 0; at < table.Length - 6; at += 7)
                _entries.Add((table[at] | table[at + 1] << 8 | table[at + 2] << 16, BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(at + 3))));
            var directories = Read(40, 122);
            for (int index = 0; index < 61; index++) _directories[index] = BinaryPrimitives.ReadInt16LittleEndian(directories.AsSpan(index * 2));
        }
        catch { _stream.Dispose(); throw; }
    }

    /// <summary>Mode-2 form-1 user data from consecutive sectors.</summary>
    public byte[] Read(int sector, int size)
    {
        if (sector < 0 || size < 0) throw new InvalidDataException("Negative disc range.");
        var result = new byte[size]; int done = 0;
        while (done < size)
        {
            int count = Math.Min(size - done, DataSize);
            _stream.Position = (long)sector * RawSector + DataOffset;
            _stream.ReadExactly(result, done, count);
            done += count; sector++;
        }
        return result;
    }

    public byte[] File(int index)
    {
        var (sector, size) = _entries[index];
        return size < 0 || sector is 0 or 0xffffff ? [] : Read(sector, size);
    }

    public bool IsMovie(int index) => index >= _directories[XenoDisc.MovieDirectory] && index < NextDirectoryStart(XenoDisc.MovieDirectory);
    private int NextDirectoryStart(int directory)
    {
        int start = _directories[directory], next = _entries.Count;
        foreach (short other in _directories) if (other > start && other < next) next = other;
        return next;
    }

    public byte[] RawMovie(int index)
    {
        var (sector, size) = _entries[index];
        if (size <= 0 || size % XaSector != 0) throw new InvalidDataException($"Movie entry {index} has an invalid XA sector count.");
        var data = new byte[size / XaSector * RawSector];
        _stream.Position = (long)sector * RawSector; _stream.ReadExactly(data);
        if (!data.AsSpan(24, 4).SequenceEqual(Convert.FromHexString("60010180"))) throw new InvalidDataException($"Movie entry {index} is not an STR stream.");
        return data;
    }

    /// <summary>The root boot executable named by SYSTEM.CNF (ISO9660, outside the private file table).</summary>
    public byte[] Executable()
    {
        var volume = Read(16, 2048);
        if (!volume.AsSpan(0, 7).SequenceEqual("\u0001CD001\u0001"u8) || BinaryPrimitives.ReadUInt16LittleEndian(volume.AsSpan(128)) != 2048) throw new InvalidDataException("Invalid boot ISO9660 volume.");
        var root = Read((int)BinaryPrimitives.ReadUInt32LittleEndian(volume.AsSpan(158)), (int)BinaryPrimitives.ReadUInt32LittleEndian(volume.AsSpan(166)));
        var files = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        for (int offset = 0; offset < root.Length;)
        {
            int length = root[offset];
            if (length == 0) { offset = (offset / 2048 + 1) * 2048; continue; }
            if (length < 34 || offset + length > root.Length) throw new InvalidDataException("Truncated boot directory record.");
            int count = root[offset + 32];
            if (33 + count > length) throw new InvalidDataException("Truncated boot directory name.");
            if ((root[offset + 25] & 2) == 0)
                files[Encoding.ASCII.GetString(root, offset + 33, count).ToUpperInvariant()] = ((int)BinaryPrimitives.ReadUInt32LittleEndian(root.AsSpan(offset + 2)), (int)BinaryPrimitives.ReadUInt32LittleEndian(root.AsSpan(offset + 10)));
            offset += length;
        }
        if (!files.TryGetValue("SYSTEM.CNF;1", out var configuration)) throw new InvalidDataException("Missing disc boot configuration.");
        var boot = Regex.Match(Encoding.ASCII.GetString(Read(configuration.Item1, configuration.Item2)), @"(?im)^\s*BOOT\s*=\s*cdrom:\\([^\\\r\n]+)\s*$");
        if (!boot.Success || !files.TryGetValue(boot.Groups[1].Value.Trim().ToUpperInvariant(), out var executable)) throw new InvalidDataException("Missing root boot executable.");
        var raw = Read(executable.Item1, executable.Item2);
        if (raw.Length < 2048 || !raw.AsSpan(0, 8).SequenceEqual("PS-X EXE"u8) || BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(28)) > raw.Length - 2048) throw new InvalidDataException("Truncated original boot executable.");
        return raw;
    }

    public void Dispose() => _stream.Dispose();
}

/// <summary>
/// The installed copy: <c>disc.json</c> (identifier, file table, directories, SHA-256 per file) plus
/// <c>files/NNNNN.bin</c> (file-table data), <c>files/NNNNN.str</c> (movie entries as raw sectors) and
/// <c>executable.bin</c>. Install copies; it never converts.
/// </summary>
public sealed class XenoDiscInstall : IXenoDiscSource
{
    public const string IndexName = "disc.json";
    private readonly string _folder;
    private readonly List<(int, int)> _entries = new();
    private readonly short[] _directories;
    public string Identifier { get; }
    public IReadOnlyList<(int Sector, int Size)> Entries => _entries;
    public IReadOnlyList<short> Directories => _directories;

    public XenoDiscInstall(string folder)
    {
        _folder = folder;
        using var index = JsonDocument.Parse(System.IO.File.ReadAllBytes(Path.Combine(folder, IndexName)));
        var root = index.RootElement;
        Identifier = root.GetProperty("identifier").GetString() ?? throw new InvalidDataException("Installed disc has no identifier.");
        foreach (var entry in root.GetProperty("entries").EnumerateArray()) _entries.Add((entry[0].GetInt32(), entry[1].GetInt32()));
        var directories = root.GetProperty("directories");
        _directories = new short[directories.GetArrayLength()];
        for (int at = 0; at < _directories.Length; at++) _directories[at] = directories[at].GetInt16();
    }

    public static string FileName(int index) => Path.Combine("files", $"{index:D5}.bin");
    public static string MovieName(int index) => Path.Combine("files", $"{index:D5}.str");
    public const string ExecutableName = "executable.bin";

    public byte[] File(int index)
    {
        var (sector, size) = _entries[index];
        if (size < 0 || sector is 0 or 0xffffff) return [];
        return System.IO.File.ReadAllBytes(Path.Combine(_folder, FileName(index)));
    }
    public byte[] RawMovie(int index) => System.IO.File.ReadAllBytes(Path.Combine(_folder, MovieName(index)));
    public byte[] Executable() => System.IO.File.ReadAllBytes(Path.Combine(_folder, ExecutableName));
    public void Dispose() { }

    /// <summary>Copies every file-table entry, every movie as raw sectors and the executable, recording SHA-256s.</summary>
    public static void Copy(XenoDiscImage image, string folder, Action<int, int>? progress = null)
    {
        Directory.CreateDirectory(Path.Combine(folder, "files"));
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        void Write(string name, byte[] data)
        {
            string path = Path.Combine(folder, name);
            System.IO.File.WriteAllBytes(path + ".tmp", data); System.IO.File.Move(path + ".tmp", path, true);
            hashes[name.Replace('\\', '/')] = Convert.ToHexStringLower(SHA256.HashData(data));
        }
        for (int index = 0; index < image.Entries.Count; index++)
        {
            var (sector, size) = image.Entries[index];
            if (size > 0 && sector is not (0 or 0xffffff))
                Write(image.IsMovie(index) ? MovieName(index) : FileName(index), image.IsMovie(index) ? image.RawMovie(index) : image.File(index));
            progress?.Invoke(index + 1, image.Entries.Count);
        }
        Write(ExecutableName, image.Executable());
        using var stream = System.IO.File.Create(Path.Combine(folder, IndexName + ".tmp"));
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject(); writer.WriteNumber("schema", 1); writer.WriteString("identifier", image.Identifier);
            writer.WriteStartArray("entries"); foreach (var (sector, size) in image.Entries) { writer.WriteStartArray(); writer.WriteNumberValue(sector); writer.WriteNumberValue(size); writer.WriteEndArray(); } writer.WriteEndArray();
            writer.WriteStartArray("directories"); foreach (short start in image.Directories) writer.WriteNumberValue(start); writer.WriteEndArray();
            writer.WriteStartObject("sha256"); foreach (var (name, hash) in hashes) writer.WriteString(name, hash); writer.WriteEndObject();
            writer.WriteEndObject();
        }
        stream.Close();
        System.IO.File.Move(Path.Combine(folder, IndexName + ".tmp"), Path.Combine(folder, IndexName), true);
    }
}
