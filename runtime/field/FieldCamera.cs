namespace Xeno.Field;

/// <summary>A retail camera vector: three s32 words in memory order x, y, z, 16.16 fixed point in field units
/// (y grows downward). Scripts give x, z, y in that operand order (61/63/65/a3, ad/ae/fe a8/fe a9).</summary>
public readonly record struct Fixed3(int X, int Y, int Z)
{
    public Fixed3 Integer => new(X >> 16, Y >> 16, Z >> 16);
}

/// <summary>The two camera points the scripts move: the look-at target and the eye.</summary>
public enum CameraFocus { Target, Eye }

/// <summary>The follow camera as the frame update leaves it: heading 800af9e6 (4096 per turn), pitch 800af9fc
/// (degrees), distance 800af9f8 and the 4096-based zoom 800af9fe.</summary>
public readonly record struct CameraFollow(int Heading, int Pitch, int Distance, int Zoom);

/// <summary>Which part of <see cref="FieldCamera"/> a handler changed, so the host can hand it to the engine.</summary>
public enum CameraChange
{
    /// <summary>a0: heading, pitch, distance and the projection.</summary>
    Geometry,
    /// <summary>A track start or end point (60..66, a3, ab).</summary>
    Points,
    /// <summary>ac started a target / eye track (count, position, step).</summary>
    TargetMove, EyeMove,
    /// <summary>ac with 0x80: the drawn target / eye jumps to the track start (800af890 / 800af880).</summary>
    TargetSnap, EyeSnap,
    /// <summary>The response rates 800af984 / 800af988.</summary>
    Response,
    /// <summary>The camera mode 800af934 and follow flags (99, 9a).</summary>
    Mode,
    /// <summary>fe 6e: the follow heading alone.</summary>
    Heading,
    /// <summary>a1: the sectors manual rotation may not stop at (800af9f5).</summary>
    RotationStops,
    /// <summary>fe 25: the follow height switch 800b21cd.</summary>
    TrackHeight,
    /// <summary>9d: the zoom 800af9fe moves to a new value over frames.</summary>
    Zoom,
    /// <summary>f2: the shake amplitude 800afa30 moves to a new value over frames.</summary>
    Shake,
}

/// <summary>
/// The script-written registers of the retail field camera block (800af880..800afa10, field overlay), in retail
/// units. The camera opcodes write them; the host hands each change to the engine's field camera
/// (<see cref="IFieldHost.CameraChanged"/>). Values that the per-frame camera update moves (the drawn eye and target
/// 800af880 / 800af890, the goals 800af8b0 / 800af8c0, the follow heading under manual rotation, the remaining move
/// ticks) belong to the engine and are read through the host.
/// Field entry (8007254c) leaves rates 8, heading 0x800 and the follow flags clear.
/// </summary>
public sealed class FieldCamera
{
    /// <summary>800af8f0 / 800af900: target track start and end (61/63, 60 copies the target goal, 62 an actor).</summary>
    public Fixed3 TargetStart, TargetEnd;
    /// <summary>800af910 / 800af920: eye track start and end (65/a3, 64 copies the eye goal, 66 an actor).</summary>
    public Fixed3 EyeStart, EyeEnd;
    /// <summary>800af93c: moving parts (bit 0 target, bit 1 eye), set by ac and cleared by the frame update.</summary>
    public int Moving;
    /// <summary>800af93e / 800af960: frames the target / eye track still runs (s16).</summary>
    public int TargetTicks, EyeTicks;
    /// <summary>800af940 / 800af964: the track position the frame update advances; 800af950 / 800af974 its per-frame step.</summary>
    public Fixed3 TargetTrack, TargetStep, EyeTrack, EyeStep;
    /// <summary>800af984 / 800af988: the response divisors that ease the drawn target / eye toward the goals (9b, 99, 9a).</summary>
    public int TargetRate = 8, EyeRate = 8;
    /// <summary>800af934: 0 follow, 1 script (99), 2 returning to follow (9a with a rate); s16.</summary>
    public int Mode;
    /// <summary>800af9d8: follow flags; 99 sets 0x8000 and 9a clears it.</summary>
    public int FollowFlags;
    /// <summary>9d: 800afa1c frames left (s16), 800afa20 the zoom as 16.16 (from 800af9fe), 800afa24 its per-frame
    /// step; follow flag 1 runs it (the frame update 80072c70 writes 800af9fe from it).</summary>
    public int ZoomTicks, ZoomFixed, ZoomStep;
    /// <summary>Follow flag 0x10's distance move: 800afa10 frames left (s16), 800afa14 the distance as 16.16, 800afa18
    /// its per-frame step (80072d74 writes 800af9f8 from it).</summary>
    public int DistanceTicks, DistanceFixed, DistanceStep;
    /// <summary>f2: 800afa28 active, 800afa2a frames, 800afa2c "ends at zero" (all operands zero), 800afa30 the shake
    /// amplitude x, y, z (16.16) and 800afa3c its per-frame step. The frame update 80073090 advances it and draws a
    /// random offset within it (8003fa38); that part is the engine's camera shake, so after a shake starts the
    /// amplitude here is the value f2 read, not the advanced one.</summary>
    public int ShakeActive, ShakeTicks, ShakeEnds;
    public Fixed3 Shake, ShakeStep;
    /// <summary>800b21cd (fe 25, 0 on field entry): zero holds the follow camera's height while the camera layer
    /// stops its target (80072a38).</summary>
    public int TrackHeight;
    /// <summary>800af9f5: one bit per heading sector where manual rotation may not stop (a1).</summary>
    public int RotationStops;
    /// <summary>800af9f4: one bit per heading sector the follow camera turns away from by itself (8009a634 writes it;
    /// field entry 800725f4 clears it); 0xff in it or in <see cref="RotationStops"/> turns the rotation off.</summary>
    public int RotationAvoid;
    /// <summary>800af9ec: the heading step of a turn, 16.16 (-0x40 or +0x40 a frame); 800af9f6: its frames left (s16).</summary>
    public int RotationStep, RotationFrames;
    /// <summary>Overlay table 800adc1c: the sector bit of each 0x200 heading sector (sectors 4..7 are bits 0..3).</summary>
    private static readonly byte[] SectorBits = [0x10, 0x20, 0x40, 0x80, 0x01, 0x02, 0x04, 0x08];
    /// <summary>800b21d8: set to 2 by 9a when it hands the camera straight back to the follow update (80072df4 reads it).</summary>
    public int Release;
    /// <summary>800af9e6 heading (s16, 4096 per turn), 800af9f0 heading &lt;&lt; 16, 800afa0c the heading the follow
    /// update turns toward (a0 writes sector &lt;&lt; 9 to all three, fe 6e the first and last).</summary>
    public int Heading = 0x800, HeadingFixed = 0x800 << 16, HeadingGoal = 0x800;
    /// <summary>800af98c: the view heading the frame update derives from the goals (80073a80: ratan2(target.z - eye.z,
    /// target.x - eye.x) - 0x400, s16); the dialogue opener's camera octant (8009a514) reads it.</summary>
    public int ViewHeading;
    /// <summary>800af9fc pitch in degrees (s16) and 800af9f8 distance (s32), written by a0.</summary>
    public int Pitch, Distance;
    /// <summary>GTE H (SetGeomScreen 8004a14c), the projection plane distance; a0 sets it to the distance operand.</summary>
    public int Projection;
    /// <summary>Hidden snapshot 800af938 heading, 800af936 pitch (s16), 800af930 distance*zoom&gt;&gt;12 (s32), and
    /// 800af93a, set to 0x1000 by 99 / fe 6d. f0, af, b0 and b1 read or overwrite them.</summary>
    public int SnapshotHeading, SnapshotPitch, SnapshotDistance, SnapshotScale;

    /// <summary>800adbac: frames counted in follow mode (rate decay every fourth); 800adbb0: frames spent returning (mode 2).</summary>
    public int FollowFrames, ReturnFrames;

    /// <summary>
    /// The mode bookkeeping of the frame update 80073230. Script mode (1) clears both counters. Follow mode (0) eases
    /// both rates toward 8 every fourth frame (a rate of 9 or more loses 2, a smaller one becomes 8). Returning (2)
    /// ends after 0x41 frames, or once the drawn target and eye are both within 0x80 (x/z, integer parts; 80099a4c)
    /// of their goals. Returns true when the rates changed.
    /// </summary>
    public bool Frame(IFieldHost host)
    {
        int mode = (short)Mode;
        bool rates = Modes(host);
        // 80073328: modes 0 and 2 (also when 2 just ended) run the follow update; its rotation part is 800726e8.
        HeadingMoved = mode is 0 or 2 && Rotate(host.Buttons & 0xffff);
        return Tail(host) | rates;
    }

    /// <summary>The last <see cref="Frame"/> turned the follow heading (the host hands it to the engine).</summary>
    public bool HeadingMoved { get; private set; }

    /// <summary>
    /// 800726e8, the follow camera's rotation (modes 0 and 2, first in 80073328). With 800af9f4 and 800af9f5 both other
    /// than 0xff and no turn running: a heading in an avoided sector starts a turn of +0x200 (unless a turn direction is
    /// already set, which only restarts the count); then a heading in a stop sector turns toward the nearer free sector
    /// (8007234c up / 80072398 down; down only when strictly nearer), and with no turn running the held pad turns one
    /// sector, L1 (4) down and R1 (8) up, when the follow flags lack 0x8000 and the next sector is no stop. A turn adds
    /// 800af9ec to 800af9f0 for 8 frames, the heading being its integer part; on the last frame (and whenever none runs)
    /// the heading takes the goal 800afa0c. Returns true when the heading changed.
    /// </summary>
    public bool Rotate(int pad)
    {
        int heading = Heading;
        bool enabled = (RotationAvoid & 0xff) != 0xff && (RotationStops & 0xff) != 0xff;
        if (enabled && (short)RotationFrames == 0)
        {
            if ((SectorBits[(Heading & 0xfff) >> 9] & RotationAvoid) != 0)
            {
                if (RotationStep != unchecked((int)0xffc00000) && RotationStep != 0x400000) { RotationStep = 0x400000; HeadingGoal += 0x200; }
                RotationFrames = 8;
            }
            int sector = (Heading & 0xfff) >> 9;
            if ((SectorBits[sector] & RotationStops) != 0)
            {
                int up = Free(RotationStops, sector, 1), down = Free(RotationStops, sector, -1);
                if (down < up) { RotationStep = unchecked((int)0xffc00000); HeadingGoal -= 0x200; }
                else { RotationStep = 0x400000; HeadingGoal += 0x200; }
                RotationFrames = 8;
            }
        }
        if (enabled && (pad & 4) != 0 && (FollowFlags & 0x8000) == 0 && (short)RotationFrames == 0
            && (SectorBits[(((short)Heading - 0x200) & 0xfff) >> 9] & RotationStops) == 0)
        { RotationStep = unchecked((int)0xffc00000); RotationFrames = 8; HeadingGoal -= 0x200; }
        if (enabled && (pad & 8) != 0 && (FollowFlags & 0x8000) == 0 && (short)RotationFrames == 0
            && (SectorBits[(((short)Heading + 0x200) & 0xfff) >> 9] & RotationStops) == 0)
        { RotationStep = 0x400000; RotationFrames = 8; HeadingGoal += 0x200; }
        bool goal = true;
        if ((short)RotationFrames != 0)
        {
            HeadingFixed = unchecked(HeadingFixed + RotationStep);
            Heading = (short)(HeadingFixed >> 16);
            RotationFrames = (short)(RotationFrames - 1);
            goal = (RotationFrames & 0xffff) == 0;
        }
        if (goal) Heading = (short)HeadingGoal;
        return Heading != heading;
    }

    /// <summary>8007234c / 80072398: steps from <paramref name="sector"/> (up or down, wrapping at 8) to the first sector
    /// without a stop bit; 0 when all eight have one.</summary>
    private static int Free(int stops, int sector, int direction)
    {
        for (int step = 0; step < 8; step++, sector += direction)
            if ((SectorBits[sector & 7] & stops) == 0) return step;
        return 0;
    }

    private bool Modes(IFieldHost host)
    {
        int mode = (short)Mode;
        bool rates = false;
        if (mode == 1) { FollowFrames = 0; ReturnFrames = 0; AdvanceTracks(); return false; }
        if (mode == 0)
        {
            ReturnFrames = 0;
            if ((FollowFrames & 3) == 0)
            {
                int target = TargetRate < 9 ? 8 : TargetRate - 2, eye = EyeRate < 9 ? 8 : EyeRate - 2;
                rates = target != TargetRate || eye != EyeRate;
                TargetRate = target; EyeRate = eye;
            }
            FollowFrames++;
            return rates;
        }
        if (mode != 2) return false;
        FollowFrames = 0;
        if (++ReturnFrames >= 0x41) { Mode = 0; return false; }
        if (Near(host.CameraGoal(CameraFocus.Target), host.CameraDrawn(CameraFocus.Target)) && Near(host.CameraGoal(CameraFocus.Eye), host.CameraDrawn(CameraFocus.Eye))) Mode = 0;
        return false;
    }

    /// <summary>
    /// Every mode ends with 80072d74 and the heading mask (8007364c..80073668): follow flag 0x10 moves the distance
    /// (800afa14 += 800afa18 while 800afa10 runs, 800af9f8 = its integer part; the flag drops, leaving only the low 16
    /// bits of the word, when the count passes 0); while 800b21d8 counts down both rates are 1; the shake amplitude
    /// advances while 800afa2a runs, or ends (800afa2c) at zero; three kernel draws (8003fa38) times the amplitude give
    /// the offset, and an axis whose offset is negative is zeroed (the offset itself is the engine's shake); then 800afa2a counts down and the heading keeps 12 bits. The
    /// drawn points' easing toward the goals is the engine's response. Returns true when the rates changed.
    /// </summary>
    private bool Tail(IFieldHost host)
    {
        bool rates = false;
        if ((FollowFlags & 0x10) != 0)
        {
            if ((short)DistanceTicks != 0) { DistanceFixed = unchecked(DistanceFixed + DistanceStep); Distance = DistanceFixed >> 16; }
            DistanceTicks = (short)(DistanceTicks - 1);
            if ((short)DistanceTicks < 0) { FollowFlags &= 0xffef; DistanceTicks = 0; }
        }
        if (Release != 0)
        {
            rates = TargetRate != 1 || EyeRate != 1;
            TargetRate = 1; EyeRate = 1; Release--;
        }
        if ((short)ShakeActive != 0)
        {
            if ((short)ShakeTicks != 0) Shake = new Fixed3(unchecked(Shake.X + ShakeStep.X), unchecked(Shake.Y + ShakeStep.Y), unchecked(Shake.Z + ShakeStep.Z));
            else if ((short)ShakeEnds != 0) { Shake = default; ShakeActive = 0; ShakeEnds = 0; }
            // 8007313c..800731fc: offset = rand() * amplitude (integer part) per axis; a negative offset zeroes the axis.
            int x = host.KernelRandom() * (short)(Shake.X >> 16), y = host.KernelRandom() * (short)(Shake.Y >> 16), z = host.KernelRandom() * (short)(Shake.Z >> 16);
            Shake = new Fixed3(x < 0 ? 0 : Shake.X, y < 0 ? 0 : Shake.Y, z < 0 ? 0 : Shake.Z);
            if ((short)ShakeTicks > 0) ShakeTicks = (short)(ShakeTicks - 1);
        }
        Heading &= 0xfff;
        return rates;
    }

    /// <summary>Script mode's track step (800734a0..80073648): a moving part with frames left adds its step to the track
    /// position; its count drops by one (from 0 it wraps to -1 and keeps running) and the part stops when it reaches 0.
    /// The goal takes the track position (the engine's own track draws it).</summary>
    private void AdvanceTracks()
    {
        int flags = Moving & 0xffff;
        if ((flags & 1) != 0)
        {
            if ((short)TargetTicks != 0) TargetTrack = new Fixed3(unchecked(TargetTrack.X + TargetStep.X), unchecked(TargetTrack.Y + TargetStep.Y), unchecked(TargetTrack.Z + TargetStep.Z));
            TargetTicks = (short)(TargetTicks - 1);
            if ((TargetTicks & 0xffff) == 0) Moving = flags & 0xfffe;
        }
        flags = Moving & 0xffff;
        if ((flags & 2) != 0)
        {
            if ((short)EyeTicks != 0) EyeTrack = new Fixed3(unchecked(EyeTrack.X + EyeStep.X), unchecked(EyeTrack.Y + EyeStep.Y), unchecked(EyeTrack.Z + EyeStep.Z));
            EyeTicks = (short)(EyeTicks - 1);
            if ((EyeTicks & 0xffff) == 0) Moving = flags & 0xfffd;
        }
    }

    private static bool Near(Fixed3 goal, Fixed3 drawn)
    {
        int dx = (short)(goal.X >> 16) - (short)(drawn.X >> 16), dz = (short)(goal.Z >> 16) - (short)(drawn.Z >> 16);
        return Xeno.Battling.BattlingMath.Length(new Xeno.Battling.BattlingVector(dx, dz, 0)) < 0x80;
    }

    /// <summary>800af8a0: the up vector of the look-at (16.16; (0, 0x1000, 0) at field entry, 80072658).</summary>
    public Fixed3 Up = new(0, 0x1000 << 16, 0);
    /// <summary>800af9d0: angles of a rotation applied after the look-at (0 at entry 80072624; fe48 writes them).</summary>
    public short RollX, RollY, RollZ;
    /// <summary>800afa54 angles, 800afa5c offset (s16) and 800afac4 scale of the field's world (0, 0, 0x3000 at field init
    /// 80070bf0..80070c28; nothing else writes them).</summary>
    public short WorldAngleX, WorldAngleY, WorldAngleZ, WorldOffsetX, WorldOffsetY, WorldOffsetZ;
    public int WorldScale = 0x3000;

    /// <summary>
    /// The view matrix 800afa64 of a frame (80073af4..80073c3c, 800722f4 -> 80072150): the look-at 80073750 from the eye
    /// to the target (800af990), the roll before it (CompMatrix with RotMatrix(800af9d0)), the world rotation after it
    /// (MulMatrix with RotMatrix(800afa54)), the translation RotTrans of the world offset (800afa78), and the rotation
    /// scaled by the world scale (ScaleMatrix 80049dcc).
    /// </summary>
    public GteMatrix ViewMatrix(Fixed3 eye, Fixed3 target)
    {
        var look = PsxGte.CompMatrix(PsxGte.RotMatrix(RollX, RollY, RollZ), PsxGte.LookAt(eye, target, Up));
        var t = PsxGte.RotTrans(look, WorldOffsetX, WorldOffsetY, WorldOffsetZ);
        var view = PsxGte.MulMatrix(look, PsxGte.RotMatrix(WorldAngleX, WorldAngleY, WorldAngleZ)) with { TX = t.X, TY = t.Y, TZ = t.Z };
        return PsxGte.ScaleMatrix(view, WorldScale, WorldScale, WorldScale);
    }

    public Fixed3 Start(CameraFocus focus) => focus == CameraFocus.Target ? TargetStart : EyeStart;
    public Fixed3 End(CameraFocus focus) => focus == CameraFocus.Target ? TargetEnd : EyeEnd;
    public void SetStart(CameraFocus focus, Fixed3 value) { if (focus == CameraFocus.Target) TargetStart = value; else EyeStart = value; }
    public void SetEnd(CameraFocus focus, Fixed3 value) { if (focus == CameraFocus.Target) TargetEnd = value; else EyeEnd = value; }
    public int Ticks(CameraFocus focus) => focus == CameraFocus.Target ? TargetTicks : EyeTicks;
}
