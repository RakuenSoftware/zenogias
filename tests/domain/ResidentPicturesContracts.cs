// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Xeno.Battle;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>Original 800bf9ec/8002dde4 LoadImage calls, then a reachable original c3 37 instruction and the action driver's
/// real end sequence. This fixture attaches an actual VRAM owner; a null presentation callback cannot count as a pass.</summary>
internal static class ResidentPicturesContracts
{
    public static void Run(string cases, string image)
    {
        using var expected = JsonDocument.Parse(File.ReadAllText(cases));
        using var disc = XenoDisc.OpenImage(image);
        byte[] file = disc.DirectoryFile(BattleEffectBanks.CommonDirectory, -1);
        if (Convert.ToHexStringLower(SHA256.HashData(file)) != expected.RootElement.GetProperty("file_sha256").GetString())
            throw new Exception("The resident-picture native fixture belongs to another resource.");
        var native = new PsxVram(); Array.Fill(native.Words, (ushort)0x1234);
        var rectangles = new List<(int, int, int, int)>();
        foreach (var upload in expected.RootElement.GetProperty("uploads").EnumerateArray())
        {
            int x=upload.GetProperty("x").GetInt32(), y=upload.GetProperty("y").GetInt32(), w=upload.GetProperty("width").GetInt32(), h=upload.GetProperty("height").GetInt32();
            native.Write(x,y,w,h,Convert.FromHexString(upload.GetProperty("words").GetString()!));
            rectangles.Add((x,y,w,h));
        }
        var actual = new PsxVram(); Array.Fill(actual.Words, (ushort)0x1234);
        var written = new List<(int, int, int, int)>(); actual.Written += (x,y,w,h)=>written.Add((x,y,w,h));
        BattleEffectBanks.UploadCommonPictures(disc, actual);
        if (!native.Words.SequenceEqual(actual.Words) || !rectangles.SequenceEqual(written)) throw new Exception("Resident-picture LoadImage rectangles or words differ from original instructions.");

        var world = XenoNewGame.Create(disc);
        var formation = BattleArenaSource.Formation(FieldArchive.Load(disc,2).Encounters,2);
        var source = BattleSource.Load(disc,formation);
        var encounter = BattleEncounter.FromDisc(world,disc,2,2);
        var playback = new BattlePlayback(encounter,disc,source.Formation.EnemySet,source.ArenaConfiguration,world.NextRandom,BattleEntryMode.Encounter);
        var ability = BattleEffectBanks.Ability(disc,13); int pc=-1;
        for (int animation=0; animation<ability.AnimationCount && pc<0; animation++)
            foreach (var (at,instruction) in BattleEffectDecoder.Reachable(ability.Data,[ability.AnimationHeader(animation)]))
                if (instruction.Opcode==0xc3 && instruction.Sub==0x37) { pc=at; break; }
        if (pc<0) throw new Exception("The original ability fixture no longer reaches c3 37.");
        int reloads=0;
        playback.ReloadResidentPictures=()=>{ reloads++; BattleEffectBanks.UploadCommonPictures(disc,actual); };
        foreach (var (x,y,w,h) in rectangles) actual.Fill(x,y,w,h,31,31,31);
        if (native.Words.SequenceEqual(actual.Words)) throw new Exception("The simulated ability did not overwrite resident pictures.");
        var task = new BattleEffectTask { Name="ability.13 resident-picture request", Code=ability.Data, Cursor=pc };
        if (!playback.Vm.Execute(task) || !playback.Vm.ResidentPicturesDue || task.Cursor!=pc+2) throw new Exception("The reachable original c3 37 did not request restoration.");
        if (reloads!=0) throw new Exception("Resident pictures restored before the action ended.");
        var plan = new List<BattleAction> { new(BattleActionKind.Delay,Delay:0) };
        encounter.State.Queue.Actor=encounter.State[0]; encounter.State.Queue.Playback.Begin(ref plan); encounter.State.Queue.Playback.Advance();
        written.Clear();
        for (int frame=0; frame<20 && encounter.State.Queue.Playback.AwaitingPlayback; frame++) playback.Frame();
        if (encounter.State.Queue.Playback.AwaitingPlayback || reloads!=1 || playback.Vm.ResidentPicturesDue || !native.Words.SequenceEqual(actual.Words) || !rectangles.SequenceEqual(written))
            throw new Exception("Action end did not restore the original pictures exactly once through the attached VRAM owner.");
        playback.Frame();
        if (reloads!=1) throw new Exception("The restored resident-picture request replayed.");
        Console.WriteLine($"XENO_RESIDENT_PICTURES native_uploads={rectangles.Count} words={rectangles.Sum(r=>r.Item3*r.Item4)} ability=13 pc={pc:x} reloads={reloads} exact_vram=1 failed=0");
    }
}
