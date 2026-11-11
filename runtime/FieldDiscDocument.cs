using System;
using Godot;
using Xeno.Disc;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

/// <summary>
/// Hands a field decoded from the disc at load time (<see cref="FieldSceneSource"/>) to the engine's field scene in its
/// load format (<c>FieldScene.LoadField(document, textures)</c>). Geometry, walkmesh, placements and pictures only;
/// script-driven parts (texture copies, palette fades, panoramas, screen pictures) come from the field interpreter.
/// </summary>
public static class FieldDiscDocument
{
    public static (GDictionary Document, GDictionary Textures) Build(FieldSceneData data)
    {
        var document = new GDictionary { ["schema"] = 1, ["field"] = data.Field };
        var models = new GArray();
        foreach (var model in data.Models)
        {
            var blocks = new GArray();
            foreach (var block in model.Blocks)
            {
                var groups = new GArray();
                foreach (var group in block.Groups)
                {
                    var item = new GDictionary
                    {
                        ["texture"] = group.Texture, ["blend"] = group.Blend, ["opacity"] = group.Opacity, ["cull"] = group.Cull ?? "front",
                        ["vertices"] = Floats(group.Vertices), ["normals"] = Floats(group.Normals), ["uv"] = Floats(group.Uv), ["colors"] = Floats(group.Colors),
                    };
                    if (group.Morphs.Count != 0)
                    {
                        var morphs = new GArray();
                        foreach (var morph in group.Morphs) morphs.Add(Points(morph));
                        item["morphs"] = morphs;
                    }
                    if (group.EnvironmentNormals != null)
                        item["environment"] = new GDictionary { ["normals"] = Floats(group.EnvironmentNormals), ["origin"] = Floats(group.EnvironmentOrigin), ["size"] = Floats(group.EnvironmentSize), ["texels"] = new GArray { 128, 128 } };
                    groups.Add(item);
                }
                blocks.Add(new GDictionary { ["groups"] = groups, ["flags"] = block.Flags });
            }
            models.Add(new GDictionary { ["blocks"] = blocks });
        }
        document["models"] = models;
        var objects = new GArray();
        foreach (var row in data.Objects)
        {
            var item = new GDictionary
            {
                ["id"] = row.Id, ["flags"] = row.Flags, ["model"] = row.Model, ["position"] = Array3(row.Position), ["rotation_radians"] = Array3(row.RotationRadians),
                ["sprite"] = row.Sprite, ["grounded"] = row.Grounded,
            };
            if (row.SurfaceOffset != 0) item["surface_offset"] = row.SurfaceOffset;
            objects.Add(item);
        }
        document["objects"] = objects;
        var entries = new GArray();
        foreach (var entrance in data.Entrances)
            entries.Add(new GDictionary { ["position"] = new GArray { entrance.X / 64.0, 0, entrance.Z / 64.0 }, ["layer"] = entrance.Layer, ["camera"] = entrance.Camera, ["facing"] = entrance.Facing });
        document["entries"] = entries;
        var layers = new GArray();
        for (int index = 0; index < data.Walkmesh.Layers.Length; index++)
        {
            var layer = data.Walkmesh.Layers[index]; var vertices = new GArray(); var triangles = new GArray();
            for (int vertex = 0; vertex < layer.VertexCount; vertex++) vertices.Add(new GArray { layer.Vertices[vertex * 3] / 64.0, -layer.Vertices[vertex * 3 + 1] / 64.0, layer.Vertices[vertex * 3 + 2] / 64.0 });
            foreach (var t in layer.Triangles)
            {
                var item = new GDictionary
                {
                    ["vertices"] = new GArray { t.A, t.B, t.C }, ["neighbours"] = new GArray { t.AB, t.BC, t.CA }, ["material_index"] = t.Material, ["material"] = t.MaterialFlags,
                    ["blocked_classes"] = t.BlockedClasses, ["jump_blocked_classes"] = t.JumpBlockedClasses, ["jump_uphill"] = t.Steep, ["walkable"] = t.Walkable, ["flags"] = t.Flags,
                };
                // 80082620: grounded bodies slide down steep (0x400000) and slip (0x20000) triangles, 12 or 6 units a 30 Hz frame.
                if (t.Steep || t.Slip) item["slide_speed"] = (t.Steep ? 12 : 6) * 30 / 64.0;
                if (t.Pushes) item["surface_push"] = new GDictionary { ["speed"] = t.PushSpeed * 30 / 64.0, ["heading"] = t.PushHeading * Math.Tau / 4096 + Math.PI / 2, ["grounded"] = (t.MaterialFlags & 0x8000) != 0, ["airborne"] = (t.MaterialFlags & 0x4000) != 0 };
                triangles.Add(item);
            }
            // 8007c9ec stops a body at an unwalkable triangle only on layer 0.
            layers.Add(new GDictionary { ["vertices"] = vertices, ["triangles"] = triangles, ["unwalkable_blocks"] = index == 0 });
        }
        document["walkmeshes"] = layers;
        document["presentation_hz"] = 30;
        document["movement_classes"] = new GDictionary { ["player"] = 4, ["actor"] = 1 };
        var movement = new GArray(); for (int layer = 0; layer < data.Walkmesh.Layers.Length - 1; layer++) movement.Add(layer);
        document["movement_layers"] = movement;
        document["actor_speed"] = 4 * 30 / 64.0;
        // The converted pipeline's lighting; the field's own view setup (FieldViewSetup, 8006fdec) is decoded but not yet bound.
        document["lighting"] = new GDictionary
        {
            ["color_space"] = "linear", ["ambient"] = new GArray { 30 / 255.0, 30 / 255.0, 30 / 255.0 },
            ["lights"] = new GArray { new GDictionary { ["color_space"] = "linear", ["id"] = "0", ["direction"] = new GArray { 504 / 4096.0, 4033 / 4096.0, -504 / 4096.0 }, ["color"] = new GArray { 0.5, 0.5, 0.5 } } },
        };
        document["shadow"] = new GDictionary { ["texture"] = "actor-shadow", ["size"] = new GArray { 0.75, 0.75 } };
        // 80070cc8 / 80074108: compass geometry (GTE offset 266,166, H 128, 0x80 + 0x1000 in front of the eye).
        document["compass"] = new GDictionary
        {
            ["center"] = new GArray { 266, 166 }, ["projection"] = 128, ["distance"] = 0x1080, ["dial_radius"] = 1024, ["letter_radius"] = 1280, ["letter_size"] = new GArray { 16, 10 },
            ["pointer_half_width"] = 256, ["pointer_length"] = 768, ["shadow_radius"] = 1536, ["turn_step"] = 0x40 / 4096.0, ["startup_ticks"] = 4,
            ["dial"] = "compass-dial", ["letters"] = "compass-letters", ["pointer"] = "compass-pointer", ["shadow"] = "compass-shadow",
        };
        var shapes = new GDictionary();
        for (int index = 0; index < FieldScenePictures.ParticleShapes.Length; index++)
        {
            var shape = FieldScenePictures.ParticleShapes[index];
            shapes[index.ToString()] = new GDictionary { ["texture"] = "particle-" + index, ["size"] = new GArray { shape.Width / 2.0, shape.Height / 2.0 }, ["offset"] = new GArray { shape.OffsetX / 4.0, -shape.OffsetY / 4.0 }, ["filter"] = "linear" };
        }
        document["particle_shapes"] = shapes;
        document["source"] = new GDictionary { ["archive_sha256"] = data.ArchiveSha256 };
        var textures = new GDictionary(); var names = new GDictionary();
        foreach (var (name, picture) in FieldScenePictures.Collect(data)) { textures[name] = Texture(picture); names[name] = name; }
        document["textures"] = names;
        return (document, textures);
    }

    public static ImageTexture Texture(RgbaImage picture)
    {
        using var image = Image.CreateFromData(picture.Width, picture.Height, false, Image.Format.Rgba8, picture.Pixels);
        return ImageTexture.CreateFromImage(image);
    }

    private static float[] Floats(System.Collections.Generic.IReadOnlyList<double> values)
    {
        var result = new float[values.Count]; for (int index = 0; index < result.Length; index++) result[index] = (float)values[index]; return result;
    }
    private static GArray Array3(double[] values) => new() { values[0], values[1], values[2] };
    private static GArray Points(System.Collections.Generic.IReadOnlyList<double> values)
    {
        var result = new GArray(); for (int at = 0; at < values.Count; at += 3) result.Add(new GArray { values[at], values[at + 1], values[at + 2] }); return result;
    }
}
