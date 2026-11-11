using System;

namespace Xeno.Battle;

/// <summary>
/// One channel track of a skeleton record (record +70 rotation, +74 translation, +78 scale), from the shared track pool
/// 800c3d0c; advanced once per update by 800a0838. The record's scalar fields are kept byte for byte in
/// <see cref="Record"/>; the data cursor (+08 for the stream kinds) is held as <see cref="Data"/> and an offset.
/// <list type="bullet">
/// <item>+02 mode: low nibble the kind (table 80070514), bits 10h/20h/40h skip x/y/z;</item>
/// <item>+04..+08 start, +0a..+0e delta or target (s16), +10 elapsed, +12 ticks.</item>
/// </list>
/// </summary>
public sealed class GearTrack
{
    public const int RecordSize = 0x20;
    public readonly byte[] Record = new byte[RecordSize];
    /// <summary>The pose data a stream kind reads (+08), and its read offset.</summary>
    public byte[] Data = [];
    public int DataCursor;

    public byte U8(int at) => Record[at];
    public short S16(int at) => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(Record.AsSpan(at));
    public ushort U16(int at) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Record.AsSpan(at));
    public int S32(int at) => System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(Record.AsSpan(at));
    public void Set8(int at, int value) => Record[at] = unchecked((byte)value);
    public void Set16(int at, int value) => System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(Record.AsSpan(at), unchecked((short)value));
    public void Set32(int at, int value) => System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(Record.AsSpan(at), value);
}
