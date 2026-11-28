// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// The retail particle cases (tests/fieldvm/retail_particle_cases.py) against <see cref="FieldParticleGroups"/>: the same
/// starts and stops at the same frames, then after every pass the kernel seed, each group's use and actor, its bank copies
/// (0x3c0 bytes; the record pointer +0x2c not compared), every particle record (0xc0 bytes: all of it but the packets'
/// ordering-table links) and every packet linked (record and entry, in link order).
/// </summary>
internal static class ParticleCases
{
    private sealed class Source(JsonElement c) : IFieldParticleSource
    {
        public uint Seed = c.GetProperty("seed").GetUInt32();
        private readonly JsonElement _actors = c.GetProperty("actors");
        private readonly JsonElement _rig = c.GetProperty("rig");
        public readonly List<(int Slot, int Record)> RigCalls = new();
        public int Random() { Seed = unchecked(Seed * 0x41c64e6d + 0x3039); return (int)(Seed >> 16 & 0x7fff); }
        private JsonElement Actor(int actor) => (uint)actor < (uint)_actors.GetArrayLength() ? _actors[actor] : throw new InvalidOperationException($"Particle actor {actor} is not one of the case's actors.");
        public Fixed3 EntityPosition(int actor) { var p = Actor(actor).GetProperty("position"); return new(p[0].GetInt32(), p[1].GetInt32(), p[2].GetInt32()); }
        public int EntityFacing(int actor) => (ushort)Actor(actor).GetProperty("facing").GetInt32();
        public int EntityScale(int actor) => (ushort)Actor(actor).GetProperty("scale").GetInt32();
        public GteMatrix WholeMatrix(int actor) => Matrix(Actor(actor).GetProperty("whole"));
        public GteMatrix RigRecordFrame(int slot, int record) { RigCalls.Add((slot, record)); return Matrix(_rig); }
    }

    private static GteMatrix Matrix(JsonElement m)
    {
        short S(int i) => (short)m[i].GetInt32();
        return new(S(0), S(1), S(2), S(3), S(4), S(5), S(6), S(7), S(8), m[9].GetInt32(), m[10].GetInt32(), m[11].GetInt32());
    }

    /// <summary>A record as retail's memory holds it (the packets' link words and the corners' pads as a zeroed heap leaves them).</summary>
    public static byte[] Record(FieldParticle p)
    {
        var b = new byte[FieldParticleGroups.ParticleSize];
        void H(int o, int v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(o), (short)v);
        void W(int o, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o), v);
        H(0, p.Live); H(2, p.Birth); H(4, p.Life); H(6, p.Angle); W(8, p.X); W(0xc, p.Y); W(0x10, p.Z);
        W(0x18, p.Vx); W(0x1c, p.Vy); W(0x20, p.Vz); W(0x28, p.Gx); W(0x2c, p.Gy); W(0x30, p.Gz);
        H(0x38, p.Width); H(0x3a, p.Height); H(0x3c, p.Depth); H(0x40, p.WidthDelta); H(0x42, p.HeightDelta); H(0x44, p.DepthDelta);
        b[0x48] = p.R; b[0x49] = p.G; b[0x4a] = p.B; b[0x4c] = p.RedDelta; b[0x4d] = p.GreenDelta; b[0x4e] = p.BlueDelta;
        for (int buffer = 0; buffer < 2; buffer++)
        {
            int o = 0x50 + 0x28 * buffer; var k = p.Packets[buffer];
            b[o + 3] = 9; b[o + 4] = k.R; b[o + 5] = k.G; b[o + 6] = k.B; b[o + 7] = 0x2e;
            H(o + 8, k.X0); H(o + 0xa, k.Y0); H(o + 0x10, k.X1); H(o + 0x12, k.Y1); H(o + 0x18, k.X2); H(o + 0x1a, k.Y2); H(o + 0x20, k.X3); H(o + 0x22, k.Y3);
            b[o + 0xc] = p.Texels[0]; b[o + 0xd] = p.Texels[1]; H(o + 0xe, p.Clut); b[o + 0x14] = p.Texels[2]; b[o + 0x15] = p.Texels[3]; H(o + 0x16, p.Page);
            b[o + 0x1c] = p.Texels[4]; b[o + 0x1d] = p.Texels[5]; b[o + 0x24] = p.Texels[6]; b[o + 0x25] = p.Texels[7];
        }
        for (int corner = 0; corner < 4; corner++) { H(0xa0 + 8 * corner, p.Corners[2 * corner]); H(0xa2 + 8 * corner, p.Corners[2 * corner + 1]); }
        return b;
    }

    /// <summary>Bytes the comparison skips: the packets' ordering-table links (low 24 bits of +0x50 / +0x78).</summary>
    private static bool Skipped(int offset) => offset is >= 0x50 and < 0x53 or >= 0x78 and < 0x7b;

    public static int Run(string path, string disc1)
    {
        byte[] overlay;
        using (var disc = Xeno.Disc.XenoDisc.OpenImage(disc1)) overlay = Xeno.Disc.XenoDisc.Unpack(disc.DirectoryFile(Xeno.Disc.FieldVram.OverlayDirectory, Xeno.Disc.FieldVram.OverlayFile));
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        int matched = 0, differed = 0, frames = 0, links = 0, records = 0;
        int number = 0;
        foreach (var c in document.RootElement.EnumerateArray())
        {
            string? difference = Compare(c, overlay, ref frames, ref links, ref records);
            if (difference == null) matched++;
            else { differed++; if (differed <= 12) Console.WriteLine($"case {number}: {difference}"); }
            number++;
        }
        Console.WriteLine($"retail particle cases: {matched} match, {differed} differ ({frames} frames, {records} records, {links} packets)");
        return differed == 0 && matched > 0 ? 0 : 1;
    }

    private static string? Compare(JsonElement c, byte[] overlay, ref int frameCount, ref int linkCount, ref int recordCount)
    {
        var source = new Source(c); var groups = new FieldParticleGroups(overlay);
        var screen = c.GetProperty("screen");
        var events = c.GetProperty("events").EnumerateArray().ToList();
        var retail = c.GetProperty("retail");
        var templates = new FieldParticles();
        var templateBytes = new Dictionary<int, byte[]>();
        for (int frame = 0; frame < c.GetProperty("frames").GetInt32(); frame++)
        {
            var started = new List<int>();
            foreach (var e in events.Where(e => e.GetProperty("frame").GetInt32() == frame))
            {
                if (e.GetProperty("kind").GetString() == "start")
                {
                    var block = Convert.FromHexString(e.GetProperty("templates").GetString()!);
                    for (int bank = 0; bank < FieldParticles.Banks; bank++) ParticleWords.Read(templates.Bank[bank], block.AsSpan(bank * ParticleWords.BankSize, ParticleWords.BankSize));
                    int group = groups.Start(e.GetProperty("actor").GetInt32(), templates);
                    if (group >= 0) templateBytes[group] = block;
                    started.Add(group);
                }
                else groups.Stop(e.GetProperty("actor").GetInt32(), e.GetProperty("mode").GetInt32());
            }
            var view = new FieldParticleView(Matrix(c.GetProperty("view")), (short)c.GetProperty("heading").GetInt32(), c.GetProperty("pitch").GetInt32(), screen[0].GetInt32(), screen[1].GetInt32(), screen[2].GetInt32(), frame & 1);
            groups.Frame(source, view);
            var expected = retail[frame]; frameCount++;
            string at = $"frame {frame}";
            var retailStarted = expected.GetProperty("started").EnumerateArray().Select(v => v.GetInt32() >= 0).ToList();
            if (!retailStarted.SequenceEqual(started.Select(g => g >= 0))) return $"{at}: starts retail [{string.Join(",", retailStarted)}], runtime [{string.Join(",", started)}]";
            if (expected.GetProperty("seed").GetUInt32() != source.Seed) return $"{at}: seed retail {expected.GetProperty("seed").GetUInt32():x8}, runtime {source.Seed:x8}";
            var retailGroups = expected.GetProperty("groups").EnumerateArray().ToList();
            var runtimeGroups = Enumerable.Range(0, FieldParticleGroups.Groups).Where(g => groups.Group[g] != null).ToList();
            if (!retailGroups.Select(g => g.GetProperty("group").GetInt32()).SequenceEqual(runtimeGroups)) return $"{at}: groups retail [{string.Join(",", retailGroups.Select(g => g.GetProperty("group").GetInt32()))}], runtime [{string.Join(",", runtimeGroups)}]";
            foreach (var g in retailGroups)
            {
                int index = g.GetProperty("group").GetInt32(); var running = groups.Group[index]!;
                if (g.GetProperty("owner").GetInt32() != groups.Owner[index]) return $"{at} group {index}: actor retail {g.GetProperty("owner").GetInt32()}, runtime {groups.Owner[index]}";
                var banks = Convert.FromHexString(g.GetProperty("banks").GetString()!);
                var mine = (byte[])templateBytes[index].Clone();
                for (int bank = 0; bank < FieldParticles.Banks; bank++) ParticleWords.Write(running.Banks[bank], mine.AsSpan(bank * ParticleWords.BankSize, ParticleWords.BankSize));
                for (int offset = 0; offset < banks.Length; offset++)
                    if (offset % ParticleWords.BankSize is not (>= 0x2c and < 0x30) && banks[offset] != mine[offset])
                        return $"{at} group {index} bank {offset / ParticleWords.BankSize} +0x{offset % ParticleWords.BankSize:x2}: retail {banks[offset]:x2}, runtime {mine[offset]:x2}";
                var recordHex = g.GetProperty("records");
                for (int bank = 0; bank < FieldParticles.Banks; bank++)
                {
                    var bytes = Convert.FromHexString(recordHex[bank].GetString()!);
                    var particles = running.Particles[bank];
                    if (bytes.Length != particles.Length * FieldParticleGroups.ParticleSize) return $"{at} group {index} bank {bank}: retail {bytes.Length / FieldParticleGroups.ParticleSize} records, runtime {particles.Length}";
                    for (int n = 0; n < particles.Length; n++)
                    {
                        var ours = Record(particles[n]); recordCount++;
                        for (int offset = 0; offset < ours.Length; offset++)
                            if (!Skipped(offset) && ours[offset] != bytes[n * FieldParticleGroups.ParticleSize + offset])
                                return $"{at} group {index} bank {bank} record {n} +0x{offset:x2}: retail {bytes[n * FieldParticleGroups.ParticleSize + offset]:x2}, runtime {ours[offset]:x2} (retail {Convert.ToHexString(bytes, n * FieldParticleGroups.ParticleSize + (offset & ~0xf), 16)}, runtime {Convert.ToHexString(ours, offset & ~0xf, 16)})";
                    }
                }
            }
            var retailLinks = expected.GetProperty("links").EnumerateArray().Select(l => $"{l[0].GetInt32()}/{l[1].GetInt32()}/{l[2].GetInt32()}@{l[3].GetInt32()}").ToList();
            var runtimeLinks = groups.Drawn.Select(d => $"{d.Group}/{d.Bank}/{d.Index}@{d.Entry}").ToList();
            linkCount += runtimeLinks.Count;
            if (!retailLinks.SequenceEqual(runtimeLinks)) return $"{at}: links retail [{string.Join(" ", retailLinks.Take(8))}..{retailLinks.Count}], runtime [{string.Join(" ", runtimeLinks.Take(8))}..{runtimeLinks.Count}]";
        }
        var rigCalls = c.GetProperty("rig_calls").EnumerateArray().Select(r => (r[0].GetInt32(), r[1].GetInt32())).ToList();
        if (!rigCalls.SequenceEqual(source.RigCalls)) return $"rig frames asked: retail {rigCalls.Count}, runtime {source.RigCalls.Count}";
        return null;
    }
}
