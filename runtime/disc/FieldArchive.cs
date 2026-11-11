using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>
/// One field archive (directory 4, entry 182 + 2*index) split into its sections exactly as the field loader
/// in the field overlay does (8007_0e88..8007_1310). The archive keeps nine LZSS sections; the header holds,
/// for section N, its unpacked allocation size at +0x10c+4N (the loader allocates size+0x10, 80031bdc) and its
/// packed start at +0x130+4N (unpacked by 8007008c -> 80032eb4). Inline data follows the offsets:
/// the view setup at +0x154 (read by 8006fdec) and the object table (u16 count at +0x18c, 16-byte rows from
/// +0x190, read at 80071324..800714a0). The companion entry 183 + 2*index is the texture upload stream.
/// </summary>
public sealed class FieldArchive
{
    /// <summary>The nine packed sections in header order.</summary>
    public enum Section
    {
        /// <summary>TIM images, u32 count + u32 offsets; each uploaded by 800771f8 (OpenTIM/ReadTIM/LoadImage).</summary>
        Images = 0,
        /// <summary>Walkmesh layers, triangles and materials (read at 80071198..80071280).</summary>
        Walkmesh = 1,
        /// <summary>Field models, u32 count + u32 offsets (8007100c loop, 8002c3e8 per model).</summary>
        Models = 2,
        /// <summary>Sprite banks (stored at 800afb1c, 800712d4).</summary>
        SpriteBanks = 3,
        /// <summary>Sprite texture pages, u32 count + u32 offsets; uploaded by 80022a70 with the 800b1f78 rows.</summary>
        SpritePages = 4,
        /// <summary>Event script: u32[32] header, u32 actor count at +0x80, 64-byte entry tables, then code (800710a4).</summary>
        Script = 5,
        /// <summary>Encounter block copied to the kernel's formation buffer 800658dc (80071060).</summary>
        Encounters = 6,
        /// <summary>Dialogue text block (8007_1150, stored at 800adbf0).</summary>
        Dialogue = 7,
        /// <summary>Trigger quads, 24 bytes each: four (x,y,z) s16 corners (8007110c, stored at 800adbf4).</summary>
        Triggers = 8,
    }

    public const int SectionCount = 9, SizeTable = 0x10c, OffsetTable = 0x130, ViewSetup = 0x154, ObjectCount = 0x18c, ObjectTable = 0x190, ObjectSize = 16;
    public const int FirstFieldEntry = 182;

    private readonly byte[] _archive;
    private readonly byte[]?[] _sections = new byte[SectionCount][];

    public FieldArchive(byte[] archive, byte[]? textureStream = null)
    {
        if (archive.Length < ObjectTable) throw new InvalidDataException($"Field archive is {archive.Length} bytes; the header needs 0x{ObjectTable:x}.");
        _archive = archive;
        TextureStream = textureStream ?? [];
        for (int section = 0; section < SectionCount; section++)
        {
            uint offset = PackedOffset(section);
            if (offset < ObjectTable || offset >= archive.Length) throw new InvalidDataException($"Field archive section {(Section)section} starts at 0x{offset:x}, outside the {archive.Length}-byte archive.");
        }
        int count = BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(ObjectCount));
        if (ObjectTable + count * ObjectSize > archive.Length) throw new InvalidDataException($"Field object table ({count} rows) runs past the archive.");
    }

    /// <summary>
    /// Field <paramref name="index"/> of <paramref name="disc"/> with its texture upload stream. Both discs number fields
    /// alike: the archive is directory 4 file 2n+0xb8 (8001b53c), the stream 2n+0xb9 (800704e8; the disc's file numbers
    /// start at 2). A field kept only on the other disc is a 24-byte "CDMAKE Dummy" placeholder.
    /// </summary>
    public static FieldArchive Load(XenoDisc disc, int index)
    {
        var archive = disc.Field(index);
        switch (Classify(archive))
        {
            case SlotKind.Placeholder: throw new InvalidDataException($"Field {index} is not on disc {disc.DiscNumber}: its slot holds the CDMAKE placeholder (the field is on the other disc).");
            case SlotKind.Empty: throw new InvalidDataException($"Field {index} has an empty slot on disc {disc.DiscNumber}.");
            case SlotKind.Other: throw new InvalidDataException($"Directory 4 file {2 * index + 0xb8} on disc {disc.DiscNumber} is not a field archive.");
        }
        return new(archive, disc.File(disc.Directories[XenoDisc.FileTableDirectory] + FirstFieldEntry + 1 + index * 2));
    }

    public enum SlotKind { Archive, Placeholder, Empty, Other }

    /// <summary>What a field slot holds: an archive, the CDMAKE placeholder of a field on the other disc, nothing, or other data.</summary>
    public static SlotKind Classify(byte[] data)
    {
        if (data.Length == 0) return SlotKind.Empty;
        if (data.Length < 64 && System.Text.Encoding.ASCII.GetString(data).Contains("CDMAKE Dummy", StringComparison.Ordinal)) return SlotKind.Placeholder;
        return IsArchive(data) ? SlotKind.Archive : SlotKind.Other;
    }

    /// <summary>The first of <paramref name="discs"/> that holds field <paramref name="index"/>.</summary>
    public static FieldArchive Find(IEnumerable<XenoDisc> discs, int index)
    {
        foreach (var disc in discs) if (Classify(disc.Field(index)) == SlotKind.Archive) return Load(disc, index);
        throw new InvalidDataException($"No disc holds field {index}.");
    }

    /// <summary>Number of field slots in directory 4 (two entries per field from entry 182).</summary>
    public static int FieldCount(XenoDisc disc)
    {
        int start = disc.Directories[XenoDisc.FileTableDirectory], next = disc.Entries.Count;
        foreach (short other in disc.Directories) if (other > start && other < next) next = other;
        return Math.Max(0, (next - start - FirstFieldEntry) / 2);
    }

    /// <summary>True when the archive has a plausible field header (non-field entries and empty slots do not).</summary>
    public static bool IsArchive(byte[] data)
    {
        if (data.Length < ObjectTable) return false;
        for (int section = 0; section < SectionCount; section++)
        {
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(OffsetTable + section * 4));
            if (offset < ObjectTable || offset >= data.Length) return false;
        }
        return true;
    }

    public ReadOnlySpan<byte> Raw => _archive;
    /// <summary>The 0x10c bytes before the size table (view and scene parameters), raw.</summary>
    public ReadOnlySpan<byte> Header => _archive.AsSpan(0, SizeTable);
    /// <summary>The 0x38 bytes at +0x154 that 8006fdec reads as the view setup, raw.</summary>
    public ReadOnlySpan<byte> View => _archive.AsSpan(ViewSetup, ObjectCount - ViewSetup);
    /// <summary>Companion entry: the 0x1200/0x1201 texture upload stream (empty if not loaded with it).</summary>
    public byte[] TextureStream { get; }

    public uint PackedOffset(int section) => BinaryPrimitives.ReadUInt32LittleEndian(_archive.AsSpan(OffsetTable + section * 4));
    /// <summary>The section size the loader allocates for (header +0x10c+4N); 80031bdc is asked for size+0x10, the unpacked stream fits in that.</summary>
    public uint AllocationSize(int section) => BinaryPrimitives.ReadUInt32LittleEndian(_archive.AsSpan(SizeTable + section * 4));

    /// <summary>The unpacked bytes of a section (unpacked once, then cached).</summary>
    public byte[] Get(Section section)
    {
        int index = (int)section;
        if ((uint)index >= SectionCount) throw new ArgumentOutOfRangeException(nameof(section));
        return _sections[index] ??= XenoDisc.Unpack(_archive.AsSpan((int)PackedOffset(index)));
    }

    public byte[] Images => Get(Section.Images);
    public byte[] Walkmesh => Get(Section.Walkmesh);
    public byte[] Models => Get(Section.Models);
    public byte[] SpriteBanks => Get(Section.SpriteBanks);
    public byte[] SpritePages => Get(Section.SpritePages);
    public byte[] Script => Get(Section.Script);
    public byte[] Encounters => Get(Section.Encounters);
    public byte[] Dialogue => Get(Section.Dialogue);
    public byte[] Triggers => Get(Section.Triggers);

    /// <summary>One object row (+0x190 + 16*i): flags, rotation x/y/z, position x/y/z (s16), model index.</summary>
    public readonly record struct FieldObject(int Index, ushort Flags, short RotationX, short RotationY, short RotationZ, short X, short Y, short Z, ushort Model)
    {
        /// <summary>Flag 0x40: the object is a sprite actor, not a model (80071444).</summary>
        public bool Sprite => (Flags & 0x40) != 0;
    }

    public int ObjectsCount => BinaryPrimitives.ReadUInt16LittleEndian(_archive.AsSpan(ObjectCount));

    public FieldObject Object(int index)
    {
        if ((uint)index >= (uint)ObjectsCount) throw new ArgumentOutOfRangeException(nameof(index));
        int row = ObjectTable + index * ObjectSize;
        short S(int at) => BinaryPrimitives.ReadInt16LittleEndian(_archive.AsSpan(row + at));
        return new FieldObject(index, (ushort)S(0), S(2), S(4), S(6), S(8), S(10), S(12), (ushort)S(14));
    }

    public IEnumerable<FieldObject> Objects()
    {
        for (int index = 0; index < ObjectsCount; index++) yield return Object(index);
    }

    /// <summary>
    /// Splits a "u32 count, u32 offsets[count]" table (Images, Models, SpritePages) into its members; each member
    /// runs to the next higher member offset (or the end). Offsets are relative to the table start, as the loaders add them.
    /// </summary>
    public static IReadOnlyList<ReadOnlyMemory<byte>> Members(byte[] table)
    {
        if (table.Length < 4) throw new InvalidDataException("Member table has no count.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(table);
        if (count < 0 || 4 + count * 4 > table.Length) throw new InvalidDataException($"Member table count {count} does not fit {table.Length} bytes.");
        var offsets = new int[count];
        for (int index = 0; index < count; index++)
        {
            offsets[index] = BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(4 + index * 4));
            if (offsets[index] < 4 + count * 4 || offsets[index] > table.Length) throw new InvalidDataException($"Member {index} starts at 0x{offsets[index]:x}, outside {table.Length} bytes.");
        }
        var members = new ReadOnlyMemory<byte>[count];
        for (int index = 0; index < count; index++)
        {
            int start = offsets[index], end = table.Length;
            foreach (int other in offsets) if (other > start && other < end) end = other;
            members[index] = table.AsMemory(start, end - start);
        }
        return members;
    }
}
