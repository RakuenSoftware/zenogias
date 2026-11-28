// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// The particle words of a retail case: the eight templates 800b02cc..800b068c (bank layout of <see cref="FieldParticleBank"/>),
/// 800b2374..800b2384, 800adb40, 800b0044, and the group start / stop the stubbed 800a99a8 / 800a98e8 recorded.
/// </summary>
internal static class ParticleWords
{
    public const int BankSize = 0x78;

    public static void Load(FieldParticles particles, JsonElement item)
    {
        var block = Convert.FromHexString(item.GetProperty("particles").GetString()!);
        for (int bank = 0; bank < FieldParticles.Banks; bank++) Read(particles.Bank[bank], block.AsSpan(bank * BankSize, BankSize));
        var selection = item.GetProperty("selection");
        particles.ResetActor = selection[0].GetInt32(); particles.Mode = selection[1].GetInt32(); particles.Rig = selection[2].GetInt32(); particles.Bone = selection[3].GetInt32(); particles.Selected = selection[4].GetInt32();
        particles.BankActor = item.GetProperty("bank_actor").GetInt32(); particles.Word44 = item.GetProperty("word44").GetInt32();
    }

    /// <summary>The runtime's words against retail's; bytes no field covers must be unchanged by retail.</summary>
    public static string? Diff(FieldParticles particles, JsonElement before, JsonElement after, UnboundFieldHost host)
    {
        var expected = Convert.FromHexString(after.GetProperty("particles").GetString()!);
        var actual = Convert.FromHexString(before.GetProperty("particles").GetString()!);
        for (int bank = 0; bank < FieldParticles.Banks; bank++) Write(particles.Bank[bank], actual.AsSpan(bank * BankSize, BankSize));
        for (int offset = 0; offset < expected.Length; offset++)
            if (expected[offset] != actual[offset]) return $"particle bank {offset / BankSize} +0x{offset % BankSize:x2}: retail {expected[offset]:x2}, runtime {actual[offset]:x2}";
        var selection = after.GetProperty("selection");
        int[] words = [particles.ResetActor, particles.Mode, particles.Rig, particles.Bone, particles.Selected];
        for (int index = 0; index < words.Length; index++)
            if (selection[index].GetInt32() != words[index]) return $"particle word 800b{0x2374 + 4 * index:x4}: retail {selection[index].GetInt32()}, runtime {words[index]}";
        if (after.GetProperty("bank_actor").GetInt32() != particles.BankActor) return $"800adb40 retail {after.GetProperty("bank_actor").GetInt32()}, runtime {particles.BankActor}";
        if (after.GetProperty("word44").GetInt32() != particles.Word44) return $"800b0044 retail {after.GetProperty("word44").GetInt32()}, runtime {particles.Word44}";
        var record = after.GetProperty("group");
        string expectedCall = record.ValueKind == JsonValueKind.Null ? "" : record[0].GetInt32() == 0 ? $"particles({record[1].GetInt32()})" : $"particles-stop({record[1].GetInt32()},{record[2].GetInt32()})";
        string actualCall = string.Join(";", host.Calls.Where(call => call.StartsWith("particles")));
        if (expectedCall != actualCall) return $"group call retail '{expectedCall}', runtime '{actualCall}'";
        return null;
    }

    private static short H(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadInt16LittleEndian(b[o..]);
    private static void H(Span<byte> b, int o, short v) => BinaryPrimitives.WriteInt16LittleEndian(b[o..], v);

    internal static void Read(FieldParticleBank k, ReadOnlySpan<byte> b)
    {
        k.Word00 = H(b, 0); k.Delay = H(b, 2); k.EmissionTicks = H(b, 4); k.Count = H(b, 6); k.Speed = BinaryPrimitives.ReadInt32LittleEndian(b[8..]);
        k.StartX = H(b, 0xc); k.StartY = H(b, 0xe); k.StartZ = H(b, 0x10); k.EndX = H(b, 0x14); k.EndY = H(b, 0x16); k.EndZ = H(b, 0x18);
        k.GravityX = H(b, 0x1c); k.GravityY = H(b, 0x1e); k.GravityZ = H(b, 0x20); k.SpeedScale = H(b, 0x24); k.StartRange = H(b, 0x26); k.EndRange = H(b, 0x28);
        k.Flags = (ushort)H(b, 0x2a);
        for (int index = 0; index < 16; index++) k.Views[index] = H(b, 0x30 + 2 * index);
        k.Word50 = H(b, 0x50); k.Actor = H(b, 0x52); k.Shape = H(b, 0x54); k.StartDelay = H(b, 0x56); k.EndDelay = H(b, 0x58);
        k.Width = H(b, 0x5a); k.Height = H(b, 0x5c); k.Depth = H(b, 0x5e); k.WidthDelta = H(b, 0x62); k.HeightDelta = H(b, 0x64); k.DepthDelta = H(b, 0x66);
        k.Red = b[0x6a]; k.Green = b[0x6b]; k.Blue = b[0x6c]; k.RedDelta = b[0x6e]; k.GreenDelta = b[0x6f]; k.BlueDelta = b[0x70];
        k.Rig = H(b, 0x72); k.Bone = H(b, 0x74); k.Angle = H(b, 0x76);
    }

    internal static void Write(FieldParticleBank k, Span<byte> b)
    {
        H(b, 0, k.Word00); H(b, 2, k.Delay); H(b, 4, k.EmissionTicks); H(b, 6, k.Count); BinaryPrimitives.WriteInt32LittleEndian(b[8..], k.Speed);
        H(b, 0xc, k.StartX); H(b, 0xe, k.StartY); H(b, 0x10, k.StartZ); H(b, 0x14, k.EndX); H(b, 0x16, k.EndY); H(b, 0x18, k.EndZ);
        H(b, 0x1c, k.GravityX); H(b, 0x1e, k.GravityY); H(b, 0x20, k.GravityZ); H(b, 0x24, k.SpeedScale); H(b, 0x26, k.StartRange); H(b, 0x28, k.EndRange);
        H(b, 0x2a, (short)k.Flags);
        for (int index = 0; index < 16; index++) H(b, 0x30 + 2 * index, k.Views[index]);
        H(b, 0x50, k.Word50); H(b, 0x52, k.Actor); H(b, 0x54, k.Shape); H(b, 0x56, k.StartDelay); H(b, 0x58, k.EndDelay);
        H(b, 0x5a, k.Width); H(b, 0x5c, k.Height); H(b, 0x5e, k.Depth); H(b, 0x62, k.WidthDelta); H(b, 0x64, k.HeightDelta); H(b, 0x66, k.DepthDelta);
        b[0x6a] = k.Red; b[0x6b] = k.Green; b[0x6c] = k.Blue; b[0x6e] = k.RedDelta; b[0x6f] = k.GreenDelta; b[0x70] = k.BlueDelta;
        H(b, 0x72, k.Rig); H(b, 0x74, k.Bone); H(b, 0x76, k.Angle);
    }
}
