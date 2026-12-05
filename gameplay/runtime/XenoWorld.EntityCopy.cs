// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Reflection;

namespace Xeno;

public sealed partial class CharacterState
{
    /// <summary>
    /// Retail 80078e24 (enemy action context 7, CopyEnemy): memcpy(800ccce8 + own*170h, 800ccce8 + source*170h, 170h), the
    /// whole battle entity (the a4h-byte character record, then the Gear record at +a4h). Every value this record owns
    /// is copied, the Gear's included, encounter status layers as they stand. Two values live outside the 170h entity and
    /// stay: <see cref="Id"/> (the record's identity, not a byte of it) and <see cref="Mounted"/> (the body byte 800c3eb8 +
    /// slot*1ch of the participant table).
    /// </summary>
    public void CopyEntity(CharacterState source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(source, this)) return;
        if (!InEncounter || !source.InEncounter) throw new InvalidOperationException("80078e24 copies one battle entity onto another inside an encounter.");
        bool mounted = Mounted;
        CopyFields(source, this, typeof(CharacterState), static field => field.Name is "<Id>k__BackingField" or "<Gear>k__BackingField");
        Mounted = mounted;
        if (!ReferenceEquals(source.Gear, Gear)) CopyFields(source.Gear, Gear, typeof(GearState), static _ => false);
    }

    /// <summary>Copies every instance field (array contents in place, so arrays keep their owner).</summary>
    internal static void CopyFields(object source, object target, Type type, Func<FieldInfo, bool> kept)
    {
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (kept(field)) continue;
            if (field.FieldType.IsArray)
            {
                var from = (Array?)field.GetValue(source); var to = (Array?)field.GetValue(target);
                if (from == null || to == null || from.Length != to.Length) throw new InvalidOperationException($"Entity array {field.Name} differs in shape between the two records.");
                Array.Copy(from, to, from.Length);
            }
            else if (field.FieldType.IsValueType) field.SetValue(target, field.GetValue(source));
            else throw new InvalidOperationException($"Entity field {field.Name} ({field.FieldType.Name}) is a reference with no byte meaning in the 170h record.");
        }
    }
}
