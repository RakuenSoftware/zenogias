// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Xeno;

/// <summary>Engine-free part of the original dialogue number controls (see DialogueNumberTemplate).</summary>
public static class DialogueNumberFormat
{
    /// <summary>80033cf0: the word's ten decimal digits with leading zeros dropped (the last kept), through the
    /// control's glyph row; a signed control prefixes plus (non-negative) or minus and prints the magnitude.
    /// Unsigned controls divide the word as unsigned.</summary>
    public static string Format(long word, string digits, string? minus, string? plus)
    {
        if (digits.Length != 10 || (minus == null) != (plus == null)) throw new ArgumentException("Invalid original number glyphs.");
        uint value = unchecked((uint)word); var text = new StringBuilder();
        if (minus != null) { bool negative = (int)value < 0; text.Append(negative ? minus : plus); if (negative) value = unchecked(0u - value); }
        foreach (char decimalDigit in value.ToString(CultureInfo.InvariantCulture)) text.Append(digits[decimalDigit - '0']);
        return text.ToString();
    }

    /// <summary>Insert each formatted number at its scalar offset (source order). shifts[k] is the scalar count
    /// inserted by the first k numbers, the displacement of a control that followed k numbers in the source.</summary>
    public static string Compose(string text, ReadOnlySpan<int> offsets, ReadOnlySpan<string> inserted, out int[] shifts)
    {
        if (offsets.Length != inserted.Length) throw new ArgumentException("Every number control needs its text.");
        var runes = new List<Rune>(); foreach (var rune in text.EnumerateRunes()) runes.Add(rune);
        var result = new StringBuilder(); int cursor = 0; shifts = new int[offsets.Length + 1];
        for (int index = 0; index < offsets.Length; index++)
        {
            if (offsets[index] < cursor || offsets[index] > runes.Count) throw new ArgumentException("A dialogue number control lies outside its text.");
            for (; cursor < offsets[index]; cursor++) result.Append(runes[cursor].ToString());
            int scalars = 0; foreach (var _ in inserted[index].EnumerateRunes()) scalars++;
            result.Append(inserted[index]); shifts[index + 1] = shifts[index] + scalars;
        }
        for (; cursor < runes.Count; cursor++) result.Append(runes[cursor].ToString());
        return result.ToString();
    }
}
