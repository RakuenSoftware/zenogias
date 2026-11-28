// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xeno.Disc;

namespace Xeno.Tests.Decode3d;

/// <summary>Decodes every field archive (and every TMD found in any file) of a disc and tallies failures by format feature.</summary>
internal static class Coverage
{
    private static string Feature(string message) => Regex.Replace(message, @"^(Model \d+: )?(block \d+: )?", "");

    public static int Fields(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        var shared = new FieldSharedResources(disc);
        int count = FieldArchive.FieldCount(disc), archives = 0, clean = 0, empty = 0;
        var failures = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        var totals = new Dictionary<string, long>();
        void Fail(string stage, int field, Exception error) { string key = stage + ": " + Feature(error.Message); if (!failures.TryGetValue(key, out var list)) failures[key] = list = new(); list.Add(field); }
        void Add(string key, long value) => totals[key] = totals.GetValueOrDefault(key) + value;
        var slots = new Dictionary<FieldArchive.SlotKind, int>(); var firstSlot = new Dictionary<FieldArchive.SlotKind, int>(); var lastSlot = new Dictionary<FieldArchive.SlotKind, int>(); int lastArchive = -1;
        var meshTypes = new SortedDictionary<int, long>(); var codes = new SortedDictionary<int, long>();
        for (int field = 0; field < count; field++)
        {
            var raw = disc.Field(field);
            var kind = FieldArchive.Classify(raw);
            if (kind != FieldArchive.SlotKind.Archive) { slots[kind] = slots.GetValueOrDefault(kind) + 1; if (kind == FieldArchive.SlotKind.Empty) empty++; else lastSlot[kind] = field; if (kind != FieldArchive.SlotKind.Empty && !firstSlot.ContainsKey(kind)) firstSlot[kind] = field; continue; }
            lastArchive = field;
            archives++; bool ok = true;
            FieldArchive archive;
            try { archive = FieldArchive.Load(disc, field); } catch (Exception error) { Fail("archive", field, error); continue; }
            var vram = shared.SharedVram.Clone();
            try { Add("sprite page uploads", FieldVram.UploadSpritePages(vram, archive.Raw, archive.SpritePages)); } catch (Exception error) { Fail("sprite pages", field, error); ok = false; }
            try { FieldVram.UploadStream(vram, archive.TextureStream); } catch (Exception error) { Fail("texture stream", field, error); ok = false; }
            try { int images = FieldVram.UploadArchiveImages(vram, archive.Images); Add("archive TIMs", images); if (images > 0) Add("fields with archive TIMs", 1); } catch (Exception error) { Fail("archive images", field, error); ok = false; }
            try
            {
                var walkmesh = new FieldWalkmesh(archive.Walkmesh);
                Add("walkmesh layers", walkmesh.Layers.Length); Add("walkmesh triangles", walkmesh.Layers.Sum(l => l.Triangles.Length));
            }
            catch (Exception error) { Fail("walkmesh", field, error); ok = false; }
            FieldModel[]? models = null;
            try
            {
                models = FieldModelDecoder.DecodeSet(archive.Models);
                Add("models", models.Length);
                foreach (var block in models.SelectMany(m => m.Blocks))
                    foreach (var primitive in block.Primitives)
                    {
                        Add("model primitives", 1);
                        meshTypes[primitive.MeshType] = meshTypes.GetValueOrDefault(primitive.MeshType) + 1;
                        codes[(int)(primitive.Command >> 24)] = codes.GetValueOrDefault((int)(primitive.Command >> 24)) + 1;
                    }
            }
            catch (Exception error) { Fail("models", field, error); ok = false; }
            if (models != null)
            {
                var textures = new VramPictureSet(vram);
                for (int index = 0; index < models.Length; index++)
                {
                    try { FieldModelMeshes.Build(models[index], textures); }
                    catch (Exception error) { Fail("model pictures", field, error); ok = false; break; }
                }
            }
            try { FieldSceneSource.Entrances(archive.Script); } catch (Exception error) { Fail("entrances", field, error); ok = false; }
            try { FieldViewSetup.Read(archive.View); } catch (Exception error) { Fail("view setup", field, error); ok = false; }
            try
            {
                foreach (var row in archive.Objects()) if (!row.Sprite && models != null && row.Model >= models.Length) throw new InvalidDataException($"object {row.Index} names model {row.Model} of {models.Length}");
            }
            catch (Exception error) { Fail("objects", field, error); ok = false; }
            if (ok) clean++;
        }
        Console.WriteLine($"DECODE3D_FIELDS disc={disc.DiscNumber} slots={count} empty={empty} archives={archives} clean={clean} failing={archives - clean}");
        Console.WriteLine($"  last archive slot {lastArchive}; " + string.Join("; ", slots.Select(p => $"{p.Key} {p.Value} (slots {firstSlot.GetValueOrDefault(p.Key, -1)}..{lastSlot.GetValueOrDefault(p.Key, -1)})")));
        foreach (var (key, value) in totals.OrderBy(p => p.Key)) Console.WriteLine($"  total {key}: {value}");
        Console.WriteLine("  mesh record types: " + string.Join(" ", meshTypes.Select(p => $"{p.Key:x2}:{p.Value}")));
        Console.WriteLine("  primitive GPU codes: " + string.Join(" ", codes.Select(p => $"{p.Key:x2}:{p.Value}")));
        foreach (var (feature, fields) in failures.OrderByDescending(p => p.Value.Count)) Console.WriteLine($"  FAIL {fields.Count,4} fields  {feature}  [{string.Join(' ', fields.Take(12))}{(fields.Count > 12 ? " ..." : "")}]");
        return 0;
    }

    /// <summary>Finds TMD headers at word offsets in every file (raw and, where it unpacks, LZSS-unpacked) and decodes them.</summary>
    public static int Tmds(string image)
    {
        using var disc = XenoDisc.OpenImage(image);
        int found = 0, decoded = 0, files = 0, scanned = 0, multi = 0; long bytes = 0;
        var failures = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var kinds = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var unique = new HashSet<string>();
        for (int index = 0; index < disc.Entries.Count; index++)
        {
            var (sector, size) = disc.Entries[index];
            if (size <= 0 || sector is 0 or 0xffffff || size > 8_000_000) continue;
            byte[] raw;
            try { raw = disc.File(index); } catch { continue; }
            var sources = new List<(string, byte[])> { ("raw", raw) };
            if (raw.Length >= 8)
            {
                uint unpacked = BinaryPrimitives.ReadUInt32LittleEndian(raw);
                if (unpacked > raw.Length && unpacked < 8_000_000) { try { sources.Add(("lzss", XenoDisc.Unpack(raw))); } catch { } }
            }
            bool any = false; scanned++; bytes += raw.Length;
            foreach (var (form, data) in sources)
                for (int at = 0; at + 40 <= data.Length; at += 4)
                {
                    if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)) != PsxTmd.Magic || BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4)) != 0) continue;
                    int objects = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 8));
                    if (objects is < 1 or > 512 || at + 12 + objects * 28 > data.Length) continue;
                    // Header plausibility: the first object's tables follow its object table.
                    int vertexTop = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 12)), vertexCount = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 16));
                    int primitiveTop = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 28)), primitiveCount = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 32));
                    if (vertexTop < objects * 28 || primitiveTop < objects * 28 || vertexCount is < 1 or > 65535 || primitiveCount is < 1 or > 65535 || at + 12 + vertexTop > data.Length || at + 12 + primitiveTop > data.Length) continue;
                    found++; any = true;
                    string where = $"{index}/{form}@{at:x}";
                    try
                    {
                        var tmd = PsxTmd.Decode(data, at);
                        decoded++; if (tmd.Length > 1) multi++;
                        string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(data.AsSpan(at, Math.Min(data.Length - at, 4096))));
                        bool fresh = unique.Add(hash);
                        foreach (var primitive in tmd.SelectMany(o => o.Primitives))
                        {
                            string kind = $"{primitive.Kind} flag {primitive.Flag:x} mode {primitive.Mode:x2}";
                            if (fresh) kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
                        }
                    }
                    catch (Exception error)
                    {
                        string key = Regex.Replace(error.Message, @"(TMD object \d+: )?(primitive \d+ )", "");
                        if (!failures.TryGetValue(key, out var list)) failures[key] = list = new();
                        list.Add(where);
                    }
                }
            if (any) files++;
        }
        Console.WriteLine($"DECODE3D_TMDS disc={disc.DiscNumber} headers={found} decoded={decoded} failed={found - decoded} files={files} distinct={unique.Count} multi_object={multi} scanned_files={scanned} scanned_bytes={bytes}");
        foreach (var (kind, value) in kinds) Console.WriteLine($"  primitives {kind}: {value}");
        foreach (var (feature, where) in failures.OrderByDescending(p => p.Value.Count)) Console.WriteLine($"  FAIL {where.Count,5}  {feature}  [{string.Join(' ', where.Take(6))}]");
        return 0;
    }
}
