// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Xeno.Disc;

public enum RecordWidth { U8, U16, U32, S32 }
public readonly record struct RecordField(string Name, int Offset, RecordWidth Width)
{
    public long Read(ReadOnlySpan<byte> record) => Width switch
    {
        RecordWidth.U8 => record[Offset],
        RecordWidth.U16 => BinaryPrimitives.ReadUInt16LittleEndian(record[Offset..]),
        RecordWidth.U32 => BinaryPrimitives.ReadUInt32LittleEndian(record[Offset..]),
        _ => BinaryPrimitives.ReadInt32LittleEndian(record[Offset..]),
    };
}

/// <summary>
/// The 0xa4-byte character record (kernel 8006d8a0 + character * 0xa4; also the base of every enemy record) and the
/// 0xa4-byte Gear record (kernel +0x978 + gear * 0xa4; enemy record +0xa4), as named fields. The names are the ones
/// <c>CharacterState</c> binds, so a record decoded here loads through the same binder as the roster.
/// </summary>
public static class CharacterRecordLayout
{
    public const int Size = 0xa4;
    public static readonly RecordField[] Character =
    [
        new("hp", 0x4c, RecordWidth.U16), new("max_hp", 0x4e, RecordWidth.U16), new("ep", 0x50, RecordWidth.U16), new("max_ep", 0x52, RecordWidth.U16),
        new("armour", 0x2d, RecordWidth.U8), new("command_loadout", 0x56, RecordWidth.U8), new("weapon_id", 0x6a, RecordWidth.U8), new("accessory_0", 0x74, RecordWidth.U8),
        new("accessory_1", 0x75, RecordWidth.U8), new("accessory_2", 0x76, RecordWidth.U8), new("power_trait0", 0x4, RecordWidth.U8), new("power_trait1", 0xc, RecordWidth.U8),
        new("power_trait2", 0x14, RecordWidth.U8), new("power_trait3", 0x1c, RecordWidth.U8), new("attack", 0x58, RecordWidth.U8), new("defence", 0x59, RecordWidth.U8),
        new("agility", 0x5a, RecordWidth.U8), new("ether", 0x5b, RecordWidth.U8), new("ether_defence", 0x5c, RecordWidth.U8), new("hit", 0x5e, RecordWidth.U8),
        new("evade", 0x5f, RecordWidth.U8), new("special_accuracy", 0x60, RecordWidth.U8), new("learning_rate", 0x55, RecordWidth.U8), new("learning_modifier", 0xa1, RecordWidth.U8),
        new("proficiency_0", 0x90, RecordWidth.U16), new("proficiency_1", 0x92, RecordWidth.U16), new("proficiency_2", 0x94, RecordWidth.U16), new("proficiency_3", 0x96, RecordWidth.U16),
        new("proficiency_4", 0x98, RecordWidth.U16), new("proficiency_5", 0x9a, RecordWidth.U16), new("proficiency_6", 0x9c, RecordWidth.U16), new("physical_exp", 0x3c, RecordWidth.U32),
        new("ether_exp", 0x40, RecordWidth.U32), new("physical_exp_remaining", 0x44, RecordWidth.S32), new("ether_exp_remaining", 0x48, RecordWidth.S32), new("ether_level", 0x63, RecordWidth.U8),
        new("level", 0x62, RecordWidth.U8), new("kill_tracker", 0x3a, RecordWidth.U16), new("commands_enabled", 0x7a, RecordWidth.U16), new("weight_base", 0x77, RecordWidth.U8),
        new("weight_extra", 0x78, RecordWidth.U8), new("attack_bonus", 0x28, RecordWidth.U8), new("defence_bonus", 0x29, RecordWidth.U8), new("agility_bonus", 0x2a, RecordWidth.U8),
        new("ether_bonus", 0x2b, RecordWidth.U8), new("ether_defence_bonus", 0x2c, RecordWidth.U8), new("hit_bonus", 0x2e, RecordWidth.U8), new("evade_bonus", 0x2f, RecordWidth.U8),
        new("bonus30", 0x30, RecordWidth.U8), new("bonus31", 0x31, RecordWidth.U8), new("weapon_trait0", 0x0, RecordWidth.U16), new("weapon_trait2", 0x2, RecordWidth.U8),
        new("weapon_trait3", 0x3, RecordWidth.U8), new("second_weapon_trait0", 0x18, RecordWidth.U16), new("second_weapon_trait2", 0x1a, RecordWidth.U8), new("second_weapon_trait3", 0x1b, RecordWidth.U8),
        new("ammunition_0", 0x6f, RecordWidth.U8), new("ammunition_1", 0x70, RecordWidth.U8), new("ammunition_2", 0x71, RecordWidth.U8), new("ammunition_3", 0x72, RecordWidth.U8),
        new("weight_tenths", 0x79, RecordWidth.U8), new("extra_gun_0", 0x6b, RecordWidth.U8), new("extra_gun_1", 0x6c, RecordWidth.U8), new("extra_gun_2", 0x6d, RecordWidth.U8),
        new("extra_gun_3", 0x6e, RecordWidth.U8), new("status32", 0x32, RecordWidth.U16), new("status34", 0x34, RecordWidth.U16), new("status36", 0x36, RecordWidth.U16),
        new("status38", 0x38, RecordWidth.U16), new("status7c", 0x7c, RecordWidth.U16), new("status7e", 0x7e, RecordWidth.U16), new("status80", 0x80, RecordWidth.U16),
        new("status82", 0x82, RecordWidth.U16), new("status84", 0x84, RecordWidth.U16), new("status86", 0x86, RecordWidth.U16), new("status88", 0x88, RecordWidth.U16),
        new("status8a", 0x8a, RecordWidth.U16), new("status8c", 0x8c, RecordWidth.U16), new("status8e", 0x8e, RecordWidth.U16),
    ];
    public static readonly RecordField[] Gear =
    [
        new("gear_hp", 0x60, RecordWidth.U32), new("gear_max_hp", 0x64, RecordWidth.U32), new("gear_fuel", 0x38, RecordWidth.U16), new("gear_max_fuel", 0x3a, RecordWidth.U16),
        new("gear_status7c", 0x7c, RecordWidth.U16), new("gear_agility", 0x98, RecordWidth.U8), new("gear_engine_output", 0x3c, RecordWidth.U8), new("gear_power_scale", 0x3f, RecordWidth.U8),
        new("gear_armour", 0x70, RecordWidth.U16), new("gear_power_trait0", 0x12, RecordWidth.U8), new("gear_power_trait1", 0x1a, RecordWidth.U8), new("gear_power_trait2", 0x22, RecordWidth.U8),
        new("gear_status80", 0x80, RecordWidth.U16), new("gear_status82", 0x82, RecordWidth.U16), new("gear_status84", 0x84, RecordWidth.U16), new("gear_status86", 0x86, RecordWidth.U16),
        new("gear_frame_id", 0x2, RecordWidth.U8), new("gear_engine_id", 0x3, RecordWidth.U8), new("gear_primary_weapon_id", 0x4, RecordWidth.U8), new("gear_secondary_weapon_id", 0x5, RecordWidth.U8),
        new("gear_tertiary_weapon_id", 0x7, RecordWidth.U8), new("gear_armour_id", 0x8, RecordWidth.U8), new("gear_second_gun_id", 0xf, RecordWidth.U8), new("gear_attribute74", 0x74, RecordWidth.U8),
        new("gear_weapon_id", 0xc, RecordWidth.U8), new("gear_engine_scale", 0x3d, RecordWidth.U8), new("gear_engine_response", 0x3e, RecordWidth.U8), new("gear_armour_bonus", 0x40, RecordWidth.U16),
        new("gear_ether_defence_bonus", 0x42, RecordWidth.U16), new("gear_accessory_weight", 0x44, RecordWidth.U16), new("gear_ability_flags", 0x48, RecordWidth.U16), new("gear_weight_penalty", 0x4a, RecordWidth.U8),
        new("gear_accuracy_bonus", 0x4c, RecordWidth.U8), new("gear_power_bonus", 0x4d, RecordWidth.U8), new("gear_attribute4e", 0x4e, RecordWidth.U8), new("gear_special_options", 0x4f, RecordWidth.U8),
        new("gear_element_fire", 0x50, RecordWidth.U8), new("gear_element_water", 0x51, RecordWidth.U8), new("gear_element_wind", 0x52, RecordWidth.U8), new("gear_element_earth", 0x53, RecordWidth.U8),
        new("gear_attribute54", 0x54, RecordWidth.U8), new("gear_attribute55", 0x55, RecordWidth.U8), new("gear_attribute56", 0x56, RecordWidth.U8), new("gear_attribute57", 0x57, RecordWidth.U8),
        new("gear_weapon_flags0", 0x5c, RecordWidth.U8), new("gear_weapon_flags1", 0x5d, RecordWidth.U8), new("gear_weapon_flags2", 0x5e, RecordWidth.U8), new("gear_weapon_flags3", 0x5f, RecordWidth.U8),
        new("gear_weight", 0x68, RecordWidth.U16), new("gear_ailment_mask", 0x6e, RecordWidth.U16), new("gear_ether_defence", 0x72, RecordWidth.U16), new("gear_weight_capacity", 0x75, RecordWidth.U8),
        new("gear_status7e", 0x7e, RecordWidth.U16), new("gear_frame_attribute9c", 0x9c, RecordWidth.U8), new("gear_frame_attribute9d", 0x9d, RecordWidth.U8), new("gear_frame_attribute9e", 0x9e, RecordWidth.U8),
        new("gear_frame_attribute9f", 0x9f, RecordWidth.U8), new("gear_weapon_status_mask0", 0x10, RecordWidth.U16), new("gear_weapon_accuracy0", 0x13, RecordWidth.U8), new("gear_weapon_status_chance0", 0x14, RecordWidth.U8),
        new("gear_weapon_status_mask1", 0x18, RecordWidth.U16), new("gear_weapon_accuracy1", 0x1b, RecordWidth.U8), new("gear_weapon_status_chance1", 0x1c, RecordWidth.U8), new("gear_weapon_status_mask2", 0x20, RecordWidth.U16),
        new("gear_weapon_accuracy2", 0x23, RecordWidth.U8), new("gear_weapon_status_chance2", 0x24, RecordWidth.U8), new("gear_accessory_0", 0x9, RecordWidth.U8), new("gear_accessory_1", 0xa, RecordWidth.U8),
        new("gear_accessory_2", 0xb, RecordWidth.U8), new("gear_status_duration_0", 0x88, RecordWidth.U8), new("gear_status_duration_1", 0x89, RecordWidth.U8), new("gear_status_duration_2", 0x8a, RecordWidth.U8),
        new("gear_status_duration_3", 0x8b, RecordWidth.U8), new("gear_status_duration_4", 0x8c, RecordWidth.U8), new("gear_status_duration_5", 0x8d, RecordWidth.U8), new("gear_status_duration_6", 0x8e, RecordWidth.U8),
        new("gear_status_duration_7", 0x8f, RecordWidth.U8), new("gear_status_duration_8", 0x90, RecordWidth.U8), new("gear_status_duration_9", 0x91, RecordWidth.U8), new("gear_status_duration_10", 0x92, RecordWidth.U8),
        new("gear_status_duration_11", 0x93, RecordWidth.U8), new("gear_status_duration_12", 0x94, RecordWidth.U8), new("gear_status_duration_13", 0x95, RecordWidth.U8), new("gear_status_duration_14", 0x96, RecordWidth.U8),
        new("gear_status_duration_15", 0x97, RecordWidth.U8),
    ];

    /// <summary>The named fields of a character record and, when given, its Gear record, as one JSON object.</summary>
    public static JsonDocument Fields(ReadOnlySpan<byte> character, ReadOnlySpan<byte> gear)
    {
        if (character.Length < Size || gear.Length != 0 && gear.Length < Size) throw new InvalidDataException("A character or Gear record is shorter than 0xa4 bytes.");
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var field in Character) writer.WriteNumber(field.Name, field.Read(character));
            if (gear.Length != 0) foreach (var field in Gear) writer.WriteNumber(field.Name, field.Read(gear));
            writer.WriteEndObject();
        }
        return JsonDocument.Parse(stream.ToArray());
    }
}

/// <summary>One enemy of an enemy set (directory 13 file 2s, records of 0x170 bytes from +0x32).</summary>
public sealed class EnemyRecord
{
    public const int Start = 0x32, Size = 0x170, Count = 8;
    public required int Type { get; init; }
    public required byte[] Bytes { get; init; }
    public ReadOnlySpan<byte> Character => Bytes.AsSpan(0, CharacterRecordLayout.Size);
    public ReadOnlySpan<byte> Gear => Bytes.AsSpan(CharacterRecordLayout.Size, CharacterRecordLayout.Size);
    public uint Exp => BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(0x14c));
    public int Gold => BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(0x156));
    /// <summary>(chance, item, category) of the primary (0) and secondary (1) drop: +0x150/+0x152/+0x154 + n.</summary>
    public (int Chance, int Item, int Category) Drop(int priority) => (Bytes[0x150 + priority], Bytes[0x152 + priority], Bytes[0x154 + priority]);
    public int EntityFlags => Bytes[0x15a];
    public int StopTicks => Bytes[0x15c];
    public ReadOnlySpan<byte> StatusTimers => Bytes.AsSpan(0x15d, 13);

    public static EnemyRecord[] ReadSet(byte[] file)
    {
        if (file.Length < Start + Count * Size) throw new InvalidDataException($"Enemy set is {file.Length} bytes; {Count} records need {Start + Count * Size:#x}.");
        var records = new EnemyRecord[Count];
        for (int type = 0; type < Count; type++) records[type] = new() { Type = type, Bytes = file[(Start + type * Size)..(Start + (type + 1) * Size)] };
        return records;
    }
}

/// <summary>
/// One 32-byte formation row of an encounter block: enemy set (0), flags (1), arena (2), event (3), party rows (4-6),
/// enemy values (8-15: type in bits 0-6, 127 none, bit 7 mounted), enemy flags (16-23: bit 7 hidden), enemy rows
/// (24-31, bits 0-6).
/// </summary>
public readonly record struct BattleFormation(byte[] Row)
{
    public int EnemySet => Row[0];
    public int Flags => Row[1];
    public int Arena => Row[2];
    public int Event => Row[3];
    public int PartyRow(int slot) => Row[4 + slot];
    public bool HasEnemy(int index) => (Row[8 + index] & 127) != 127;
    public int EnemyType(int index) => Row[8 + index] & 127;
    public bool EnemyMounted(int index) => (Row[8 + index] & 128) != 0;
    public bool EnemyHidden(int index) => (Row[16 + index] & 128) != 0;
    public int EnemyRow(int index) => Row[24 + index] & 127;
    /// <summary>Flag 0x20: the battle event program runs at entry. Flag 8: no result screen. Flag 0x10: guest Gears.</summary>
    public bool EventEnabled => (Flags & 0x20) != 0;
}

/// <summary>Formation spots, Gear spots and jump routes of an arena configuration (dir 15 file 5+2a, after its u32).</summary>
public sealed class BattleLayout
{
    /// <summary>[row 0-7][member 0-7] (x, z) in engine units: config +4 + row*32 + member*4 (80087edc reads all eight rows).</summary>
    public required (double X, double Z)[][] Positions { get; init; }
    /// <summary>[row 0-7][side 0 party, 1 enemy]: config +0x100 + row*8 + side*4.</summary>
    public required (double X, double Z)[][] GearPositions { get; init; }
    /// <summary>[origin][target]: waypoints read by initJumpData 800877e0 (selector &amp; 7 picks config + n*32; bit 7 jumps).</summary>
    public required List<(double X, double Z, bool Jump)>[][] Routes { get; init; }
    /// <summary>[origin][target]: config +0x140 + (origin*8 + target)*8 is zero.</summary>
    public required bool[][] Accessible { get; init; }

    public static BattleLayout Read(byte[] config, bool anyOnFoot)
    {
        (double, double) Point(int at) => (BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(at)) / 64.0, BinaryPrimitives.ReadInt16LittleEndian(config.AsSpan(at + 2)) / 64.0);
        var positions = new (double, double)[8][]; var gears = new (double, double)[8][]; var routes = new List<(double, double, bool)>[8][]; var accessible = new bool[8][];
        for (int row = 0; row < 8; row++) { positions[row] = new (double, double)[8]; for (int member = 0; member < 8; member++) positions[row][member] = Point(4 + row * 32 + member * 4); }
        for (int row = 0; row < 8; row++) gears[row] = [Point(0x100 + row * 8), Point(0x104 + row * 8)];
        for (int origin = 0; origin < 8; origin++)
        {
            routes[origin] = new List<(double, double, bool)>[8]; accessible[origin] = new bool[8];
            for (int target = 0; target < 8; target++)
            {
                int at = 0x140 + (origin * 8 + target) * 8; var route = new List<(double, double, bool)>();
                accessible[origin][target] = config[at] == 0;
                if (anyOnFoot)
                    for (int k = 1; k < 8; k++)
                    {
                        int selector = config[at + k]; if (selector == 255) break;
                        var (x, z) = Point((selector & 7) * 32); route.Add((x, z, (selector & 128) != 0));
                    }
                routes[origin][target] = route;
            }
        }
        return new() { Positions = positions, GearPositions = gears, Routes = routes, Accessible = accessible };
    }
}

/// <summary>A battle's disc data: the formation row, its enemy set, the arena configuration's layout.</summary>
public sealed class BattleSource
{
    public const int EnemyDirectory = 13;
    public required BattleFormation Formation { get; init; }
    public required EnemyRecord[] Enemies { get; init; }
    public required byte[] ArenaConfiguration { get; init; }

    public static BattleSource Load(XenoDisc disc, byte[] formationRow)
    {
        var formation = new BattleFormation(formationRow);
        var raw = disc.DirectoryFile(BattleArenaSource.ArenaDirectory, 5 + formation.Arena * 2);
        if (raw.Length < 4 + 0x514) throw new InvalidDataException($"Arena {formation.Arena} configuration is {raw.Length} bytes.");
        return new() { Formation = formation, Enemies = EnemyRecord.ReadSet(disc.DirectoryFile(EnemyDirectory, formation.EnemySet * 2)), ArenaConfiguration = raw[4..] };
    }
}
