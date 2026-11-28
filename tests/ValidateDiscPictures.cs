// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// The disc path's live VRAM: enters --field=N, runs it at 30 Hz in real time for --seconds=S and reports what the field's
/// picture words and the one VRAM word store did (strip animations, palette uploads, texture movies, screen picture),
/// with captures of the frame and of a VRAM rectangle at --captures=t1,t2,... seconds.
/// Args: --disc-root=PATH --field=N [--seconds=S] [--captures=..] [--capture-prefix=P] [--rect=x,y,w,h] (a 16-bit VRAM
/// rectangle saved with each capture) [--fade=x,y,w,h] (analysis only: those words scaled to black over 30 frames from 2 s) [--skip=op,op]: opcodes other lanes own, stepped over by their length (analysis
/// only, reported as DISC_PICTURES skipped) [--request=actor:script:priority]: after startup, the request 07 makes
/// (analysis only: reaches a script no route reaches yet; reported).
/// </summary>
public partial class ValidateDiscPictures : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int field = 378; double seconds = 10; double[] captures = []; string prefix = "user://disc-pictures"; Rect2I? rect = null; int[]? request = null; Rect2I? fade = null;
            string[] skips = [];
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                string Value() => arg[(arg.IndexOf('=') + 1)..];
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(Value());
                else if (arg.StartsWith("--seconds=", StringComparison.Ordinal)) seconds = double.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--captures=", StringComparison.Ordinal)) captures = Value().Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                else if (arg.StartsWith("--capture-prefix=", StringComparison.Ordinal)) prefix = Value();
                else if (arg.StartsWith("--rect=", StringComparison.Ordinal)) { var v = Value().Split(',').Select(int.Parse).ToArray(); rect = new Rect2I(v[0], v[1], v[2], v[3]); }
                else if (arg.StartsWith("--skip=", StringComparison.Ordinal)) skips = Value().Split(',');
                else if (arg.StartsWith("--request=", StringComparison.Ordinal)) request = Value().Split(':').Select(int.Parse).ToArray();
                else if (arg.StartsWith("--fade=", StringComparison.Ordinal)) { var v = Value().Split(',').Select(int.Parse).ToArray(); fade = new Rect2I(v[0], v[1], v[2], v[3]); }
            }
            var skipped = new System.Collections.Generic.SortedDictionary<string, int>();
            ushort[]? fadeFrom = null; int fadeStep = 0;
            DiscFieldView.InterpreterCreated = vm =>
            {
                foreach (var info in FieldOpcodes.All)
                    if ((skips.Contains(info.Name) || skips.Contains("all")) && !vm.IsImplemented(info.Code) && info.Flow == OpcodeFlow.Next)
                    {
                        string name = info.Name;
                        vm.Register(info.Code, machine => { skipped[name] = skipped.GetValueOrDefault(name) + 1; machine.Advance(FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length); });
                    }
            };
            var loop = GetNode<TitleLoop>("/root/TitleLoop");
            loop.ChangeField(field);
            ulong start = 0; int next = 0; bool requested = request == null; int moviesStarted = 0, movieFrames = 0; bool movieRunning = false;
            long redecodedAtStart = 0; int stripMoves = 0;
            while (true)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (loop.Failure != "") { GD.Print("DISC_PICTURES stop field=" + field + " reason=" + loop.Failure.Split('\n')[0]); break; }
                if (!IsInstanceValid(loop.DiscField) || loop.DiscField!.Vram == null || loop.DiscField.Movies == null) continue;
                var view = loop.DiscField;
                if (start == 0) { start = Time.GetTicksMsec(); redecodedAtStart = view.Vram.Redecoded; GD.Print($"DISC_PICTURES started field={field} strips={view.State.Pictures.Strips.Count} redecoded={view.Vram.Redecoded}"); }
                double t = (Time.GetTicksMsec() - start) / 1000.0;
                if (!requested && t > 1)
                {
                    requested = true; var target = view.Interpreter.Entities[request![0]];
                    var slot = target.Slots.First(s => s.IsFree && !s.Reserved);
                    slot.Pc = (ushort)view.Interpreter.Script.Entry(request[0], request[1]); slot.Priority = request[2]; slot.Script = (byte)request[1];
                    GD.Print($"DISC_PICTURES request (analysis only) actor={request[0]} script={request[1]} pc={slot.Pc:x4}");
                }
                foreach (var strip in view.State.Pictures.Strips) stripMoves += 2 * strip.Strips;
                // --fade (analysis only): from t = 2 s the words of the rectangle (sprite palettes) are scaled toward black over
                // 30 frames with LoadImage, as a palette fade writes them; the live owner must carry it to every sprite frame.
                if (fade is { } f && t > 2 && fadeStep <= 30 && view.Interpreter.Executed > 0)
                {
                    var vramWords = view.Vram.Words;
                    fadeFrom ??= vramWords.Read(f.Position.X, f.Position.Y, f.Size.X, f.Size.Y);
                    var scaled = new ushort[fadeFrom.Length]; int weight = 30 - fadeStep;
                    for (int i = 0; i < scaled.Length; i++) { int w = fadeFrom[i]; scaled[i] = w == 0 ? (ushort)0 : (ushort)((w & 0x8000) | ((w & 31) * weight / 30) | ((w >> 5 & 31) * weight / 30) << 5 | ((w >> 10 & 31) * weight / 30) << 10); if (w != 0 && scaled[i] == 0) scaled[i] = 0x8000; }
                    long before = view.Vram.Redecoded;
                    vramWords.Write(f.Position.X, f.Position.Y, f.Size.X, f.Size.Y, scaled);
                    if (fadeStep % 10 == 0) GD.Print($"DISC_PICTURES fade (analysis only) step={fadeStep} rect={f.Position.X},{f.Position.Y},{f.Size.X},{f.Size.Y} readers={view.Vram.PicturesReading(f).Count} sprite_readers={view.Vram.PicturesReading(f).Count(n => n.StartsWith("sprite-", StringComparison.Ordinal))}");
                    fadeStep++;
                }
                var movie = view.State.ScriptMovie;
                if (view.Movies.Running && !movieRunning) { movieRunning = true; moviesStarted++; GD.Print($"DISC_PICTURES movie start file={movie.File + 2} state={movie.State} rect={movie.X0},{movie.Y0},{movie.Width},{movie.Height} t={t:0.0}"); }
                if (movieRunning && !view.Movies.Running) { movieRunning = false; GD.Print($"DISC_PICTURES movie end frame={movie.Frame} t={t:0.0}"); }
                if (movieRunning) movieFrames = Math.Max(movieFrames, movie.Frame);
                if (next < captures.Length && t >= captures[next])
                {
                    string name = $"{prefix}-{next}";
                    var image = GetViewport().GetTexture().GetImage();
                    if (image != null && !image.IsEmpty()) image.SavePng(name + "-frame.png");
                    if (rect is { } r)
                    {
                        var words = view.Vram.Words;
                        var picture = words.DecodeDirect(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);
                        using var vramImage = Image.CreateFromData(picture.Width, picture.Height, false, Image.Format.Rgba8, picture.Pixels); vramImage.SavePng(name + "-vram.png");
                        ulong hash = 1469598103934665603; for (int y = r.Position.Y; y < r.End.Y; y++) for (int x = r.Position.X; x < r.End.X; x++) hash = (hash ^ words[x, y]) * 1099511628211;
                        var readers = view.Vram.PicturesReading(r);
                        // the largest picture that samples the rectangle, as the material shows it
                        string? shown = readers.OrderByDescending(n => view.Vram.Texture(n)!.GetWidth() * view.Vram.Texture(n)!.GetHeight()).FirstOrDefault(n => !n.StartsWith("screen-picture", StringComparison.Ordinal)) ?? readers.FirstOrDefault();
                        if (shown != null) { using var live = view.Vram.Texture(shown)!.GetImage(); live.SavePng(name + "-texture.png"); }
                        int saved = 0;
                        foreach (var reader in readers.Take(8)) { using var live = view.Vram.Texture(reader)!.GetImage(); live.SavePng($"{name}-texture{saved++}.png"); }
                        if (next == 0) GD.Print("DISC_PICTURES readers " + string.Join(" ", readers.Take(8)));
                        GD.Print($"DISC_PICTURES picture {next} readers={readers.Count} saved={shown ?? "none"}");
                        GD.Print($"DISC_PICTURES capture {next} t={t:0.0} vram_hash={hash:x16} redecoded={view.Vram.Redecoded - redecodedAtStart} movie_frame={movie.Frame}");
                    }
                    else GD.Print($"DISC_PICTURES capture {next} t={t:0.0} redecoded={view.Vram.Redecoded - redecodedAtStart}");
                    next++;
                }
                if (t >= seconds)
                {
                    var p = view.State.Pictures;
                    GD.Print($"DISC_PICTURES result field={field} frames={view.Interpreter.Executed} strips={p.Strips.Count} strip_moves~{stripMoves} palette_rows={(p.Capture?.Length ?? 0) / 256} screen_mode={p.ScreenMode} movies={moviesStarted} movie_frame_max={movieFrames} redecoded={view.Vram.Redecoded - redecodedAtStart}");
                    code = 0; break;
                }
            }
            if (skipped.Count > 0) GD.Print("DISC_PICTURES skipped (analysis only): " + string.Join(" ", skipped.Select(kv => $"{kv.Key}x{kv.Value}")));
        }
        catch (Exception error) { GD.PrintErr("DISC_PICTURES error " + error); }
        GetTree().Quit(code);
    }
}
