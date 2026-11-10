using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Wol.Engine.Install;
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
            if (!ClassDB.ClassExists("NativePs1AudioSandbox")) throw new InvalidDataException("Build the pinned WoL Engine native library before converting audio.");
            var results = new List<object>();
            bool needsBanks=false;
            foreach (var request in job.GetProperty("requests").EnumerateArray())
            {
                using GodotObject sandbox = ClassDB.Instantiate("NativePs1AudioSandbox").AsGodotObject();
                if (!sandbox.Call("load_executable", executable).AsBool()) throw new InvalidDataException("The verified sound-driver executable could not be loaded.");
                foreach (long address in new long[] { 0x800404d4, 0x800404e4, 0x800404f4, 0x80040514, 0x80040474, 0x800405f4, 0x800406c8, 0x8004d600 })
                    sandbox.Call("add_return", address, 1);
                sandbox.Call("add_failure", 0x8003f6b0L);
                sandbox.Call("add_spu_transfer", 0x8004d8d8L, 0x8004d878L, 0x8003bb64L);
                sandbox.Call("call", 0x80037b88L, new int[] { 0 }, 1_000_000L);
                if (sandbox.Call("get_last_error").AsString() is { Length: > 0 } initError) throw new InvalidDataException(initError);
                sandbox.Call("spu_write", 0x1aa / 2, 0xc000);
                var banks = new List<string> { request.GetProperty("bank").GetString()! };
                if (request.TryGetProperty("additional_banks", out var additionalBanks)) foreach (var bank in additionalBanks.EnumerateArray()) banks.Add(bank.GetString()!);
                byte[] sequence = FileAccess.ReadAllBytes(request.GetProperty("sequence").GetString()!);
                foreach (string path in banks)
                {
                    sandbox.Call("write_memory", 0x80100000L, FileAccess.ReadAllBytes(path));
                    sandbox.Call("call", 0x80037fd8L, new int[] { unchecked((int)0x80100000) }, 1_000_000L);
                    if (sandbox.Call("get_last_error").AsString() is { Length: > 0 } bankError) throw new InvalidDataException(bankError);
                }
                sandbox.Call("write_memory", 0x80140000L, sequence);
                bool music = request.GetProperty("kind").GetString() == "music";
                long manager;
                int tracks;
                if (music)
                {
                    manager = unchecked((uint)sandbox.Call("call", 0x800397fcL, new int[] { unchecked((int)0x80140000), 127, 0 }, 1_000_000L).AsInt32());
                    tracks = sequence[20];
                }
                else
                {
                    sandbox.Call("call", 0x80038428L, new int[] { unchecked((int)0x80140000) }, 1_000_000L);
                    if (sandbox.Call("get_last_error").AsString() is { Length: > 0 } sequenceError) throw new InvalidDataException(sequenceError);
                    sandbox.Call("call", 0x80039f18L, new int[] { request.GetProperty("sound_id").GetInt32(), 127, 64 }, 1_000_000L);
                    manager = sandbox.Call("read_word", 0x800595d8L).AsInt64();
                    tracks = 16;
                }
                string error = sandbox.Call("get_last_error").AsString();
                if (error.Length != 0) throw new InvalidDataException("Sound-driver initialization failed: " + error);
                string destination = request.GetProperty("destination").GetString()!;
                using var output = new BinaryWriter(FileAccess.Open(destination, FileMode.Create));
                output.Write(new byte[44]);
                int? loopStart = null, loopEnd = null;
                var selectedBanks=new bool[256];
                // Banks the caller proved retail cannot have registered here. The driver's bank opcodes
                // (8003e44c, 8003e4f0) look the id up in the registered list (800383ec) and, when absent,
                // use the list head 80059558: the first bank registered at boot, never released.
                var fallbackBanks=new HashSet<int>();var fallenBanks=new SortedSet<int>();
                if(request.TryGetProperty("fallback_banks",out var fallbackList))foreach(var value in fallbackList.EnumerateArray())fallbackBanks.Add(value.GetInt32());
                long head=sandbox.Call("read_word",0x80059558L).AsInt64();
                int quietTicks = 0, frames = 0, maxTicks = checked(request.GetProperty("maximum_seconds").GetInt32() * 240);
                bool finished = false;int missingBank=-1;
                for (int tick = 0; tick < maxTicks; tick++)
                {
                    sandbox.Call("call", 0x8003c020L, Array.Empty<int>(), 1_000_000L);
                    error = sandbox.Call("get_last_error").AsString();
                    if (error.Length != 0) throw new InvalidDataException("Sound-driver tick failed: " + error);
                    int count = (int)(((long)tick + 1) * 44100 / 240 - (long)tick * 44100 / 240);
                    byte[] samples = sandbox.Call("render", count).AsByteArray();
                    output.Write(samples); frames += count;
                    byte[] state = sandbox.Call("read_memory", manager + 0x94, tracks * 0x158).AsByteArray();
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
                            byte[] actual=sandbox.Call("read_memory",(long)address+0x20,2).AsByteArray();
                            int loadedBank=BinaryPrimitives.ReadUInt16LittleEndian(actual);
                            if(loadedBank!=requestedBank)
                            {
                                if(!fallbackBanks.Contains(requestedBank)||address!=(uint)head){missingBank=requestedBank;break;}
                                // 8003e5bc reads the instrument record at bank+0x30+16*n with no bound; only records
                                // inside the head bank's copied header (its +0x10 size) are original data.
                                int headerSize=BinaryPrimitives.ReadInt32LittleEndian(sandbox.Call("read_memory",head+0x10,4).AsByteArray());
                                if(0x30+16*(bytes[0x26]+1)>headerSize)throw new InvalidDataException($"{request.GetProperty("kind").GetString()} {request.GetProperty("sound_id").GetInt32()}: absent bank {requestedBank} falls back to instrument {bytes[0x26]} beyond the resident bank header.");
                                fallenBanks.Add(requestedBank);
                            }
                            else selectedBanks[requestedBank]=true;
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
                results.Add(new { loop_start = loopEnd.HasValue ? loopStart : null, frames, sample_rate = 44100, source = fallenBanks.Count==0 ? (object)new { executable_sha256 = catalog.FileDigests["SLUS_006.64"], sample_banks=usedBanks } : new { executable_sha256 = catalog.FileDigests["SLUS_006.64"], sample_banks=usedBanks, absent_banks=fallenBanks } });
            }
            FileAccess.WriteAllText(job.GetProperty("result").GetString()!, JsonSerializer.Serialize(results));
            GD.Print((needsBanks?"XENO_SHARED_AUDIO_BANKS_REQUIRED requests=":"XENO_SHARED_AUDIO_INSTALL_PASS assets=") + results.Count); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
