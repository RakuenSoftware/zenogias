// SPDX-License-Identifier: AGPL-3.0-only
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>retail_party_cases.py through the actor harness: fe 18 / fe c6 / fe 1a / fe 19 with the staging words, the
/// party characters, slot drawings (8006fabc) and the recruited word compared besides the actor state.</summary>
internal static class PartyCases
{
    private static FieldInterpreter? _vm;

    public static int Run(string path, string disc1) => ActorCases.Run(path, disc1, "party", Setup, Compare, vm =>
    {
        _vm = vm;
        var staging = Staging!.Value;
        vm.StagedLoad = staging.GetProperty("staged").GetInt32(); vm.StagedCharacter = staging.GetProperty("character").GetInt32(); vm.StagedSlot = staging.GetProperty("slot").GetInt32();
        if (staging.TryGetProperty("gear_actors", out var gearActors)) for (int slot = 0; slot < 3; slot++) vm.GearActors[slot] = gearActors[slot].GetInt32();
    });

    private static JsonElement? Staging;

    private static void Setup(JsonElement item, UnboundFieldHost host)
    {
        var staging = item.GetProperty("staging"); Staging = staging;
        host.DiscBusy = staging.GetProperty("busy").GetInt32() != 0; host.MusicStreaming = staging.GetProperty("stream").GetInt32() != 0;
        var drawings = staging.GetProperty("drawings"); for (int slot = 0; slot < 3; slot++) host.Drawings[slot] = drawings[slot].GetInt32();
        host.RecruitedBits = staging.GetProperty("recruited").GetInt32();
        var gears = staging.GetProperty("gears"); for (int character = 0; character < 11; character++) host.Gears[character] = (sbyte)gears[character].GetInt32();
        host.TriggerBlock = staging.GetProperty("triggers").EnumerateArray().SelectMany(q => q.EnumerateArray().SelectMany(v => System.BitConverter.GetBytes((short)v.GetInt32()))).ToArray();
        host.Camera.FollowFlags = staging.GetProperty("follow").GetInt32();
        host.Actor(0).File = (short)staging.GetProperty("file").GetInt32();
    }

    private static string? Compare(JsonElement item, UnboundFieldHost host)
    {
        var after = item.GetProperty("after").GetProperty("staging"); var vm = _vm!;
        if (after.GetProperty("staged").GetInt32() != vm.StagedLoad) return $"800adbc4 retail {after.GetProperty("staged").GetInt32():x}, runtime {vm.StagedLoad:x}";
        if (vm.StagedLoad != 0xff && (after.GetProperty("character").GetInt32() != vm.StagedCharacter || after.GetProperty("slot").GetInt32() != vm.StagedSlot))
            return $"800adbc8 / 800adbcc retail {after.GetProperty("character")} {after.GetProperty("slot")}, runtime {vm.StagedCharacter} {vm.StagedSlot}";
        var characters = after.GetProperty("characters").EnumerateArray().Select(e => (int)e.GetInt64()).ToArray();
        if (!characters.SequenceEqual(host.Characters)) return $"80062590 retail [{string.Join(',', characters)}], runtime [{string.Join(',', host.Characters)}]";
        var drawings = after.GetProperty("drawings").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        for (int slot = 0; slot < 3; slot++)
            if (characters[slot] != 0xff && drawings[slot] != host.Drawings[slot]) return $"8006fabc retail [{string.Join(',', drawings)}], runtime [{string.Join(',', host.Drawings)}]";
        if (after.GetProperty("recruited").GetInt32() != host.RecruitedBits) return $"+0x1d30 retail {after.GetProperty("recruited").GetInt32():x}, runtime {host.RecruitedBits:x}";
        if (after.GetProperty("follow").GetInt32() != host.Camera.FollowFlags) return $"800af9d8 retail {after.GetProperty("follow").GetInt32():x}, runtime {host.Camera.FollowFlags:x}";
        if (after.GetProperty("file").GetInt32() != host.Actor(0).File) return $"+0x124 retail {after.GetProperty("file").GetInt32()}, runtime {host.Actor(0).File}";
        var gearsAfter = after.GetProperty("gears").EnumerateArray().Take(11).Select(e => (int)(sbyte)e.GetInt32()).ToArray();
        if (!gearsAfter.SequenceEqual(host.Gears)) return $"+0x30c gears retail [{string.Join(',', gearsAfter)}], runtime [{string.Join(',', host.Gears)}]";
        return null;
    }
}
