// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace Xeno.Battle;

/// <summary>What a heap block holds, for reads that land in it (a retail routine indexing past its own block).</summary>
public interface IKernelHeapContents
{
    /// <summary>The name a read error gives (the owner and its retail allocation site).</summary>
    string Name { get; }
    /// <summary>The byte at <paramref name="offset"/> from the block's data start, or null when the owner does not model it.</summary>
    byte? Byte(int offset);
    /// <summary>A retail store of <paramref name="value"/> at <paramref name="offset"/> (a routine writing past its own block):
    /// false when the owner does not model that byte.</summary>
    bool Write(int offset, byte value) => false;
}

/// <summary>A read of heap memory whose bytes the model does not have.</summary>
public sealed class KernelHeapUnknownException(string message) : Exception(message);

/// <summary>
/// The executable's heap (block list from 1b0($gp)), one routine per retail routine:
/// <list type="bullet">
/// <item>Each block has an 8-byte header before its data: +0 the next block's data address, +4 the flags word: bits 0..20
/// the allocating caller ((return address - 8) &gt;&gt; 2), 21..24 the tag (0 free, 1 the end block, else 0x1ac($gp) at the
/// allocation), 25 locked (800320a4 / 800320b8), 26..31 the kind (0x1a8($gp); 21h for a free block). A block's capacity
/// is next - header - 10h.</item>
/// <item>80031a68(start, end): one free block at start, the end block at end - 8 (pointing to itself).</item>
/// <item>80031bdc(size, mode): size rounded up to 4 (the kind 1a8($gp) back to 20h after it); a dirty heap is merged first (80031ff8). Mode 0 (and any mode but 1 and
/// 2): the first free block it fits, taken whole when 0 or 4 bytes would remain, else split from its low end; mode 2: the
/// first exact fit, else the smallest larger block (split from its low end); mode 1: the highest exact fit or larger
/// block, a larger one split from its high end. Nothing found: 0 when 1c0($gp) is set, else the fatal error 80019acc(82h).</item>
/// <item>800320e8(block): a locked block answers -1; otherwise its flags become 84000000h (free) and the heap is dirty.</item>
/// <item>80031ff8: every free block absorbs the free blocks that follow it.</item>
/// <item>80031f70(block, size): a block with more than size + 10h of capacity is cut after size bytes; the rest becomes a
/// free block (flags 84000000h), the heap dirty; answers the block's header address (0 when not cut).</item>
/// <item>80031b10(start): every block freed (8003223c; locked ones stay), merged, and the heap restarts with a free block
/// at start that reaches the old first block's next.</item>
/// <item>8003218c(tag): every block of that tag freed.</item>
/// </list>
/// Memory is modelled as far as the heap writes it: header words (bits a new header keeps from the memory under it are
/// known only when that memory is), and each allocation's data as its owner's contents (<see cref="IKernelHeapContents"/>);
/// a read past a block resolves through whatever the model holds there or throws naming the owner whose bytes are not
/// modelled.
/// </summary>
public sealed class KernelHeap
{
    public const uint FreeFlags = 0x84000000, EndTag = 1, LockBit = 0x02000000, TagMask = 0x01e00000;

    /// <summary>A word with the bits the model knows.</summary>
    public readonly record struct Word(uint Value, uint Known)
    {
        public static Word Unknown => new(0, 0);
        public static Word Of(uint value) => new(value, 0xffffffff);
    }

    private sealed class Span(uint start, uint end, IKernelHeapContents? owner, long sequence)
    {
        public readonly uint Start = start, End = end; public readonly IKernelHeapContents? Owner = owner; public readonly long Sequence = sequence;
    }

    /// <summary>Header words the heap wrote (address -&gt; word, when written).</summary>
    private readonly Dictionary<uint, (Word Word, long Sequence)> _words = new();
    private readonly List<Span> _spans = new();
    private long _sequence;
    /// <summary>The memory under everything the heap and its owners wrote (null: unknown).</summary>
    public Func<uint, byte?> Backing { get; init; } = static _ => null;
    /// <summary>The name of the memory under the model, for errors.</summary>
    public string BackingName { get; init; } = "the memory before the heap was made";

    /// <summary>1b0($gp): the first block's data address.</summary>
    public uint First { get; private set; }
    /// <summary>1ac($gp) (80032498): the tag of the next allocations.</summary>
    public int Tag { get; set; } = 0xa;
    /// <summary>1a8($gp) (800324b8): the kind of the next allocations.</summary>
    public int Kind { get; set; } = 0x20;
    /// <summary>1bc($gp): a block was freed since the last merge.</summary>
    public bool Dirty { get; private set; }
    /// <summary>1c0($gp) (80031bb4): an allocation that finds no block answers 0 instead of the fatal error.</summary>
    public bool OutOfMemoryAnswersZero { get; set; }

    /// <summary>80031a68(start, end) (with 80031a30: tags 20h / 0ah).</summary>
    public KernelHeap(uint start, uint end, Func<uint, byte?>? backing = null)
    {
        if (backing != null) Backing = backing;
        start &= ~3u; end &= ~3u;
        First = start + 8;
        WriteNext(start, end);
        Write(start + 4, Keep(Read(start + 4), 0xfe1fffff & 0x03ffffff, 0x84000000));
        var endFlags = Read(end - 4);
        endFlags = Keep(endFlags, 0xfe1fffff, 0x00200000);
        endFlags = Keep(endFlags, 0x03ffffff, 0x80000000);
        WriteNext(end - 8, end); Write(end - 4, endFlags);
        Tag = 0xa; Kind = 0x20;
    }

    private KernelHeap() { }

    /// <summary>A heap as a block list holds it (data address, next, flags, from the first block to the end block), with
    /// the tag 1ac($gp) and the dirty flag: for comparing a routine's allocations with retail from the same state.</summary>
    public static KernelHeap FromBlocks(IEnumerable<(uint Data, uint Next, uint Flags)> blocks, int tag, bool dirty, Func<uint, byte?>? backing = null)
    {
        var heap = new KernelHeap { Tag = tag, Dirty = dirty, Backing = backing ?? (static _ => null) };
        bool first = true;
        foreach (var (data, next, flags) in blocks)
        {
            if (first) { heap.First = data; first = false; }
            heap.WriteNext(data - 8, next); heap.Write(data - 4, Word.Of(flags));
        }
        if (first) throw new ArgumentException("A heap needs at least its end block.");
        return heap;
    }

    /// <summary>(word &amp; keep) | set, the kept bits as known as the word's.</summary>
    private static Word Keep(Word word, uint keep, uint set) => new((word.Value & keep) | set, (word.Known & keep) | ~keep);

    public uint Next(uint header) => Known(header, "next");
    /// <summary>80031894(block): the block's capacity, next - block - 8.</summary>
    public uint Capacity(uint block) => Next(block - 8) - block - 8;
    public uint FlagsOf(uint header) => Read(header + 4).Value;
    private uint Known(uint header, string what)
    {
        var w = Read(header); if (w.Known != 0xffffffff) throw new KernelHeapUnknownException($"Heap header {header:x8} {what} word is not known.");
        return w.Value;
    }
    private static int TagOf(uint flags) => (int)(flags >> 21 & 15);
    private int HeaderTag(uint header)
    {
        var w = Read(header + 4); if ((w.Known & TagMask) != TagMask) throw new KernelHeapUnknownException($"Heap header {header:x8}: the tag bits are not known.");
        return TagOf(w.Value);
    }

    /// <summary>The blocks from the first: (header address, next data address, flags, known flag bits).</summary>
    public IEnumerable<(uint Header, uint Next, uint Flags, uint Known)> Blocks()
    {
        uint p = First - 8;
        for (int guard = 0; guard < 100000; guard++)
        {
            var flags = Read(p + 4); uint next = Next(p);
            yield return (p, next, flags.Value, flags.Known);
            if (TagOf(flags.Value) == EndTag) yield break;
            p = next - 8;
        }
        throw new InvalidOperationException("The heap's block list does not end.");
    }

    /// <summary>80031bdc(size, mode) from the call whose return address is <paramref name="returnAddress"/>; <paramref name="owner"/>
    /// names what the data holds. Answers the data address (0: none, when <see cref="OutOfMemoryAnswersZero"/>).</summary>
    public uint Allocate(uint size, int mode, uint returnAddress, IKernelHeapContents? owner)
    {
        uint caller = ((returnAddress - 8) >> 2) & 0x1fffff;
        if (Dirty) Merge();
        uint need = (size + 3) & ~3u;
        bool none = true; uint best = 0x800000;
        uint exact = 0, chosen = 0, chosenData = 0;
        uint data = First, t2 = data - 8;
        while (true)
        {
            int tag = HeaderTag(t2);
            if (tag == EndTag) break;
            if (tag == 0)
            {
                uint next = Next(t2), capacity = next - t2 - 0x10; int rest = (int)(capacity - need);
                if (rest == 4 || rest == 0)
                {
                    if (mode != 1) return Take(t2, caller, owner, need);
                    none = false; exact = t2;
                }
                else if (rest >= 5)
                {
                    none = false;
                    if (mode == 1) chosen = t2;
                    else if (mode == 2) { if (capacity < best) { chosenData = data; chosen = t2; best = capacity; } }
                    else return Split(chosen = t2, data, need, caller, owner);
                }
            }
            data = Next(t2); t2 = data - 8;
        }
        if (none)
        {
            if (OutOfMemoryAnswersZero) return 0;
            throw new InvalidOperationException($"80031bdc: no heap block for {size:x} bytes (mode {mode}): the fatal error 80019acc(82h).");
        }
        if (mode != 1) return Split(chosen, chosenData, need, caller, owner);
        if (chosen < exact) return Take(exact, caller, owner, need);
        // 80031dfc: a block of the size at the top of the chosen one.
        uint top = Next(chosen), newData = top - (need + 8);
        WriteNext(newData - 8, top);
        Write(newData - 4, Allocated(caller));
        WriteNext(chosen, newData);
        return Own(newData, need, owner);
    }

    /// <summary>80031cd8: the whole block, its flags the allocation's.</summary>
    private uint Take(uint header, uint caller, IKernelHeapContents? owner, uint need)
    {
        Write(header + 4, Allocated(caller));
        return Own(header + 8, Next(header) - header - 0x10, owner);
    }

    /// <summary>80031e68: the low end of the block; the rest a new block with the old flags.</summary>
    private uint Split(uint header, uint data, uint need, uint caller, IKernelHeapContents? owner)
    {
        uint rest = data + need; var old = Read(header + 4);
        WriteNext(rest, Next(header));
        Write(rest + 4, old);
        WriteNext(header, rest + 8);
        Write(header + 4, Allocated(caller));
        return Own(data, need, owner);
    }

    /// <summary>The allocation's flags: kind, tag, unlocked, caller (all bits set); the kind is for one allocation (each
    /// path sets 1a8($gp) back to 20h).</summary>
    private Word Allocated(uint caller)
    {
        var flags = Word.Of((uint)(Kind << 26) | ((uint)(Tag & 0xf) << 21) | caller);
        Kind = 0x20;
        return flags;
    }

    private uint Own(uint data, uint size, IKernelHeapContents? owner)
    {
        _spans.Add(new Span(data, data + size, owner, ++_sequence));
        return data;
    }

    /// <summary>800320e8(block): 0, or -1 for a locked block.</summary>
    public int Free(uint block)
    {
        if (block == 0)
        {
            if (OutOfMemoryAnswersZero) return 1;
            throw new InvalidOperationException("800320e8(0): the fatal error 80019acc(83h).");
        }
        var flags = Read(block - 4);
        if ((flags.Known & LockBit) == 0) throw new KernelHeapUnknownException($"800320e8({block:x8}): the lock bit is not known.");
        if ((flags.Value & LockBit) != 0) return -1;
        Write(block - 4, Word.Of(FreeFlags));
        Dirty = true;
        return 0;
    }

    public void Lock(uint block) { var f = Read(block - 4); Write(block - 4, new Word(f.Value | LockBit, f.Known | LockBit)); }
    public void Unlock(uint block) { var f = Read(block - 4); Write(block - 4, new Word(f.Value & ~LockBit, f.Known | LockBit)); }

    /// <summary>80031ff8.</summary>
    public void Merge()
    {
        uint a1 = First - 8;
        if (HeaderTag(a1) != EndTag)
            while (true)
            {
                if (HeaderTag(a1) == 0)
                {
                    uint next = Next(a1);
                    while (HeaderTag(next - 8) == 0) { next = Next(next - 8); WriteNext(a1, next); }
                }
                uint following = Next(a1);
                if (HeaderTag(following - 8) == EndTag) break;
                a1 = following - 8;
            }
        Dirty = false;
    }

    /// <summary>80031f70(block, size): the block's header address when it was cut, else 0.</summary>
    public uint Shrink(uint block, uint size)
    {
        uint header = block - 8, next = Next(header);
        if (!(size + 0x10 < next - header - 0x10)) return 0;
        uint cut = block + size;
        Dirty = true;
        WriteNext(cut, next);
        Write(cut + 4, Word.Of(FreeFlags));
        WriteNext(header, cut + 8);
        return header;
    }

    /// <summary>80031b10(start).</summary>
    public void Restart(uint start)
    {
        // 8003223c: each block freed in turn (locked ones answer -1).
        uint p = First - 8;
        if (HeaderTag(p) != EndTag)
            while (true)
            {
                uint next = Next(p); Free(p + 8);
                if (HeaderTag(next - 8) == EndTag) break;
                p = next - 8;
            }
        if (Dirty) Merge();
        start &= ~3u;
        uint oldFirst = First;
        First = start + 8;
        var flags = Keep(Read(start + 4), 0xfe1fffff & 0x03ffffff, 0x84000000);
        uint next0 = Next(oldFirst - 8);
        Write(start + 4, flags); WriteNext(start, next0);
    }

    /// <summary>8003218c(tag): every block of the tag freed.</summary>
    public void FreeTag(int tag)
    {
        uint p = First - 8;
        if (HeaderTag(p) == EndTag) return;
        while (true)
        {
            uint next = Next(p);
            if (HeaderTag(p) == (tag & 0xff)) Free(p + 8);
            p = next - 8;
            if (HeaderTag(p) == EndTag) return;
        }
    }

    private void Write(uint address, Word word) { _words[address] = (word, ++_sequence); _nextWords.Remove(address); }
    private void WriteNext(uint address, uint next) { _words[address] = (Word.Of(next), ++_sequence); _nextWords.Add(address); }
    private readonly HashSet<uint> _nextWords = new();

    /// <summary>The heap's addresses are the model's own, not retail's (the allocations before it are not modelled): the
    /// blocks' places relative to each other are retail's, a header's next word (an absolute address) is not known to a
    /// reader (<see cref="ByteAt"/>).</summary>
    public bool AddressesNominal { get; init; }

    /// <summary>The word at <paramref name="address"/> (4-aligned) as the model holds it: a header word the heap wrote last
    /// with its known bits, else the bytes of whatever lies there.</summary>
    public Word Read(uint address)
    {
        for (long limit = long.MaxValue; ;)
        {
            var span = Writer(address, limit, out var header);
            if (header is { } word) return word;
            if (span is { Owner: null }) { limit = span.Sequence; continue; }
            break;
        }
        uint value = 0, known = 0;
        for (int k = 0; k < 4; k++)
            if (ByteAt(address + (uint)k, out _) is byte v) { value |= (uint)v << (8 * k); known |= 0xffu << (8 * k); }
        return new Word(value, known);
    }

    /// <summary>The newest writer of <paramref name="address"/> before <paramref name="limit"/>: an owner span (returned) or
    /// a header word (<paramref name="header"/>), neither: the backing memory.</summary>
    private Span? Writer(uint address, long limit, out Word? header)
    {
        Span? span = null;
        for (int i = _spans.Count - 1; i >= 0; i--)
        {
            var s = _spans[i];
            if (s.Sequence < limit && address >= s.Start && address < s.End) { span = s; break; }
        }
        header = null;
        if (_words.TryGetValue(address & ~3u, out var h) && h.Sequence < limit && h.Sequence > (span?.Sequence ?? -1)) { header = h.Word; return null; }
        return span;
    }

    /// <summary>The byte at <paramref name="address"/>: the newest writer (a header word or an owner that models it); an
    /// owner that leaves memory as it was (null) passes to the writer before it, down to the backing memory.</summary>
    public byte? ByteAt(uint address, out string writer)
    {
        int shift = (int)(address & 3) * 8;
        long limit = long.MaxValue;
        while (true)
        {
            var span = Writer(address, limit, out var header);
            if (header is { } h)
            {
                writer = $"heap header word {address & ~3u:x8}";
                if (AddressesNominal && _nextWords.Contains(address & ~3u)) { writer += " (a block's next address; the battle's absolute addresses are not modelled)"; return null; }
                return (h.Known >> shift & 0xff) == 0xff ? (byte)(h.Value >> shift) : null;
            }
            if (span == null) { writer = BackingName; return Backing(address); }
            if (span.Owner == null) { limit = span.Sequence; continue; }
            writer = span.Owner.Name;
            return span.Owner.Byte((int)(address - span.Start));
        }
    }

    /// <summary>A retail store of the halfword <paramref name="value"/> at <paramref name="address"/> by <paramref name="writer"/>
    /// (a routine writing past its own block): each byte goes to the newest writer there, a header word the heap wrote (its
    /// bits then known) or the owner of the block, which takes it into its contents; throws when neither models the byte.</summary>
    public void WriteHalf(uint address, ushort value, string writer)
    {
        for (int k = 0; k < 2; k++) WriteByte(address + (uint)k, (byte)(value >> (8 * k)), writer);
    }

    private void WriteByte(uint address, byte value, string writer)
    {
        int shift = (int)(address & 3) * 8;
        long limit = long.MaxValue;
        while (true)
        {
            var span = Writer(address, limit, out var header);
            if (header is { } h)
            {
                uint word = address & ~3u;
                if (AddressesNominal && _nextWords.Contains(word))
                    throw new KernelHeapUnknownException($"{writer} writes {address:x8}, a block's next address (heap header word {word:x8}); the battle's absolute addresses are not modelled.");
                bool next = _nextWords.Contains(word);
                Write(word, new Word((h.Value & ~(0xffu << shift)) | (uint)value << shift, h.Known | 0xffu << shift));
                if (next) _nextWords.Add(word);
                return;
            }
            if (span == null) throw new KernelHeapUnknownException($"{writer} writes {address:x8}, which holds {BackingName}: that memory is not modelled.");
            if (span.Owner == null) { limit = span.Sequence; continue; }
            if (!span.Owner.Write((int)(address - span.Start), value))
                throw new KernelHeapUnknownException($"{writer} writes {address:x8}, byte +{address - span.Start:x} in {span.Owner.Name}: those bytes are not modelled.");
            return;
        }
    }

    /// <summary>A byte retail reads at <paramref name="address"/>; throws naming the writer when the model does not hold it.</summary>
    public byte ReadByte(uint address, string reader)
    {
        var b = ByteAt(address, out string writer);
        return b ?? throw new KernelHeapUnknownException($"{reader} reads {address:x8}, which holds {writer}: those bytes are not modelled.");
    }
}
