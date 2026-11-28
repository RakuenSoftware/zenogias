// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;

namespace Xeno.Disc;

/// <summary>Which sprite VM runs the bank: the field's (movement at 30 Hz) or the battle/world-map one (60 Hz).</summary>
public enum SpriteHost : byte { Field, Battle }

/// <summary>How an animation program ends: 80 release, 81 hold the last drawing, 82 loop, 8e end and hide.</summary>
public enum SpriteEnd : byte { Release = 0x80, Hold = 0x81, Loop = 0x82, Hide = 0x8e }

public enum SpriteCueKind : byte
{
    /// <summary>c6 nn: a numbered marker the host reacts to (sounds, effects).</summary>
    Marker,
    /// <summary>a9/aa/ab: a source position offset on one axis (X, Y, Z in scene units; X mirrors with the actor).</summary>
    Offset,
    /// <summary>f1 rgb while modulation is on, or 91 (modulate with the stored colour) / 92 (unmodulated): R, G, B with 1.0 = 0x80.</summary>
    Tint,
    /// <summary>Battle c3 0f (800b4b44): clear the mirror flags and face direction 0.</summary>
    ResetFacing,
    /// <summary>Battle c3 nn other than 0f: a host control (for example 56, the attack voice) the host decides on from its state.</summary>
    Control,
    /// <summary>e0: spawn the modeled child whose header is at <see cref="SpriteCue.Value"/>.</summary>
    SpawnChild,
    /// <summary>96: release every child this actor owns.</summary>
    ClearOwned,
    /// <summary>fc: upload the embedded texture set at <see cref="SpriteCue.Value"/> (see <see cref="SpriteAnimations.Uploads"/>).</summary>
    Upload,
}

public sealed record SpriteCue(int Tick, SpriteCueKind Kind, int Value = 0, double X = 0, double Y = 0, double Z = 0);
public sealed record SpriteSample(int Frame, int Ticks, bool FlipX, bool FlipY, double? Scale);
/// <summary>The first upward launch (a1 with negative velocity under positive gravity): at 60 Hz tick <see cref="Tick"/>.</summary>
public sealed record SpriteLaunch(int Tick, double VelocityPerTick, double GravityPerTick);
/// <summary>One rectangle of an embedded texture set (fc): kind 0x1100 is placed relative to the bank origin, 0x1101 absolute.</summary>
public sealed record SpriteTextureUpload(int Kind, int X, int Y, int DeltaX, int DeltaY, int Width, int Height, int DataOffset);

/// <summary>One view of one animation program, run to its end (or to its first repeated state, the loop start).</summary>
public sealed class SpriteClip
{
    public required int Animation { get; init; }
    public required int Direction { get; init; }
    public required IReadOnlyList<SpriteSample> Samples { get; init; }
    public required SpriteEnd End { get; init; }
    /// <summary>60 Hz tick the loop returns to; -1 when the program does not repeat a state.</summary>
    public required int LoopFrom { get; init; }
    /// <summary>Height above the ground per 60 Hz tick, scene units (64 source units).</summary>
    public required float[] Motion { get; init; }
    /// <summary>Forward speed byte (a0/a5) per 60 Hz tick.</summary>
    public required int[] Speeds { get; init; }
    public required IReadOnlyList<SpriteCue> Cues { get; init; }
    /// <summary>Gravity per tick in scene units, from the header or an a3 before any motion.</summary>
    public required double GravityPerTick { get; init; }
    public SpriteLaunch? Launch { get; init; }
    /// <summary>The program draws nothing but issues commands (a single empty frame of one tick stands in).</summary>
    public bool Instant { get; init; }
    public int Ticks { get { int total = 0; foreach (var sample in Samples) total += sample.Ticks; return total; } }
}

/// <summary>A modeled child (e0 header kind 2): a model drawn with its own position/rotation/scale track at 60 Hz.</summary>
public sealed class SpriteModelChild
{
    public required int Header { get; init; }
    /// <summary>Bank offset of the child's model (f5), for the model decoder.</summary>
    public required int Model { get; init; }
    public required int LoopFrom { get; init; }
    public required bool HideOnEnd { get; init; }
    public required int ProtectionFrames { get; init; }
    public required bool InheritHeading { get; init; }
    /// <summary>Per tick: height (scene units), rotation (x, y, z in 1/65536 turn as the VM keeps it), scale (1.0 = 4096).</summary>
    public required IReadOnlyList<(double Height, int RotationX, int RotationY, int RotationZ, double Scale)> Track { get; init; }
}

/// <summary>
/// The one sprite-animation program decoder. It runs an animation's program (header u16: bits 0..1 view mode, bits 2..7
/// signed gravity; u16 program offset; u16 frame-table offset per view) the way the kernel sprite VM steps it and records
/// the drawings, timing, vertical motion and host cues. Every opcode is handled once; an opcode outside this table stops
/// with its address.
/// </summary>
public sealed class SpriteAnimations
{
    public const int Views = 5;
    private readonly SpriteBank _bank;
    private readonly SpriteHost _host;
    public SpriteAnimations(SpriteBank bank, SpriteHost host) { _bank = bank; _host = host; }

    /// <summary>Hz of the movement clock the VM steps physics with (sprite programs themselves tick at 60 Hz).</summary>
    public int MotionHz => _host == SpriteHost.Field ? 30 : 60;

    /// <summary>The five views of an animation (mode 0 shares one program table, mode 1 pairs views, mode 2 has five).</summary>
    public SpriteClip[] Decode(int animation, List<SpriteModelChild>? children = null)
    {
        var clips = new SpriteClip[Views];
        for (int direction = 0; direction < Views; direction++) clips[direction] = (SpriteClip)Run(_bank.AnimationHeader(animation), animation, direction, children, false)!;
        return clips;
    }

    public SpriteClip Decode(int animation, int direction, List<SpriteModelChild>? children = null) => (SpriteClip)Run(_bank.AnimationHeader(animation), animation, direction, children, false)!;

    /// <summary>The rectangles of an embedded texture set (fc operand): u32 count, u32 offsets, then (u32 kind, 6 s16, words).</summary>
    public IReadOnlyList<SpriteTextureUpload> Uploads(int resource)
    {
        uint count = _bank.U32(resource);
        if (count == 0 || count > 64) throw new InvalidDataException($"Invalid embedded sprite texture count {count} at 0x{resource:x}.");
        var result = new List<SpriteTextureUpload>(); int offset = 4 + (int)count * 4;
        for (int item = 0; item < count; item++)
        {
            if (_bank.U32(resource + 4 + item * 4) != offset) throw new InvalidDataException($"Invalid embedded sprite texture pointer {item} at 0x{resource:x}.");
            int kind = (int)_bank.U32(resource + offset), x = _bank.S16(resource + offset + 4), y = _bank.S16(resource + offset + 6), dx = _bank.S16(resource + offset + 8), dy = _bank.S16(resource + offset + 10), width = _bank.S16(resource + offset + 12), height = _bank.S16(resource + offset + 14);
            if (kind is not (0x1100 or 0x1101) || width <= 0 || height <= 0) throw new InvalidDataException($"Invalid embedded sprite texture rectangle {item} at 0x{resource:x}.");
            if (resource + offset + 16 + width * height * 2 > _bank.Data.Length) throw new InvalidDataException($"Embedded sprite texture {item} at 0x{resource:x} runs past its bank.");
            result.Add(new(kind, x, y, dx, dy, width, height, resource + offset + 16));
            offset += 16 + width * height * 2;
        }
        return result;
    }

    private Exception Error(string message, int at) => new InvalidDataException($"Sprite animation: {message} (bank offset 0x{at:x}).");

    private object? Run(int start, int animation, int direction, List<SpriteModelChild>? children, bool child)
    {
        var data = _bank.Data;
        int header = _bank.U16(start), mode = header & 3;
        if (mode == 3) throw Error("view mode 3 is not a sprite VM mode", start);
        int view = child ? 0 : mode == 2 ? direction : mode == 1 ? direction / 2 : 0;
        int table = start + 4 + view * 2 + _bank.U16(start + 4 + view * 2);
        int cursor = start + 2 + _bank.U16(start + 2);
        var samples = new List<SpriteSample>();
        int frame = 0, tableIndex = 63; int? held = null;
        var stack = new List<int>(); var calls = new List<int>();
        (double R, double G, double B)? tint = null; bool? modulated = null; bool unshownTint = false;
        bool mirror = false, flipY = false; double? drawingScale = null;
        long y = 0, vy = 0;
        int gravityRaw = (header >> 2) & 63; if ((gravityRaw & 32) != 0) gravityRaw -= 64;
        int steps = 60 / MotionHz;
        long gravity = gravityRaw * 2048L * steps * steps;
        double gravityPerTick = gravity / (65536.0 * 64);
        var motion = new List<float>(); var speeds = new List<int>(); var cues = new List<SpriteCue>();
        int speed = 0; SpriteLaunch? launch = null;
        var track = new List<(double, int, int, int, double)>();
        int modelScale = 4096; var rotation = new int[3]; int? model = null; int? protectAt = null; int protection = 0; bool inheritHeading = false; int loopFrom = -1;
        var visited = new Dictionary<string, int>();
        int op = 0; bool ended = false;

        void Advance(int ticks)
        {
            for (int tick = 0; tick < ticks; tick++)
            {
                motion.Add((float)(-y / (65536.0 * 64))); speeds.Add(speed);
                if (child)
                {
                    if (motion.Count > 65536) throw Error($"unbounded modeled-child animation (y {y}, vy {vy}, scale {modelScale})", cursor);
                    track.Add((-y / (65536.0 * 64), rotation[0], rotation[1], rotation[2], modelScale / 4096.0));
                }
                if (motion.Count % steps == 0)
                {
                    y += vy; vy += gravity;
                    if (!child && y >= 0 && vy > 0) { y = 0; vy = 0; }
                }
            }
        }
        int Held(int value)
        {
            // 8001db54..8001db68 / 8001f91c..8001f928: a counter at or past frame count + 1 leaves the previous drawing.
            if (value <= _bank.FrameCount) return value;
            return held ?? throw Error($"frame {value} is beyond the bank's {_bank.FrameCount} before any drawing", cursor);
        }
        void Draw(int ticks)
        {
            held = Held(frame);
            samples.Add(new(held.Value, ticks, mirror, flipY, drawingScale));
            Advance(ticks);
        }

        int limit = child ? 262144 : 8192;
        for (int instruction = 0; instruction < limit; instruction++)
        {
            string state = $"{cursor},{frame},{held},{tableIndex},{mirror},{flipY},{y},{vy},{string.Join('.', stack)},{string.Join('.', calls)},{rotation[0] & 4095}.{rotation[1] & 4095}.{rotation[2] & 4095},{model},{drawingScale},{modelScale}";
            if (visited.TryGetValue(state, out int seen))
            {
                loopFrom = seen;
                if (loopFrom == motion.Count) throw Error("the loop has no drawing duration", cursor);
                op = 0x82; ended = true; break;
            }
            visited[state] = motion.Count;
            int at = cursor;
            op = _bank.U8(cursor++);
            if (op is 0x80 or 0x81 or 0x82 or 0x8e) { ended = true; break; }
            switch (op)
            {
                case 0xfc:
                {
                    int resource = cursor + (_bank.U8(cursor) | _bank.U8(cursor + 1) << 8 | _bank.U8(cursor + 2) << 16); cursor += 3;
                    Uploads(resource);
                    cues.Add(new(motion.Count, SpriteCueKind.Upload, resource));
                    continue;
                }
                case 0xe0:
                {
                    if (child) throw Error("a modeled child spawning its own child needs an ownership binding", at);
                    int target = cursor + _bank.S16(cursor); cursor += 2;
                    if (target < 0 || target >= data.Length - 6) throw Error($"child header 0x{target:x} is outside the bank", at);
                    int kind = (_bank.U16(target) >> 8) & 7;
                    if (kind != 2) throw Error($"child header kind {kind} (only modeled children, kind 2, are decoded)", at);
                    if (children != null && !children.Exists(item => item.Header == target)) children.Add((SpriteModelChild)Run(target, animation, 0, null, true)!);
                    else if (children == null) Run(target, animation, 0, null, true);
                    cues.Add(new(motion.Count, SpriteCueKind.SpawnChild, target));
                    continue;
                }
                case 0x96:
                    if (!child) cues.Add(new(motion.Count, SpriteCueKind.ClearOwned));
                    continue;
                case 0xe1: case 0xe2:
                    if (op == 0xe2) { if (calls.Count >= 32) throw Error("call stack overflow", at); calls.Add(cursor + 2); }
                    cursor = at + _bank.S16(cursor);
                    continue;
                case 0x85:
                    if (calls.Count == 0) throw Error("return with an empty call stack", at);
                    cursor = calls[^1]; calls.RemoveAt(calls.Count - 1);
                    continue;
                case 0x84: continue; // Reserved, no effect.
                case 0x8a: continue; // Stops horizontal locomotion; a pose has no implicit X/Z motion.
                case 0xb5:
                    // Sprite scale: signed byte << 8 in 12.12 units.
                    drawingScale = _bank.S8(cursor++) / 16.0;
                    if (drawingScale <= 0) throw Error("a nonpositive sprite drawing scale needs mirrored drawing", at);
                    continue;
                case 0xa0: case 0xa5:
                {
                    // 80021958 (a0) sets and 80021884 (a5) adds the forward speed b*16*(skip+1); it never moves the drawing.
                    int value = _bank.S8(cursor++);
                    speed = op == 0xa0 ? value : speed + value;
                    continue;
                }
                case 0xa1:
                    vy = _bank.S8(cursor++) * 8192L * steps;
                    if (!child && launch == null && vy < 0 && gravity > 0) launch = new(motion.Count, -vy / (65536.0 * 64), gravity / (65536.0 * 64));
                    continue;
                case 0xcc:
                {
                    // Selects the external local-data window; frame aliases belong to the bank.
                    int window = at + _bank.S16(cursor); cursor += 2;
                    if (window < 0 || window >= data.Length) throw Error("the external local-data window exceeds the bank", at);
                    continue;
                }
                case 0xbe:
                {
                    int packed = _bank.U16(cursor); cursor += 2;
                    frame = packed & 0x1ff;
                    if ((packed & 0x8000) != 0 && frame != 0)
                    {
                        if (frame > _bank.FrameAliases.Length) throw Error($"mapped frame {frame} exceeds the bank's {_bank.FrameAliases.Length} aliases", at);
                        frame = _bank.FrameAliases[frame - 1];
                    }
                    mirror = (packed & 0x200) != 0; flipY = (packed & 0x400) != 0;
                    Draw(((packed >> 11) & 15) + 1);
                    continue;
                }
                case 0xee:
                    y = (long)Math.Truncate(_bank.S16(cursor) * (drawingScale ?? 2)) * 65536; cursor += 2;
                    continue;
                case 0x86: case 0x87:
                {
                    int count = 0;
                    while (op == 0x86 ? vy < 0 : y < 0) { Advance(1); if (++count > 4096) throw Error("unbounded physics barrier", at); }
                    if (samples.Count > 0) samples[^1] = samples[^1] with { Ticks = samples[^1].Ticks + count };
                    continue;
                }
                case 0xc6: cues.Add(new(motion.Count, SpriteCueKind.Marker, _bank.U8(cursor++))); continue;
                case 0xb3: tableIndex = _bank.U8(cursor++) & 63; continue;
                case 0xb4: stack.Add(_bank.U8(cursor++)); continue;
                case 0xe4:
                {
                    if (stack.Count == 0) throw Error("loop counter stack underflow", at);
                    int count = stack[^1]; stack.RemoveAt(stack.Count - 1);
                    if (count != 0) { stack.Add(count - 1); cursor = at + _bank.S16(cursor); } else cursor += 2;
                    continue;
                }
                case 0xa9: case 0xaa: case 0xab:
                {
                    int value = _bank.S8(cursor++);
                    double offset = (int)(value * (drawingScale ?? 2)) / 64.0;
                    cues.Add(op switch
                    {
                        0xa9 => new SpriteCue(motion.Count, SpriteCueKind.Offset, 1, X: offset),
                        0xaa => new SpriteCue(motion.Count, SpriteCueKind.Offset, 0, Y: -offset),
                        _ => new SpriteCue(motion.Count, SpriteCueKind.Offset, 0, Z: offset),
                    });
                    continue;
                }
                case 0xa7:
                {
                    int delay = _bank.U8(cursor++);
                    if ((delay & 128) != 0) throw Error("a global sprite delay (bit 7) needs the scene clock", at);
                    if (samples.Count == 0) throw Error("delay before the first drawing", at);
                    samples[^1] = samples[^1] with { Ticks = samples[^1].Ticks + delay + 2 };
                    Advance(delay + 2);
                    continue;
                }
            }
            if (child)
            {
                switch (op)
                {
                    case 0xa3: if (_bank.U8(cursor) != 0) throw Error("nonzero modeled-child gravity", at); gravity = 0; cursor++; continue;
                    case 0xe7:
                        modelScale = (modelScale + _bank.S16(cursor) * 2) & 65535; if ((modelScale & 32768) != 0) modelScale -= 65536;
                        if (modelScale <= 0) throw Error("a nonpositive modeled-child scale needs mirrored drawing", at);
                        cursor += 2; continue;
                    case 0xa6: vy += _bank.S8(cursor++) * 8192L * steps; continue;
                    case 0xbc:
                    {
                        int operand = _bank.U8(cursor++);
                        if (operand == 0xa4) protectAt = motion.Count;
                        else if (operand == 0xa5) { if (protectAt != null) { if (protectAt != 0) throw Error("delayed modeled-child protection", at); protection = motion.Count; protectAt = null; } }
                        else if (operand == 0x96) y = 0;
                        else throw Error($"modeled-child positioning 0x{operand:x}", at);
                        continue;
                    }
                    case 0x8d: continue;
                    case 0x94: inheritHeading = true; rotation[1] = 0; continue;
                    case 0xce:
                    {
                        int packed = _bank.U16(cursor); cursor += 2;
                        if ((packed & ~0x1ff) != 0) throw Error("modeled-child subgroup rotations", at);
                        rotation[1] = (rotation[1] + (packed & 511) * 8) & 65535; continue;
                    }
                    case 0xf5:
                    {
                        int target = cursor + (_bank.U8(cursor) | _bank.U8(cursor + 1) << 8 | _bank.U8(cursor + 2) << 16); cursor += 3;
                        if (model != null && model != target) throw Error("an animated model replacement needs separate visual nodes", at);
                        model = target; continue;
                    }
                }
            }
            else if (op == 0xa3)
            {
                // 800217a4: gravity b*4096*(skip+1)^2, replacing the header's for the rest of the animation.
                gravity = _bank.S8(cursor++) * 4096L * steps * steps;
                if (motion.Count == 0) gravityPerTick = gravity / (65536.0 * 64);
                continue;
            }
            if (_host == SpriteHost.Battle && op == 0xc3)
            {
                int operand = _bank.U8(cursor++);
                if (operand == 0x0f) { mirror = false; cues.Add(new(motion.Count, SpriteCueKind.ResetFacing)); }
                else cues.Add(new(motion.Count, SpriteCueKind.Control, operand));
                continue;
            }
            if (_host == SpriteHost.Field && !child && op == 0xf1)
            {
                // 80020f4c stores the colour; 8001f6b0 copies it into every piece's primitive colour (0x80 = 1.0).
                tint = (_bank.U8(cursor) / 128.0, _bank.U8(cursor + 1) / 128.0, _bank.U8(cursor + 2) / 128.0); cursor += 3;
                if (modulated == true) cues.Add(new(motion.Count, SpriteCueKind.Tint, 0, tint.Value.R, tint.Value.G, tint.Value.B));
                else if (modulated == null) unshownTint = true;
                continue;
            }
            if (_host == SpriteHost.Field && !child && op is 0x91 or 0x92)
            {
                // 80020de8 (91) clears and 80020df8 (92) sets the raw-texture bit; 91 shows the stored colour, 92 draws 1.0.
                modulated = op == 0x91;
                if (modulated == true && tint == null) throw Error("colour modulation turns on before its colour is known", at);
                var colour = modulated == true ? tint!.Value : (1.0, 1.0, 1.0);
                cues.Add(new(motion.Count, SpriteCueKind.Tint, 0, colour.Item1, colour.Item2, colour.Item3));
                unshownTint = false;
                continue;
            }
            if (op >= 0x40) throw Error($"opcode 0x{op:x} ({(child ? "modeled child" : _host.ToString().ToLowerInvariant())} VM) is not decoded, following {Convert.ToHexString(data, cursor, Math.Min(6, data.Length - cursor)).ToLowerInvariant()}", at);
            if (op < 0x10) frame += 1;
            else if (op < 0x20)
            {
                tableIndex = (tableIndex + 1) & 63;
                int entry = _bank.U16(table + tableIndex * 2);
                frame = entry & 0x1ff; mirror = (entry & 0x200) != 0;
            }
            else if (op < 0x30) frame -= 1;
            // The counter is the u16 at +0x34 (80022738..80022744); nothing wraps or clamps it.
            frame &= 0xffff;
            Draw((op & 15) + 1);
        }
        if (!ended) throw Error("the program does not end within its instruction limit", cursor);
        if (unshownTint) throw Error("a sprite colour is set while its modulation state is unknown", cursor);
        if (child)
        {
            if (model == null || track.Count == 0) throw Error("a modeled child has no model or timeline", start);
            if (protectAt != null) throw Error("unbounded modeled-child protection", start);
            track.Add(track[loopFrom >= 0 ? loopFrom : track.Count - 1]);
            return new SpriteModelChild { Header = start, Model = model.Value, LoopFrom = loopFrom, HideOnEnd = op == 0x8e, ProtectionFrames = protection, InheritHeading = inheritHeading, Track = track };
        }
        bool instant = false;
        if (samples.Count == 0)
        {
            bool commands = cues.Exists(cue => cue.Kind is SpriteCueKind.SpawnChild or SpriteCueKind.ClearOwned or SpriteCueKind.Upload or SpriteCueKind.Offset or SpriteCueKind.Tint or SpriteCueKind.ResetFacing);
            if (!commands || op is not (0x80 or 0x81 or 0x8e)) throw Error($"animation {animation} view {direction} draws nothing", start);
            samples.Add(new(0, 1, false, false, null)); instant = true;
        }
        return new SpriteClip
        {
            Animation = animation, Direction = direction, Samples = samples, End = (SpriteEnd)op, LoopFrom = loopFrom, Motion = motion.ToArray(), Speeds = speeds.ToArray(),
            Cues = cues, GravityPerTick = gravityPerTick, Launch = launch, Instant = instant,
        };
    }
}
