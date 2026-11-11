using System;
using System.Buffers.Binary;
using System.IO;

namespace Xeno.Disc;

/// <summary>
/// Where an enemy type's AI programs start in its enemy set (directory 13 file 2s; 801e4870): the file opens with eight
/// u16 table offsets, one per enemy type; each table holds four u16 program offsets relative to the table (0 turn,
/// 2 reaction, 3 end of turn). ffffh marks an absent reaction or end-of-turn program. Interpreting the programs is the
/// enemy AI interpreter's (four-byte instructions, OPCODES_BATTLE.md); this only locates them.
/// </summary>
public static class EnemyPrograms
{
    public const int Turn = 0, Reaction = 2, EndTurn = 3;

    /// <summary>The program's absolute offset in the set file, or -1 when the type has no such program.</summary>
    public static int Offset(byte[] set, int enemyType, int program)
    {
        if (set.Length < 0x32 || (uint)enemyType >= 8 || program is not (Turn or Reaction or EndTurn)) throw new ArgumentException("Invalid enemy-set program selector.");
        int table = BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(enemyType * 2));
        if (table < 0x32 || table >= set.Length - 8) throw new InvalidDataException($"Enemy type {enemyType} has no program table (offset {table:x}).");
        int relative = BinaryPrimitives.ReadUInt16LittleEndian(set.AsSpan(table + program * 2));
        if (relative == 0xffff && program != Turn) return -1;
        if (relative < 8 || table + relative >= set.Length) throw new InvalidDataException($"Enemy type {enemyType} program {program} has an invalid offset {relative:x}.");
        return table + relative;
    }
}
