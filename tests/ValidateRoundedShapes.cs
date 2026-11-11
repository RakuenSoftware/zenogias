using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>
/// The general rounded-shape display enhancement on installed scenes (fields, battle arenas, the world map): prints the
/// geometry classification of every model, checks that exact geometry keeps its source mesh, that rounded meshes keep
/// their materials and leave their source buffers alone, and (with a display) renders each scene and the rounded models
/// with the enhancement off and on.
/// Args: --ids=field.1,battle.2.1,world1 [--output=DIR] [--disc-root=DIR] [--closeups=N]
/// </summary>
public partial class ValidateRoundedShapes : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); var display = GetNode<Wol.Engine.Display.DisplaySettings>("/root/DisplaySettings");
            string output = ""; string[] ids = []; int closeups = 6; var reference = new Dictionary<string, int[]>(); var verbose = new HashSet<string>();
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--output=")) output = arg[9..];
                else if (arg.StartsWith("--ids=")) ids = arg[6..].Split(',', StringSplitOptions.RemoveEmptyEntries);
                else if (arg.StartsWith("--disc-root=")) assets.DiscRoot = arg[12..];
                else if (arg.StartsWith("--verbose=")) foreach (string entry in arg[10..].Split(',')) verbose.Add(entry);
                else if (arg.StartsWith("--closeups=")) closeups = int.Parse(arg[11..]);
                else if (arg.StartsWith("--reference="))
                    foreach (string entry in arg[12..].Split(';', StringSplitOptions.RemoveEmptyEntries)) { var parts = entry.Split(':'); reference[parts[0]] = parts[1].Split(',').Select(int.Parse).ToArray(); }
            }
            bool render = output != "" && DisplayServer.GetName() != "headless"; if (output != "") DirAccess.MakeDirRecursiveAbsolute(output);
            if (!display.RoundGeometry) throw new InvalidOperationException("Rounded shapes are not on by default.");
            int scenes = 0, rounded = 0, exact = 0;
            foreach (string id in ids)
            {
                GDictionary content;
                if (id.StartsWith("world")) { using var converted = assets.FieldContent("field.1024")["document"].AsGodotDictionary(); content = assets.WorldMapContent(TitleLoop.WorldMapDisc, int.Parse(id[5..]), converted); }
                else content = assets.FieldContent(id);
                if (content.Count == 0) throw new InvalidOperationException("Not installed: " + id);
                // Load time with the enhancement off, for its cost.
                display.RoundGeometry = false; var plain = new FieldScene(); AddChild(plain); plain.SetProcess(false); plain.SetPhysicsProcess(false);
                ulong plainStarted = Time.GetTicksUsec();
                if (plain.LoadField(content["document"].AsGodotDictionary(), content["textures"].AsGodotDictionary()) != Error.Ok || plain.RoundCurvedModels) throw new InvalidOperationException($"{id}: the scene did not load with the enhancement off.");
                double plainMilliseconds = (Time.GetTicksUsec() - plainStarted) / 1000.0; plain.QueueFree(); display.RoundGeometry = true;
                var field = new FieldScene(); AddChild(field); field.SetProcess(false); field.SetPhysicsProcess(false);
                ulong started = Time.GetTicksUsec();
                var loaded = field.LoadField(content["document"].AsGodotDictionary(), content["textures"].AsGodotDictionary());
                double milliseconds = (Time.GetTicksUsec() - started) / 1000.0;
                if (loaded != Error.Ok) throw new InvalidOperationException($"{id}: {loaded}");
                if (!field.RoundCurvedModels) throw new InvalidOperationException("The display preference did not reach the scene.");
                foreach (var material in field.Materials) material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                var views = Views(field); var curved = new List<(int Model, float Size)>();
                for (int model = 0; model < field.ModelMeshes.Count; model++)
                {
                    var source = field.ModelMeshes[model]; var report = field.ModelCurvatureOf(model);
                    var shown = views.Where(view => view.Model == model).Select(view => view.Instance.Mesh).ToList();
                    bool replaced = shown.Any(mesh => mesh != source);
                    if (report == null || !report.Curved)
                    {
                        if (replaced) throw new InvalidOperationException($"{id} model {model}: exact geometry was replaced.");
                        exact++;
                    }
                    else
                    {
                        if (shown.Count > 0 && !replaced) throw new InvalidOperationException($"{id} model {model}: curved geometry was not rounded.");
                        var display3 = shown.FirstOrDefault(mesh => mesh != source) as ArrayMesh;
                        if (display3 != null) { if (display3.GetSurfaceCount() != source.GetSurfaceCount()) throw new InvalidOperationException($"{id} model {model}: surfaces lost."); for (int surface = 0; surface < source.GetSurfaceCount(); surface++) if (display3.SurfaceGetMaterial(surface) != source.SurfaceGetMaterial(surface)) throw new InvalidOperationException($"{id} model {model}: material replaced."); }
                        rounded++; if (shown.Count > 0) curved.Add((model, source.GetAabb().Size.Length()));
                    }
                    if (report != null && verbose.Contains($"{id}:{model}"))
                        foreach (var profile in report.Profiles.Concat(report.Enclosures)) GD.Print($"  PROFILE {profile.Kind} closed={profile.Closed} turn={profile.SegmentTurn:0.#} r={profile.Radius:0.###} center={profile.Center} normal={profile.Normal} vertices={profile.Vertices.Length} edges={profile.Edges.Length} share={field.ProfileShare(model, profile):0.##}");
                    if (report != null)
                        GD.Print($"ROUND_MODEL scene={id} model={model} curved={(report.Curved ? 1 : 0)} profiles={report.Profiles.Count} arcs={report.Profiles.Count(p => p.Kind == CurvedProfileKind.Arc)} outlines={report.Profiles.Count(p => p.Kind == CurvedProfileKind.Outline)} enclosures={report.Enclosures.Count} faces={report.EligibleFaces} ground_faces={report.GroundFaces} curved_faces={report.CurvedFaces} steps={(report.Curved ? report.Subdivisions : 0)} radii={string.Join('/', report.Profiles.Select(p => p.Radius.ToString("0.##")).Distinct().Take(6))} enclosure_radii={string.Join('/', report.Enclosures.Select(p => p.Radius.ToString("0.#")).Distinct().Take(3))}");
                }
                var walk = new Aabb(); bool walked = false; foreach (var layer in field.WalkmeshLayers) foreach (var triangle in layer.Triangles) if (triangle.Walkable) foreach (int index in triangle.Vertices) { var point = layer.Vertices[index]; walk = walked ? walk.Expand(point) : new Aabb(point, Vector3.Zero); walked = true; }
                GD.Print($"ROUND_SCENE walk={walk} bounds={field.Bounds} scene={id} models={field.ModelMeshes.Count} rounded={curved.Count} extent={field.SceneExtent:0.#} load_ms={milliseconds:0} load_ms_off={plainMilliseconds:0}");
                // A reference selection (the former hand-picked model lists): for each model, whether the classifier rounds
                // it, and how far the former policy (two smoothing subdivisions) and the general display move its surface.
                if (reference.TryGetValue(id, out var listed))
                    foreach (int model in listed)
                    {
                        float general = Shift(field.ModelMeshes[model], field.DisplayedModelMesh(model));
                        if (field.RoundModel(model, 2, .65f, id == "field.1" ? .35f : .12f, 75) != Error.Ok) throw new InvalidOperationException($"{id} model {model}: former policy failed.");
                        float former = Shift(field.ModelMeshes[model], field.DisplayedModelMesh(model));
                        if (render) await Shoot(field, model, output.PathJoin($"{id}-m{model}-former.png"));
                        field.RoundCurvedModels = false; field.RoundModel(model, 0); field.RoundCurvedModels = true;
                        GD.Print($"ROUND_REFERENCE scene={id} model={model} selected={(field.ModelCurvatureOf(model)?.Curved == true ? 1 : 0)} former_shift={former:0.####} general_shift={general:0.####}");
                        if (render && field.ModelCurvatureOf(model)?.Curved != true) { await Shoot(field, model, output.PathJoin($"{id}-m{model}-original.png")); }
                    }
                // Off restores every source mesh; on again prepares the same display.
                field.RoundCurvedModels = false;
                foreach (var view in Views(field)) if (view.Instance.Mesh != field.ModelMeshes[view.Model]) throw new InvalidOperationException($"{id}: turning the enhancement off left model {view.Model} rounded.");
                field.RoundCurvedModels = true;
                if (render)
                {
                    foreach (bool enabled in new[] { false, true })
                    {
                        field.RoundCurvedModels = enabled;
                        await Shoot(field, null, output.PathJoin($"{id}-scene-{(enabled ? "round" : "original")}.png"));
                        foreach (var (model, _) in curved.OrderByDescending(entry => entry.Size).Take(closeups))
                            await Shoot(field, model, output.PathJoin($"{id}-m{model}-{(enabled ? "round" : "original")}.png"));
                    }
                }
                field.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); scenes++;
            }
            GD.Print($"XENO_ROUNDED_SHAPES_PASS scenes={scenes} rounded_models={rounded} exact_models={exact} exact_unchanged=1 materials=1 reversible=1 default_on=1");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    /// <summary>Largest distance from a displayed mesh's vertices to the source surface.</summary>
    private static float Shift(ArrayMesh source, ArrayMesh shown)
    {
        if (source == shown) return 0;
        var triangles = new List<(Vector3, Vector3, Vector3)>();
        for (int surface = 0; surface < source.GetSurfaceCount(); surface++)
        {
            using var arrays = source.SurfaceGetArrays(surface); var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var indices = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            int count = indices?.Length ?? vertices.Length; for (int n = 0; n + 2 < count; n += 3) triangles.Add((vertices[indices?[n] ?? n], vertices[indices?[n + 1] ?? n + 1], vertices[indices?[n + 2] ?? n + 2]));
        }
        float largest = 0;
        for (int surface = 0; surface < shown.GetSurfaceCount(); surface++)
        {
            using var arrays = shown.SurfaceGetArrays(surface);
            foreach (var point in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array())
            {
                float nearest = float.PositiveInfinity;
                foreach (var (a, b, c) in triangles) { nearest = Math.Min(nearest, point.DistanceTo(Closest(point, a, b, c))); if (nearest < 1e-5f) break; }
                largest = Math.Max(largest, nearest);
            }
        }
        return largest;
    }

    private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a; var ac = c - a; var ap = p - a; float d1 = ab.Dot(ap), d2 = ac.Dot(ap); if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b; float d3 = ab.Dot(bp), d4 = ac.Dot(bp); if (d3 >= 0 && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2; if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c; float d5 = ab.Dot(cp), d6 = ac.Dot(cp); if (d6 >= 0 && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6; if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4; if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + d5 - d6));
        float denominator = 1 / (va + vb + vc); return a + ab * (vb * denominator) + ac * (vc * denominator);
    }

    private static List<(int Model, MeshInstance3D Instance)> Views(FieldScene field)
    {
        var views = new List<(int, MeshInstance3D)>();
        foreach (var actor in field.Actors.Values)
            foreach (var child in actor.GetChildren())
                if (child is MeshInstance3D instance && instance.Mesh is ArrayMesh mesh)
                    for (int model = 0; model < field.ModelMeshes.Count; model++)
                        if (field.ModelMeshes[model] == mesh || field.DisplayedModelMesh(model) == mesh) { views.Add((model, instance)); break; }
        return views;
    }

    /// <summary>Renders the scene's model instances (or one model's instances) in an own world with a framing camera.</summary>
    private async System.Threading.Tasks.Task Shoot(FieldScene field, int? model, string path)
    {
        var viewport = new SubViewport { Size = new(960, 672), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa4X }; AddChild(viewport);
        var bounds = new Aabb(); bool any = false;
        foreach (var actor in field.Actors.Values)
            foreach (var child in actor.GetChildren())
                if (child is MeshInstance3D instance && instance.Mesh != null && instance.Visible)
                {
                    // A close-up shows the model's own instances alone.
                    if (model != null && field.ModelMeshes[model.Value] != instance.Mesh && field.DisplayedModelMesh(model.Value) != instance.Mesh) continue;
                    var copy = new MeshInstance3D { Mesh = instance.Mesh, Transform = instance.GlobalTransform }; viewport.AddChild(copy);
                    var box = instance.GlobalTransform * instance.Mesh!.GetAabb(); bounds = any ? bounds.Merge(box) : box; any = true;
                }
        float size = Math.Max(bounds.Size.Length(), .5f); var center = bounds.GetCenter();
        var camera = new Camera3D { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new(.1f, .1f, .12f) } };
        viewport.AddChild(camera); camera.SetPerspective(40, size * .01f, size * 20); camera.Position = center + new Vector3(.9f, .75f, 1.1f).Normalized() * size * (model == null ? .8f : 1.0f); camera.LookAt(center); camera.Current = true;
        for (int frame = 0; frame < 4; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = viewport.GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); image.SavePng(path);
        viewport.QueueFree();
    }

}
