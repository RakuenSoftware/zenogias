using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text.Json;

namespace Xeno.Disc;

/// <summary>
/// The one decoder of the 40-byte battle calculation record (battle bank directory 12 file 1: part 3 the common enemy
/// records, part 4 + character the on-foot records, part 16 + Gear the Gear records; 801e54e0..801e55f8 copies them).
/// It names the result kind byte +16h through the on-foot result table (dispatcher 80094310) or, for a mounted attacker
/// (80094230 -> 8009c198), the Gear result table 800c34dc, with the operands each handler reads. A record whose handler
/// or operands the typed rules do not model is not decoded: <see cref="Decode"/> returns the reason instead, and the
/// encounter keeps that record absent, so using it is refused rather than approximated.
/// Output is the operation object <c>AttackProfile.Import</c> binds (field names are its contract).
/// </summary>
public static class BattleAttackRecord
{
    public const int Size = 40;

    public sealed record Decoded(string Operation, IReadOnlyList<(string Name, int Value)> Fields)
    {
        public void Write(Utf8JsonWriter writer)
        {
            writer.WriteStartObject(); writer.WriteString("operation", Operation);
            foreach (var (name, value) in Fields) writer.WriteNumber(name, value);
            writer.WriteEndObject();
        }
    }

    /// <summary>The bytes the evaluation's last step copies to 800d2ca4..a7 (80099fb0 on foot, 8009c9c4 for a Gear):
    /// record +20h..+23h, published to an enemy target's reaction inputs (80079840).</summary>
    public static ReadOnlySpan<byte> Descriptor(ReadOnlySpan<byte> record) => record.Slice(0x20, 4);

    /// <summary>Decode one record; <paramref name="reason"/> says why a record has no modelled handler.</summary>
    public static Decoded? Decode(ReadOnlySpan<byte> attack, bool mounted, out string? reason)
    {
        if (attack.Length != Size) { reason = "Invalid original attack record length."; return null; }
        (var decoded, reason) = Decode(attack, mounted);
        return decoded;
    }

    private static (Decoded?, string?) Decode(ReadOnlySpan<byte> attack, bool mounted)
    {
        int flags = U16(attack, 10), kind = attack[0x16];
        var fields = new List<(string, int)>();
        (Decoded?, string?) Make(string operation) => (new(operation, fields), null);
        if (mounted && kind == 1)
        {
            // 8009dbfc: every group/mask pair is the selector's (XenogearsCombatRules.GearStatus); groups 0ch/0dh write the
            // battle table 800c34b0 + 5f6ch, which no rule models.
            int group = attack[0x1d], mask = U16(attack, 0x1e);
            if ((flags & ~0x8101) != 0) return (null, $"Gear status record flags {flags:x4} besides 8101h (8009c198).");
            if (group is 0x0c or 0x0d) return (null, $"Gear status group {group:x2}h writes 800c34b0 + 5f6ch (8009e0e0..8009e184), not modelled.");
            fields.Add(("power", attack[0x11])); fields.Add(("accuracy", (sbyte)attack[0x1c])); fields.Add(("group", group)); fields.Add(("mask", mask));
            return Make("gear_status");
        }
        // 8009e278 (Fix Frame HP): the recipient's special-options byte (+4fh) times its maximum HP (+64h) / 10.
        if (mounted && kind == 3 && flags is 0x100 or 0x8100) return Make("gear_frame_repair");
        if (mounted && kind == 4 && flags == 0) { fields.Add(("power", attack[0x11])); return Make("gear_repair"); } // 8009e2ec
        if (mounted && kind is 6 or 7 && flags == 0)
        {
            // 8009e410 / 8009e48c: result 0ah removes, 0bh restores power/20 of the recipient's fuel capacity.
            fields.Add(("power", attack[0x11])); fields.Add(("stat_selector", kind == 6 ? 10 : 11)); return Make("gear_fuel");
        }
        if (mounted && kind != 0) return (null, $"Unconverted Gear attack result kind {kind}.");
        // 80094310 consumes the ether flag 100h before the result call only for a command-loadout-1 attacker (cast roll
        // 80096824); healing 80095690 reads only the power byte +11h, so an ether healing record is the ordinary kind 1.
        if ((flags & 0x100) != 0 && kind is not (0 or 1 or 2)) return (null, "Unconverted ether result kind.");
        if (kind == 0)
        {
            if ((flags & 0x100) != 0 && (attack[0x1a] != 1 || attack[0x1b] != 1)) return (null, "Unconverted ether power or defence selector.");
            if ((flags & 0x100) == 0 && (attack[0x1a] == 1 || attack[0x1b] != 0 || attack[0x22] != 0 && !mounted)) return (null, "Unverified physical stat or element selector.");
            // Flag 2000h is read only by the counterattack step 800968c0; 20h zeroes the attack term (800972f4); 800h on
            // foot runs the weapon status selector 80095b44 after the post-hit step 800946f4 with group +1dh / mask +1eh.
            if ((flags & ~0xbd21) != 0 || (attack[0x10] & ~0xf0) != 0 || attack[0x1a] > 2 || attack[0x1b] > 1 || (attack[0x22] & ~0x3f) != 0)
                return (null, "Physical record requires another weapon, element or damage handler.");
            fields.Add(("power", attack[0x11])); fields.Add(("hit_modifier", (sbyte)attack[0x15]));
            if (flags != 0) fields.Add(("attack_flags", flags));
            if (attack[0x10] != 0) fields.Add(("power_components", attack[0x10]));
            if (attack[0x1a] != 0) fields.Add(("power_mode", attack[0x1a]));
            if (attack[0x1b] != 0) fields.Add(("defence_mode", attack[0x1b]));
            if (attack[0x22] != 0) fields.Add(("element", attack[0x22]));
            if (mounted && U16(attack, 8) != 0) fields.Add(("resist_mask", U16(attack, 8)));
            if ((flags & 0x800) != 0 && !mounted) { fields.Add(("post_group", attack[0x1d])); fields.Add(("post_mask", U16(attack, 0x1e))); }
            return Make("physical");
        }
        if (kind == 3)
        {
            int chanceMode = attack[0x18], mode = attack[0x1a];
            if (chanceMode > 1 || mode is not (0 or 1 or 2 or 3 or 5)) return (null, "Unverified drain accuracy/stat selector.");
            fields.Add(("power", attack[0x11])); fields.Add(("accuracy", attack[0x1c])); fields.Add(("accuracy_mode", chanceMode)); fields.Add(("stat_selector", mode));
            return Make("drain");
        }
        if (kind == 2 && ((flags & ~0x4000) == 0 || flags is 0x0101 or 0x8101))
        {
            if ((flags & 0x100) != 0 && attack[0x1d] is not (0 or 2 or 5 or 7 or 9)) return (null, "Unconverted Ether status group.");
            // 80095a78: 80097964(accuracy +1ch, group +1dh, mask +1eh), then 800995a0 stores duration 5 (flag 4000h) or the power.
            fields.Add(("power", attack[0x11])); fields.Add(("accuracy", attack[0x1c])); fields.Add(("group", attack[0x1d])); fields.Add(("mask", U16(attack, 0x1e)));
            if (flags != 0) fields.Add(("attack_flags", flags));
            if ((flags & 0x100) != 0) fields.Add(("cast_bonus", attack[0x14]));
            return Make("status");
        }
        if (kind == 1) { fields.Add(("power", attack[0x11])); return Make("healing"); }
        if (kind == 6 && flags == 0) { fields.Add(("power", attack[0x11])); return Make("recovery"); }
        if (kind == 7 && flags == 0) { fields.Add(("power", attack[0x11])); return Make("gear_repair"); }
        if (kind == 4 && attack[0x1a] < 8 && attack[0x18] <= 1 && (attack[0x1a] != 0 || attack[0x11] > 0))
        {
            // 80096018: accuracy mode 0 reads the attacker's +60h, 1 the record's +1ch; selectors 0-7 are the table 800703a0.
            fields.Add(("power", attack[0x11])); fields.Add(("stat_selector", attack[0x1a])); fields.Add(("accuracy", attack[0x1c])); fields.Add(("accuracy_mode", attack[0x18]));
            return Make("resource_damage");
        }
        if (kind == 5 && flags == 0)
        {
            // 80095bac: one rand()%100 draw against accuracy +1ch, then the bits of +1dh clear the target's own words.
            fields.Add(("accuracy", attack[0x1c])); fields.Add(("mask", attack[0x1d])); return Make("status_clear");
        }
        return (null, $"Unconverted attack result kind {kind}.");
    }

    private static int U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
}
