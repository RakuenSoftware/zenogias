// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Wol.Engine.World;

namespace Xeno;

/// <summary>A dialogue whose text holds original number controls (0F 09/0A/0C). Retail 8007f8dc copies
/// script variables 16+2n into window words +70+4n as the window opens; 80033cf0 formats that word when the
/// text reaches the control. The opened text is therefore fixed by the register words read at open.</summary>
public sealed class DialogueNumberTemplate
{
    private readonly record struct Slot(int Offset, int Register, string Digits, string? Minus, string? Plus);
    private readonly string _text; private readonly DialogueToken[] _tokens; private readonly int[] _precedingSlots; private readonly Slot[] _slots;
    private readonly int _autoClose, _columns, _lines;
    private readonly Dictionary<string, DialogueMessage> _opened = new(StringComparer.Ordinal);
    public int RegisterMask { get; }

    private DialogueNumberTemplate(string text, DialogueToken[] tokens, int[] precedingSlots, Slot[] slots, int autoClose, int columns, int lines)
    {
        _text = text; _tokens = tokens; _precedingSlots = precedingSlots; _slots = slots; _autoClose = autoClose; _columns = columns; _lines = lines;
        foreach (var slot in slots) RegisterMask |= 1 << slot.Register;
    }

    /// <summary>Null when the installed message has no number control.</summary>
    public static DialogueNumberTemplate? Load(JsonElement message)
    {
        if (!message.TryGetProperty("tokens", out var controls)) return null;
        var tokens = new List<DialogueToken>(); var preceding = new List<int>(); var slots = new List<Slot>();
        foreach (var token in controls.EnumerateArray())
        {
            string type = token.GetProperty("type").GetString()!; int offset = token.GetProperty("offset").GetInt32();
            if (type == "number")
            {
                int register = token.GetProperty("register").GetInt32(); string digits = token.GetProperty("digits").GetString()!;
                bool signed = token.TryGetProperty("minus", out var minus);
                if ((uint)register > 3 || digits.Length != 10 || signed != token.TryGetProperty("plus", out var plus)) throw new ArgumentException("Invalid original dialogue number control.");
                slots.Add(new(offset, register, digits, signed ? minus.GetString() : null, signed ? plus.GetString() : null)); continue;
            }
            var kind = type switch
            {
                "page" => DialogueTokenKind.Page, "pause" => DialogueTokenKind.Pause, "confirm_window" => DialogueTokenKind.ConfirmWindow, "auto_close" => DialogueTokenKind.AutoClose, "confirm_pause" => DialogueTokenKind.ConfirmPause, "rate" => DialogueTokenKind.Rate, "character_delay" => DialogueTokenKind.CharacterDelay,
                var name => throw new ArgumentException("Unbound dialogue control: " + name)
            };
            preceding.Add(slots.Count); // Source order: a control after the number at the same offset follows its digits.
            tokens.Add(new(kind, offset, token.TryGetProperty(kind is DialogueTokenKind.Rate or DialogueTokenKind.CharacterDelay ? "value" : "ticks", out var ticks) ? ticks.GetInt32() : 0, token.TryGetProperty("confirmed_ticks", out var confirmed) ? confirmed.GetInt32() : 0, token.TryGetProperty("timeout_choice", out var choice) ? choice.GetInt32() : 0));
        }
        if (slots.Count == 0) return null;
        bool sized = message.TryGetProperty("dimensions", out var size);
        var template = new DialogueNumberTemplate(message.GetProperty("text").GetString()!, tokens.ToArray(), preceding.ToArray(), slots.ToArray(), message.TryGetProperty("auto_close_ticks", out var close) ? close.GetInt32() : 0,
            sized && size.TryGetProperty("width", out var width) ? width.GetInt32() : 68, sized && size.TryGetProperty("height", out var height) ? height.GetInt32() : 4);
        template.Open([0, 0, 0, 0]); // Validates offsets against the engine message rules at load.
        return template;
    }

    /// <summary>The message as opened with these window register words (index = register 0-3).</summary>
    public DialogueMessage Open(ReadOnlySpan<long> registers)
    {
        var inserted = new string[_slots.Length];
        for (int index = 0; index < _slots.Length; index++) { var slot = _slots[index]; inserted[index] = DialogueNumberFormat.Format(registers[slot.Register], slot.Digits, slot.Minus, slot.Plus); }
        string key = string.Join('\u0001', inserted);
        if (_opened.TryGetValue(key, out var prepared)) return prepared;
        var offsets = new int[_slots.Length];
        for (int index = 0; index < offsets.Length; index++) offsets[index] = _slots[index].Offset;
        string text = DialogueNumberFormat.Compose(_text, offsets, inserted, out var shifts);
        var tokens = new DialogueToken[_tokens.Length];
        for (int index = 0; index < tokens.Length; index++) tokens[index] = _tokens[index] with { Offset = _tokens[index].Offset + shifts[_precedingSlots[index]] };
        if (_opened.Count >= 64) _opened.Clear();
        return _opened[key] = new DialogueMessage(text, tokens, _autoClose, _columns, _lines);
    }
}
