// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Tests.BattleFx;

/// <summary>`pictures`: every ability resource's picture file (directory 14 file 2a + 21h) read as the texture stream
/// 800b7e10 hands 80029eb0 (records 1200h / 1201h, <see cref="FieldVram.UploadStream"/>), and the sheet-picture ability banks'
/// frames composed from the VRAM it leaves.</summary>
internal static class AbilityPictures
{
    public static int Run(string[] images)
    {
        int streams = 0, failed = 0, sheetBanks = 0, frames = 0, frameFailures = 0;
        for (int number = 1; number <= images.Length; number++)
        {
            using var disc = XenoDisc.OpenImage(images[number - 1]);
            int abilities = (BattleEffectBanks.DirectorySize(disc, BattleEffectBanks.AbilityDirectory) - 0x20) / 2;
            for (int ability = 0; ability < abilities; ability++)
            {
                var file = disc.DirectoryFile(BattleEffectBanks.AbilityDirectory, ability * 2 + 0x21);
                if (file.Length <= 0x10) continue;
                var vram = new PsxVram(); var written = new bool[PsxVram.Width * PsxVram.Height];
                vram.Written += (x, y, w, h) => { for (int r = y; r < y + h; r++) for (int c = x; c < x + w; c++) written[r * PsxVram.Width + c] = true; };
                try { FieldVram.UploadStream(vram, file); streams++; }
                catch (Exception error) { failed++; Console.WriteLine($"BATTLEFX_PICTURES fail disc={number} ability={ability}: {error.Message}"); continue; }
                SpriteBank bank;
                try { bank = BattleEffectBanks.Ability(disc, ability); } catch (Exception) { continue; }
                if (!bank.SheetPictures) continue;
                sheetBanks++;
                for (int frame = 1; frame <= bank.FrameCount; frame++)
                {
                    try
                    {
                        var composed = bank.Frame(frame, new SpriteSheet(vram, (0, 0))); frames++;
                        // Every word the frame samples (pieces and palettes) was written by the ability's own stream.
                        foreach (var (x, y, w, h) in composed.Reads ?? [])
                            for (int r = y; r < y + h; r++) for (int c = x; c < x + w; c++)
                                if (!written[r * PsxVram.Width + c]) throw new InvalidOperationException($"reads VRAM ({c},{r}), which the ability's stream did not write");
                    }
                    catch (Exception error) { frameFailures++; if (frameFailures <= 12) Console.WriteLine($"BATTLEFX_PICTURES frame disc={number} ability={ability} frame={frame}: {error.Message}"); }
                }
            }
        }
        Console.WriteLine($"BATTLEFX_PICTURES streams={streams} failed={failed} sheet_banks={sheetBanks} frames={frames} frame_failures={frameFailures}");
        return failed == 0 && frameFailures == 0 ? 0 : 1;
    }

    /// <summary>`models`: every f3 model reached in the scanned banks decoded by the one TMD decoder and built by the one
    /// model mesh builder (through <see cref="PsxTmd.ToFieldModel"/>).</summary>
    public static int Models(string[] images)
    {
        int models = 0, failed = 0, polygons = 0, skipped = 0; var seen = new System.Collections.Generic.HashSet<string>();
        for (int number = 1; number <= images.Length; number++)
        {
            using var disc = XenoDisc.OpenImage(images[number - 1]);
            foreach (var bank in BattleEffectBanks.All(disc, EnemySets.Named(disc)))
            {
                var data = bank.Bank.Data; var spawned = new System.Collections.Generic.HashSet<int>();
                foreach (int header in bank.Headers())
                {
                    try
                    {
                        foreach (var (at, i) in BattleEffectDecoder.Reachable(data, [header], spawned))
                        {
                            if (i.Opcode != 0xf3) continue;
                            int offset = data[at + 1] | data[at + 2] << 8 | (sbyte)data[at + 3] << 16; if (offset == 0) continue;
                            int start = at + 1 + offset; if (!seen.Add($"{number}:{bank.Name}:{start}")) continue;
                            try
                            {
                                var tmd = PsxTmd.Decode(data, start);
                                var model = PsxTmd.ToFieldModel(tmd[0], 1, out int lost);
                                FieldModelMeshes.Build(model, new VramPictureSet(new PsxVram()));
                                models++; polygons += model.Blocks[0].Primitives.Length; skipped += lost;
                            }
                            catch (Exception error) { failed++; if (failed <= 10) Console.WriteLine($"BATTLEFX_MODELS fail {number}:{bank.Name} 0x{start:x}: {error.Message}"); }
                        }
                    }
                    catch (System.IO.InvalidDataException) { }
                }
            }
        }
        Console.WriteLine($"BATTLEFX_MODELS models={models} failed={failed} polygons={polygons} lines_sprites_skipped={skipped}");
        return failed == 0 ? 0 : 1;
    }
}
