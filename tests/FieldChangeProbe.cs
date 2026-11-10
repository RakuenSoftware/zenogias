using Godot;
using System;
using System.Collections.Generic;

namespace Xeno.Tests;

/// <summary>Watches the field changes a campaign run makes on its own and checks every frame of 800a5c40's styling
/// against the retail loops: the leaving fader (80071dcc / 800a5710), the still frames (800a5884), the picture growth
/// (800c2684 += 0x20, at most 0x22c0) and dimming (800a5600), and the new field's fade-in (80071e58 / 800a56a8). With a
/// capture folder it saves frames and compares the drawn leaving frame with the picture under the retail fader.</summary>
public partial class FieldChangeProbe : Node
{
    private readonly string _capture;
    private FieldChangeOverlay? _watched;
    private readonly List<string> _failures = new();
    private int _loadFrames, _changes, _frames, _samples;
    private int _shotChange; private Texture2D? _shotPicture; private Rect2 _shotFrame; private int _shotMode;
    public FieldChangeProbe(string capture) { _capture = capture; ProcessMode = ProcessModeEnum.Always; }
    public int Changes => _changes;
    public string Summary => $"changes={_changes} frames={_frames} samples={_samples} failures={_failures.Count}";
    public IReadOnlyList<string> Failures => _failures;
    public override void _PhysicsProcess(double delta)
    {
        var loop = GetNode<TitleLoop>("/root/TitleLoop");
        if (loop.FieldChange is { } overlay && overlay != _watched)
        {
            _watched = overlay; _changes++; _loadFrames = 0; overlay.Stepped += Check;
            GD.Print($"FIELD_CHANGE_PROBE start field={loop.FieldId} mode={overlay.Mode} ticks={overlay.Ticks} picture={(overlay.Picture != null)}");
        }
    }
    private void Fail(string message) { _failures.Add(message); GD.PushError("FIELD_CHANGE_PROBE " + message); }
    private void Check(FieldChangeOverlay overlay)
    {
        _frames++; int mode = overlay.Mode, n = overlay.Ticks, frame = overlay.Frame;
        switch (overlay.Phase)
        {
            case FieldChangeOverlay.Stage.Leaving:
            {
                int step = mode == 1 ? 0x10000 / n : mode is 0 or 6 ? 0xff00 / n : 0;
                int fader = mode is 0 or 1 or 6 ? Math.Min(0xff00, frame * step) >> 8 : 0;
                int frames = mode switch { 0 or 1 or 6 => n, 2 or 4 => 4, _ => 1 };
                if (overlay.Fader != fader || overlay.Zoom != 0x1000 || overlay.Brightness != (mode == 6 ? 0 : 0x80) || frame > frames)
                    Fail($"mode {mode} leaving frame {frame}: fader {overlay.Fader}/{fader} zoom {overlay.Zoom:x} brightness {overlay.Brightness}.");
                if (_capture != "" && _shotChange != _changes && mode is 0 or 1 && frame == Math.Max(1, n / 2) && overlay.Picture != null) Shoot(overlay, $"leave-{_changes}-mode{mode}");
                break;
            }
            case FieldChangeOverlay.Stage.Loading:
                _loadFrames = frame;
                if (overlay.Zoom != (mode is 2 or 4 ? Math.Min(0x22c0, 0x1000 + 0x20 * frame) : 0x1000)) Fail($"mode {mode} load frame {frame}: zoom {overlay.Zoom:x}.");
                break;
            case FieldChangeOverlay.Stage.Entering:
            {
                if (mode is 2 or 4)
                {
                    int brightness = frame <= 1 ? 0x80 : Math.Max(0, 0x800000 - (frame - 2) * (0x800000 / n)) >> 16;
                    int zoom = Math.Min(0x22c0, 0x1000 + 0x20 * (_loadFrames + Math.Max(0, frame - 1)));
                    if (overlay.Brightness != brightness || overlay.Zoom != zoom) Fail($"mode {mode} entering frame {frame - 1}: brightness {overlay.Brightness}/{brightness} zoom {overlay.Zoom:x}/{zoom:x}.");
                }
                else if (overlay.Brightness != 0x80) Fail($"mode {mode} entering frame {frame}: the old frame dimmed.");
                var view = GetNode<TitleLoop>("/root/TitleLoop").FieldView;
                if (frame == 0 && view != null && mode is 0 or 2 or 4 or 6 && view.Field.ScreenFade.Color.A < .9f) Fail($"mode {mode}: the new field did not start from black.");
                if (frame == 0 && view != null && mode == 1 && view.Field.ScreenEffect.Color.R < .9f) Fail("mode 1: the new field did not start from white.");
                if (_capture != "" && _shotChange != -_changes && frame == Math.Max(1, n / 2) && mode is 2 or 4) Shoot(overlay, $"enter-{_changes}-mode{mode}");
                break;
            }
            case FieldChangeOverlay.Stage.Done:
                GD.Print($"FIELD_CHANGE_PROBE done mode={mode} ticks={n} load_frames={_loadFrames}");
                break;
        }
    }
    private async void Shoot(FieldChangeOverlay overlay, string name)
    {
        _shotChange = name.StartsWith("leave") ? _changes : -_changes; _shotPicture = overlay.Picture; _shotFrame = overlay.PictureFrame; _shotMode = overlay.Mode;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb();
        DirAccess.MakeDirRecursiveAbsolute(_capture); image.SavePng(_capture.PathJoin(name + ".png"));
        if (name.StartsWith("leave") && _shotPicture != null && IsInstanceValid(overlay) && overlay.Phase == FieldChangeOverlay.Stage.Leaving)
        {
            // The drawn frame is the picture under the fader as it stood when the frame was drawn.
            int fader = overlay.Fader; using var picture = _shotPicture.GetImage(); picture.Convert(Image.Format.Rgba8);
            var shown = GetViewport().GetScreenTransform() * _shotFrame; int checkedPixels = 0, off = 0;
            for (int y = 8; y < picture.GetHeight() - 8; y += 23) for (int x = 8; x < picture.GetWidth() - 8; x += 23)
            {
                // The picture is redrawn through the canvas; a sample may land on either side of a texel edge.
                var got = image.GetPixel((int)(shown.Position.X + x), (int)(shown.Position.Y + y)); bool matched = false;
                for (int dy = -1; dy <= 1 && !matched; dy++) for (int dx = -1; dx <= 1 && !matched; dx++)
                {
                    var was = picture.GetPixel(x + dx, y + dy); matched = true;
                    for (int channel = 0; channel < 3; channel++)
                        if (Math.Abs(got[channel] - Math.Clamp(was[channel] + (_shotMode == 1 ? fader : -fader) / 255f, 0, 1)) > 3f / 255) matched = false;
                }
                if (!matched) { off++; float best = 9; for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { var was = picture.GetPixel(x + dx, y + dy); float worst = 0; for (int channel = 0; channel < 3; channel++) worst = Math.Max(worst, Math.Abs(got[channel] - Math.Clamp(was[channel] + (_shotMode == 1 ? fader : -fader) / 255f, 0, 1))); best = Math.Min(best, worst); } GD.Print($"FIELD_CHANGE_PROBE off ({x},{y}) got={got} was={picture.GetPixel(x, y)} error={best * 255:0.0}"); }
                checkedPixels++;
            }
            if (off != 0) Fail($"{name}: {off} pixels of {checkedPixels} samples differ from the picture under fader {fader}.");
            _samples += checkedPixels;
        }
    }
}
