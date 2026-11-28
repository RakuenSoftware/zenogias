// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battling;

namespace Xeno.Field;

/// <summary>
/// The camera and projection opcodes (field overlay 8008fa38..80090e70, 8009ba7c, 80093a68/98, 8009a670, fe 6d/6e):
/// each writes the retail registers of <see cref="FieldCamera"/> exactly as its handler does and hands the change to
/// the engine through <see cref="IFieldHost.CameraChanged"/>. Most of them also add to the run's instruction budget
/// (800afc7c), so a camera setup does not use up an actor's eight instructions.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterCamera()
    {
        Register(0xa0, static vm => vm.CameraGeometry());                                        // 8009ba7c
        Register(0x99, static vm => vm.CameraScript());                                          // 8008fb98
        Register(0x16d, static vm => { vm.CameraSnapshot(); vm.Advance(2); });                   // fe 6d, 8008fb28
        Register(0x9a, static vm => vm.CameraRelease());                                         // 8008fc4c
        Register(0x9b, static vm => vm.CameraResponse());                                        // 8008fd40
        Register(0x60, static vm => vm.CameraCapture(start: true, end: false, target: true, eye: false));  // 8008fdd0
        Register(0x64, static vm => vm.CameraCapture(start: true, end: false, target: false, eye: true));  // 80090068
        Register(0xab, static vm => vm.CameraCapture(start: true, end: true, target: true, eye: true));    // 80090300
        Register(0x61, static vm => vm.CameraPoint(CameraFocus.Target, end: false));            // 8008fe2c
        Register(0x63, static vm => vm.CameraPoint(CameraFocus.Target, end: true));             // 8008ff90
        Register(0x65, static vm => vm.CameraPoint(CameraFocus.Eye, end: false));               // 800900c4
        Register(0xa3, static vm => vm.CameraPoint(CameraFocus.Eye, end: true));                // 80090228
        Register(0x62, static vm => vm.CameraActorPoint(CameraFocus.Target));                   // 8008ff04
        Register(0x66, static vm => vm.CameraActorPoint(CameraFocus.Eye));                      // 8009019c
        Register(0xac, static vm => vm.CameraMove());                                            // 800903bc
        Register(0xef, static vm => vm.CameraWait());                                            // 8008fa38
        Register(0xad, static vm => vm.CameraRead(vm.Host.Camera.TargetGoal, 1, 7));   // 80090b18
        Register(0xae, static vm => vm.CameraRead(vm.Host.Camera.EyeGoal, 1, 7));      // 80090b9c
        Register(0x1a8, static vm => vm.CameraRead(vm.Host.Camera.TargetDrawn, 2, 8)); // fe a8, 80090a10
        Register(0x1a9, static vm => vm.CameraRead(vm.Host.Camera.EyeDrawn, 2, 8));    // fe a9, 80090a94
        Register(0xaf, static vm => vm.SnapshotRegister(ref vm.Host.Camera.SnapshotHeading, word: false)); // 80090c20
        Register(0xb0, static vm => vm.SnapshotRegister(ref vm.Host.Camera.SnapshotPitch, word: false));   // 80090cb8
        Register(0xb1, static vm => vm.SnapshotRegister(ref vm.Host.Camera.SnapshotDistance, word: true)); // 80090d50
        Register(0xf0, static vm =>                                                                  // 80090dec
        {
            var camera = vm.Host.Camera;
            vm.Set(vm.U16(1), (short)camera.SnapshotHeading); vm.Set(vm.U16(3), (short)camera.SnapshotPitch); vm.Set(vm.U16(5), camera.SnapshotDistance);
            vm.Budget++; vm.Advance(7);
        });
        Register(0x16e, static vm =>                                                                 // fe 6e, 8008fabc
        {
            var camera = vm.Host.Camera;
            int heading = vm.Operand(2, vm.U8(4), 0x80);
            camera.Heading = (short)heading; camera.HeadingGoal = (short)heading;
            vm.Advance(5);
        });
        Register(0x76, static vm => vm.CameraRotationLock(false));                              // 80093a68
        Register(0x77, static vm => vm.CameraRotationLock(true));                               // 80093a98
        Register(0xf1, static vm =>                                                                  // 8008b248
        {
            // 80071d08(1, operand 9 frames, r 3, g 5, b 7, mode 1); every operand through 800acdec.
            int frames = vm.ImmediateOrVariable(9), red = vm.ImmediateOrVariable(3), green = vm.ImmediateOrVariable(5), blue = vm.ImmediateOrVariable(7), mode = vm.ImmediateOrVariable(1);
            vm.Host.Screen.Start(1, frames, red, green, blue, mode);
            vm.Host.ScreenChanged(1);
            vm.Advance(11);
        });
        // b4 n (80097364): the fade to black 80071dcc(n), operand 1 through 800acdec. b3 n (8009731c): layer 0 is reset
        // (8007d93c(0): cleared, so a fade-out in progress or held black ends at once), then the fade from black
        // 80071e58(n), which starts only while the hold is set. Both advance 3.
        Register(0xb4, static vm => { if (vm.Host.Screen.FadeOut(vm.ImmediateOrVariable(1))) vm.Host.ScreenChanged(0); vm.Advance(3); });
        Register(0xb3, static vm => { vm.Host.Screen.Reset(0); vm.Host.Screen.FadeIn(vm.ImmediateOrVariable(1)); vm.Host.ScreenChanged(0); vm.Advance(3); });
        // fe 26 a b c d e f n (8008b2f0 -> 800a484c(0)): the distortion is drawn (800b2078 = 1; the grid and frame copy are
        // built once, 800adb24), its six parameters move to the seven 800acdec operands' targets over n frames (800a4cc4),
        // 800b207a = 0. Advances 16.
        Register(0x126, static vm =>
        {
            var warp = vm.Host.Screen.Warp;
            warp.Active = 1;
            System.Span<int> targets = stackalloc int[FieldScreenWarp.Parameters];
            for (int index = 0; index < FieldScreenWarp.Parameters; index++) targets[index] = vm.ImmediateOrVariable(2 + 2 * index);
            warp.Retarget(targets, vm.ImmediateOrVariable(14));
            warp.Release = 0;
            vm.Host.ScreenWarpChanged(ScreenWarpChange.Started);
            vm.Advance(16);
        });
        // fe 27 mode (8008b328): 0 n: the parameters run to 0 over n frames (800a4cc4) and then end (800b207a = 1), 5 bytes;
        // 1: waits (PC kept) while the distortion is drawn, 3 bytes; 2: 800b2078 = 0, 3 bytes; 3: 800a47d4 (frees the
        // buffers, 800b2078 = 0), 3 bytes. Every mode ends the actor's frame.
        Register(0x127, static vm =>
        {
            var warp = vm.Host.Screen.Warp;
            vm.Yielded = true;
            switch (vm.U8(2))
            {
                case 0:
                    warp.Retarget(stackalloc int[FieldScreenWarp.Parameters], vm.ImmediateOrVariable(3));
                    warp.Release = 1;
                    vm.Host.ScreenWarpChanged(ScreenWarpChange.Releasing);
                    vm.Advance(5); break;
                case 1: if (warp.Active == 0) vm.Advance(3); break;
                case 2: warp.Active = 0; vm.Host.ScreenWarpChanged(ScreenWarpChange.Stopped); vm.Advance(3); break;
                case 3: warp.Active = 0; vm.Host.ScreenWarpChanged(ScreenWarpChange.Freed); vm.Advance(3); break;
                default: throw vm.Error($"fe 27: mode {vm.U8(2)} has no case (8008b444 leaves the PC inside the instruction)");
            }
        });
        Register(0xe7, static vm =>                                                                  // 80091a78
        {
            var screen = vm.Host.Screen;   // low bytes of three 800acdec operands
            screen.BackgroundRed = (byte)vm.ImmediateOrVariable(1); screen.BackgroundGreen = (byte)vm.ImmediateOrVariable(3); screen.BackgroundBlue = (byte)vm.ImmediateOrVariable(5);
            vm.Host.BackgroundChanged();
            vm.Advance(7);
        });
        Register(0xf3, static vm => vm.CameraAim());                                             // 80090e70
        Register(0x9d, static vm => vm.CameraZoom());                                            // 8009a34c
        Register(0xf2, static vm => vm.CameraShake());                                           // 8008f90c
        // 97 (8009a634): 800af9f4, the heading sectors the follow camera turns away from (read by 800726e8).
        // fe aa (8008db2c): the follow camera's actor 800b233e = the actor operand after the opcode (8009cdb4); 3 bytes.
        Register(0x1aa, static vm => { vm.Host.Camera.Actor = vm.ActorOperand(2); vm.Advance(3); });
        // e6 (80091a08): the camera area 800af9dc..800af9e2 = x, z, width (s16 operands 1, 3, 5, 800acd7c) and the
        // negated depth (operand 7); advances 9.
        Register(0xe6, static vm =>
        {
            var camera = vm.Host.Camera;
            camera.AreaX = (short)vm.S16(1); camera.AreaZ = (short)vm.S16(3); camera.AreaWidth = (short)vm.S16(5); camera.AreaDepth = (short)-vm.S16(7);
            vm.Advance(9);
        });
        // fe 02 actor target (80095b3c): while 800adc18 counts the field's first frames, or while the actor (8009cd7c, byte
        // +2) projects (80095a7c: CompMatrix of the view and the actor, RotTransPers of its origin) to 0x21 &lt;= x &lt; 0x120,
        // 0x21 &lt;= y &lt; 0xc0, the PC moves past (+5); otherwise it jumps to the u16 at +3. The frame ends unless the
        // counter was running.
        Register(0x102, static vm =>
        {
            if (vm.Host.Control.StartFrames != 0) { vm.Advance(5); return; }
            var (x, y) = vm.Host.ActorScreenPoint(vm.ActorOperandOrLeader(2), 0);
            vm.Yielded = true;
            if ((uint)(y - 0x21) < 0x9f && (uint)(x - 0x21) < 0xff) vm.Advance(5); else vm.JumpTo(vm.U16(3));
        });
        // 8a actor target (80095c00): fe 02's test with the whole screen, 1 &lt;= x &lt; 0x140 and 1 &lt;= y &lt; 0xe0 (actor byte +1,
        // target u16 +2): on screen, or while 800adc18 counts, the PC moves past (+4); otherwise it jumps. The frame ends unless
        // the counter was running.
        Register(0x8a, static vm =>
        {
            if (vm.Host.Control.StartFrames != 0) { vm.Advance(4); return; }
            var (x, y) = vm.Host.ActorScreenPoint(vm.ActorOperandOrLeader(1), 0);
            vm.Yielded = true;
            if ((uint)(y - 1) < 0xdf && (uint)(x - 1) < 0x13f) vm.Advance(4); else vm.JumpTo(vm.U16(2));
        });
        Register(0x97, static vm => { vm.Host.Camera.RotationAvoid = (byte)vm.ImmediateOrVariable(1); vm.Advance(3); });
        Register(0xa1, static vm =>                                                                  // 8009a670
        {
            vm.Host.Camera.RotationStops = (byte)vm.ImmediateOrVariable(1);
            vm.Advance(3);
        });
    }

    /// <summary>
    /// a0 (8009ba7c): pitch 800af9fc = operand 3; heading sector (operand 1 + 4) &amp; 7, as sector &lt;&lt; 9 in
    /// 800afa0c and 800af9e6 and &lt;&lt; 16 more in 800af9f0; distance 800af9f8 = operand 5, which is also the
    /// projection plane distance (SetGeomScreen 8004a14c). Every operand through 800acdec.
    /// </summary>
    private void CameraGeometry()
    {
        var camera = Host.Camera;
        camera.Pitch = (short)ImmediateOrVariable(3);
        int heading = ((ImmediateOrVariable(1) + 4) & 7) << 9;
        camera.HeadingGoal = heading; camera.Heading = heading; camera.HeadingFixed = heading << 16;
        camera.Distance = ImmediateOrVariable(5);
        camera.Projection = camera.Distance;
        Host.CameraChanged(CameraChange.Geometry);
        Advance(7);
    }

    /// <summary>The snapshot 99 and fe 6d take (8008fb28): 800af93a = 0x1000, 800af936 pitch, 800af938 heading,
    /// 800af930 = distance * zoom &gt;&gt; 12 (32-bit product).</summary>
    private void CameraSnapshot()
    {
        var camera = Host.Camera;
        camera.SnapshotScale = 0x1000;
        camera.SnapshotPitch = (short)camera.Pitch;
        camera.SnapshotHeading = (short)camera.Heading;
        camera.SnapshotDistance = unchecked(camera.Distance * (short)camera.Zoom) >> 12;
    }

    /// <summary>99 (8008fb98): script camera. Mode 800af934 = 1, both rates 12, the rotation lock 0x8000 in
    /// 800af9d8, the snapshot as fe 6d; four more instructions this run.</summary>
    private void CameraScript()
    {
        var camera = Host.Camera;
        camera.Mode = 1;
        Budget += 4;
        CameraSnapshot();
        camera.TargetRate = 12; camera.EyeRate = 12;
        camera.FollowFlags |= 0x8000;
        Advance(1);
    }

    /// <summary>
    /// 9a (8008fc4c): hands a script camera back to the follow update. In mode 1 a zero operand (800acdec) returns at
    /// once (mode 0, 800b21d8 = 2; that path advances the PC twice, 6 bytes) and any other value eases back with that rate for both points (mode 2). Mode 0 only
    /// drops the rotation lock. Both clear 800af9d8 down to its low 15 bits. Any other mode leaves the PC, so the
    /// instruction runs again until the frame update has finished the return.
    /// </summary>
    private void CameraRelease()
    {
        var camera = Host.Camera;
        int mode = (short)camera.Mode;
        if (mode == 1)
        {
            int rate = ImmediateOrVariable(1);
            if (rate == 0)
            {
                // 8008fcd8 advances by 3 and then joins the common exit 8008fd10, which advances by 3 again.
                camera.Mode = 0; camera.FollowFlags &= 0x7fff; camera.Release = 2;
                Advance(3);
            }
            else
            {
                camera.Mode = 2; camera.TargetRate = rate; camera.EyeRate = rate;
            }
            Advance(3);
        }
        else if (mode == 0)
        {
            camera.FollowFlags &= 0x7fff;
            Advance(3);
        }
    }

    /// <summary>9b (8008fd40): target rate 800af984 = operand 1, eye rate 800af988 = operand 3 (800acdec), 0 read as 1.</summary>
    private void CameraResponse()
    {
        var camera = Host.Camera;
        camera.TargetRate = ImmediateOrVariable(1);
        camera.EyeRate = ImmediateOrVariable(3);
        if (camera.TargetRate == 0) camera.TargetRate = 1;
        if (camera.EyeRate == 0) camera.EyeRate = 1;
        Budget++;
        Advance(5);
    }

    /// <summary>60 / 64 / ab: the track start (and for ab the end) of the target and/or eye become their goals
    /// (800af8c0 -> 800af8f0, 800af8b0 -> 800af910).</summary>
    private void CameraCapture(bool start, bool end, bool target, bool eye)
    {
        var camera = Host.Camera;
        if (target)
        {
            var goal = camera.TargetGoal;
            if (start) camera.TargetStart = goal;
            if (end) camera.TargetEnd = goal;
        }
        if (eye)
        {
            var goal = camera.EyeGoal;
            if (start) camera.EyeStart = goal;
            if (end) camera.EyeEnd = goal;
        }
        Budget++;
        Advance(1);
    }

    /// <summary>61 / 63 / 65 / a3: a track point from three operands x, z, y (flags byte 7: 0x80, 0x40, 0x20 mark
    /// literals; 8009cf78 / 8009cfbc / 8009d000), each the integer part of a 16.16 word.</summary>
    private void CameraPoint(CameraFocus focus, bool end)
    {
        int flags = U8(7);
        var point = new Fixed3(Operand(1, flags, 0x80) << 16, Operand(5, flags, 0x20) << 16, Operand(3, flags, 0x40) << 16);
        if (end) Host.Camera.SetEnd(focus, point); else Host.Camera.SetStart(focus, point);
        Budget++;
        Advance(8);
    }

    /// <summary>62 / 66: the track end of the target / eye is an actor's position (operand 1 through 8009cd7c).</summary>
    private void CameraActorPoint(CameraFocus focus)
    {
        Host.Camera.SetEnd(focus, Host.ActorPosition(ActorOperandOrLeader(1)));
        Budget++;
        Advance(2);
    }

    /// <summary>
    /// ac (800903bc): starts a track. Kind byte 1, low nibble: 0 target / 1 eye in a straight line over operand 2
    /// frames (800acdec; 0 becomes 1 and sets that point's rate to 1), the step (end - start) / frames; 2 target / 3
    /// eye at operand 2 units per frame along the normalized direction (VectorNormal 80048d7c, length 80099a04), for
    /// length / speed frames. The track starts at the start point and sets the part's bit in 800af93c; kind bit 0x80
    /// also puts the drawn point there. Other kinds only advance.
    /// </summary>
    private void CameraMove()
    {
        int kind = U8(1);
        var camera = Host.Camera;
        int part = kind & 0xf;
        if (part <= 3)
        {
            var focus = (part & 1) == 0 ? CameraFocus.Target : CameraFocus.Eye;
            var start = camera.Start(focus); var end = camera.End(focus);
            int ticks; Fixed3 step;
            if (part < 2)
            {
                int frames = ImmediateOrVariable(2);
                ticks = (short)frames;
                if ((frames & 0xffff) == 0)
                {
                    ticks = (short)(frames + 1);
                    if (focus == CameraFocus.Target) camera.TargetRate = 1; else camera.EyeRate = 1;
                }
                step = new Fixed3(Divide(unchecked(end.X - start.X), ticks), Divide(unchecked(end.Y - start.Y), ticks), Divide(unchecked(end.Z - start.Z), ticks));
            }
            else
            {
                int dx = unchecked(start.X - end.X) >> 16, dy = unchecked(start.Y - end.Y) >> 16, dz = unchecked(start.Z - end.Z) >> 16;
                BattlingMath.Normalize(dx, dy, dz, out var normal);
                int length = BattlingMath.Length(new BattlingVector(dx, dy, dz));
                int speed = ImmediateOrVariable(2);
                if (speed == 0) throw Error("camera move at speed 0 (ac 800903bc divides the length by it)");
                ticks = (short)(length / speed);
                step = new Fixed3(unchecked(-(normal.X * speed) << 4), unchecked(-(normal.Y * speed) << 4), unchecked(-(normal.Z * speed) << 4));
            }
            camera.Moving = (camera.Moving | (focus == CameraFocus.Target ? 1 : 2)) & 0xffff;
            if (focus == CameraFocus.Target) { camera.TargetTicks = ticks; camera.TargetTrack = start; camera.TargetStep = step; }
            else { camera.EyeTicks = ticks; camera.EyeTrack = start; camera.EyeStep = step; }
            if ((kind & 0x80) != 0) { if (focus == CameraFocus.Target) camera.TargetDrawn = start; else camera.EyeDrawn = start; }
        }
        Advance(4);
    }

    /// <summary>MIPS div: truncates toward zero; INT_MIN / -1 leaves INT_MIN.</summary>
    private static int Divide(int dividend, int divisor) => unchecked((int)((long)dividend / divisor));

    /// <summary>ef (8008fa38): yields every frame until no track named by operand 1 (bit 0 target, bit 1 eye) still runs.</summary>
    private void CameraWait()
    {
        int mask = ImmediateOrVariable(1);
        var camera = Host.Camera;
        int moving = (camera.Ticks(CameraFocus.Target) != 0 ? 1 : 0) | (camera.Ticks(CameraFocus.Eye) != 0 ? 2 : 0);
        Yielded = true;
        if ((moving & mask) == 0) Advance(3);
    }

    /// <summary>ad / ae / fe a8 / fe a9: the integer halves of a camera point into three variables named by raw
    /// words (x, z, y).</summary>
    private void CameraRead(Fixed3 point, int first, int length)
    {
        Set(U16(first), point.X >> 16);
        Set(U16(first + 2), point.Z >> 16);
        Set(U16(first + 4), point.Y >> 16);
        Budget++;
        Advance(length);
    }

    /// <summary>af / b0 / b1: byte 3 zero copies the snapshot register into the variable named by the raw word 1;
    /// otherwise the raw word itself replaces the register (halfword for heading and pitch).</summary>
    private void SnapshotRegister(ref int register, bool word)
    {
        if (U8(3) == 0) Set(U16(1), word ? register : (short)register);
        else register = word ? U16(1) : (short)U16(1);
        Budget++;
        Advance(4);
    }

    /// <summary>9d (8009a34c): the zoom moves to operand 1 (800acdec, 4096 = 1) over byte 3 frames (0 becomes 1 and adds
    /// 2 to 800b21d8): 800afa20 = zoom &lt;&lt; 16, step -((zoom - goal) &lt;&lt; 16) / frames, follow flag 1.</summary>
    private void CameraZoom()
    {
        var camera = Host.Camera;
        int frames = U8(3);
        if (frames == 0) { frames = 1; camera.Release += 2; }
        camera.ZoomTicks = frames;
        int goal = ImmediateOrVariable(1), zoom = (short)camera.Zoom;
        camera.ZoomStep = Divide(unchecked(-((zoom - goal) << 16)), frames);
        camera.ZoomFixed = zoom << 16;
        camera.FollowFlags |= 1;
        Advance(4);
    }

    /// <summary>
    /// f2 (8008f90c): the shake amplitude moves to x operand 1, y operand 5, z operand 3 (800acdec, integer parts) over
    /// operand 7 frames (0 becomes 1). Steps are (goal &lt;&lt; 16 - current) / frames; retail's z step subtracts the
    /// current y (8008f9a8 reuses 800afa34). All three goals zero makes it end at zero, two frames later.
    /// </summary>
    private void CameraShake()
    {
        var camera = Host.Camera;
        int x = ImmediateOrVariable(1), z = ImmediateOrVariable(3), y = ImmediateOrVariable(5), frames = ImmediateOrVariable(7);
        if (frames == 0) frames = 1;
        camera.ShakeStep = new Fixed3(Divide(unchecked((x << 16) - camera.Shake.X), frames), Divide(unchecked((y << 16) - camera.Shake.Y), frames), Divide(unchecked((z << 16) - camera.Shake.Y), frames));
        camera.ShakeTicks = (short)frames; camera.ShakeActive = 1;
        bool ends = x == 0 && y == 0 && z == 0;
        if (ends) camera.ShakeTicks = (short)(frames + 2);
        camera.ShakeEnds = ends ? 1 : 0;
        Host.CameraChanged(CameraChange.Shake);
        Advance(9);
    }

    /// <summary>
    /// f3 (80090e70): the follow camera that looks from the eye end at the target end, into three variables named by
    /// raw words: heading ((-ratan2(dz, dx)) - 0x400) &amp; 0xfff from the 16.16 differences target - eye; pitch
    /// ((-ratan2(xz length, dy) * 360) &gt;&gt; 12) + 91 degrees; distance half the length (80099a04 / 80099a4c on the
    /// integer differences eye - target). 800af93a = 0x1000.
    /// </summary>
    private void CameraAim()
    {
        var camera = Host.Camera; var target = camera.TargetEnd; var eye = camera.EyeEnd;
        int length = BattlingMath.Length(new BattlingVector(unchecked(eye.X - target.X) >> 16, unchecked(eye.Y - target.Y) >> 16, unchecked(eye.Z - target.Z) >> 16));
        camera.SnapshotScale = 0x1000;
        int heading = ((-Host.Ratan2(unchecked(target.Z - eye.Z), unchecked(target.X - eye.X)) & 0xffff) - 0x400) & 0xfff;
        int horizontal = BattlingMath.Length(new BattlingVector(unchecked(eye.X - target.X) >> 16, unchecked(eye.Z - target.Z) >> 16, 0));
        int pitch = (unchecked(-Host.Ratan2(horizontal, unchecked(target.Y - eye.Y) >> 16) * 360) >> 12) + 0x5b;
        Set(U16(1), heading); Set(U16(3), pitch); Set(U16(5), length / 2);
        Budget++;
        Advance(7);
    }

    /// <summary>76 / 77: clear / set the manual rotation lock 0x8000 of 800af9d8 (76 keeps only the low 15 bits).</summary>
    private void CameraRotationLock(bool locked)
    {
        var camera = Host.Camera;
        camera.FollowFlags = locked ? camera.FollowFlags | 0x8000 : camera.FollowFlags & 0x7fff;
        Advance(1);
    }
}
