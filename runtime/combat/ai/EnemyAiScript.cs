// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;

namespace Xeno.Combat;

/// <summary>
/// One enemy set's AI file as it is on the disc (directory 13, file 2s for enemy set s; the battle loader 801e4870
/// points each enemy's program words at it). The file starts with eight u16 offsets, one table per enemy type; each
/// table holds four u16 program offsets relative to the table: 0 the turn routine (800d3400 + e*64, run by
/// 800799c8), 2 the reaction (800d3408, 80079ab0), 3 the end-of-turn routine (80079c24). 0xffff = no program.
/// </summary>
public sealed class EnemyAiScript
{
    public const int Types = 8, Turn = 0, Reaction = 2, EndTurn = 3;
    public EnemyAiScript(ReadOnlyMemory<byte> file)
    {
        if (file.Length < Types * 2) throw new ArgumentException("An enemy AI file is shorter than its type table.");
        File = file;
    }
    public ReadOnlyMemory<byte> File { get; }
    public ReadOnlySpan<byte> Code => File.Span;

    /// <summary>The offset of the type's program table, or -1 when the type has none inside the file.</summary>
    public int Table(int type)
    {
        if ((uint)type >= Types) throw new ArgumentOutOfRangeException(nameof(type), "An enemy type is 0..7.");
        int table = BinaryPrimitives.ReadUInt16LittleEndian(Code[(type * 2)..]);
        return table + 8 <= Code.Length ? table : -1;
    }

    /// <summary>The first instruction of program <paramref name="program"/> (0, 2, 3) of an enemy type, or -1 when
    /// the type has none (program offset 0xffff).</summary>
    public int Start(int type, int program)
    {
        if (program is not (Turn or 1 or Reaction or EndTurn)) throw new ArgumentOutOfRangeException(nameof(program));
        int table = Table(type);
        if (table < 0) return -1;
        int relative = BinaryPrimitives.ReadUInt16LittleEndian(Code[(table + program * 2)..]);
        if (relative == 0xffff) return -1;
        int start = table + relative;
        return start < Code.Length ? start : -1;
    }

    /// <summary>The program slot of a decision phase.</summary>
    public static int ProgramOf(BattleProgram phase) => phase switch
    {
        BattleProgram.Turn => Turn,
        BattleProgram.Reaction => Reaction,
        BattleProgram.EndTurn => EndTurn,
        _ => throw new ArgumentOutOfRangeException(nameof(phase), "Enemy programs are turn, reaction and end of turn."),
    };
}
