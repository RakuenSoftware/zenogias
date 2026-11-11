using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>The kernel's New Game block (directory 16 file 1), the image of the campaign state at 8006d634.</summary>
    public const int NewGameDirectory = 16, NewGameFile = 1;
    /// <summary>(category, item ids, quantities, slots) of the five inventory banks in the state block.</summary>
    private static readonly (int Category, int Ids, int Quantities, int Count)[] InventoryBanks = [(0, 0x2026, 0x1f90, 150), (1, 0x1d9c, 0x1d38, 100), (2, 0x1ec8, 0x1e00, 200), (3, 0x2120, 0x20bc, 100), (4, 0x221a, 0x2184, 150)];

    /// <summary>
    /// A campaign as New Game starts it: the kernel's state image. Eleven 0xa4-byte character records at +26ch (each
    /// names its Gear at +a0h; Gear records at +978h), ability records at +16c0h (0x20 each: words 0-3, gear command
    /// flags +1ah, AP per turn +17h), recruited word +1d30h, party frame word +1d32h, party slots +1d34h, gold +1924h,
    /// the inventory banks, the loaded-ammunition counters +22b8h and the party lock word +2318h. The character and
    /// Gear records load through the one record binder (<see cref="CharacterRecordLayout"/>, CharacterState.ReadDisc).
    /// </summary>
    public static XenoWorld NewGame(byte[] kernel)
    {
        if (kernel.Length < 0x231c) throw new InvalidDataException("Truncated New Game state block.");
        int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(kernel.AsSpan(at));
        var world = new XenoWorld(); int locked = U16(0x2318), available = U16(0x1d30);
        for (int id = 0; id < 11; id++)
        {
            int record = 0x26c + id * CharacterRecordLayout.Size, gear = (sbyte)kernel[record + 0xa0], ability = 0x16c0 + id * 0x20;
            if (gear is < -1 or >= 20) throw new InvalidDataException($"Character {id} names Gear {gear}.");
            using var fields = CharacterRecordLayout.Fields(kernel.AsSpan(record, CharacterRecordLayout.Size), gear >= 0 ? kernel.AsSpan(0x978 + gear * CharacterRecordLayout.Size, CharacterRecordLayout.Size) : []);
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream))
            {
                w.WriteStartObject();
                foreach (var field in fields.RootElement.EnumerateObject()) field.WriteTo(w);
                w.WriteNumber("ap_per_turn", kernel[ability + 0x17]); w.WriteNumber("gear_command_flags", U16(ability + 0x1a));
                for (int word = 0; word < 4; word++) w.WriteNumber($"abilities_{word}", U16(ability + word * 2));
                w.WriteBoolean("party_locked", (locked & (1 << id)) != 0);
                w.WriteEndObject();
            }
            using var merged = JsonDocument.Parse(stream.ToArray());
            var character = CharacterState.ReadDisc(id, merged.RootElement);
            character.Gear.Id = gear; character.Available = (available & (1 << id)) != 0;
            world.Roster.AddInactive(character);
        }
        if ((available & (1 << FieldGuest)) != 0) world.GuestRecruited = true;
        world.PartyFrameMask = (uint)U16(0x1d32);
        for (int slot = 0; slot < 3; slot++)
        {
            int member = kernel[0x1d34 + slot]; if (member == EmptyPartySlot) continue;
            if (member > FieldGuest) throw new InvalidDataException($"New Game party slot {slot} holds {member}.");
            world.JoinParty(member);
        }
        world.Gold = BinaryPrimitives.ReadUInt32LittleEndian(kernel.AsSpan(0x1924));
        for (int index = 0; index < world.AmmunitionCounters.Length; index++) world.AmmunitionCounters[index] = kernel[0x22b8 + index];
        var categories = new ItemStack[InventoryBanks.Length][];
        foreach (var (category, ids, quantities, count) in InventoryBanks)
        {
            categories[category] = new ItemStack[count];
            for (int slot = 0; slot < count; slot++) if (kernel[ids + slot] != 255 && kernel[quantities + slot] > 0) categories[category][slot] = new() { Item = kernel[ids + slot], Quantity = Math.Min(99, (int)kernel[quantities + slot]) };
        }
        world.Inventory.Categories = categories;
        return world;
    }
}
