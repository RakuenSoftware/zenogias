using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>The full-screen picture of fe 9d / fe 9c / fe 9b (US800a5924) over VRAM (704,256,320,224).
/// fe 9b (mode 1) first copies the displayed frame into the picture (800a4748) and then leaves as fe 9c does.
/// A script only stores a request; it is served after the tick's scripts, as retail serves it after the frame.
/// The picture is added to the frame (B+F) above the field fade, its texels scaled by brightness/0x80.</summary>
public sealed partial class XenoScreenPicture : Control
{
    private enum Stage : byte { Idle, In, Hold, Still, Out, Leaving }
    private readonly FieldScene _scene;
    private readonly Dictionary<string, Texture2D> _pictures = new();
    private readonly ColorRect _backdrop;
    private Texture2D? _current;
    private Stage _stage;
    private int _request, _requestTicks, _ticks, _step, _frame;
    /// <summary>Texel scale of the frame now on screen, 0x80 being the picture itself.</summary>
    public int Brightness { get; private set; }
    public bool Shown => Visible;
    /// <summary>Retail draws the picture alone for four frames (US800a5884) before it fades out; nothing else advances.</summary>
    public bool Frozen => _stage == Stage.Still;
    public bool Idle => _stage == Stage.Idle && _request == 0;
    public Texture2D? Current => _current;
    /// <summary>The field's scripts use fe 9b, whose picture is the frame on screen.</summary>
    public bool Captures { get; private set; }
    private XenoScreenPicture(FieldScene scene)
    {
        _scene = scene; MouseFilter = MouseFilterEnum.Ignore; Visible = false; Name = "ScreenPicture";
        Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        if (scene.ScreenLayer == null) scene.CreateScreenLayer();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _backdrop = new ColorRect { Color = Colors.Black, Visible = false, MouseFilter = MouseFilterEnum.Ignore, Name = "ScreenPictureBackdrop" }; _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // Above the field fade: retail links the fade below the picture columns.
        scene.ScreenLayer!.AddChild(_backdrop); scene.ScreenLayer.AddChild(this);
        Resized += QueueRedraw; scene.DialogueLayer.Resized += QueueRedraw;
    }
    /// <summary>Bind the installed pictures of a field, if its scripts upload any.</summary>
    public static XenoScreenPicture? Load(FieldScene scene, GDictionary document, GDictionary textures)
    {
        if (!document.TryGetValue("screen_pictures", out var source)) return null;
        var picture = new XenoScreenPicture(scene) { Captures = document.TryGetValue("screen_capture", out var capture) && capture.AsBool() }; using var names = source.AsGodotDictionary();
        foreach (var entry in names)
        {
            if (!textures.TryGetValue(entry.Value, out var resource) || resource.AsGodotObject() is not Texture2D texture || texture.GetWidth() != 320 || texture.GetHeight() != 224) throw new ArgumentException("A screen picture names a missing 320x224 texture: " + entry.Value.AsString());
            picture._pictures.Add(entry.Key.AsString(), texture);
        }
        if (picture._pictures.Count == 0 && !picture.Captures) throw new ArgumentException("The field installs no screen picture.");
        return picture;
    }
    public bool Has(string picture) => _pictures.ContainsKey(picture);
    /// <summary>fe 77 to (704,256): the uploaded words are what the columns sample from then on.</summary>
    public Error Upload(string picture)
    {
        if (!_pictures.TryGetValue(picture, out var texture)) return Error.DoesNotExist;
        _current = texture; QueueRedraw(); return Error.Ok;
    }
    /// <summary>fe 9d (mode 3), fe 9c (mode 2) and fe 9b (mode 1) overwrite the mode and duration registers 800adb38 / 800adb3c.</summary>
    public Error Request(bool fadeIn, int ticks) => Request(fadeIn ? 3 : 2, ticks);
    public Error Request(int mode, int ticks)
    {
        if (ticks <= 0 || mode is < 1 or > 3 || mode == 1 && !Captures) return Error.InvalidParameter;
        _request = mode; _requestTicks = ticks; return Error.Ok;
    }
    private void Show(int brightness)
    {
        Brightness = Math.Clamp(brightness, 0, 0x80); Visible = true; QueueRedraw();
    }
    /// <summary>800a5924 reads the request once the frame that stored it has been drawn; its own frames follow.</summary>
    private void Arm()
    {
        _ticks = _requestTicks; _step = 0x800000 / _ticks; _frame = -1;
        if (_request == 1) Capture();
        _stage = _request == 3 ? Stage.In : Stage.Still;
    }
    /// <summary>800a476c: MoveImage of the displayed 320x224 frame to (704,256). The last frame the viewport drew is read
    /// back and cropped to the field frame; a display without frames (headless) leaves an empty, black picture.</summary>
    private void Capture()
    {
        _current = null;
        if (DisplayServer.GetName() == "headless") return;
        using var image = GetViewport().GetTexture().GetImage(); if (image == null || image.IsEmpty()) return;
        image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb();
        var shown = GetViewport().GetScreenTransform() * GetGlobalTransformWithCanvas() * Frame;
        var frame = new Rect2I((Vector2I)shown.Position.Round(), (Vector2I)shown.Size.Round());
        frame = frame.Intersection(new Rect2I(Vector2I.Zero, image.GetSize())); if (frame.Size.X <= 0 || frame.Size.Y <= 0) return;
        _current = ImageTexture.CreateFromImage(image.GetRegion(frame));
    }
    private int Rising(int frame) => Math.Max(0, frame) * _step >> 16;
    /// <summary>Step the picture once a tick's scripts have run, or for a frame in which retail runs none.</summary>
    public void EndTick()
    {
        switch (_stage)
        {
            case Stage.Idle:
                if (_request != 0) Arm();
                break;
            case Stage.In:
                // 80071dcc: the field fades to black under the picture. 800a5600 writes the buffer of the next
                // frame, so frames 0 and 1 draw brightness 0 and frame i the step of frame i-1.
                if (++_frame == 0) { _backdrop.Visible = false; _scene.FadeScreen(false, _ticks); }
                Show(Rising(_frame - 1));
                if (_frame < _ticks - 1) break;
                if (_request != 3) Arm(); else { _stage = Stage.Hold; _frame = -1; }
                break;
            case Stage.Hold:
                // The two primitive buffers keep the last two steps and alternate until the mode register changes.
                Show(Rising((++_frame & 1) == 0 ? _ticks - 1 : _ticks - 2));
                if (_request != 3) Arm();
                break;
            case Stage.Still:
                // 800a5884: four frames of the picture alone on a cleared screen.
                _backdrop.Visible = true; Show(0x80);
                if (++_frame == 3) { _stage = Stage.Out; _frame = -1; }
                break;
            case Stage.Out:
                // 800a5a90 / 80071e58: the fade restarts from black and the field returns under the picture.
                if (++_frame == 0) { _backdrop.Visible = false; _scene.ScreenFade.Color = new(0, 0, 0, 1); _scene.FadeScreen(true, _ticks); }
                Show(_frame == 0 ? 0x80 : Math.Max(0, 0x800000 - (_frame - 1) * _step) >> 16);
                // 800a5c0c clears the mode register: a request stored during the fade is lost.
                if (_frame == _ticks - 1) { _stage = Stage.Leaving; _request = 0; }
                break;
            case Stage.Leaving:
                _stage = Stage.Idle; Brightness = 0; Visible = false;
                if (_request != 0) Arm();
                break;
        }
    }
    public Rect2 Frame => new(_scene.DialogueLayer.Position, new Vector2(320, 224) * _scene.DialogueLayer.Scale);
    public override void _Draw()
    {
        if (_current == null || Brightness == 0) return;
        float scale = Brightness / 128f; TextureFilter = _scene.DialogueLayer.TextureFilter;
        DrawTextureRect(_current, Frame, false, new Color(scale, scale, scale));
    }
}
