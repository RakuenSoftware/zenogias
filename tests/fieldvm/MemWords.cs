// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// The single words retail_field_cases.py writes before a handler and reads after it (its <c>mem</c> list, MEM_WORDS):
/// each retail address bound to the typed owner the runtime keeps it in.
/// </summary>
internal static class MemWords
{
    private const uint Campaign = 0x80160000, Entities = 0x801a0000, Battling = 0x80050618, Clip0 = 0x800b249c, Clip1 = 0x800ba590;

    private static (Func<long> Get, Action<long> Set) Bind(UnboundFieldHost host, uint address)
    {
        if (address >= Entities && address < Entities + 4 * 0x200)
        {
            var actor = host.Actor((int)(address - Entities) / 0x200);
            return ((address - Entities) % 0x200) switch
            {
                0xe4 => (() => actor.Character, v => actor.Character = (ushort)v),
                0x75 => (() => actor.Linked, v => actor.Linked = (byte)v),
                // +0x134: the runtime keeps bits 5..6 (SpriteDrawMode); the rest of the word is compared unchanged.
                0x134 => (() => actor.SpriteDrawMode << 5, v => actor.SpriteDrawMode = (int)(v >> 5) & 3),
                0xee => (() => (ushort)actor.SpriteLift, v => actor.SpriteLift = (short)v),
                var offset => throw new InvalidOperationException($"script entity +0x{offset:x} is not bound"),
            };
        }
        var screen = host.Screen;
        return address switch
        {
            0x8004f328 => (() => (uint)host.ClockMode, v => host.ClockMode = unchecked((int)v)),
            0x8004f318 => (() => (uint)host.ClockTicks, v => host.ClockTicks = unchecked((int)v)),
            0x800b2354 => (() => host.ControlsReversed, v => host.ControlsReversed = (int)v),
            // 80050618: 800379b4's word, read only by the Battling program (no field owner): written 0 by fe bf.
            Battling => (() => host.Calls.Exists(call => call.StartsWith("battling(", StringComparison.Ordinal)) ? 0 : BattlingWord, v => BattlingWord = v),
            >= Battling + 4 and < Battling + 10 => (() => host.BattlingBytes[address - Battling - 4], v => host.BattlingBytes[address - Battling - 4] = (int)v),
            Battling + 10 => (() => host.BattlingResult, v => host.BattlingResult = (int)v),
            Campaign + 0x22b6 => (() => host.Flags22B6, v => host.Flags22B6 = (int)v),
            Campaign + 0x1844 => (() => host.ThamesX, v => host.ThamesX = (int)v),
            Campaign + 0x1846 => (() => host.ThamesZ, v => host.ThamesZ = (int)v),
            Campaign + 0x184e => (() => host.DriftX, v => host.DriftX = (int)v),
            Campaign + 0x1852 => (() => host.DriftZ, v => host.DriftZ = (int)v),
            Clip0 => (() => (ushort)screen.ClipX, v => screen.ClipX = (short)v),
            Clip0 + 2 => (() => (ushort)screen.ClipY, v => screen.ClipY = (short)v),
            Clip0 + 4 => (() => (ushort)screen.ClipWidth, v => screen.ClipWidth = (short)v),
            Clip0 + 6 => (() => (ushort)screen.ClipHeight, v => screen.ClipHeight = (short)v),
            // Environment 1 is environment 0 with y + 0x100 (80071f64).
            Clip1 => (() => (ushort)screen.ClipX, _ => { }),
            Clip1 + 2 => (() => (ushort)(screen.ClipY + 0x100), _ => { }),
            Clip1 + 4 => (() => (ushort)screen.ClipWidth, _ => { }),
            Clip1 + 6 => (() => (ushort)screen.ClipHeight, _ => { }),
            _ => throw new InvalidOperationException($"word {address:x8} is not bound"),
        };
    }

    private static long BattlingWord;

    public static void Load(UnboundFieldHost host, JsonElement item)
    {
        if (!item.TryGetProperty("mem", out var words)) return;
        foreach (var word in words.EnumerateArray()) Bind(host, word[0].GetUInt32()).Set(word[2].GetInt64());
    }

    public static string? Diff(UnboundFieldHost host, JsonElement item, JsonElement after)
    {
        if (!item.TryGetProperty("mem", out var words)) return null;
        int index = 0;
        foreach (var word in words.EnumerateArray())
        {
            uint address = word[0].GetUInt32(); string kind = word[1].GetString()!;
            long expected = after.GetProperty("mem")[index++].GetInt64(), actual = Bind(host, address).Get();
            if (address % 0x200 == 0x134 && address >= Entities && address < Entities + 0x800) { expected &= 0x60; actual &= 0x60; }
            long mask = kind switch { "B" => 0xff, "H" or "h" => 0xffff, _ => 0xffffffff };
            if ((expected & mask) != (actual & mask)) return $"word {address:x8} retail {expected & mask:x}, runtime {actual & mask:x}";
        }
        return null;
    }
}
