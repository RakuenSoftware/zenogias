using System;
using Godot;
using System.Collections.Generic;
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
    /// <summary>The disc field's background layers and the panorama's picture name.</summary>
    /// <summary>The light set of the field objects' column-1 records (FieldScene.SetVertexLight).</summary>
    public const string ObjectLightSet = "field-objects";
    public const string PanoramaLayer = "field.panorama", GradientLayer = "field.gradient", PanoramaTexture = "field-panorama";
    public static (GDictionary Document, GDictionary Textures) Build(FieldSceneData data)
    {
        var document = new GDictionary { ["schema"] = 1, ["field"] = data.Field };
        // The object pass (80074f3c..80074f6c): an object with (flags & 3) == 1 is drawn through 800afa84 (the matrix
        // 80074418 builds from the view each frame) instead of the full view; matched against retail frames (field 22's
        // light shafts, 0x291 rows) it turns about the vertical only: a model only such objects draw is a fixed-y billboard.
        // Partial: 800afa84's construction (80074344..8007441c) is not traced term by term.
        var billboards = new List<string>(); for (int m = 0; m < data.Models.Count; m++) billboards.Add("none");
        var turned = new Dictionary<int, bool>();
        foreach (var row in data.Objects) if (!row.Sprite && (uint)row.Model < (uint)data.Models.Count) turned[row.Model] = turned.GetValueOrDefault(row.Model, true) && (row.Flags & 3) == 1;
        foreach (var (model, all) in turned) if (all) billboards[model] = "y";
        var models = Models(data.Models, billboards);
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
                // No slide or push of the scene's own: the field interpreter's actor update runs 80082620 (FieldInterpreter.SurfaceMotion)
                // and hands the motion to the one mover with the walk.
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
        // A fixed lighting; the field's own view setup (FieldViewSetup, 8006fdec) is decoded but not yet bound.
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
        // The field's background (800b0080..800b00b2): one panorama and one gradient layer, hidden until fe 80 / fe 82 set
        // their words; the panorama's picture is decoded from VRAM when fe 80 names it.
        textures[PanoramaTexture] = Texture(new RgbaImage(1, 1)); names[PanoramaTexture] = PanoramaTexture;
        document["background_layers"] = new GArray
        {
            new GDictionary { ["resource"] = PanoramaLayer, ["mode"] = "panorama", ["texture"] = PanoramaTexture, ["enabled"] = false, ["reference_size"] = new GArray { 320, 224 }, ["pixel_size"] = new GArray { 1, 1 }, ["distance"] = 64, ["height"] = 0, ["turns"] = 0, ["priority"] = -127 },
            new GDictionary { ["resource"] = GradientLayer, ["mode"] = "gradient", ["enabled"] = false, ["reference_size"] = new GArray { 320, 224 }, ["distance"] = 64, ["height"] = 0, ["colors"] = new GArray { new GArray { 0, 0, 0 }, new GArray { 0, 0, 0 }, new GArray { 0, 0, 0 } }, ["priority"] = -128 },
        };
        document["textures"] = names;
        return (document, textures);
    }

    /// <summary>Mesh models in the scene's load format; <paramref name="billboards"/> names each model's billboard mode.</summary>
    public static GArray Models(IReadOnlyList<MeshModel> source, IReadOnlyList<string>? billboards)
    {
        var models = new GArray();
        for (int index = 0; index < source.Count; index++)
        {
            var blocks = new GArray();
            foreach (var block in source[index].Blocks)
            {
                var groups = new GArray();
                foreach (var group in block.Groups)
                {
                    var item = new GDictionary
                    {
                        ["texture"] = group.Texture, ["blend"] = group.Blend, ["opacity"] = group.Opacity, ["cull"] = group.Cull ?? "none",
                        ["vertices"] = Floats(group.Vertices), ["normals"] = Floats(group.Normals), ["uv"] = Floats(group.Uv), ["colors"] = Floats(group.Colors),
                    };
                    if (group.Unshaded) item["unshaded"] = true;
                    else if (group.EnvironmentNormals == null && group.LightNormals.Count == group.Vertices.Count) item["light_normals"] = Floats(group.LightNormals);
                    // Column 1's relit records take the field objects' light (XenoFieldHost.ModelLightFrame), not a Gear's.
                    if (group.MatrixLit) item["light_set"] = ObjectLightSet;
                    if (group.DepthCued) item["depth_cue"] = true;
                    if (billboards != null) item["billboard"] = billboards[index];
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
        return models;
    }

    /// <summary>A battle arena's geometry, camera, terrain and background layers in the scene's load format.</summary>
    public static (GDictionary Document, GDictionary Textures) BuildArena(BattleArenaData data)
    {
        var document = new GDictionary { ["schema"] = 1, ["entries"] = new GArray(), ["particle_shapes"] = new GDictionary(), ["ambient_particles"] = new GArray() };
        document["models"] = Models(data.Models, data.ModelModes.ConvertAll(mode => mode switch { 1 => "y", 2 => "full", _ => "none" }));
        var objects = new GArray();
        foreach (var o in data.Objects) objects.Add(new GDictionary { ["id"] = o.Id, ["model"] = o.Model, ["position"] = Array3(o.Position), ["rotation_radians"] = new GArray { 0, 0, 0 }, ["sprite"] = false, ["depth_mode"] = o.Mode });
        document["objects"] = objects;
        var walkmeshes = new GArray();
        if (data.TerrainTriangles.Length > 0)
        {
            var vertices = new GArray(); var triangles = new GArray(); var t = data.TerrainTriangles;
            for (int at = 0; at < data.TerrainVertices.Length; at += 3) vertices.Add(new GArray { data.TerrainVertices[at], data.TerrainVertices[at + 1], data.TerrainVertices[at + 2] });
            for (int at = 0; at < t.Length; at += 7) triangles.Add(new GDictionary { ["vertices"] = new GArray { t[at], t[at + 1], t[at + 2] }, ["neighbours"] = new GArray { t[at + 3], t[at + 4], t[at + 5] }, ["flags"] = t[at + 6], ["walkable"] = true });
            walkmeshes.Add(new GDictionary { ["vertices"] = vertices, ["triangles"] = triangles });
        }
        document["walkmeshes"] = walkmeshes;
        document["camera"] = new GDictionary { ["target"] = Array3(data.CameraTarget), ["eye"] = Array3(data.CameraEye) };
        var layers = new GArray();
        foreach (var layer in data.Layers)
        {
            switch (layer)
            {
                case ArenaGradient g:
                {
                    var colors = new GArray(); foreach (var c in g.Colors) colors.Add(Array3(c));
                    var item = new GDictionary { ["mode"] = "gradient", ["colors"] = colors, ["reference_size"] = new GArray { 320, 224 }, ["height"] = g.Height, ["distance"] = g.Distance, ["priority"] = -128 };
                    if (g.BandWidth is { } band) item["band_width"] = band;
                    if (g.LowerAnchorScale is { } lower) item["lower_anchor_scale"] = lower;
                    layers.Add(item); break;
                }
                case ArenaCloudPlane c:
                {
                    var curve = new GArray(); foreach (var p in c.PitchTiltCurve) curve.Add(new GArray { p[0], p[1] });
                    layers.Add(new GDictionary { ["mode"] = "plane", ["texture"] = c.Texture, ["height"] = c.PlaneHeight, ["camera_height_scale"] = 0.25, ["world_period"] = c.WorldPeriod, ["uv_velocity"] = new GArray { c.UvVelocity[0], c.UvVelocity[1] }, ["pitch_tilt_curve"] = curve, ["priority"] = -127 });
                    break;
                }
                case ArenaPanorama p:
                {
                    var item = new GDictionary { ["texture"] = p.Texture, ["pixel_size"] = new GArray { p.Width, p.PixelHeight }, ["reference_size"] = new GArray { 320, 224 }, ["height"] = p.Height, ["distance"] = p.Distance, ["turns"] = p.Turns, ["fill_background"] = false, ["priority"] = -126 };
                    if (p.DistanceScale is { } scale) item["distance_scale"] = new GDictionary { ["offset"] = scale.Offset, ["step"] = scale.Step, ["levels"] = 256, ["quantum"] = 1 / 64.0 };
                    layers.Add(item); break;
                }
            }
        }
        document["background_layers"] = layers;
        document["environment_model_count"] = data.Models.Count;
        var textures = new GDictionary(); var names = new GDictionary();
        foreach (string key in data.Textures.Order) { textures[key] = Texture(data.Textures.Pictures[key]); names[key] = key; }
        foreach (var (name, picture) in data.LayerPictures) { textures[name] = Texture(picture); names[name] = name; }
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
