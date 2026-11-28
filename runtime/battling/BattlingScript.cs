// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Field;
using F=Xeno.Battling.BattlingFighterFlags;

namespace Xeno.Battling;

/// <summary>
/// The Battling program's script machine 8007107c and the two programs it runs: the tutorial (program state 7,
/// 80071ad0, lessons from the table 8009105c) and the scripted event (800720d4 -> 80072170, script 800910c4; the
/// rubber-band bout's ending and the give-up self-destruct). One interpreter, one opcode table (jump table 8006fb0c,
/// 35 entries), reading the scripts from the program image at their retail addresses.
/// <para>Globals as retail keeps them: pc 800925f8, counter 800925fc, actor 80092894, message 800925d4 and the message
/// shown 800925d8, the window's point 800925e0/e4 and its goal 800925e8/ec (moving 800925f0), the camera mode 80092904,
/// the event state 80092900, the heat pin 80092600, the lesson cursor 80092604 and the lesson list 80092608, the event
/// latch 8009293c. The text windows are the kernel's (80032f54 / 80034714 / 80033cd0 / 800345e0 / 800346a4): the one
/// window model <see cref="FieldTextWindow"/>, the message window 800a868c and the lesson list 80092954.</para>
/// </summary>
public sealed class BattlingScript
{
    public const int Opcodes=0x23;
    readonly BattlingProgram _program;
    readonly TextCursor _messages;
    readonly BattlingMatchState _state;
    /// <summary>The machine's pc 800925f8 and counter 800925fc, the message 800925d4 / shown 800925d8, the event latch
    /// 8009293c, state 80092900 and spark timers 800929f4.. live on the match state (BattlingMatch.StartEvent writes them).</summary>
    public uint Pc { get=>_state.ScriptPc; set=>_state.ScriptPc=value; }
    public int Counter { get=>_state.ScriptWait; set=>_state.ScriptWait=value; }
    public int Message { get=>_state.Message; set=>_state.Message=value; }
    public int Shown { get=>_state.MessageShown; set=>_state.MessageShown=value; }
    public int EventState { get=>_state.EventPhase; set=>_state.EventPhase=value; }
    public bool EventRunning=>_state.EventRunning!=0;
    /// <summary>[80092894]: the fighter the script drives: 0 player 1 (8009872c), 1 player 2 (80097010).</summary>
    public int Actor;
    public int WindowX=0xa0, WindowY=0x6d, WindowGoalX=0xa0, WindowGoalY=0x6d;
    public bool WindowMoving;
    public int CameraMode;
    public short HeatPin;
    public sbyte LessonCursor;
    public bool LessonList;
    /// <summary>[800925f4]: the lift the follow cameras add (0, 0xa0 or 0x80).</summary>
    public int CameraLift;
    /// <summary>s16 [8009260c]: the self-destruct's volume / fade (0xff at its start, 8008e2b8).</summary>
    public short Fade;
    /// <summary>Kernel window 800a868c (the message window) and 80092954 (the lesson list).</summary>
    public readonly FieldTextWindow Window=new(), List=new();
    /// <summary>The program left (800851d4 from the event's state 4, or op 1e's state 3 request).</summary>
    public int ProgramRequest=-1;

    public BattlingScript(BattlingProgram program, BattlingMatch match)
    {
        _program=program??throw new ArgumentNullException(nameof(program));
        _state=match.State;
        _messages=new TextCursor(program.Messages(),0);
        Window.Initialise(0x30,0x1c,0x9a,0x40,4,TextVramX,TextClutEven,TextClutOdd,true);
    }

    /// <summary>The program's text strips: both windows' 80032f54 calls take VRAM x 0x140 (800718ec, 80071a20), and the
    /// program start's 80033698(0x140, 0xff) (800853ec) loads the text colours there, so the strips' CLUTs are
    /// GetClut(0x140, 0xff) for even lines and GetClut(0x150, 0xff) for odd ones.</summary>
    public const int TextVramX=0x140, TextPaletteX=0x140, TextPaletteY=0xff;
    public const ushort TextClutEven=TextPaletteY<<6|TextPaletteX>>4, TextClutOdd=TextPaletteY<<6|(TextPaletteX+0x10)>>4;

    /// <summary>800718c0 (program start): the message window 800a868c at row 0x30, x 0x1c, y 0x9a, 0x40 wide, 4 lines;
    /// message 0 and none shown (800925d8 = -1).</summary>
    public void ProgramStart()
    {
        Window.Initialise(0x30,0x1c,0x9a,0x40,4,TextVramX,TextClutEven,TextClutOdd,true); Shown=-1; Message=0;
    }

    byte At(uint address, int offset=0)=>_program.Bytes(address+(uint)offset,1)[0];

    /// <summary>80070f80: start a script: pc, counter 0, both fighters' stick magnitude (+0x48) 0 and the 0x8000 bit of
    /// +0xd0 cleared.</summary>
    public void Begin(uint address, BattlingMatch match)
    {
        Pc=address; Counter=0;
        match.First.StickMagnitude=0; match.Second.StickMagnitude=0;
        match.First.Flags&=~F.BoostRequested; match.Second.Flags&=~F.BoostRequested;
    }

    BattlingFighter ActorOf(BattlingMatch match)=>Actor==0?match.First:match.Second;

    /// <summary>
    /// 8007107c: one step. The actor's stick magnitude is cleared first; a pinned heat (80092600) never falls. Then
    /// instructions run until one yields. <paramref name="pressed"/> is the pad's pressed word (8005948c).
    /// </summary>
    public void Step(BattlingMatch match, int pressed)
    {
        var actor=ActorOf(match);
        actor.StickMagnitude=0;
        if (HeatPin!=0)
        {
            if (HeatPin<actor.Heat) HeatPin=actor.Heat;
            actor.Heat=HeatPin;
        }
        var state=match.State;
        for (int guard=0;guard<0x10000;guard++)
        {
            byte op=At(Pc);
            if (op>=Opcodes) return;
            switch (op)
            {
                case 0x00: return;
                case 0x01:
                    if (Counter==0) { Counter=At(Pc,1); return; }
                    if (--Counter!=0) return;
                    Pc+=2; continue;
                case 0x02: Actor=0; actor=match.First; Pc++; continue;
                case 0x03: Actor=1; actor=match.Second; Pc++; continue;
                case 0x04: actor.ClearQueue(); Pc++; continue;
                case 0x05: actor.Push(1); Pc++; continue;
                case 0x06: actor.Push(2); Pc++; continue;
                case 0x07: actor.Push(4); Pc++; continue;
                case 0x08: actor.Push(3); Pc++; continue;
                case 0x09: case 0x0a: actor.Push(5); Pc++; continue;
                case 0x0b:
                    if (state.DistanceXZ<0x100) { Pc++; continue; }
                    Walk(actor,0); return;
                case 0x0c:
                    if (state.DistanceXZ>0x400) { Pc++; continue; }
                    Walk(actor,0x800); return;
                case 0x0d:
                    if (BattlingOpponent.InZone(actor,state)) { Steer(actor,match); return; }
                    if (state.DistanceXZ>0x800) { Pc++; continue; }
                    Walk(actor,0x800); return;
                case 0x0e: case 0x0f: case 0x14:
                    if (Counter==0) { Counter=At(Pc,1); return; }
                    if (--Counter==0) { Pc+=2; continue; }
                    Walk(actor,op==0x0f?0x400:-0x400);
                    if (op==0x14) actor.Flags|=F.BoostRequested;
                    return;
                case 0x12: Message=At(Pc,1); Pc+=2; continue;
                case 0x13: Window.Confirm(); Pc++; continue;
                case 0x15: WindowGoalX=At(Pc,1)*2; WindowMoving=true; WindowGoalY=At(Pc,2); Pc+=3; continue;
                case 0x16: Action(At(Pc,1),match); Pc+=2; continue;
                case 0x17: CameraMode=At(Pc,1); Pc+=2; continue;
                case 0x18: EventState=At(Pc,1); Pc+=2; continue;
                case 0x19:
                {
                    // 800714c4: on a stopped window and a circle press, a stop of reason 1 also steps over this instruction;
                    // the window is confirmed and the fetch repeats.
                    if (Window.Stopped==0 || (pressed&0x20)==0) return;
                    if (Window.Stopped==1) Pc++;
                    Window.Confirm(); continue;
                }
                case 0x1a:
                {
                    int reason=Window.Stopped;
                    if (reason==0 || (pressed&0x20)==0 || reason>=4 || reason<2) return;
                    Window.Confirm(); Pc++; return;
                }
                case 0x1b: WindowGoalX=WindowX=0xa0; WindowMoving=false; WindowGoalY=WindowY=0x6d; Pc++; continue;
                case 0x1c: { var target=At(Pc,1)!=0?actor.Opponent:actor; target.Hp=target.MaxHp; Pc+=2; continue; }
                case 0x1d: { var target=At(Pc,1)!=0?actor.Opponent:actor; target.Hp=1; Pc+=2; continue; }
                case 0x1e:
                    // 800707a8: program state 3 (leave), the lesson list closed (800346d4).
                    match.Program=3; ProgramRequest=3; List.EndIfIdle(); Pc++; continue;
                case 0x1f: actor.Heat=(short)(At(Pc,1)<<4); Pc+=2; continue;
                case 0x20: HeatPin=(short)(At(Pc,1)<<4); Pc+=2; continue;
                case 0x21: Reposition(At(Pc,1),match); Pc+=2; continue;
                case 0x22:
                    if (At(Pc,1)!=0) actor.Flags|=F.GuardRequested; else actor.Flags&=~(F.GuardRequested|F.GuardCountMask);
                    Pc+=2; continue;
                default:
                    // 10 and 11 jump back to the fetch without advancing (800710e4): retail never leaves them.
                    throw new InvalidOperationException($"Battling script op {op:x2} at {Pc:x8} loops in place forever (8006fb0c entry 800710e4).");
            }
        }
        throw new InvalidOperationException($"Battling script at {Pc:x8} did not yield.");
    }

    /// <summary>A walk request of the script: magnitude 0xf0, the direction (0 towards the opponent), control angle 0.</summary>
    static void Walk(BattlingFighter actor, int direction)
    {
        actor.StickMagnitude=0xf0; actor.MoveDirection=direction; actor.ControlAngle=0;
    }

    /// <summary>80070fd8: out of the zone: the direction from the arena centre (0x3f80, 0x3f80); within 0x200 of
    /// straight ahead 0x800 - bearing, otherwise 0xc00 - bearing; magnitude 0xff, control angle 0.</summary>
    static void Steer(BattlingFighter actor, BattlingMatch match)
    {
        int angle=match.Content.Arctangent.Atan2(actor.Position.X-0x3f80,actor.Position.Z-0x3f80)&0xfff;
        actor.MoveDirection=(angle<=0x200?0xc00:0x800)-match.State.Bearing;
        actor.StickMagnitude=0xff; actor.ControlAngle=0;
    }

    /// <summary>80071f8c(n): 0 stops the music and every effect; 1 settles player 1 on the terrain and chooses the
    /// message by the HP fractions (0x43 when player 2 kept less of its HP than player 1, else 0x44); 2 settles player
    /// 2; 3 raises the eye to minus the fighters' XZ distance, no higher than -0x600.</summary>
    void Action(int action, BattlingMatch match)
    {
        switch (action)
        {
            case 0: match.State.Record(BattlingPresentationKind.StopSounds,BattlingPresentationEvent.NoFighter,BattlingAnchor.None,0,0); break;
            case 1:
            {
                Settle(match.First,match);
                int first=(match.First.Hp<<8)/match.First.MaxHp, second=(match.Second.Hp<<8)/match.Second.MaxHp;
                Message=second<first?0x43:0x44;
                break;
            }
            case 2: Settle(match.Second,match); break;
            case 3: match.Camera.Eye.Y=Math.Max(-match.State.DistanceXZ,-0x600); break;
        }
    }

    /// <summary>
    /// 80071da4(fighter): up to 20 rounds, the lowest of the eight neighbouring points (table 80091084: offsets times
    /// 0xc0) more than 0x40 below the current height moves the fighter back by that offset; then its height and the
    /// surface class bits (800828c4 &gt;&gt; 24 &amp; 3 into +0xd0 bits 29..30).
    /// </summary>
    void Settle(BattlingFighter fighter, BattlingMatch match)
    {
        var terrain=match.State.Terrain;
        for (int round=0;round<0x14;round++)
        {
            int height=terrain.Height(in fighter.Position,true,out _); fighter.Position.Y=height;
            int lowest=height, chosen=-1;
            for (int index=0;index<8;index++)
            {
                int dx=(int)_program.Word(0x80091084+(uint)index*8), dz=(int)_program.Word(0x80091088+(uint)index*8);
                var probe=fighter.Position; probe.X+=dx*0xc0; probe.Z+=dz*0xc0;
                int at=terrain.Height(in probe,true,out _);
                if (at<lowest-0x40) { chosen=index; lowest=at; }
            }
            if (lowest>=fighter.Position.Y-0x40) { fighter.Position.Y=terrain.Height(in fighter.Position,true,out _); break; }
            fighter.Position.X-=(int)_program.Word(0x80091084+(uint)chosen*8)*0xc0;
            fighter.Position.Z-=(int)_program.Word(0x80091088+(uint)chosen*8)*0xc0;
        }
        fighter.GroundHeight=terrain.Height(in fighter.Position,true,out _);
        uint surface=(uint)terrain.SurfaceClass(fighter.Position.X,fighter.Position.Z);
        fighter.Flags=(F)(((uint)fighter.Flags&0x9fffffffu)|(surface<<29));
    }

    /// <summary>80070c7c(n): both fighters and the eye move by the same offset so the fighters' midpoint (Y 0) lands on
    /// spot n (0: 0x4000/0x4000, 1: 0x6000/0x6000, 2: 0x2000/0x2000, 3: 0x4000/0x2400; others keep it); the fighters'
    /// Y is 0 and the eye's -0x300.</summary>
    static void Reposition(int spot, BattlingMatch match)
    {
        var first=match.First.Position; var second=match.Second.Position; var eye=match.Camera.Eye;
        int midX=Half(first.X+second.X), midY=Half(first.Y+second.Y), midZ=Half(first.Z+second.Z);
        int toX=midX, toY=midY, toZ=midZ;
        switch (spot)
        {
            case 0: toX=0x4000; toY=0; toZ=0x4000; break;
            case 1: toX=0x6000; toY=0; toZ=0x6000; break;
            case 2: toX=0x2000; toY=0; toZ=0x2000; break;
            case 3: toX=0x4000; toY=0; toZ=0x2400; break;
        }
        match.First.Position=new(first.X-midX+toX,0,first.Z-midZ+toZ);
        match.Second.Position=new(second.X-midX+toX,0,second.Z-midZ+toZ);
        match.Camera.Eye=new(eye.X-midX+toX,-0x300,eye.Z-midZ+toZ);
        _=midY; _=toY;
    }

    static int Half(int value)=>value/2;

    /// <summary>800707d8(a, b, d): (a - b) / d rounded away from zero (a step of at least one toward a).</summary>
    public static int Approach(int target, int current, int divisor)
    {
        int delta=target-current;
        delta=delta>=0?delta-1+divisor:delta+1-divisor;
        return delta/divisor;
    }

    // ---- the tutorial (program state 7) -------------------------------------------------------------------------

    /// <summary>800719f0: the tutorial starts: no computer fighters, program state 7, game kind 5, tether off, the
    /// lesson list (80092954: row 0x70, x 0xa2, y 0x2a, 0x1c wide, 8 lines) showing message 0x42, its speed 0x1e,
    /// the intro lesson (index 9) started with the cursor at 0, camera mode and event state 0.</summary>
    public void StartTutorial(BattlingMatch match)
    {
        match.FirstComputer=0; match.SecondComputer=0;
        match.Program=7; match.State.ProgramState=7; match.State.GameKind=5; match.State.Tether=0;
        List.Initialise(0x70,0xa2,0x2a,0x1c,8,TextVramX,TextClutEven,TextClutOdd,true); List.Enqueue(_messages.Message(0x42)); List.Speed=0x1e;
        Begin(0x80090f38,match);
        LessonCursor=0; CameraMode=0; EventState=0;
        StartLesson(9,match);
    }

    /// <summary>8007191c(n): lesson n starts; n = 0 opens the lesson list (sound 0x37, list window +0xc = 2, its y 0xb4),
    /// others hide it (+0xc = 4, y 0x9a). The window goes back to its rest point, the heat pin is released, player 1's
    /// HP is set to its maximum and player 2's heat to its maximum heat field (+0xbc into +0xb4 / 800970cc into 800970c4).</summary>
    public void StartLesson(int lesson, BattlingMatch match)
    {
        LessonList=lesson==0;
        if (lesson==0) { match.State.Record(BattlingPresentationKind.Sound,BattlingPresentationEvent.NoFighter,BattlingAnchor.None,0x37,0); Window.Lines=2; Window.Y=0xb4; }
        else { Window.Lines=4; Window.Y=0x9a; }
        Begin(_program.Lesson(lesson),match);
        WindowGoalX=WindowX=0xa0; WindowGoalY=WindowY=0x6d; HeatPin=0;
        match.First.Hp=match.First.MaxHp; match.Second.Hp=match.Second.MaxHp;
    }

    /// <summary>
    /// 80071ad0: one tutorial frame. On the lesson list the cursor follows up / down on the repeat word (wrapping over
    /// 8 lines) and circle starts the chosen lesson; a script that reached a halt returns to the list. Then the script
    /// step, the window easing toward its goal (800707d8 by 4), a changed message replaces the window's text (speed 3),
    /// the fight update and the tutorial camera.
    /// </summary>
    public void TutorialFrame(BattlingMatch match, ReadOnlySpan<BattlingPadSample> samples, int pressed, int repeat, IFieldTextSource text, IFieldWindowSink? sink=null, int buffer=0)
    {
        // 80071ad0..80071b0c: while the window moves (800925f0), the pointer blinks (frame counter 800928e8 bit 2).
        if (WindowMoving && (match.State.FrameCounter&4)!=0 && sink is BattlingOverlay overlay) overlay.Pointer(WindowX,WindowY);
        if (LessonList)
        {
            if ((repeat&0x1000)!=0) { match.State.Record(BattlingPresentationKind.Sound,BattlingPresentationEvent.NoFighter,BattlingAnchor.None,0x1e,0); LessonCursor--; }
            if ((repeat&0x4000)!=0) { match.State.Record(BattlingPresentationKind.Sound,BattlingPresentationEvent.NoFighter,BattlingAnchor.None,0x1e,0); LessonCursor++; }
            if (LessonCursor>=8) LessonCursor=0;
            if (LessonCursor<0) LessonCursor=7;
            // 80071be0..80071c18: the list's line colour (frame counter 800928e8 * 7 & 0x3f, 0xc0, 0x10) (80034800) and the
            // highlighted line (80034874).
            List.Colour((byte)(match.State.FrameCounter*7&0x3f),0xc0,0x10);
            List.SetHighlight(LessonCursor);
            if ((pressed&0x20)!=0)
            {
                match.State.Record(BattlingPresentationKind.Sound,BattlingPresentationEvent.NoFighter,BattlingAnchor.None,0x21,0);
                StartLesson(LessonCursor+1,match); Window.Abort();
            }
        }
        if (At(Pc)==0) StartLesson(0,match);
        Step(match,pressed);
        WindowX+=Approach(WindowGoalX,WindowX,4); WindowY+=Approach(WindowGoalY,WindowY,4);
        // 80071d00: the lesson list's frame, linked into 80092938 (80034888).
        if (LessonList) List.Frame(text,sink,buffer);
        ShowMessage(3);
        match.Update(samples);
        Camera(match);
    }

    void ShowMessage(byte speed)
    {
        if (Message==Shown) return;
        Window.Speed=speed; Window.Abort(); Window.Enqueue(_messages.Message(Message)); Shown=Message;
    }

    // ---- the scripted event (80072170) --------------------------------------------------------------------------


    /// <summary>
    /// 80072170, run by the fight update after the push (8007a184) while the event runs. Event states (table 8006fb9c,
    /// state - 1): 11 plays sounds 0x2a..0x2c and becomes 1; 1 keeps three spark timers (rand % 16 + 8 ticks, a spark
    /// effect 9 on odd ticks); 2 sets player 1's HP to 1 and the fade to 0xff and becomes 3; 3 becomes 4 and fades by 8;
    /// 4 raises the fade by 3 and at 0x100 stores result 0x7f and leaves the program (800851d4); 3 and 4 hold player 1 in
    /// animation 10 at rate 0x10 with full heat (+0xd0 0x400) and an explosion effect on half the ticks. Then the script
    /// step, a changed message (speed 1, two lines at y 0xb4) and the event camera; player 1's stick is released.
    /// </summary>
    public void EventFrame(BattlingMatch match, int pressed)
    {
        if (!EventRunning) return;
        var p1=match.First; var state=match.State;
        switch (EventState)
        {
            case 11:
                foreach (int sound in (ReadOnlySpan<int>)[0x2a,0x2b,0x2c]) state.Record(BattlingPresentationKind.Sound,BattlingPresentationEvent.NoFighter,BattlingAnchor.None,sound,0);
                EventState=1; Sparks(match); break;
            case 1: Sparks(match); break;
            case 2:
                p1.Hp=1; Fade=0xff; EventState=3;
                goto case 3;
            case 3:
                EventState++;
                state.Record(BattlingPresentationKind.MusicVolume,BattlingPresentationEvent.NoFighter,BattlingAnchor.None,Fade,0);
                if (Fade<0) Fade=0;
                Fade-=8;
                Explode(match); break;
            case 4:
                Fade+=3;
                if (Fade>=0x100) { Fade=0xff; match.Result=0x7f; ProgramRequest=BattlingScriptRequests.Leave; }
                state.Record(BattlingPresentationKind.MusicVolume,BattlingPresentationEvent.NoFighter,BattlingAnchor.None,Fade,1);
                Explode(match); break;
        }
        Step(match,pressed);
        if (Message!=Shown)
        {
            Window.Speed=1; Window.EndIfIdle(); Window.Enqueue(_messages.Message(Message)); Window.Lines=2; Window.Y=0xb4; Shown=Message;
        }
        Camera(match);
        p1.StickMagnitude=0;
    }

    void Sparks(BattlingMatch match)
    {
        for (int index=0;index<3;index++)
        {
            if (--_state.EventTimers[index]==-1) _state.EventTimers[index]=(int)(match.State.CosmeticRandom.Next()%16)+8;
            if ((_state.EventTimers[index]&1)!=0) match.State.Record(BattlingPresentationKind.Effect,0,BattlingAnchor.Position,9,index);
        }
    }

    void Explode(BattlingMatch match)
    {
        var p1=match.First;
        p1.AnimationRate=0x10; p1.Animation=10; p1.WalkRate=0; p1.Heat=0x1000; p1.Flags|=F.LeaveAnimation;
        if ((match.State.CosmeticRandom.Next()&1)!=0) { match.State.Record(BattlingPresentationKind.Effect,0,BattlingAnchor.Position,0xb,0); match.State.Record(BattlingPresentationKind.Effect,0,BattlingAnchor.Position,8,0); }
    }

    // ---- the script cameras (8007099c) -------------------------------------------------------------------------

    /// <summary>8007099c(mode 80092904): 0 the tutorial follow camera (80083738); 1 / 2 the reference eases (by 4) to
    /// player 1 / 2 with Y - 0xa0; 3 / 4 the reference eases (by 0x10) to player 1's chest point +0x94c lifted by 0xa0 /
    /// 0x80 and the eye (by 0x46, wall-limited 0x3d00) to 0xd0 in front of player 1 at facing + 0xa80, kept 0x40 + lift
    /// above the terrain; 5 puts the reference on player 2 (Y - 0xc0) and the eye 0xe0 out at its facing + 0x900, 0xd0
    /// above it.</summary>
    public void Camera(BattlingMatch match)
    {
        var camera=match.Camera; var p1=match.First; var p2=match.Second;
        switch (CameraMode)
        {
            case 0: camera.Follow(in p1.Position,in p2.Position,match.State.Terrain,match.Content.Arctangent,match.State.StaleWord); match.State.CameraSide=camera.Mirrored?(byte)1:(byte)0; break;
            case 1: case 2:
            {
                var target=(CameraMode==1?p1:p2).Position; target.Y-=0xa0; CameraLift=0;
                EaseReference(camera,target,4); break;
            }
            case 3: case 4:
            {
                CameraLift=CameraMode==3?0xa0:0x80;
                var chest=p1.BodyCentre; chest.Y+=CameraLift;
                EaseReference(camera,chest,0x10);
                int angle=p1.Facing+0xa80;
                var eye=new BattlingVector(p1.Position.X+(BattlingMath.Sin(angle)*0xd0>>12),p1.Position.Y-0x20-CameraLift,p1.Position.Z+(BattlingMath.Cos(angle)*0xd0>>12));
                EaseEye(camera,eye,0x46,match.State);
                int floor=match.State.Terrain.Height(in camera.Eye,false,out _)-0x40-CameraLift;
                if (floor<camera.Eye.Y) camera.Eye.Y=floor;
                break;
            }
            case 5:
            {
                camera.Reference=new(p2.Position.X,p2.Position.Y-0xc0,p2.Position.Z);
                int angle=p2.Facing+0x900;
                camera.Eye=new(camera.Reference.X+(BattlingMath.Sin(angle)*0xe0>>12),p2.Position.Y-0xd0,camera.Reference.Z+(BattlingMath.Cos(angle)*0xe0>>12));
                break;
            }
        }
    }

    /// <summary>80070808(target, d): the reference moves toward the target, Y compared with the lift added.</summary>
    void EaseReference(BattlingCamera camera, BattlingVector target, int divisor)=>EaseReference(camera,target,divisor,CameraLift);

    /// <summary>80070808 with the lift 800925f4 given.</summary>
    public static void EaseReference(BattlingCamera camera, BattlingVector target, int divisor, int lift)
    {
        camera.Reference.X+=Approach(target.X,camera.Reference.X,divisor);
        camera.Reference.Z+=Approach(target.Z,camera.Reference.Z,divisor);
        camera.Reference.Y+=Approach(target.Y,camera.Reference.Y+lift,divisor);
    }

    /// <summary>800708c4(target, d): the eye's step toward the target, limited by the wall routine 800828f8 (radius
    /// 0x3d00).</summary>
    public static void EaseEye(BattlingCamera camera, BattlingVector target, int divisor, BattlingMatchState state)
    {
        var delta=new BattlingVector(Approach(target.X,camera.Eye.X,divisor),Approach(target.Y,camera.Eye.Y,divisor),Approach(target.Z,camera.Eye.Z,divisor));
        BattlingTerrain.WallSlide(in camera.Eye,ref delta,0x3d00,state.StaleWord);
        camera.Eye.X+=delta.X; camera.Eye.Y+=delta.Y; camera.Eye.Z+=delta.Z;
    }
}

/// <summary>Program requests the script machine makes of the mode owner.</summary>
public static class BattlingScriptRequests
{
    /// <summary>800851d4: the program leaves (back to the field).</summary>
    public const int Leave=0x100;
}
