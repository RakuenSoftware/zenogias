// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Wol.Engine.Install;
using Xeno.Sound;
using FileAccess = System.IO.File;

namespace Xeno.Installation;

/// <summary>Install-time Xenogears sound-driver adapter; CPU, SPU and executable verification belong to WoL Engine.</summary>
public partial class XenogearsAudioInstallation : Node
{
    public override void _Ready()
    {
        try
        {
            string? jobPath = null;
            foreach (string argument in OS.GetCmdlineUserArgs())
                if (argument.StartsWith("--audio-job=", StringComparison.Ordinal)) jobPath = argument[12..];
            if (jobPath == null) throw new InvalidDataException("An audio installation job is required.");
            using var document = JsonDocument.Parse(FileAccess.ReadAllText(jobPath));
            var job = document.RootElement;
            var catalog = new PlayStationDisc.Catalog("US Xenogears Disc 1", "XENOGEARS", @"BOOT = cdrom:\SLUS_006.64;1",
                new Dictionary<string, string>
                {
                    ["SYSTEM.CNF"] = "89ff2f38133369d947720116c2f9b879aef5e19c064f53c4b0f8e5cbc0520a3b",
                    ["SLUS_006.64"] = "dc0b2dd786203d4cce5927c5a3fc85a18f39a3f7406078860076ebb0bbae7119"
                }, new Dictionary<string, string>());
            using var disc = PlayStationDisc.Open(job.GetProperty("disc").GetString()!, catalog);
            byte[] executable = disc.ReadFile("SLUS_006.64");
            var results = new List<object>();
            bool needsBanks=false;
            foreach (var request in job.GetProperty("requests").EnumerateArray())
            {
                // The runtime's one sound-driver host, fresh per request.
                using var driver = new XenoSoundDriver(executable);
                var banks = new List<string> { request.GetProperty("bank").GetString()! };
                if (request.TryGetProperty("additional_banks", out var additionalBanks)) foreach (var bank in additionalBanks.EnumerateArray()) banks.Add(bank.GetString()!);
                byte[] sequence = FileAccess.ReadAllBytes(request.GetProperty("sequence").GetString()!);
                foreach (string path in banks) driver.LoadBank(FileAccess.ReadAllBytes(path));
                bool music = request.GetProperty("kind").GetString() == "music";
                long manager;
                int tracks;
                if (music)
                {
                    var (handle, _) = driver.OpenMusic(sequence);
                    driver.StartMusic(handle, 127, 0);
                    manager = (uint)handle;
                    tracks = sequence[20];
                }
                else
                {
                    driver.RegisterSoundSet(sequence);
                    driver.PlaySound(request.GetProperty("sound_id").GetInt32(), 127, 64);
                    manager = driver.ReadWord(0x800595d8);
                    tracks = 16;
                }
                string destination = request.GetProperty("destination").GetString()!;
                using var output = new BinaryWriter(FileAccess.Open(destination, FileMode.Create));
                output.Write(new byte[44]);
                int? loopStart = null, loopEnd = null;
                var selectedBanks=new bool[256];
                int quietTicks = 0, frames = 0, maxTicks = checked(request.GetProperty("maximum_seconds").GetInt32() * 240);
                bool finished = false;int missingBank=-1;
                for (int tick = 0; tick < maxTicks; tick++)
                {
                    byte[] samples = driver.StepBytes();
                    int count = samples.Length / 4;
                    output.Write(samples); frames += count;
                    byte[] state = driver.ReadMemory((uint)manager + 0x94, tracks * 0x158);
                    bool active = false;
                    int minLoop = int.MaxValue;
                    for (int track = 0; track < tracks; track++)
                    {
                        var bytes = state.AsSpan(track * 0x158);
                        if ((BinaryPrimitives.ReadUInt16LittleEndian(bytes) & 1) == 0) continue;
                        int requestedBank=bytes[0x25];
                        if(!selectedBanks[requestedBank])
                        {
                            uint address=BinaryPrimitives.ReadUInt32LittleEndian(bytes[0x2c..]);
                            byte[] actual=driver.ReadMemory(address+0x20,2);
                            int loadedBank=BinaryPrimitives.ReadUInt16LittleEndian(actual);
                            if(loadedBank!=requestedBank){missingBank=requestedBank;break;}
                            selectedBanks[requestedBank]=true;
                        }
                        active = true;
                        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[24..]) != 0)
                            minLoop = Math.Min(minLoop, BinaryPrimitives.ReadInt16LittleEndian(bytes[32..]));
                    }
                    if(missingBank>=0)break;
                    if (minLoop != int.MaxValue && minLoop >= 1 && loopStart == null) loopStart = frames;
                    if (minLoop != int.MaxValue && minLoop >= 2) { loopEnd = frames; finished = true; break; }
                    int peak = 0;
                    for (int offset = 0; offset < samples.Length; offset += 2)
                        peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(samples.AsSpan(offset))));
                    quietTicks = !active && peak <= 4 ? quietTicks + 1 : 0;
                    if (quietTicks >= 24) { finished = true; break; }
                }
                if(missingBank>=0){needsBanks=true;results.Add(new{required_sample_bank=missingBank});continue;}
                if (!finished) throw new InvalidDataException($"{request.GetProperty("kind").GetString()} {request.GetProperty("sound_id").GetInt32()}: audio did not finish or reach two loop boundaries within its time budget.");
                output.Seek(0, SeekOrigin.Begin);
                output.Write(Encoding.ASCII.GetBytes("RIFF")); output.Write(36 + frames * 4); output.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                output.Write(16); output.Write((short)1); output.Write((short)2); output.Write(44100); output.Write(44100 * 4); output.Write((short)4); output.Write((short)16);
                output.Write(Encoding.ASCII.GetBytes("data")); output.Write(frames * 4);
                var usedBanks=new List<int>();for(int bank=0;bank<selectedBanks.Length;bank++)if(selectedBanks[bank])usedBanks.Add(bank);
                results.Add(new { loop_start = loopEnd.HasValue ? loopStart : null, frames, sample_rate = 44100, source = new { executable_sha256 = catalog.FileDigests["SLUS_006.64"], sample_banks=usedBanks } });
            }
            FileAccess.WriteAllText(job.GetProperty("result").GetString()!, JsonSerializer.Serialize(results));
            GD.Print((needsBanks?"XENO_SHARED_AUDIO_BANKS_REQUIRED requests=":"XENO_SHARED_AUDIO_INSTALL_PASS assets=") + results.Count); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
