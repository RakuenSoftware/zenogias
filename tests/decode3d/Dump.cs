using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Disc;

namespace Xeno.Tests.Decode3d;

/// <summary>Writes a field decoded from the disc in the converted document's schema (field.json + PNGs) for comparison.</summary>
internal static class Dump
{
    public static void Write(FieldSceneData data, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var (name, image) in FieldScenePictures.Collect(data)) Png.Write(Path.Combine(folder, name + ".png"), image);
        using var stream = File.Create(Path.Combine(folder, "field.json"));
        using var w = new Utf8JsonWriter(stream);
        void Numbers(string name, System.Collections.Generic.IEnumerable<double> values) { w.WriteStartArray(name); foreach (double v in values) w.WriteNumberValue(v); w.WriteEndArray(); }
        void Triples(string name, System.Collections.Generic.IReadOnlyList<double> values, int size)
        {
            w.WriteStartArray(name);
            for (int at = 0; at < values.Count; at += size) { w.WriteStartArray(); for (int k = 0; k < size; k++) w.WriteNumberValue(values[at + k]); w.WriteEndArray(); }
            w.WriteEndArray();
        }
        w.WriteStartObject();
        w.WriteNumber("schema", 1); w.WriteNumber("field", data.Field);
        w.WriteStartArray("models");
        foreach (var model in data.Models)
        {
            w.WriteStartObject(); w.WriteStartArray("blocks");
            foreach (var block in model.Blocks)
            {
                w.WriteStartObject(); w.WriteStartArray("groups");
                foreach (var g in block.Groups)
                {
                    w.WriteStartObject();
                    w.WriteString("texture", g.Texture); w.WriteString("blend", g.Blend); w.WriteNumber("opacity", g.Opacity);
                    Triples("vertices", g.Vertices, 3); Triples("normals", g.Normals, 3); Triples("uv", g.Uv, 2); Triples("colors", g.Colors, 4);
                    w.WriteStartArray("morphs"); foreach (var morph in g.Morphs) { w.WriteStartArray(); for (int at = 0; at < morph.Count; at += 3) { w.WriteStartArray(); w.WriteNumberValue(morph[at]); w.WriteNumberValue(morph[at + 1]); w.WriteNumberValue(morph[at + 2]); w.WriteEndArray(); } w.WriteEndArray(); } w.WriteEndArray();
                    if (g.EnvironmentNormals != null)
                    {
                        w.WriteStartObject("environment"); Triples("normals", g.EnvironmentNormals, 3); Numbers("origin", g.EnvironmentOrigin); Numbers("size", g.EnvironmentSize); Numbers("texels", [128, 128]); w.WriteEndObject();
                    }
                    if (g.Cull != null) w.WriteString("cull", g.Cull);
                    w.WriteEndObject();
                }
                w.WriteEndArray(); w.WriteNumber("flags", block.Flags); w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("objects");
        foreach (var o in data.Objects)
        {
            w.WriteStartObject(); w.WriteNumber("id", o.Id); w.WriteNumber("flags", o.Flags); w.WriteNumber("model", o.Model);
            Numbers("position", o.Position); Numbers("rotation_radians", o.RotationRadians); w.WriteBoolean("sprite", o.Sprite); w.WriteBoolean("grounded", o.Grounded);
            if (o.SurfaceOffset != 0) w.WriteNumber("surface_offset", o.SurfaceOffset);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("entries");
        foreach (var e in data.Entrances) { w.WriteStartObject(); Numbers("position", [e.X / 64.0, 0, e.Z / 64.0]); w.WriteNumber("layer", e.Layer); w.WriteNumber("camera", e.Camera); w.WriteNumber("facing", e.Facing); w.WriteEndObject(); }
        w.WriteEndArray();
        w.WriteStartArray("walkmeshes");
        for (int index = 0; index < data.Walkmesh.Layers.Length; index++)
        {
            var layer = data.Walkmesh.Layers[index];
            w.WriteStartObject(); w.WriteStartArray("vertices");
            for (int v = 0; v < layer.VertexCount; v++) { w.WriteStartArray(); w.WriteNumberValue(layer.Vertices[v * 3] / 64.0); w.WriteNumberValue(-layer.Vertices[v * 3 + 1] / 64.0); w.WriteNumberValue(layer.Vertices[v * 3 + 2] / 64.0); w.WriteEndArray(); }
            w.WriteEndArray(); w.WriteStartArray("triangles");
            foreach (var t in layer.Triangles)
            {
                w.WriteStartObject();
                Numbers("vertices", [t.A, t.B, t.C]); Numbers("neighbours", [t.AB, t.BC, t.CA]);
                w.WriteNumber("material_index", t.Material); w.WriteNumber("material", t.MaterialFlags); w.WriteNumber("blocked_classes", t.BlockedClasses); w.WriteNumber("jump_blocked_classes", t.JumpBlockedClasses);
                w.WriteBoolean("jump_uphill", t.Steep); w.WriteBoolean("walkable", t.Walkable); w.WriteNumber("flags", t.Flags);
                if (t.Steep || t.Slip) w.WriteNumber("slide_speed", (t.Steep ? 12 : 6) * 30 / 64.0);
                if (t.Pushes)
                {
                    w.WriteStartObject("surface_push"); w.WriteNumber("speed", t.PushSpeed * 30 / 64.0); w.WriteNumber("heading", t.PushHeading * Math.Tau / 4096 + Math.PI / 2);
                    w.WriteBoolean("grounded", (t.MaterialFlags & 0x8000) != 0); w.WriteBoolean("airborne", (t.MaterialFlags & 0x4000) != 0); w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray(); w.WriteBoolean("unwalkable_blocks", index == 0); w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }
}
