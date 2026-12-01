// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>
/// The battle entity record (800ccce8 + slot*0x170: the 0xa4-byte character record, then the Gear record at +0xa4)
/// as the enemy AI's property accessors reach it. Byte accessor 80079ed8 (table 8006fb7c, 24 selectors) and word
/// accessor 8007a280 (table 8006fbdc, 24 selectors) turn a selector into an entity offset and read (a3 != 0) or
/// store (a3 == 0) there. Each offset is bound to the typed owner named by <see cref="Xeno.Disc.CharacterRecordLayout"/>;
/// an offset with no owner stops with a precise error.
/// </summary>
public static class EntityRecordFields
{
    /// <summary>8006fb7c: entity byte offset per selector (read from the 24 cases 80079f00..8007a23c).</summary>
    public static ReadOnlySpan<int> ByteSelectors => [0x4, 0x56, 0xe0, 0xe3, 0x58, 0x59, 0x5a, 0x2d, 0x5d, 0x5b, 0x5c, 0x5e, 0x5f, 0x60, 0x61, 0x64, 0x65, 0x66, 0x67, 0x13c, 0xb6, 0x140, 0x141, 0x142];
    /// <summary>8006fbdc: entity halfword offset per selector (cases 8007a2a8..8007a5e4).</summary>
    public static ReadOnlySpan<int> WordSelectors => [0x4e, 0x4c, 0x7c, 0x7e, 0x80, 0x82, 0x84, 0x86, 0x88, 0x8a, 0x8c, 0x8e, 0x110, 0x114, 0x116, 0x120, 0x122, 0x124, 0x126, 0x128, 0x12a, 0x34, 0x36, 0x38];

    private const int GearRecord = 0xa4;

    public static int ByteOffset(int selector) => (uint)selector < (uint)ByteSelectors.Length ? ByteSelectors[selector] : throw new ArgumentOutOfRangeException(nameof(selector), $"Byte property selector {selector} is past the 24 cases of 8006fb7c.");
    public static int WordOffset(int selector) => (uint)selector < (uint)WordSelectors.Length ? WordSelectors[selector] : throw new ArgumentOutOfRangeException(nameof(selector), $"Word property selector {selector} is past the 24 cases of 8006fbdc.");

    /// <summary>The byte at an entity offset (lbu).</summary>
    public static int ReadByte(CharacterState record, int offset) => (int)(Read(record, offset, 1) & 0xff);
    /// <summary>The halfword at an entity offset (lhu).</summary>
    public static int ReadWord(CharacterState record, int offset) => (int)(Read(record, offset, 2) & 0xffff);
    public static void WriteByte(CharacterState record, int offset, int value) => Write(record, offset, 1, value & 0xff);
    public static void WriteWord(CharacterState record, int offset, int value) => Write(record, offset, 2, value & 0xffff);

    private static long Read(CharacterState c, int offset, int width)
    {
        var g = c.Gear;
        return (offset, width) switch
        {
            (0x4, 1) => c.PowerTrait0,
            (0x2d, 1) => c.Armour,
            (0x56, 1) => c.CommandLoadout,
            (0x58, 1) => c.CombatAttack,
            (0x59, 1) => c.CombatDefence,
            (0x5a, 1) => c.CombatAgility,
            (0x5b, 1) => c.CombatEther,
            (0x5c, 1) => c.CombatEtherDefence,
            (0x5e, 1) => c.CombatHit,
            (0x5f, 1) => c.CombatEvade,
            (0x60, 1) => c.SpecialAccuracy,
            (0x4c, 2) => c.Hp,
            (0x4e, 2) => c.CombatMaxHp,
            (0x34, 2) => c.Status34,
            (0x36, 2) => c.Status36,
            (0x38, 2) => c.Status38,
            (0x7c, 2) => c.Status7c,
            (0x7e, 2) => c.Status7e,
            (0x80, 2) => c.Status80,
            (0x82, 2) => c.Status82,
            (0x84, 2) => c.Status84,
            (0x86, 2) => c.Status86,
            (0x88, 2) => c.Status88,
            (0x8a, 2) => c.Status8a,
            (0x8c, 2) => c.Status8c,
            (0x8e, 2) => c.Status8e,
            (GearRecord + 0x12, 1) => g.PowerTrait0,
            (GearRecord + 0x3c, 1) => g.EngineOutput,
            (GearRecord + 0x3f, 1) => g.PowerScale,
            // Gear +5ch..+5fh, the weapon flag bytes (800ae34c's timeline effect number reads +5dh + n).
            (GearRecord + 0x5c, 1) => g.WeaponFlags0,
            (GearRecord + 0x5d, 1) => g.WeaponFlags1,
            (GearRecord + 0x5e, 1) => g.WeaponFlags2,
            (GearRecord + 0x5f, 1) => g.WeaponFlags3,
            (GearRecord + 0x98, 1) => g.Agility,
            (GearRecord + 0x9c, 1) => g.FrameAttribute9c,
            (GearRecord + 0x9d, 1) => g.FrameAttribute9d,
            (GearRecord + 0x9e, 1) => g.FrameAttribute9e,
            (GearRecord + 0x70, 2) => g.Armour,
            (GearRecord + 0x72, 2) => g.EtherDefence,
            (GearRecord + 0x7c, 2) => g.Status7c,
            (GearRecord + 0x7e, 2) => g.Status7e,
            (GearRecord + 0x80, 2) => g.Status80,
            (GearRecord + 0x82, 2) => g.Status82,
            (GearRecord + 0x84, 2) => g.Status84,
            (GearRecord + 0x86, 2) => g.Status86,
            _ => throw new NotSupportedException($"Entity offset 0x{offset:x} ({width} bytes) has no typed owner."),
        };
    }

    private static void Write(CharacterState c, int offset, int width, int value)
    {
        var g = c.Gear;
        switch (offset, width)
        {
            case (0x4, 1): c.PowerTrait0 = value; break;
            case (0x2d, 1): c.Armour = value; break;
            case (0x56, 1): c.CommandLoadout = value; break;
            case (0x58, 1): c.CombatAttack = value; break;
            case (0x59, 1): c.CombatDefence = value; break;
            case (0x5a, 1): c.CombatAgility = value; break;
            case (0x5b, 1): c.CombatEther = value; break;
            case (0x5c, 1): c.CombatEtherDefence = value; break;
            case (0x5e, 1): c.CombatHit = value; break;
            case (0x5f, 1): c.CombatEvade = value; break;
            case (0x60, 1): c.SpecialAccuracy = value; break;
            case (0x4c, 2): c.Hp = value; break;
            case (0x4e, 2): c.CombatMaxHp = value; break;
            case (0x34, 2): c.Status34 = value; break;
            case (0x36, 2): c.Status36 = value; break;
            case (0x38, 2): c.Status38 = value; break;
            case (0x7c, 2): c.Status7c = value; break;
            case (0x7e, 2): c.Status7e = value; break;
            case (0x80, 2): c.Status80 = value; break;
            case (0x82, 2): c.Status82 = value; break;
            case (0x84, 2): c.Status84 = value; break;
            case (0x86, 2): c.Status86 = value; break;
            case (0x88, 2): c.Status88 = value; break;
            case (0x8a, 2): c.Status8a = value; break;
            case (0x8c, 2): c.Status8c = value; break;
            case (0x8e, 2): c.Status8e = value; break;
            case (GearRecord + 0x12, 1): g.PowerTrait0 = value; break;
            case (GearRecord + 0x3c, 1): g.EngineOutput = value; break;
            case (GearRecord + 0x3f, 1): g.PowerScale = value; break;
            case (GearRecord + 0x98, 1): g.Agility = value; break;
            case (GearRecord + 0x9c, 1): g.FrameAttribute9c = value; break;
            case (GearRecord + 0x9d, 1): g.FrameAttribute9d = value; break;
            case (GearRecord + 0x9e, 1): g.FrameAttribute9e = value; break;
            case (GearRecord + 0x70, 2): g.Armour = value; break;
            case (GearRecord + 0x72, 2): g.EtherDefence = value; break;
            case (GearRecord + 0x7c, 2): g.Status7c = value; break;
            case (GearRecord + 0x7e, 2): g.Status7e = value; break;
            case (GearRecord + 0x80, 2): g.Status80 = value; break;
            case (GearRecord + 0x82, 2): g.Status82 = value; break;
            case (GearRecord + 0x84, 2): g.Status84 = value; break;
            case (GearRecord + 0x86, 2): g.Status86 = value; break;
            default: throw new NotSupportedException($"Entity offset 0x{offset:x} ({width} bytes) has no typed owner.");
        }
    }
}
