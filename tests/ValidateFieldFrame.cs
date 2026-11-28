// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Xeno.Tests;

/// <summary>
/// The port's side of the whole-frame field comparison (tests/fieldvm/retail_field_frame.py is retail's): New Game's
/// campaign from the kernel, field F entered at entry E as the save record starts it, run by its own scripts with no input,
/// one field frame (<see cref="DiscFieldView.Tick"/>) per step. After field frames N1, N2, ... (the count of field main-loop
/// passes, 800782d4) it saves the drawn frame (PNG at the window's size) and prints the camera words: the drawn eye and
/// target (800af880 / 800af890) and the projection distance (800af9f8).
/// Args: --disc-root=PATH --field=F [--entry=E] --frames=N1,N2,.. --capture=PREFIX (PREFIX-fNNNN.png) [--trace-camera]
/// (the drawn eye and target after every frame) [--trace-random] (the kernel rand() draws of every frame) [--trace-particles] (the particle packets linked on each captured frame) [--hide-screen-effect] [--hide-particles] (captures without the screen colour layer / the particles).
/// </summary>
public partial class ValidateFieldFrame : Node
{
    /// <summary>The kernel rand() draws (8003fa38: seed * 0x41c64e6d + 0x3039) between two seeds, -1 past 100000.</summary>
    private static int Draws(uint from, uint to)
    {
        for (int count = 0; count <= 100000; count++, from = unchecked(from * 1103515245u + 12345u)) if (from == to) return count;
        return -1;
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int field = 4, entry = 0; string capture = "user://field-frame"; var frames = new SortedSet<int> { 60 }; (int Actor, int X, int Y)? probePixel = null; bool trace = false, traceSprites = false, traceRandom = false, traceParticles = false, traceObjects = false, hideEffect = false, hideParticles = false; var pads = new List<(int Word, int First, int Last)>(); int traceActor = -1; var hideActors = new List<string>(); var depthActors = new List<string>(); var paintActors = new List<string>();
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
                else if (arg.StartsWith("--entry=", StringComparison.Ordinal)) entry = int.Parse(arg[8..]);
                else if (arg.StartsWith("--frames=", StringComparison.Ordinal)) frames = new SortedSet<int>(arg[9..].Split(',').Select(int.Parse));
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
                else if (arg == "--trace-camera") trace = true;
                else if (arg.StartsWith("--pad=", StringComparison.Ordinal))
                    foreach (string pad in arg[6..].Split(','))
                    {   // HEX@FIRST[-LAST]: the pad word held over field frames FIRST..LAST (a player's buttons, as the oracle's --pad)
                        var parts = pad.Split('@'); var span = parts[1].Split('-'); int first = int.Parse(span[0]), lastFrame = span.Length > 1 ? int.Parse(span[1]) : first;
                        pads.Add((Convert.ToInt32(parts[0], 16), first, lastFrame));
                    }
                else if (arg.StartsWith("--trace-actor=", StringComparison.Ordinal)) traceActor = arg[14..] == "c" ? -2 : arg[14..] == "all" ? -3 : int.Parse(arg[14..]);
                else if (arg == "--trace-random") traceRandom = true;
                else if (arg == "--trace-particles") traceParticles = true;
                else if (arg == "--trace-objects") traceObjects = true;
                else if (arg == "--trace-sprites") traceSprites = true;
                else if (arg.StartsWith("--probe-pixel=", StringComparison.Ordinal)) { var v = arg[14..].Split(','); probePixel = (int.Parse(v[0]), int.Parse(v[1]), int.Parse(v[2])); }
                else if (arg.StartsWith("--depth-actors=", StringComparison.Ordinal)) depthActors.AddRange(arg[15..].Split(','));
                else if (arg.StartsWith("--paint-actors=", StringComparison.Ordinal)) paintActors.AddRange(arg[15..].Split(','));
                else if (arg.StartsWith("--hide-actors=", StringComparison.Ordinal)) hideActors.AddRange(arg[14..].Split(','));
                else if (arg == "--hide-screen-effect") hideEffect = true;
                else if (arg == "--hide-particles") hideParticles = true;
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            // Captures show each tick's own poses: the engine's render-rate blending between ticks is off here.
            GetNode<Wol.Engine.SceneManager>("/root/SceneManager").PresentationInterpolation = false;
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.Campaign = null; loop.ChangeField(field, entry);
            for (int wait = 0; wait < 600 && !IsInstanceValid(loop.DiscField); wait++)
            {
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            var view = loop.DiscField ?? throw new InvalidOperationException($"Field {field} did not start.");
            loop.Paused = true; // only this validator ticks the field (DiscFieldReady unpaused the loop's own 30 Hz ticks)
            int done = 0, last = frames.Max;
            if (traceRandom) GD.Print($"FIELD_FRAME_RANDOM start draws={Draws(0, view.Host.World.RandomSeed)} seed={view.Host.World.RandomSeed:x8}");
            while (done < last)
            {
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                if (!IsInstanceValid(loop.DiscField) || loop.DiscField != view) { GD.Print($"FIELD_FRAME left field={field} after={done}"); break; }
                uint seedBefore = view.Host.World.RandomSeed;
                int buttons = 0; foreach (var pad in pads) if (done + 1 >= pad.First && done + 1 <= pad.Last) buttons |= pad.Word;
                view.Tick(buttons); done++;
                if (traceRandom) GD.Print($"FIELD_FRAME_RANDOM frame={done} draws={Draws(seedBefore, view.Host.World.RandomSeed)} seed={view.Host.World.RandomSeed:x8}");
                if (traceActor == -3 && frames.Contains(done))
                    foreach (var (name, node) in view.Field.Actors) foreach (var child in node.FindChildren("*", "AnimatedSprite3D", true, false)) if (child is AnimatedSprite3D shown && shown.IsVisibleInTree())
                    {
                        var at = view.Field.Camera.UnprojectPosition(shown.GlobalPosition);
                        GD.Print($"FIELD_FRAME_SPRITES frame={done} actor={name} anim={shown.Animation} screen={at / 3} opaque={(shown.SpriteFrames?.GetFrameTexture(shown.Animation, shown.Frame)?.GetImage() is { } img ? CountOpaque(img) : "-")}");
                    }
                if (traceActor >= 0 || traceActor == -2)
                {
                    int id = traceActor == -2 ? view.Host.ControlledActor : traceActor; var actor = view.Host.Actor(id); var model = actor.Model;
                    int S32(int at) => BitConverter.ToInt32(model, at); int U16(int at) => BitConverter.ToUInt16(model, at);
                    if (view.Field.Actors.TryGetValue(id.ToString(), out var traced)) foreach (var child in traced.FindChildren("*", "AnimatedSprite3D", true, false)) if (child is AnimatedSprite3D sprite3) { var tex = sprite3.SpriteFrames?.GetFrameTexture(sprite3.Animation, sprite3.Frame); GD.Print($"FIELD_FRAME_SPRITE actor={id} visible={sprite3.IsVisibleInTree()} anim={sprite3.Animation} frame={sprite3.Frame} tex={tex?.GetSize()} pixel={sprite3.PixelSize} scale={sprite3.GlobalTransform.Basis.Scale} at={sprite3.GlobalPosition} offset={sprite3.Offset} centered={sprite3.Centered} mod={sprite3.Modulate} mat={sprite3.MaterialOverride?.GetType().Name} opaque={(tex?.GetImage() is { } img ? CountOpaque(img) : -1)}"); }
                    GD.Print($"FIELD_FRAME_ACTOR frame={done} pad={buttons:x} actor={id} pos={S32(0) >> 16},{S32(4) >> 16},{S32(8) >> 16} frame34={U16(0x34)} mirror={(BitConverter.ToUInt32(model, 0x3c) >> 3) & 1} m30={U16(0x30)} m32={U16(0x32)} dir={actor.Direction:x}/{actor.Direction106:x}/{actor.Direction108:x} view={view.Host.Camera.DrawnViewHeading:x} anim={actor.Animation:x} visible={(view.Field.Actors.TryGetValue(id.ToString(), out var node) ? node.Visible : false)} engine_mirror={(view.Field.SpriteStates.TryGetValue(id.ToString(), out var drawn) ? drawn.DirectionMirror ? "1" : "0" : "-")}");
                }
                var eased = view.Host.Camera;
                if (trace) GD.Print($"FIELD_FRAME_CAMERA frame={done} eye={eased.EyeDrawn.X},{eased.EyeDrawn.Y},{eased.EyeDrawn.Z} target={eased.TargetDrawn.X},{eased.TargetDrawn.Y},{eased.TargetDrawn.Z} heading={eased.Heading:x} goal={eased.HeadingGoal:x} angles={eased.AngleX:x},{eased.AngleZ:x} mode={eased.Mode:x} bank={view.Host.Sound.MusicBankLoading} pending={view.Host.Sound.PendingMusic} fx1={view.State.Screen.Effects[1].Red >> 8}");
                if (!frames.Contains(done)) continue;
                if (traceParticles && view.Host.Vram?.Texture(Xeno.Disc.FieldScenePictures.ParticlePicture) is { } particlePage) particlePage.GetImage().SavePng($"{capture}-particles-f{done:d4}.png");
                if (traceObjects) foreach (var (name, node) in view.Field.Actors)
                {
                    var meshes = node.FindChildren("*", "MeshInstance3D", true, false); int shown = 0; var box = new Aabb();
                    foreach (var child in meshes) if (child is MeshInstance3D mesh && mesh.IsVisibleInTree() && mesh.Mesh != null) { box = shown == 0 ? mesh.GlobalTransform * mesh.GetAabb() : box.Merge(mesh.GlobalTransform * mesh.GetAabb()); shown++; }
                    GD.Print($"FIELD_FRAME_OBJECT frame={done} actor={name} order={view.Field.ModelOrderOf(name)} scale={view.Host.Camera.WorldScale} visible={node.IsVisibleInTree()} at={node.GlobalPosition} meshes={meshes.Count} shown={shown} box={box.Position}+{box.Size} screen={view.Field.Camera.UnprojectPosition(node.GlobalPosition) / 3} behind={view.Field.Camera.IsPositionBehind(node.GlobalPosition)}");
                }
                if (traceObjects) foreach (string traced in new[] { "6", "7" }) if (view.Field.Actors.TryGetValue(traced, out var tracedNode))
                    foreach (var child in tracedNode.FindChildren("*", "MeshInstance3D", true, false)) if (child is MeshInstance3D shownMesh && shownMesh.Mesh != null)
                        for (int surface = 0; surface < shownMesh.Mesh.GetSurfaceCount(); surface++)
                        {
                            var active = shownMesh.GetActiveMaterial(surface);
                            string texture = active is StandardMaterial3D std ? $"std tex={std.AlbedoTexture?.GetSize()} opaque={(std.AlbedoTexture?.GetImage() is { } img ? CountOpaque(img) : "-")} transp={std.Transparency} shading={std.ShadingMode} albedo={std.AlbedoColor}" : active is ShaderMaterial sm ? $"shader {sm.Shader?.Code.Length} tex={(sm.GetShaderParameter("albedo_texture").AsGodotObject() as Texture2D ?? sm.GetShaderParameter("texture_albedo").AsGodotObject() as Texture2D)?.GetSize()} opaque={((sm.GetShaderParameter("albedo_texture").AsGodotObject() as Texture2D)?.GetImage() is { } simg ? CountOpaque(simg) : "-")} textured={sm.GetShaderParameter("textured")} albedo={sm.GetShaderParameter("albedo_color")} back={sm.GetShaderParameter("light_back")}" : "none";
                            var arrays = shownMesh.Mesh.SurfaceGetArrays(surface); var colours = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
                            var firstVertex = shownMesh.GlobalTransform * arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array()[0]; var camNode = view.Field.Camera;
                            GD.Print($"FIELD_FRAME_SURFACE_POINT actor={traced} at={firstVertex} screen={camNode.UnprojectPosition(firstVertex)} frustum={camNode.IsPositionInFrustum(firstVertex)} cam={camNode.GlobalPosition} fwd={-camNode.GlobalTransform.Basis.Z} far={camNode.Far} near={camNode.Near} fov={camNode.Fov} proj={camNode.Projection} size={camNode.Size} offset={camNode.FrustumOffset} global_mesh={shownMesh.GlobalTransform}");
                            GD.Print($"FIELD_FRAME_SURFACE actor={traced} surface={surface} vertices={arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length} colour0={(colours.Length > 0 ? colours[0] : default)} {texture}");
                        }
                if (traceObjects)
                {
                    // The object pass's screen test (800aaa74) as the ordered shaders make it: the bound's square projected,
                    // wholly outside the screen and its margins = not drawn this frame.
                    var culled = new List<string>(); var cam = view.Field.Camera; var proj = cam.GetCameraProjection();
                    foreach (var (name, node) in view.Field.Actors)
                    {
                        if (view.Field.ModelScreenBoundOf(name) is not { } bound) continue;
                        Node3D shown = node; foreach (var child in node.GetChildren()) if (child is Wol.Engine.World.ModelInstance model) { shown = model; break; }
                        var v = cam.GlobalTransform.AffineInverse() * (shown.GlobalTransform * bound.Centre); float w = Math.Max(-v.Z, bound.NearestDepth);
                        // Corners A = (-h, +h) and B = (h, -h) (y up); screen-down y = -NDC y.
                        float ax = proj.X.X * (v.X - bound.HalfSize) / w, ex = proj.X.X * (v.X + bound.HalfSize) / w, ay = -proj.Y.Y * (v.Y + bound.HalfSize) / w, ey = -proj.Y.Y * (v.Y - bound.HalfSize) / w;
                        if (!(ax < 1 + bound.Margin.X && ex > -1 - bound.Margin.X && ay < 1 + bound.Margin.Y && ey > -1 - bound.Margin.Y)) culled.Add(name);
                    }
                    culled.Sort((a, b) => (int.TryParse(a, out int x) ? x : int.MaxValue).CompareTo(int.TryParse(b, out int y) ? y : int.MaxValue));
                    GD.Print($"FIELD_FRAME_BOUND_CULLED frame={done} {string.Join(',', culled)}");
                }
                if (traceObjects && view.Field.OrderingTable is { } table) foreach (var (name, node) in view.Field.Actors)
                {
                    var order = view.Field.ModelOrderOf(name); if (order == Wol.Engine.World.ModelOrder.Depth) continue;
                    foreach (var child in node.FindChildren("*", "MeshInstance3D", true, false))
                    {
                        if (child is not MeshInstance3D mesh || mesh.Mesh is not ArrayMesh arrays) continue;
                        var cam = view.Field.Camera; var mv = cam.GlobalTransform.AffineInverse() * mesh.GlobalTransform; var proj = cam.GetCameraProjection();
                        int prims = 0, refused = 0; float lo = float.MaxValue, hi = float.MinValue;
                        for (int surface = 0; surface < arrays.GetSurfaceCount(); surface++)
                        {
                            var a = arrays.SurfaceGetArrays(surface); var c1 = a[(int)Mesh.ArrayType.Custom1].AsFloat32Array(); var c2 = a[(int)Mesh.ArrayType.Custom2].AsFloat32Array(); var c3 = a[(int)Mesh.ArrayType.Custom3].AsFloat32Array();
                            for (int v = 0; v + 2 < c1.Length / 4; v += 3)
                            {
                                Vector3[] corners = [new(c1[v * 4], c1[v * 4 + 1], c1[v * 4 + 2]), new(c1[v * 4 + 3], c2[v * 4], c2[v * 4 + 1]), new(c2[v * 4 + 2], c2[v * 4 + 3], c3[v * 4]), new(c3[v * 4 + 1], c3[v * 4 + 2], c3[v * 4 + 3])];
                                bool tri = corners[2] == corners[3]; bool bad = false; var sz = new float[4];
                                for (int k = 0; k < 4; k++) { var p = mv * corners[k]; sz[k] = MathF.Floor(-p.Z * table.DepthPerUnit); var clip = proj * new Vector4(p.X, p.Y, p.Z, 1); var n = new Vector2(clip.X, clip.Y) / clip.W; if (sz[k] < 0 || sz[k] > 65535 || MathF.Abs(p.X * table.DepthPerUnit) > table.Lateral || MathF.Abs(p.Y * table.DepthPerUnit) > table.Lateral || clip.W <= 0 || !table.Screen.HasPoint(n)) bad = true; }
                                if (tri) sz[3] = sz[2];
                                float ord = order == Wol.Engine.World.ModelOrder.Average ? (tri ? MathF.Floor((sz[0] + sz[1] + sz[2]) * table.Weight3) : MathF.Floor((sz[0] + sz[1] + sz[2] + sz[3]) * table.Weight4)) : order == Wol.Engine.World.ModelOrder.Farthest ? MathF.Floor(MathF.Max(MathF.Max(sz[0], sz[1]), MathF.Max(sz[2], sz[3])) * table.ExtremeWeight) : MathF.Floor(MathF.Min(MathF.Min(sz[0], sz[1]), MathF.Min(sz[2], sz[3])) * table.ExtremeWeight);
                                var layer = view.Field.ModelLayerOf(name); float depth = (layer.X + MathF.Floor(ord / table.OrderPerEntry) * layer.Y) * table.EntryDepth;
                                if (bad && refused == 0) { var p0 = mv * corners[0]; var c0 = proj * new Vector4(p0.X, p0.Y, p0.Z, 1); GD.Print($"FIELD_FRAME_REFUSED actor={name} vertex={a[(int)Mesh.ArrayType.Vertex].AsVector3Array()[v]},{a[(int)Mesh.ArrayType.Vertex].AsVector3Array()[v + 1]} c1={corners[1]} c2={corners[2]} c3={corners[3]} corner={corners[0]} view={p0} ndc={new Vector2(c0.X, c0.Y) / c0.W} w={c0.W} sz={sz[0]}"); }
                                prims++; if (bad) refused++; else { lo = MathF.Min(lo, depth); hi = MathF.Max(hi, depth); }
                            }
                        }
                        GD.Print($"FIELD_FRAME_ORDER frame={done} actor={name} order={order} triangles={prims} refused={refused} depth={lo}..{hi} near={cam.Near} far={cam.Far} unit={table.DepthPerUnit} entry={table.EntryDepth}");
                    }
                }
                if (probePixel is { } probe && view.Host.SceneData is { } probed)
                    for (int probeActor = probe.Actor < 0 ? 0 : probe.Actor; probeActor < (probe.Actor < 0 ? probed.Archive.ObjectsCount : probe.Actor + 1); probeActor++)
                        if (!probed.Archive.Object(probeActor).Sprite && probed.Archive.Object(probeActor).Model < probed.SourceModels.Length) ProbePixel(view.Host, done, probeActor, probe.X, probe.Y);
                if (traceSprites) for (int traced = 0; traced < view.Host.Interpreter!.Entities.Length; traced++)
                    if (view.Host.SpriteTask(traced) is { } tracedTask && view.Host.TryActorPosition(traced, out var tracedAt))
                        GD.Print($"FIELD_FRAME_SPRITE_TASK frame={done} actor={traced} object={tracedTask.S32(0)},{tracedTask.S32(4)},{tracedTask.S32(8)} actor_at={tracedAt.X},{tracedAt.Y},{tracedAt.Z} frame_shown={tracedTask.Frame} parts={tracedTask.PartCount}");
                if (traceSprites) foreach (var (actor, linkedEntry, p) in view.Host.SpritePacketsDrawn)
                    GD.Print($"FIELD_FRAME_SPRITE frame={done} actor={actor} entry={linkedEntry} xy={p.X0},{p.Y0} {p.X1},{p.Y1} {p.X2},{p.Y2} {p.X3},{p.Y3} uv={p.U0},{p.V0} {p.U1},{p.V1} {p.U2},{p.V2} {p.U3},{p.V3} colour={p.Colour:x8} page={p.Page:x} clut={p.Clut:x} group={p.Subgroup}");
                if (traceSprites) foreach (var (childTask, childEntry, p) in view.Host.ChildPacketsDrawn)
                    GD.Print($"FIELD_FRAME_CHILD frame={done} task={childTask.Name} entry={childEntry} xy={p.X0},{p.Y0} {p.X1},{p.Y1} {p.X2},{p.Y2} {p.X3},{p.Y3} uv={p.U0},{p.V0} {p.U1},{p.V1} {p.U2},{p.V2} {p.U3},{p.V3} colour={p.Colour:x8} page={p.Page:x} clut={p.Clut:x} group={p.Subgroup}");
                if (traceParticles) foreach (var d in view.Host.ParticleGroups.Drawn)
                    GD.Print($"FIELD_FRAME_PARTICLE frame={done} group={d.Group} bank={d.Bank} index={d.Index} entry={d.Entry} rgb={d.Packet.R},{d.Packet.G},{d.Packet.B} xy0={d.Packet.X0},{d.Packet.Y0} xy3={d.Packet.X3},{d.Packet.Y3} xy1={d.Packet.X1},{d.Packet.Y1} xy2={d.Packet.X2},{d.Packet.Y2} uv={string.Join(",", d.Particle.Texels)} blend={d.Blend}");
                // One engine frame passes (the screen layer's controls run their _Process, as between any two ticks of a
                // played field), then the drawn frame is read.
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                bool effectShown = view.Field.ScreenEffect?.Visible ?? false;
                if (hideEffect && view.Field.ScreenEffect != null) view.Field.ScreenEffect.Visible = false;
                if (hideParticles) view.Host.ParticlesHidden = true;
                foreach (string kept in depthActors) view.Field.SetModelOrder(kept, Wol.Engine.World.ModelOrder.Depth);
                foreach (string painted in paintActors) if (view.Field.Actors.TryGetValue(painted, out var paintedNode)) foreach (var child in paintedNode.FindChildren("*", "MeshInstance3D", true, false)) if (child is MeshInstance3D paintedMesh) paintedMesh.MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1, 0, 0), CullMode = BaseMaterial3D.CullModeEnum.Disabled, NoDepthTest = true };
                foreach (string hidden in hideActors) if (view.Field.Actors.TryGetValue(hidden, out var hiddenNode)) hiddenNode.Visible = false;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                // An HDR 2D viewport (Forward+ with viewport/hdr_2d) holds linear values: the display shows them encoded to sRGB.
                using var image = ViewportCapture.Take(GetViewport());
                string path = $"{capture}-f{done:d4}.png"; image.SavePng(path);
                if (hideEffect && view.Field.ScreenEffect != null) view.Field.ScreenEffect.Visible = effectShown;
                if (hideParticles) view.Host.ParticlesHidden = false;
                var camera = view.Host.Camera;
                GD.Print($"FIELD_FRAME field={field} frame={done} eye={camera.EyeDrawn.X},{camera.EyeDrawn.Y},{camera.EyeDrawn.Z} target={camera.TargetDrawn.X},{camera.TargetDrawn.Y},{camera.TargetDrawn.Z} distance={camera.Distance} projection={camera.Projection} godot_eye={view.Field.Camera.GlobalPosition} scene_eye={view.Field.CameraEye} expected={XenoFieldHost.ToScene(camera.EyeDrawn)} fx0={view.State.Screen.Effects[0].Red >> 8},{view.State.Screen.Effects[0].Green >> 8},{view.State.Screen.Effects[0].Blue >> 8}/{view.State.Screen.Effects[0].Mode}/{view.State.Screen.Effects[0].Ticks} fx1={view.State.Screen.Effects[1].Red >> 8},{view.State.Screen.Effects[1].Green >> 8},{view.State.Screen.Effects[1].Blue >> 8}/{view.State.Screen.Effects[1].Mode}/{view.State.Screen.Effects[1].Ticks} shown_fx={(view.Field.ScreenEffect == null ? "none" : $"{view.Field.ScreenEffect.Color.R8},{view.Field.ScreenEffect.Color.G8},{view.Field.ScreenEffect.Color.B8},{view.Field.ScreenEffect.Color.A8}/{view.Field.ScreenEffect.Visible}")} particle_packets={view.Host.ParticleGroups.Drawn.Count} child_packets={view.Host.ChildPacketsDrawn.Count} fog={view.Host.Lighting.Fog}:{view.Host.Lighting.FogNear}-{view.Host.Lighting.FogFar}:{view.Host.Lighting.FogRed},{view.Host.Lighting.FogGreen},{view.Host.Lighting.FogBlue} cue={view.Host.Lighting.CueRed},{view.Host.Lighting.CueGreen},{view.Host.Lighting.CueBlue} ambient={view.Host.Lighting.AmbientRed} warp={view.State.Screen.Warp.Active}/{view.Field.ScreenWarp?.Visible} compass={(view.Compass == null ? "none" : $"{view.Compass.Visible}/{view.Compass.Shown}")} hidden={view.State.CompassHidden} size={image.GetWidth()}x{image.GetHeight()} png={path}");
            }
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("FIELD_FRAME error " + error); }
        GetTree().Quit(code);
    }
    private static string CountOpaque(Image image)
    {
        int count = 0; long r = 0, g = 0, b = 0;
        for (int y = 0; y < image.GetHeight(); y++) for (int x = 0; x < image.GetWidth(); x++) { var c = image.GetPixel(x, y); if (c.A > 0.5f) { count++; r += c.R8; g += c.G8; b += c.B8; } }
        return count == 0 ? "0" : $"{count}:{r / count},{g / count},{b / count}";
    }

    /// <summary>--probe-pixel=A,X,Y: every primitive of actor A's model whose projected corners (the GTE's RTPS of the view
    /// times the actor's whole matrix) cover pixel (X, Y): corners, SZ, FLAG, NCLIP, the average entry, texels and page.</summary>
    private static void ProbePixel(Xeno.XenoFieldHost host, int frame, int actor, int x, int y)
    {
        if (host.SceneData is not { } data || host.Interpreter is not { } vm) return;
        var row = data.Archive.Object(actor); var camera = host.Camera;
        var view = camera.ViewTaken ? camera.ViewMatrix(camera.ViewEye, camera.ViewTarget) : camera.ViewMatrix(camera.EyeDrawn, camera.TargetDrawn);
        var own = actor < vm.Entities.Length ? vm.ActorWholeMatrix(actor)
            : Xeno.Field.PsxGte.RotMatrix(row.RotationX, row.RotationY, row.RotationZ) with { TX = row.X, TY = row.Y, TZ = row.Z };
        var whole = Xeno.Field.PsxGte.CompMatrix(view, own);
        int h = Math.Max(1, camera.Projection), block = 0;
        GD.Print($"FIELD_FRAME_PROBE frame={frame} actor={actor} model={row.Model} flags={row.Flags:x} whole={whole}");
        foreach (var b in data.SourceModels[row.Model].Blocks)
        {
            for (int index = 0; index < b.Primitives.Length; index++)
            {
                var prim = b.Primitives[index]; int n = prim.Corners;
                var p = new Xeno.Field.GteProjection[n];
                for (int c = 0; c < n; c++) { int v = prim.Index(c); p[c] = Xeno.Field.FieldProjection.Rtps(whole, (b.Vertices[v * 3], b.Vertices[v * 3 + 1], b.Vertices[v * 3 + 2]), h, 160, 112); }
                static bool Inside(double px, double py, Xeno.Field.GteProjection a, Xeno.Field.GteProjection b, Xeno.Field.GteProjection c)
                {
                    double E(Xeno.Field.GteProjection s, Xeno.Field.GteProjection t) => (t.X - s.X) * (py - s.Y) - (t.Y - s.Y) * (px - s.X);
                    double w0 = E(b, c), w1 = E(c, a), w2 = E(a, b); return (w0 >= 0 && w1 >= 0 && w2 >= 0) || (w0 <= 0 && w1 <= 0 && w2 <= 0);
                }
                bool covers = Inside(x + .5, y + .5, p[0], p[1], p[2]) || (n == 4 && Inside(x + .5, y + .5, p[1], p[3], p[2]));
                if (!covers) continue;
                long nclip = (long)(p[1].X - p[0].X) * (p[2].Y - p[0].Y) - (long)(p[2].X - p[0].X) * (p[1].Y - p[0].Y);
                int sum = 0; uint flag = 0; foreach (var q in p) { sum += q.Z; flag |= q.Flag; }
                int order = n == 4 ? (sum * 0x100) >> 12 : (sum * 0x155) >> 12;
                GD.Print($"FIELD_FRAME_PROBE_PRIM frame={frame} block={block} prim={index} type={prim.MeshType} n={n} xy={string.Join(' ', Array.ConvertAll(p, q => $"{q.X},{q.Y}"))} sz={string.Join(',', Array.ConvertAll(p, q => q.Z))} flag={flag:x8} nclip={nclip} entry={order >> 2} uv={prim.U0},{prim.V0} tp={prim.TexturePage:x} clut={prim.Clut:x} cmd={prim.Command:x8} raw={prim.RawTexture} semi={prim.SemiTransparent}");
            }
            block++;
        }
    }
}
