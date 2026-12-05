// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>One owned range of the original 2 KiB word bank, addressed by source byte offsets.</summary>
public sealed class ScriptVariables
{
    public const int ByteLength = 0x800;
    private readonly ushort[] _words;
    private readonly int _byteBase;
    public ScriptVariables(int byteBase = 0, int byteLength = ByteLength)
    {
        if (byteBase<0 || byteLength<2 || (byteBase&1)!=0 || (byteLength&1)!=0 || byteBase>ByteLength-byteLength) throw new ArgumentOutOfRangeException(nameof(byteLength));
        _byteBase=byteBase; _words=new ushort[byteLength/2];
    }

    public int Read(int byteOffset, bool signed)
    {
        int offset=byteOffset-_byteBase;
        if ((uint)offset >= _words.Length*2 || (offset & 1) != 0) throw new ArgumentOutOfRangeException(nameof(byteOffset));
        ushort word = _words[offset >> 1]; return signed ? unchecked((short)word) : word;
    }
    public void Write(int byteOffset, long value)
    {
        int offset=byteOffset-_byteBase;
        if ((uint)offset >= _words.Length*2 || (offset & 1) != 0) throw new ArgumentOutOfRangeException(nameof(byteOffset));
        _words[offset >> 1] = unchecked((ushort)value);
    }

    /// <summary>Serialization borrows the actual word bank; it does not create an independent campaign snapshot.</summary>
    public ReadOnlySpan<ushort> Words => _words;
    public void Load(ReadOnlySpan<ushort> words)
    {
        if (words.Length != _words.Length) throw new ArgumentException("A script-variable save has the wrong source memory size.", nameof(words));
        words.CopyTo(_words);
    }
}
