// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Wol.Engine.Install;
using Xeno.Disc;

namespace Xeno.Tests;

/// <summary>
/// A pack's messages in a message block (<see cref="XenoText.Replace"/>): an entry made for a message's own bytes
/// replaces it, the message's window size pair changes by the difference in glyph cells, and nothing else in the block
/// moves; an entry made for other bytes or for a message the block does not have is ignored; an entry that is not
/// message text ending in 0 is an error.
/// </summary>
public static class TextReplacementContracts
{
    public static void Run()
    {
        // Font: codes 16..253, all 8 pixels wide, lead 254.
        var fontData = new byte[14 + (253 - 16 + 1) * 22];
        void Word(int index, int value) => BinaryPrimitives.WriteUInt16LittleEndian(fontData.AsSpan(index * 2), (ushort)value);
        Word(0, 253); Word(1, 14); Word(2, 254); Word(3, 0); Word(4, 238); Word(5, 0); Word(6, 16);
        var font = new XenoFont(fontData);

        byte[][] messages =
        [
            [32, 33, 1, 34, 0],        // "AB" / "C": glyph cells (4, 2)
            [15, 0, 20, 35, 0],        // a pause, then "D"
            [36, 0],                   // "E"
        ];
        (byte Width, byte Height)[] sizes = [(6, 2), (2, 1), (2, 1)]; // message 0 leaves 2 cells for live text
        int text = 4 + messages.Length * 4; var block = new byte[text + messages.Sum(static message => message.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(block, (uint)(messages.Length - 1));
        for (int index = 0, at = text; index < messages.Length; at += messages[index++].Length)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(4 + index * 2), (ushort)at);
            block[4 + messages.Length * 2 + index * 2] = sizes[index].Width; block[4 + messages.Length * 2 + index * 2 + 1] = sizes[index].Height;
            messages[index].CopyTo(block, at);
        }

        byte[] replacement = [32, 33, 34, 35, 36, 1, 37, 1, 38, 0]; // "ABCDE" / "F" / "G": glyph cells (10, 3)
        static string Digest(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
        string Document(params (int Index, string Source, byte[] Data)[] entries) =>
            "{\"schema\":1,\"language\":\"en\",\"replacements\":{" + string.Join(",", entries.Select(static entry => $"\"{entry.Index}\":{{\"source_sha256\":\"{entry.Source}\",\"data\":\"{Convert.ToBase64String(entry.Data)}\"}}")) + "}}";
        ContentReplacements Load(string json) => new(System.Text.Encoding.UTF8.GetBytes(json));

        var replaced = XenoText.Replace(block, Load(Document((0, Digest(messages[0]), replacement), (1, Digest([1, 2, 3]), replacement), (7, Digest(messages[0]), replacement))), font);
        if (replaced.Length != block.Length + replacement.Length) throw new InvalidOperationException($"One replacement must append its {replacement.Length} bytes; the block grew by {replaced.Length - block.Length}.");
        if (!replaced.AsSpan(text, block.Length - text).SequenceEqual(block.AsSpan(text))) throw new InvalidOperationException("Replacing a message moved the block's original text.");
        var first = XenoText.Message(replaced, 0);
        if (first.Text != "ABCDE\nF\nG" || first.Width != 12 || first.Height != 3) throw new InvalidOperationException($"Message 0 reads '{first.Text}' in a {first.Width}x{first.Height} window; expected the replacement in 12x3.");
        for (int index = 1; index < messages.Length; index++)
        {
            var before = XenoText.Message(block, index); var after = XenoText.Message(replaced, index);
            if (before.Text != after.Text || before.Width != after.Width || before.Height != after.Height || before.Tokens.Count != after.Tokens.Count) throw new InvalidOperationException($"Message {index} changed although no entry was made for it.");
        }
        if (!ReferenceEquals(XenoText.Replace(block, Load(Document((1, Digest([1, 2, 3]), replacement))), font), block)) throw new InvalidOperationException("A document made for other data must leave the block as it is.");
        bool refused = false;
        try { XenoText.Replace(block, Load(Document((0, Digest(messages[0]), [32, 33]))), font); }
        catch (InvalidDataException) { refused = true; }
        if (!refused) throw new InvalidOperationException("A replacement without its terminating 0 must be refused.");
        Console.WriteLine("TEXT_REPLACEMENT_CONTRACTS_OK: replacement, window size, untouched messages, digest guard, refusal");
    }
}
