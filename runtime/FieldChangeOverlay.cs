// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;
using Wol.Engine.World;

namespace Xeno;

/// <summary>The field change of the field loop (80078540 -> 800a5c40), styled by the transition mode 800b0048 and its
/// duration 800afd14. Opcode 12 stores both; every other change finds the values the field program left: mode 2 and
/// 0x20 frames, stored on field entry (80070868/80070874) and again after each change (800a63c0). Except in mode 6 the
/// routine first copies the displayed 320x224 frame to the picture at (704,256) (800a4748; mode 4 keeps the picture
/// fe 77 uploaded), then by mode (jump table 8006fdac):
/// <list type="bullet">
/// <item>0 (800a5e10): the frame is drawn opaque (800a663c(0,0)) under the screen fader, which darkens it to black over
/// N frames (80071dcc, subtractive); the new field is loaded and fades in from black over N (80071e58).</item>
/// <item>1 (800a5f1c): as 0 with the additive fader, to white (800a5710) and back from white over N+1 (800a56a8).</item>
/// <item>2 and 4 (800a6020): the frame is drawn alone for four frames (800a5884(1,1)); while the disc reads the new field
/// it grows by 0x20/0x1000 a frame about the screen centre (800c2684, 800a6408), and then for N frames the new field runs
/// and fades in from black while the frame, added on top, keeps growing (to 0x22c0) and dims from 0x80 to 0 (800a5600).</item>
/// <item>3 (800a61d0) and 5 (800a62a4): the opaque frame is drawn once, the new field is loaded and runs four frames
/// under it, then appears at once. Mode 5 also moves the picture to VRAM (320,255) (8004495c), into texture pages the
/// destination field draws (TitleLoop hands the picture to the field's XenoVramPictures).</item>
/// <item>6 (800a5da4): the screen is cleared and the fader drawn over black for N frames; the new field fades in over N.
/// With N = 0 the fader is left black (80071e58 divides by zero into a step of +1 with no frames left) until a script
/// fades the screen in.</item>
/// </list>
/// The old field does not update while it leaves. A field frame is 1/30 s.
/// <para>The disc read of the new field takes its time (<see cref="Read"/>): a change from a field's main loop has read
/// the archive already while the old field kept running (800784f4, <see cref="ArchiveRead"/>); otherwise field init
/// (80070cc8 -> 800777dc) reads it while nothing is drawn. Then 80070488 streams its texture file (the archive's next disc file, through the CD
/// callback 8002bb50 that loads each sector into VRAM) and the routine waits for the drive (800286cc): modes 2 and 4 draw
/// and grow the picture once a pass of 800a6924 (VSync(2)) while it reads (800a6070), modes 0 and 1 wait at 80070508,
/// modes 3 and 5 start the stream before field init (800a61dc / 800a62b0) and wait for it after. The drive reads at double
/// speed (mode byte 0xa0, 800298e8): 150 sectors of 2048 bytes a second.</para></summary>
public sealed partial class FieldChangeOverlay : CanvasLayer
{
    public const int SourceHz = 30, Still = 4, ZoomStep = 0x20, ZoomLimit = 0x22c0;
    /// <summary>Data sectors a second of the double-speed drive, and the bytes of one.</summary>
    public const int SectorsPerSecond = 150, SectorBytes = 2048;
    public enum Stage : byte { Leaving, Loading, Entering, Done }
    public int Mode { get; }
    public int Ticks { get; }
    public Stage Phase { get; private set; }
    /// <summary>Frames drawn in the current stage.</summary>
    public int Frame { get; private set; }
    /// <summary>Scale of the picture columns, 0x1000 being the frame itself (800c2684).</summary>
    public int Zoom { get; private set; } = 0x1000;
    /// <summary>Texel scale of the picture, 0x80 being the frame itself.</summary>
    public int Brightness { get; private set; }
    /// <summary>The screen fader drawn over the leaving picture, 0..0xff (80071a8c, high byte of 800b20fc).</summary>
    public int Fader { get; private set; }
    /// <summary>Raised once the old field has left: the caller changes the scene.</summary>
    public event Action? Left;
    public event Action? Completed;
    /// <summary>Raised after every field frame of the routine.</summary>
    public event Action<FieldChangeOverlay>? Stepped;
    public Texture2D? Picture => _picture.Texture;
    public Rect2 PictureFrame => new(_picture.Position, _picture.Size);
    private readonly ColorRect _clear = new() { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
    // The GPU samples the copied frame texel by texel (no filtering), at 1:1 until it grows.
    private readonly TextureRect _picture = new() { TextureFilter = CanvasItem.TextureFilterEnum.Nearest, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly ColorRect _fader = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private double _elapsed;
    private int _step;
    private Action? _read;
    private int _initLeft, _streamLeft;
    /// <summary>Field frames the read of the new field's archive takes (field init draws nothing meanwhile).</summary>
    public int InitFrames { get; private set; }
    /// <summary>Field frames the texture stream's read takes (in modes 2 and 4 a growing frame each).</summary>
    public int StreamFrames { get; private set; }
    /// <summary>Field frames of wall time the new field took to build (counted against <see cref="InitFrames"/>).</summary>
    public int BuildFrames { get; private set; }
    private ulong _loadingSince;

    /// <summary>The leaving field's main loop already read the new field's archive (800784f4 -> 8001b484): field init
    /// finds it loaded (800777dc) and reads only the texture stream.</summary>
    public bool ArchiveRead { get; init; }
    /// <summary>Vertical blanks (1/60 s) the drive takes for <paramref name="bytes"/> of one file (whole sectors).</summary>
    public static int DiscBlanks(int bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        int sectors = (bytes + SectorBytes - 1) / SectorBytes;
        return (sectors * 60 + SectorsPerSecond - 1) / SectorsPerSecond;
    }
    /// <summary>Field frames (1/30 s) the drive takes for <paramref name="bytes"/> of one file (whole sectors).</summary>
    public static int DiscFrames(int bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        int sectors = (bytes + SectorBytes - 1) / SectorBytes;
        return (sectors * SourceHz + SectorsPerSecond - 1) / SectorsPerSecond;
    }

    /// <summary>
    /// The new field is built: the routine now reads it from the disc, <paramref name="archiveBytes"/> in field init and
    /// the <paramref name="streamBytes"/> of its texture stream after (modes 3 and 5: during), then
    /// <paramref name="done"/> runs and the new field may start (<see cref="Entered"/> / <see cref="Enter"/>).
    /// </summary>
    public void Read(int archiveBytes, int streamBytes, Action done)
    {
        if (Phase != Stage.Loading || _read != null) throw new InvalidOperationException("The field change read the new field twice or outside its load.");
        InitFrames = ArchiveRead ? 0 : DiscFrames(archiveBytes); StreamFrames = DiscFrames(streamBytes);
        if (Mode is 3 or 5) { StreamFrames = Math.Max(0, StreamFrames - InitFrames); }
        // Building the new field is this port's part of field init: the frames it took since the old field left count
        // against the archive's read, during which retail draws nothing new either, so the held picture lasts the longer
        // of the two instead of both.
        BuildFrames = (int)Math.Min(int.MaxValue, (Time.GetTicksUsec() - _loadingSince) * (ulong)SourceHz / 1_000_000UL);
        _initLeft = Math.Max(0, InitFrames - BuildFrames); _streamLeft = StreamFrames; _read = done;
        if (_initLeft == 0 && _streamLeft == 0) Finish();
    }
    private void Finish() { var done = _read; _read = null; done?.Invoke(); }

    /// <summary>Validate a mode/duration pair as 800a5c40 serves it.</summary>
    public static bool Valid(int mode, int ticks) => mode is >= 0 and <= 6 && ticks is >= 0 and <= 0x7fff && (ticks > 0 || mode is 3 or 5 or 6);

    public FieldChangeOverlay(int mode, int ticks, Texture2D? picture, Rect2 frame)
    {
        if (!Valid(mode, ticks)) throw new ArgumentOutOfRangeException(nameof(mode), "Unsupported field change transition " + mode + "/" + ticks + ".");
        Mode = mode; Ticks = ticks; Layer = 129; ProcessMode = ProcessModeEnum.Always; Name = "FieldChange";
        _clear.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(_clear);
        _picture.Texture = picture; _picture.Position = frame.Position; _picture.Size = frame.Size; _picture.PivotOffset = frame.Size / 2; AddChild(_picture);
        _fader.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(_fader);
        _picture.Material = new CanvasItemMaterial { BlendMode = mode is 2 or 4 ? CanvasItemMaterial.BlendModeEnum.Add : CanvasItemMaterial.BlendModeEnum.Mix };
        _fader.Material = new CanvasItemMaterial { BlendMode = mode == 1 ? CanvasItemMaterial.BlendModeEnum.Add : CanvasItemMaterial.BlendModeEnum.Sub };
        // 80071dcc: 0xff00/N; 800a5710: 0x10000/N.
        _step = ticks == 0 ? 0 : (mode == 1 ? 0x10000 : 0xff00) / ticks;
        Brightness = mode == 6 ? 0 : 0x80; Apply();
    }
    /// <summary>Frames the old field shows before the disc read starts.</summary>
    public int LeavingFrames => Mode switch { 0 or 1 or 6 => Ticks, 2 or 4 => Still, _ => 1 };
    /// <summary>Frames drawn over the running new field.</summary>
    public int EnteringFrames => Mode switch { 2 or 4 => Ticks, 3 or 5 => Still, _ => 0 };

    private void Apply()
    {
        _picture.Visible = Mode != 6 && Brightness > 0 && _picture.Texture != null;
        float level = Brightness / 128f; _picture.Modulate = new(level, level, level, 1);
        float scale = Zoom / 4096f; _picture.Scale = new(scale, scale);
        _clear.Visible = Phase != Stage.Entering;
        float fade = Fader / 255f; _fader.Color = new(fade, fade, fade, 1); _fader.Visible = Fader > 0;
    }
    /// <summary>One field frame of the routine.</summary>
    public void Step()
    {
        switch (Phase)
        {
            case Stage.Leaving:
                if (Frame >= LeavingFrames) { Phase = Stage.Loading; Frame = 0; _loadingSince = Time.GetTicksUsec(); Left?.Invoke(); break; }
                Frame++;
                // 80071a8c steps the fader before 80071cb4 draws it.
                if (Mode is 0 or 1 or 6) Fader = Math.Min(0xff00, Frame * _step) >> 8;
                break;
            case Stage.Loading:
                // Until the new field is built and read nothing is drawn (field init); then 800a6070: each pass of the
                // stream's read draws the picture and grows it.
                if (_read == null) break;
                if (_initLeft > 0) _initLeft--;
                else if (_streamLeft > 0) { if (Mode is 2 or 4) Grow(); _streamLeft--; }
                Frame++;
                Apply(); Stepped?.Invoke(this);
                if (_initLeft == 0 && _streamLeft == 0) Finish();
                return;
            case Stage.Entering:
                if (Frame >= EnteringFrames) { Phase = Stage.Done; Completed?.Invoke(); Stepped?.Invoke(this); QueueFree(); return; }
                if (Mode is 2 or 4)
                {
                    // 800a5600 writes the next frame's columns: frame 0 and 1 draw 0x80, frame i the step of frame i-1.
                    Brightness = Frame == 0 ? 0x80 : Math.Max(0, 0x800000 - (Frame - 1) * (0x800000 / Ticks)) >> 16;
                    if (Frame > 0) Grow();
                }
                Frame++;
                break;
        }
        Apply(); Stepped?.Invoke(this);
    }
    private void Grow() { if (Zoom < ZoomLimit) Zoom += ZoomStep; }
    /// <summary>The new field is loaded: start its fade-in (80071e58 / 800a56a8) and draw the remaining frames over it.</summary>
    public void Enter(FieldScene field, int hz)
    {
        if (Phase != Stage.Loading) throw new InvalidOperationException("The field change entered a field before leaving the old one.");
        int Scaled(int frames) => Math.Max(1, frames * hz / SourceHz);
        if (Mode is 0 or 2 or 4 or 6)
        {
            field.FadeScreen(false, 1); field.ScreenFade.Color = new(0, 0, 0, 1);
            if (Ticks > 0) field.FadeScreen(true, Scaled(Ticks));
        }
        else if (Mode == 1)
        {
            if (field.SetScreenColorEffect(Colors.White, 1, CanvasItemMaterial.BlendModeEnum.Add) != Error.Ok) throw new InvalidOperationException("Cannot raise the white field change fader.");
            field.ScreenEffect.Color = Colors.White;
            if (field.SetScreenColorEffect(new(0, 0, 0, 1), Scaled(Ticks + 1), CanvasItemMaterial.BlendModeEnum.Add, releaseWhenZero: true) != Error.Ok) throw new InvalidOperationException("Cannot release the white field change fader.");
        }
        Entered();
    }
    /// <summary>The new field runs: the remaining frames are drawn over it (its fade-in is the caller's).</summary>
    public void Entered()
    {
        if (Phase != Stage.Loading) throw new InvalidOperationException("The field change entered a field before leaving the old one.");
        Phase = Stage.Entering; Frame = 0; Fader = 0;
        if (EnteringFrames == 0) { Phase = Stage.Done; Completed?.Invoke(); Stepped?.Invoke(this); QueueFree(); return; }
        Apply(); Stepped?.Invoke(this);
    }
    public override void _PhysicsProcess(double delta)
    {
        if (Phase == Stage.Done) return;
        // Real time, like the other screen transitions; a stalled frame counts as one source frame.
        const double frame = 1.0 / SourceHz, stall = .25;
        // While the archive's read is still being waited for (field init draws nothing new), a long frame (the new field's
        // first draw) is time the read takes too: it counts in full against the init frames left, never beyond them.
        if (Phase == Stage.Loading && _read != null && _initLeft > 0) _elapsed += Math.Min(delta, _initLeft * frame);
        else _elapsed += delta > stall ? frame : delta;
        while (_elapsed >= frame - 1e-9 && Phase != Stage.Done && IsInstanceValid(this)) { _elapsed -= frame; Step(); }
    }
}
