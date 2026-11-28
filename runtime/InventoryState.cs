// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

public struct ItemStack
{
    public int Item, Quantity;
}

/// <summary>The ordered inventory slots own item quantities. There is no second quantity database.</summary>
public sealed partial class InventoryState
{
    public ItemStack[][] Categories { get; set; } = [];
    public int Quantity(int encoded)
    {
        int category = encoded >> 8, item = encoded & 255;
        if ((uint)category >= Categories.Length || item == 0) return 0;
        foreach (var slot in Categories[category]) if (slot.Item == item) return slot.Quantity;
        return 0;
    }
    public void SetQuantity(int encoded, long quantity)
    {
        int category = encoded >> 8, item = encoded & 255;
        if ((uint)category >= Categories.Length || item == 0 || quantity is < 0 or > 99) throw new ArgumentOutOfRangeException(nameof(encoded));
        var bank = Categories[category];
        for (int index = 0; index < bank.Length; index++) if (bank[index].Item == item) { bank[index].Quantity = (int)quantity; return; }
        if (quantity != 0) throw new InvalidOperationException("An item quantity requires its existing ordered inventory slot.");
    }
    public int Slot(int category, int index)
    {
        int item = Categories[category][index].Item; return item == 0 ? -1 : (category << 8) | item;
    }
    public void SetSlot(int category, int index, int encoded)
    {
        var bank = Categories[category]; ref var slot = ref bank[index];
        if (encoded == -1)
        {
            if (slot.Quantity != 0) throw new InvalidOperationException("Cannot discard an occupied item stack.");
            slot = default; return;
        }
        int item = encoded & 255;
        if (encoded < 0 || encoded >> 8 != category || item == 0) throw new ArgumentOutOfRangeException(nameof(encoded));
        if (slot.Item == item) return;
        if (slot.Item != 0 && slot.Quantity != 0) throw new InvalidOperationException("Cannot replace an occupied item stack.");
        for (int other = 0; other < bank.Length; other++) if (other != index && bank[other].Item == item) throw new InvalidOperationException("An item already owns another ordered slot.");
        slot = new() { Item = item };
    }
    public bool Add(int category, int item, int amount)
    {
        if ((uint)category >= Categories.Length || item <= 0 || amount <= 0) throw new ArgumentOutOfRangeException(nameof(category));
        var bank = Categories[category]; int free = -1;
        for (int index = 0; index < bank.Length; index++)
        {
            if (bank[index].Item == 0) { if (free < 0) free = index; continue; }
            if (bank[index].Item != item) continue;
            if (bank[index].Quantity >= 99) return false;
            bank[index].Quantity = (int)Math.Min(99L, (long)bank[index].Quantity + amount); return true;
        }
        if (free < 0) return false;
        bank[free] = new() { Item = item, Quantity = Math.Min(99, amount) }; return true;
    }
}
