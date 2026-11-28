// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>
/// The battle's action records 800c3fe8 + r*48h (32 records, 900h bytes, battle BSS: zero when the battle module is
/// switched in, 80019acc -> 80019560) as the record builders leave them, with the per-turn result accumulators
/// 800d2d5c (types) / 800d2d70 (amounts) and the record index [800c3eac]+2dah. A record: +00 the eleven s16 amounts,
/// +16 a halfword, +18 the eleven result types, +23 the actor, +24 the eleven accumulated amounts, +3a a halfword,
/// +3c the eleven accumulated types, +47 the kind (an animation below f3h, f3..feh the builders' kinds, ffh unused).
/// The playback reads them; so does every reader that indexes the combatant table 800c3eb0 + slot*1ch past the eleven
/// combatants (800c3eb0 + 0bh*1ch = 800c3fe4): a Gear's home for a slot from 0bh on (800aef68, 51) is these bytes.
/// Bytes no modelled builder has written since the battle began, and every byte after a builder that is not traced
/// here (<see cref="Forget"/>), are unknown; reading one throws.
/// </summary>
public sealed partial class BattleActionRecords
{
    public const uint Base = 0x800c3fe8;
    public const int Size = 0x48, Count = 32;
    private const int Amounts = 0, Halfword16 = 0x16, Types = 0x18, Actor = 0x23, Accumulated = 0x24, Halfword3a = 0x3a, AccumulatedTypes = 0x3c, Kind = 0x47;
    private readonly byte[] _bytes = new byte[Size * Count];
    private readonly bool[] _known = new bool[Size * Count];
    private readonly int[] _accumulatedType = new int[BattleState.SlotCount], _accumulatedAmount = new int[BattleState.SlotCount];
    private bool _indexKnown;
    /// <summary>Prints each untraced writer (XENO_RECORDS_TRACE=1, diagnostics).</summary>
    public static bool Trace = Environment.GetEnvironmentVariable("XENO_RECORDS_TRACE") == "1";
    private int _index;
    /// <summary>Why the bytes became unknown (the untraced builder), for the read's error.</summary>
    private string _forgotten = "";

    public BattleActionRecords()
    {
        // Battle BSS: every record byte and both accumulators are zero; the record index lives in the work block
        // [800c3eac] and is first set by a turn start (80071c20) or a writer that sets it itself.
        Array.Fill(_known, true);
    }

    /// <summary>[800c3eac]+2dah, the record the builders write next.</summary>
    public int Index => _indexKnown ? _index : throw new InvalidOperationException("The action record index ([800c3eac]+2dah) is not known.");

    /// <summary>80071bd8 (80085350) and 80071c20, every turn's start: accumulated types ffh and amounts 0, the index 0;
    /// 80071b94's start also sets the label counter 800c3e8c to 1.</summary>
    public void BeginTurn() { ResetAccumulators(); SetIndex(0); NameLabels = 1; }

    /// <summary>80085350: the eleven accumulated types (800d2d5c) ffh and amounts (800d2d70) 0.</summary>
    public void ResetAccumulators() { Array.Fill(_accumulatedType, 0xff); Array.Fill(_accumulatedAmount, 0); }

    public void SetIndex(int index) { _index = index; _indexKnown = true; }

    /// <summary>A halfword argument of <see cref="Record"/>: the builder writes a value the model does not know.</summary>
    public const int Unwritten = -1;
    /// <summary>A halfword argument of <see cref="Record"/>: the builder leaves the halfword as it is.</summary>
    public const int Untouched = -2;

    /// <summary>The kinds of all 32 records (+47) set to <paramref name="kind"/> (80079a18, 80079d0c, 8008ae00, 8008b934),
    /// with 800879a8 also the actor (+23) of each and their +16 halfwords (80089c08 of the target: <paramref name="h16"/>).</summary>
    public void ResetKinds(int kind = 0xff, int actor = -1, int h16 = Unwritten)
    {
        for (int record = 0; record < Count; record++)
        {
            Set(record, Kind, kind);
            if (actor < 0) continue;
            Set(record, Actor, actor); Half(record, Halfword16, h16);
        }
    }

    /// <summary>80085388: the current record's amounts and accumulated amounts 0, its types and accumulated types ffh.</summary>
    public void Clear()
    {
        if (!_indexKnown) { Forget("80085388 with an unknown record index"); return; }
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            Set16(_index, Amounts + 2 * slot, 0); Set(_index, Types + slot, 0xff);
            Set16(_index, Accumulated + 2 * slot, 0); Set(_index, AccumulatedTypes + slot, 0xff);
        }
    }

    /// <summary>A record built at the current index: actor (+23) and kind (+47); the halfwords +16 / +3a each a value, or
    /// <see cref="Unwritten"/> (written, value not modelled) or <see cref="Untouched"/>; the index advances when
    /// <paramref name="advance"/>.</summary>
    public void Record(int kind, int actor, int h16 = Unwritten, int h3a = Unwritten, bool advance = true)
    {
        if (!_indexKnown) { Forget($"record kind {kind:x2} at an unknown record index"); return; }
        if (_index >= Count) throw new InvalidOperationException($"The record builders write record {_index}, past the 32 action records (800c3fe8 + {_index:x} * 48h).");
        Set(_index, Actor, actor); Set(_index, Kind, kind & 0xff);
        Half(_index, Halfword16, h16); Half(_index, Halfword3a, h3a);
        if (advance) _index++;
    }

    private void Half(int record, int offset, int value)
    {
        if (value == Untouched) return;
        if (value == Unwritten) Unknown(record, offset, 2); else Set16(record, offset, value);
    }

    /// <summary>80085454's accumulators (from the commit 80085c88, every committed result row): per slot a damage (types 0
    /// and 5) adds to a damage total (0/5) and offsets a heal total (2), the larger side keeping or taking the kind (0 when
    /// the damage is larger); a heal (2) the other way round; another accumulated kind restarts from the packet; other
    /// types (1, 3, 4, none ffh) leave it. Each packet then carries its slot's total and kind (+24 / +3c of the record).</summary>
    public void CommitTotals(Span<DamagePacket> packets)
    {
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            ref var packet = ref packets[slot];
            int type = packet.Type & 0xff, amount = unchecked((int)packet.Amount) & 0xffff;
            ref int acc = ref _accumulatedAmount[slot]; ref int kind = ref _accumulatedType[slot];
            int signedAmount = (short)amount, signedAcc = (short)acc;
            if (type is 0 or 5)
            {
                if (kind is 0 or 5) acc = (acc + amount) & 0xffff;                                   // 80085554
                else if (kind == 2)
                {
                    if (signedAmount - signedAcc < 0) acc = (signedAcc - signedAmount) & 0xffff;     // 80085594
                    else { acc = (signedAmount - signedAcc) & 0xffff; kind = 0; }                    // 80085534
                }
                else { acc = amount; kind = type; }                                                 // 800855b0
            }
            else if (type == 2)
            {
                if (kind == 2) acc = (acc + amount) & 0xffff;
                else if (kind is 0 or 5)
                {
                    if (signedAmount - signedAcc >= 0) { acc = (signedAmount - signedAcc) & 0xffff; kind = 2; }   // 800855a0
                    else acc = (signedAcc - signedAmount) & 0xffff;
                }
                else { acc = amount; kind = type; }
            }
            packet.Total = acc; packet.TotalKind = kind;                                           // 800855c8
        }
    }

    /// <summary>80085454(record)'s record write: the committed packets' amounts (800d2c54) and types (800d2c88) at +00 / +18,
    /// their totals (<see cref="CommitTotals"/>) at +24 / +3c.</summary>
    public void Commit(int record, ReadOnlySpan<DamagePacket> packets)
    {
        if ((uint)record >= Count) throw new InvalidOperationException($"80085454 commits record {record}, past the 32 action records.");
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            Set16(record, Amounts + 2 * slot, unchecked((int)packets[slot].Amount) & 0xffff); Set(record, Types + slot, packets[slot].Type & 0xff);
            Set16(record, Accumulated + 2 * slot, packets[slot].Total); Set(record, AccumulatedTypes + slot, packets[slot].TotalKind);
        }
    }

    /// <summary>800c3e8c: the next name label a plan's name row takes (1 at each turn's start, 80071b9c; a name row,
    /// 80078658, takes it while it is below 9 and counts on).</summary>
    public int NameLabels { get; set; } = 1;

    /// <summary>A type byte of a record alone (800c4000 + record*48h + slot), as OP45 (801e852c) writes it.</summary>
    public void SetType(int record, int slot, int type) { if ((uint)slot < BattleState.SlotCount) Set(record, Types + slot, type & 0xff); }

    /// <summary>A byte store inside the records (800aa414: 800c4000 + the first target, which can lie past the eleven type
    /// bytes).</summary>
    public void Write8(uint address, int value)
    {
        long offset = (long)address - Base;
        if (offset < 0 || offset >= _bytes.Length) throw new InvalidOperationException($"A store to {address:x8} lies outside the action records 800c3fe8..800c48e8 (not modelled).");
        Set((int)(offset / Size), (int)(offset % Size), value);
    }

    /// <summary>The byte at <paramref name="address"/> inside the records; a byte outside them or unknown throws.</summary>
    public int Read8(uint address, string reader)
    {
        long offset = (long)address - Base;
        if (offset < 0 || offset >= _bytes.Length) throw new InvalidOperationException($"{reader} reads {address:x8}, outside the action records 800c3fe8..800c48e8 (not modelled).");
        if (!_known[offset]) throw Unknown(address, offset, reader);
        return _bytes[offset];
    }

    /// <summary>800c3fe8 + record*48h + 2*slot: a record's amount (s16, 80085454 stores the packet's halfword).</summary>
    public int Amount(int record, int slot, string reader) => (short)Read16((uint)(Base + record * Size + Amounts + 2 * slot), reader);
    /// <summary>800c4000 + record*48h + slot: a record's result type byte.</summary>
    public int Type(int record, int slot, string reader) => Read8((uint)(Base + record * Size + Types + slot), reader);
    /// <summary>800c400b + record*48h: the consumed record's acting slot (+23), also for inlined reactions.</summary>
    public int ActorOf(int record, string reader) => Read8((uint)(Base + record * Size + Actor), reader);

    /// <summary>800c402f + record*48h: a record's kind byte.</summary>
    public int KindOf(int record, string reader) => Read8((uint)(Base + record * Size + Kind), reader);

    /// <summary>A writer that is not traced here changed records, accumulators or the index: all of it is unknown.</summary>
    public void Forget(string writer)
    {
        if (Trace) Console.Error.WriteLine($"RECORDS_FORGET {writer}");
        Array.Fill(_known, false); _indexKnown = false; _forgotten = writer;
    }

    /// <summary>A kind byte a writer that is not traced here may have changed (80079d14: record 31 of an end-turn run).</summary>
    public void ForgetKind(int record, string writer) { _known[record * Size + Kind] = false; _forgotten = writer; }

    /// <summary>The u16 at <paramref name="address"/> inside the records (little-endian); a byte outside them or unknown throws.</summary>
    public int Read16(uint address, string reader)
    {
        long offset = (long)address - Base;
        if (offset < 0 || offset + 2 > _bytes.Length) throw new InvalidOperationException($"{reader} reads {address:x8}, outside the action records 800c3fe8..800c48e8 (not modelled).");
        if (!_known[offset]) throw Unknown(address, offset, reader);
        if (!_known[offset + 1]) throw Unknown(address + 1, offset + 1, reader);
        return _bytes[offset] | _bytes[offset + 1] << 8;
    }

    private InvalidOperationException Unknown(uint address, long offset, string reader) =>
        new($"{reader} reads {address:x8} (action record {offset / Size} +{offset % Size:x2}), which {(_forgotten.Length > 0 ? $"no traced builder has written since {_forgotten}" : "the record builders leave unwritten")}.");

    /// <summary>800c3eb0 + slot*1ch +0e / +12 / +10 for a slot past the eleven combatants: the bytes of the action records
    /// there (u16 each; the readers store them as halfwords).</summary>
    public (int X, int Y, int Z) Home(int slot, string reader)
    {
        uint at = (uint)(0x800c3eb0 + slot * 0x1c);
        return (Read16(at + 0xe, reader), Read16(at + 0x12, reader), Read16(at + 0x10, reader));
    }

    /// <summary>800d2d5c / 800d2d70 + 2*slot (tests and diagnostics); -1 when unknown.</summary>
    public int AccumulatedType(int slot) => _accumulatedType[slot];
    public int AccumulatedAmount(int slot) => _accumulatedAmount[slot];
    /// <summary>A record byte (tests and diagnostics); -1 when unknown.</summary>
    public int Byte(int record, int offset) => _known[record * Size + offset] ? _bytes[record * Size + offset] : -1;

    private void Set(int record, int offset, int value) { int at = record * Size + offset; _bytes[at] = (byte)value; _known[at] = true; }
    private void Set16(int record, int offset, int value) { Set(record, offset, value & 0xff); Set(record, offset + 1, (value >> 8) & 0xff); }
    private void Unknown(int record, int offset, int length) { for (int i = 0; i < length; i++) _known[record * Size + offset + i] = false; }
}
