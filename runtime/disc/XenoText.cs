using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Xeno.Disc;

/// <summary>
/// The disc's message bundles: u32 count - 1 (0xffff = empty), then u16 offsets, then per message a (width, height)
/// byte pair, then the texts, each ending at byte 0. Character codes: 1 new line, 2 new page, 3 confirm pause,
/// 15 sub operand a control pair (sub 4 takes no operand byte), 16..253 glyphs of the dialogue font (digits 22..31,
/// capitals 32..57, small letters 61..86, punctuation as below; other glyphs map to U+E000 + code).
/// One text decoder for every bundle; this is its plain-text form. Controls that need live state (character names,
/// numbers) throw: their text comes from the campaign, not the bundle.
/// </summary>
public static class XenoText
{
    private static readonly string?[] Glyphs = BuildGlyphs();

    private static string?[] BuildGlyphs()
    {
        var glyphs = new string?[256];
        for (int code = 16; code < 254; code++) glyphs[code] = ((char)(0xe000 + code)).ToString();
        for (int code = 22; code <= 31; code++) glyphs[code] = ((char)('0' + code - 22)).ToString();
        for (int code = 32; code <= 57; code++) glyphs[code] = ((char)('A' + code - 32)).ToString();
        for (int code = 61; code <= 86; code++) glyphs[code] = ((char)('a' + code - 61)).ToString();
        foreach (var (code, text) in new[] { (16, " "), (17, "+"), (18, ","), (19, "-"), (20, "."), (21, "/"), (58, "["), (59, "]"), (60, "="), (87, "!"), (88, "\""), (89, "#"), (90, "%"), (91, "&"), (92, "'"), (93, "("), (94, ")"), (95, ":"), (96, "?") })
            glyphs[code] = text;
        return glyphs;
    }

    /// <summary>Number of messages in a bundle (0 for the empty marker 0xffff).</summary>
    public static int Count(ReadOnlySpan<byte> bundle)
    {
        if (bundle.Length < 4) throw new InvalidDataException("A message bundle has no count word.");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(bundle);
        if (count == 0xffff) return 0;
        if (4 + (count + 1) * 2 > (uint)bundle.Length) throw new InvalidDataException($"A message bundle of {bundle.Length} bytes cannot hold {count + 1} offsets.");
        return (int)count + 1;
    }

    /// <summary>Every message's text.</summary>
    public static string[] Messages(ReadOnlySpan<byte> bundle)
    {
        var texts = new string[Count(bundle)];
        for (int index = 0; index < texts.Length; index++) texts[index] = Message(bundle, index);
        return texts;
    }

    /// <summary>Message <paramref name="index"/>'s text: glyphs and line breaks (a page break is a blank line); pauses,
    /// rates, delays and closes add no text.</summary>
    public static string Message(ReadOnlySpan<byte> bundle, int index)
    {
        int count = Count(bundle);
        if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index), index, $"The bundle has {count} messages.");
        int cursor = BinaryPrimitives.ReadUInt16LittleEndian(bundle[(4 + index * 2)..]);
        var text = new StringBuilder();
        while (cursor < bundle.Length)
        {
            int at = cursor, value = bundle[cursor++];
            switch (value)
            {
                case 0: return text.ToString();
                case 1: text.Append('\n'); break;
                case 2: text.Append("\n\n"); break;
                case 3: break;
                case 15:
                    if (cursor >= bundle.Length) throw new InvalidDataException($"Message {index} ends inside a control at {at:x}.");
                    int sub = bundle[cursor++];
                    // Sub 4 (item name), 5 (character name) and the number controls 9, 10, 12 (80034360/80034370/8003439c) print live
                    // campaign text; the plain-text form refuses them.
                    if (sub is 4 or 5 or 9 or 10 or 12) throw new NotSupportedException($"Message {index} control 0f {sub:x2} at {at:x} prints live campaign text (item, character or number).");
                    if (cursor >= bundle.Length) throw new InvalidDataException($"Message {index} ends inside a control at {at:x}.");
                    cursor++;
                    break;
                default:
                    text.Append(Glyphs[value] ?? throw new InvalidDataException($"Message {index} has character code {value} at {at:x}, which is no glyph."));
                    break;
            }
        }
        throw new InvalidDataException($"Message {index} runs past the end of its bundle.");
    }
}
