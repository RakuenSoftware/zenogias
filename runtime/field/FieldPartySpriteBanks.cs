// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Disc;
namespace Xeno.Field;

/// <summary>The field module's three retained party sprite buffers (8005a414) and drawing ids (8006fabc).
/// Same-mode field changes retain their bytes; native kernel 8001b044/8001b3a8 reloads on graphics-mode changes,
/// and menu return 8007a370 reloads even when the ids did not change. These are transient assets, never save state.</summary>
public sealed class FieldPartySpriteBanks
{
    private readonly Dictionary<int, (int Drawing, SpriteBank Bank)> _banks = new();
    public readonly int[] Drawings = [0xff, 0xff, 0xff];
    public int Mode { get; private set; }
    public bool TryGet(int slot, out (int Drawing, SpriteBank Bank) loaded) => _banks.TryGetValue(slot, out loaded);

    public SpriteBank Load(int slot, int drawing, byte[] data, Action<SpriteBank, byte[]> replaced)
    {
        if ((uint)slot >= 3) throw new ArgumentOutOfRangeException(nameof(slot));
        Drawings[slot] = drawing;
        if (!_banks.TryGetValue(slot, out var loaded))
        {
            var bank = new SpriteBank(data); _banks[slot] = (drawing, bank); return bank;
        }
        byte[] previous = loaded.Bank.Data;
        loaded.Bank.Reload(data); _banks[slot] = (drawing, loaded.Bank);
        replaced(loaded.Bank, previous);
        return loaded.Bank;
    }

    public void Prepare(int mode, ReadOnlySpan<int> drawings, Func<int, byte[]> read, Action<SpriteBank, byte[]> replaced, bool force = false)
    {
        if (mode is not (1 or 2) || drawings.Length != 3) throw new ArgumentException("Native field graphics preparation needs mode 1/2 and three slots.");
        if (Mode == mode && !force) return;
        for (int slot = 0; slot < 3; slot++)
        {
            int drawing = drawings[slot]; Drawings[slot] = drawing;
            if (drawing != 0xff) Load(slot, drawing, read(drawing), replaced);
        }
        Mode = mode;
    }

    /// <summary>8001b158(0) on a restarted field (8004f30c set, 8001b044 -> 8001b07c) and 8007a370 after a menu: each slot's
    /// retained drawing (8006fabc, not ff) is read back into its own buffer and decoded there (8001b3a8 -> 80032eb4). The
    /// party list (+1d34) is not consulted and the prepared mode (8004f31c) is left as it is. False when no slot holds a
    /// drawing (nothing was prepared in this module lifetime).</summary>
    public bool Restore(Func<int, byte[]> read, Action<SpriteBank, byte[]> replaced)
    {
        bool any = false;
        for (int slot = 0; slot < 3; slot++)
        {
            int drawing = Drawings[slot];
            if (drawing == 0xff || !_banks.ContainsKey(slot)) continue;
            Load(slot, drawing, read(drawing), replaced); any = true;
        }
        return any;
    }

    /// <summary>8008bf38: later members move into the previous fixed buffer (8008bfe4 copies 14000h bytes), then ids shift.</summary>
    public void RemoveSlot(int slot, Action<SpriteBank, byte[]> replaced)
    {
        for (int index = slot; index < 2; index++)
        {
            int drawing = Drawings[index + 1];
            if (drawing != 0xff && _banks.TryGetValue(index + 1, out var next)) Load(index, drawing, (byte[])next.Bank.Data.Clone(), replaced);
            else Drawings[index] = drawing;
        }
        Drawings[2] = 0xff;
    }

    /// <summary>A module return must restore its buffers before it draws, even when the graphics mode repeats.</summary>
    public void InvalidateMode() => Mode = 0;
    /// <summary>A new field-module lifetime (title/load/world-map handoff) owns fresh buffers.</summary>
    public void Retire() { _banks.Clear(); Array.Fill(Drawings, 0xff); Mode = 0; }
}
