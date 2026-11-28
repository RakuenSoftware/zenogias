// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Xeno.Tests;

/// <summary>Runtime number insertion against the retail routine's output (tests/validate_dialogue_numbers.py).</summary>
public static class DialogueNumberContracts
{
    public static void Run(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int formats = 0, composed = 0;
        foreach (var item in document.RootElement.GetProperty("format").EnumerateArray())
        {
            string? minus = item.GetProperty("minus").ValueKind == JsonValueKind.Null ? null : item.GetProperty("minus").GetString();
            string? plus = item.GetProperty("plus").ValueKind == JsonValueKind.Null ? null : item.GetProperty("plus").GetString();
            string actual = DialogueNumberFormat.Format(item.GetProperty("value").GetInt64(), item.GetProperty("digits").GetString()!, minus, plus);
            if (actual != item.GetProperty("text").GetString()) throw new InvalidOperationException($"Number {item.GetProperty("value")}: {actual} != {item.GetProperty("text")}");
            formats++;
        }
        foreach (var item in document.RootElement.GetProperty("compose").EnumerateArray())
        {
            var message = item.GetProperty("message"); var registers = new List<long>();
            foreach (var register in item.GetProperty("registers").EnumerateArray()) registers.Add(register.GetInt64());
            var offsets = new List<int>(); var inserted = new List<string>(); var controls = new List<(string Type, int Offset, int Preceding)>();
            foreach (var token in message.GetProperty("tokens").EnumerateArray())
            {
                string type = token.GetProperty("type").GetString()!; int offset = token.GetProperty("offset").GetInt32();
                if (type != "number") { controls.Add((type, offset, offsets.Count)); continue; }
                offsets.Add(offset);
                inserted.Add(DialogueNumberFormat.Format(registers[token.GetProperty("register").GetInt32()], token.GetProperty("digits").GetString()!,
                    token.TryGetProperty("minus", out var minus) ? minus.GetString() : null, token.TryGetProperty("plus", out var plus) ? plus.GetString() : null));
            }
            string text = DialogueNumberFormat.Compose(message.GetProperty("text").GetString()!, offsets.ToArray(), inserted.ToArray(), out var shifts);
            if (text != item.GetProperty("text").GetString()) throw new InvalidOperationException($"Field {item.GetProperty("field")} dialogue {item.GetProperty("dialog")}: '{text}' != '{item.GetProperty("text")}'");
            var expected = item.GetProperty("tokens"); if (expected.GetArrayLength() != controls.Count) throw new InvalidOperationException("Number insertion changed the control count.");
            for (int index = 0; index < controls.Count; index++)
                if (expected[index].GetProperty("type").GetString() != controls[index].Type || expected[index].GetProperty("offset").GetInt32() != controls[index].Offset + shifts[controls[index].Preceding])
                    throw new InvalidOperationException($"Field {item.GetProperty("field")} dialogue {item.GetProperty("dialog")} control {index} moved to the wrong offset.");
            composed++;
        }
        Console.WriteLine($"XENO_DIALOGUE_NUMBER_RUNTIME_PASS format_cases={formats} compose_cases={composed} retail_reference=1");
    }
}
