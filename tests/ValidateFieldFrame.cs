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
            int field = 4, entry = 0; string capture = "user://field-frame"; var frames = new SortedSet<int> { 60 }; bool trace = false, traceRandom = false, traceParticles = false, traceObjects = false, hideEffect = false, hideParticles = false; var pads = new List<(int Word, int First, int Last)>(); int traceActor = -1;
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
                    GD.Print($"FIELD_FRAME_OBJECT frame={done} actor={name} visible={node.IsVisibleInTree()} at={node.GlobalPosition} meshes={meshes.Count} shown={shown} box={box.Position}+{box.Size} screen={view.Field.Camera.UnprojectPosition(node.GlobalPosition) / 3} behind={view.Field.Camera.IsPositionBehind(node.GlobalPosition)}");
                }
                if (traceParticles) foreach (var d in view.Host.ParticleGroups.Drawn)
                    GD.Print($"FIELD_FRAME_PARTICLE frame={done} group={d.Group} bank={d.Bank} index={d.Index} entry={d.Entry} rgb={d.Packet.R},{d.Packet.G},{d.Packet.B} xy0={d.Packet.X0},{d.Packet.Y0} xy3={d.Packet.X3},{d.Packet.Y3} xy1={d.Packet.X1},{d.Packet.Y1} xy2={d.Packet.X2},{d.Packet.Y2} uv={string.Join(",", d.Particle.Texels)} blend={d.Blend}");
                // One engine frame passes (the screen layer's controls run their _Process, as between any two ticks of a
                // played field), then the drawn frame is read.
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                bool effectShown = view.Field.ScreenEffect?.Visible ?? false;
                if (hideEffect && view.Field.ScreenEffect != null) view.Field.ScreenEffect.Visible = false;
                if (hideParticles) view.Host.ParticlesHidden = true;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                string path = $"{capture}-f{done:d4}.png"; image.SavePng(path);
                if (hideEffect && view.Field.ScreenEffect != null) view.Field.ScreenEffect.Visible = effectShown;
                if (hideParticles) view.Host.ParticlesHidden = false;
                var camera = view.Host.Camera;
                GD.Print($"FIELD_FRAME field={field} frame={done} eye={camera.EyeDrawn.X},{camera.EyeDrawn.Y},{camera.EyeDrawn.Z} target={camera.TargetDrawn.X},{camera.TargetDrawn.Y},{camera.TargetDrawn.Z} distance={camera.Distance} projection={camera.Projection} godot_eye={view.Field.Camera.GlobalPosition} scene_eye={view.Field.CameraEye} expected={XenoFieldHost.ToScene(camera.EyeDrawn)} fx0={view.State.Screen.Effects[0].Red >> 8},{view.State.Screen.Effects[0].Green >> 8},{view.State.Screen.Effects[0].Blue >> 8}/{view.State.Screen.Effects[0].Mode}/{view.State.Screen.Effects[0].Ticks} fx1={view.State.Screen.Effects[1].Red >> 8},{view.State.Screen.Effects[1].Green >> 8},{view.State.Screen.Effects[1].Blue >> 8}/{view.State.Screen.Effects[1].Mode}/{view.State.Screen.Effects[1].Ticks} shown_fx={(view.Field.ScreenEffect == null ? "none" : $"{view.Field.ScreenEffect.Color.R8},{view.Field.ScreenEffect.Color.G8},{view.Field.ScreenEffect.Color.B8},{view.Field.ScreenEffect.Color.A8}/{view.Field.ScreenEffect.Visible}")} particle_packets={view.Host.ParticleGroups.Drawn.Count} fog={view.Host.Lighting.Fog}:{view.Host.Lighting.FogNear}-{view.Host.Lighting.FogFar}:{view.Host.Lighting.FogRed},{view.Host.Lighting.FogGreen},{view.Host.Lighting.FogBlue} cue={view.Host.Lighting.CueRed},{view.Host.Lighting.CueGreen},{view.Host.Lighting.CueBlue} ambient={view.Host.Lighting.AmbientRed} warp={view.State.Screen.Warp.Active}/{view.Field.ScreenWarp?.Visible} compass={(view.Compass == null ? "none" : $"{view.Compass.Visible}/{view.Compass.Shown}")} hidden={view.State.CompassHidden} size={image.GetWidth()}x{image.GetHeight()} png={path}");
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
}
