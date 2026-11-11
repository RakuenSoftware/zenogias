using System;

namespace Xeno.Field;

/// <summary>
/// The field interpreter's view of the 2 KiB variable bank (800c3a68). It owns no words: bytes 0..0x3ff are the
/// campaign words owned by <c>XenoWorld.Variables</c>, bytes 0x400..0x7ff the field words owned by
/// <c>XenoFieldState.Variables</c>. Signedness of a read comes from the running script's bitmap (800a3018);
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

    public int Read(int offset, bool unsigned) { int word = Word(offset); return Owner(word).Read(word, !unsigned); }
    public void Write(int offset, long value) { int word = Word(offset); Owner(word).Write(word, value); }
}
