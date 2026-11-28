// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Tests.FieldVm;

/// <summary>Debug listing: walkmesh --field=N --out=FILE writes the field's walkmesh layers (vertices x/y/z, triangles with
/// neighbours and material index), the material words and the trigger quads as JSON, for route planning.</summary>
internal static class WalkmeshDump
{
    public static int Run(string image, int field, string output)
    {
        using var disc = XenoDisc.OpenImage(image);
        var archive = new FieldArchive(disc.Field(field));
        var mesh = new FieldWalkmesh(archive.Walkmesh);
        var triggers = archive.Get(FieldArchive.Section.Triggers);
        using var stream = File.Create(output);
        using var json = new Utf8JsonWriter(stream);
        json.WriteStartObject();
        json.WriteStartArray("layers");
        foreach (var layer in mesh.Layers)
        {
            json.WriteStartObject();
            json.WriteStartArray("vertices"); foreach (short v in layer.Vertices) json.WriteNumberValue(v); json.WriteEndArray();
            json.WriteStartArray("triangles");
            foreach (var t in layer.Triangles) { json.WriteStartArray(); foreach (int v in new int[] { t.A, t.B, t.C, t.AB, t.BC, t.CA, t.Material }) json.WriteNumberValue(v); json.WriteEndArray(); }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("materials"); foreach (uint m in mesh.Materials) json.WriteNumberValue(m); json.WriteEndArray();
        json.WriteStartArray("triggers");
        for (int at = 0; at + 24 <= triggers.Length; at += 24) { json.WriteStartArray(); for (int k = 0; k < 12; k++) json.WriteNumberValue(BitConverter.ToInt16(triggers, at + k * 2)); json.WriteEndArray(); }
        json.WriteEndArray();
        json.WriteEndObject();
        return 0;
    }
}
