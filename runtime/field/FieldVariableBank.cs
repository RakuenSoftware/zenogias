// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>
/// The field interpreter's view of the 2 KiB variable bank (800c3a68). It owns no words: bytes 0..0x3ff are the
/// campaign words, bytes 0x400..0x7ff the field words owned by <c>XenoFieldState.Variables</c>. The campaign half is the
/// running field's own copy, not the save record's words (<c>XenoWorld.Variables</c>, [8005a39c]+0x1930): field init loads
/// it from the record (<see cref="Load"/>, 80070b94) and the record step copies it back (<see cref="Store"/>, 800a31a8). Signedness of a read comes from the running script's bitmap (800a3018);
/// writes store the low 16 bits (800a3074). Both address the word (offset &gt;&gt; 1), so an odd offset names the word
/// below it; an offset past the bank is rejected (retail would touch memory after it).
/// </summary>
public sealed class FieldVariableBank
{
    public const int Split = 0x400, Length = ScriptVariables.ByteLength;
    private readonly ScriptVariables _campaign, _field;

    public FieldVariableBank(ScriptVariables campaign, ScriptVariables field)
    {
        _campaign = campaign; _field = field;
    }

    private static int Word(int offset)
    {
        if ((uint)offset >= Length) throw new ArgumentOutOfRangeException(nameof(offset), $"Variable 0x{offset:x} lies outside the 2 KiB bank.");
        return offset & ~1;
    }
    private ScriptVariables Owner(int word) => word < Split ? _campaign : _field;

    /// <summary>80070b94 (field init 80070cc8 -> 800705dc): the campaign words from the record's 0x200 words, the field
    /// words cleared.</summary>
    public void Load(ScriptVariables record)
    {
        _campaign.Load(record.Words);
        for (int word = Split; word < Length; word += 2) _field.Write(word, 0);
    }

    /// <summary>800a31a8..800a31d0 (the end of 800a30fc): the campaign words into the record's 0x200 words.</summary>
    public void Store(ScriptVariables record) => record.Load(_campaign.Words);

    public int Read(int offset, bool unsigned) { int word = Word(offset); return Owner(word).Read(word, !unsigned); }
    public void Write(int offset, long value) { int word = Word(offset); Owner(word).Write(word, value); }
}
