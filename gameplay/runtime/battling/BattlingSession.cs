// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Battling;

/// <summary>The kernel pad driver's words of one frame (80036420): port 1's pressed (8005948c) and repeat (800594a4) words
/// and the two ports' pad types.</summary>
public readonly record struct BattlingKernelPad(ushort Pressed, ushort Repeat, byte Type0, byte Type1);

/// <summary>
/// The Battling program's main task (800852c4) for one launch, Godot-free: the set-up, the outer loop (the program's own
/// menu, the load wait with the versus screen) and the program states of the fight loop, each frame's 2-D layer on the
/// program's VRAM (<see cref="Overlay"/>) and its sound driver calls. The scene node (BattlingMode) runs one
/// <see cref="Step"/> per retail frame and presents what it left; the draw contract runs the same steps against retail.
/// Program states as 80092794: 0 the pause menu (80085cdc), 1 fight (80085bd0), 2 between rounds (80085d70), 3 leave
/// (80085d44), 4 the knock-out replay (80085c5c), 6 the result table (80085c08), 7 the tutorial (80085c18).
/// </summary>
public sealed class BattlingSession
{
    public readonly BattlingProgram Program;
    public readonly BattlingContent Content;
    public readonly BattlingTerrain Terrain;
    readonly Func<int,int,int> _arenaPalette;
    public BattlingMatch Match { get; private set; } = null!;
    public BattlingRequest Request { get; private set; }
    /// <summary>Retail main-loop frames run since the program started.</summary>
    public int Frames { get; private set; }
    /// <summary>The program left (state 3 ran for a field launch, or the menu's exit).</summary>
    public bool Finished { get; private set; }
    /// <summary>The script machine (tutorial, scripted event); bound to the match's event sequence.</summary>
    public BattlingScript Script { get; private set; } = null!;
    /// <summary>The kernel's text renderer source for the program's windows; null leaves the windows unframed (a test without text).</summary>
    public readonly IFieldTextSource? Text;
    /// <summary>The kernel sound driver the program calls (null: no sound).</summary>
    public readonly IBattlingSoundOutput? SoundOutput;
    /// <summary>The program's sound manager (8008e620..8008ee18) over <see cref="SoundOutput"/>.</summary>
    public BattlingSound? Sounds { get; private set; }
    /// <summary>The program's 2-D layer (fire, menu, help lines, text windows, HUD) on its VRAM.</summary>
    public readonly BattlingOverlay Overlay;
    /// <summary>The program's own menu and pause menus (program state 0, 80081d2c).</summary>
    public BattlingMenu Menu { get; private set; } = null!;
    /// <summary>The kernel word 8006f980 the menu keeps its options in between visits (80088a40 / 80088af8): kernel memory,
    /// kept for the session.</summary>
    public static uint OptionWord;
    /// <summary>The story progress the program's Gear list compares with (kernel u16 8006ef64: variable 0).</summary>
    public ushort Progress;
    /// <summary>The outer loop runs the menu (80085908, $s0 = 0) until a mode starts (80092924).</summary>
    public bool MenuLoop { get; private set; }
    /// <summary>[800928e8]: the main loop's frame counter (80088f4c, one a frame).</summary>
    public int FrameCounter { get; private set; }
    /// <summary>The match's Gears changed (a new match): the presenter rebuilds its scene for them with this arena palette.</summary>
    public Action<int>? GearsChanged;
    /// <summary>A frame was drawn (true: the camera cuts).</summary>
    public Action<bool>? Presented;
    /// <summary>The program left.</summary>
    public Action? Left;

    /// <summary>The displayed frame as 320 x 218 15-bit words (the presenter's; null: none) for the pause's capture.</summary>
    public Func<ushort[]?>? FrameGrabber;

    /// <summary>The program start's effect pools (their set-up's generator draws).</summary>
    public readonly BattlingEffectPools Effects=new();

    /// <summary>The launch byte 8005061c as the program keeps it: cleared by the set-up for launches 0 and 2 (800856ac).</summary>
    byte _launch;
    uint _seed;
    ushort _previousFirst, _previousSecond;
    /// <summary>The kernel pad driver's words for this frame (8005948c pressed, 800594a4 repeat), from the one pad model.</summary>
    readonly FieldInputState _pad=new();
    int _pressed, _repeat;
    byte _type0=4, _type1;
    /// <summary>The kernel pad driver 80036420 in place of the pad model (a retail oracle's machine stubs it): the frame's
    /// pressed and repeat words of port 1 and both ports' pad types.</summary>
    public Func<ushort,BattlingKernelPad>? PadDriver;
    /// <summary>The kernel queue 80035cdc gets two samples a frame (vertical blanks); an oracle machine without interrupts may
    /// have none.</summary>
    public bool PadSamples=true;
    /// <summary>The kernel's vertical-blank counter 80059488 (two a frame); a retail oracle's machine has no interrupts and
    /// keeps it still.</summary>
    public Func<int,int> VerticalBlanks=static frames => frames*2;

    public BattlingSession(BattlingProgram program, BattlingContent content, BattlingTerrain terrain, PsxVram vram, Func<int,int,int> arenaPalette, IFieldTextSource? text, IBattlingSoundOutput? sound)
    {
        Program=program??throw new ArgumentNullException(nameof(program)); Content=content??throw new ArgumentNullException(nameof(content));
        Terrain=terrain??throw new ArgumentNullException(nameof(terrain)); _arenaPalette=arenaPalette??throw new ArgumentNullException(nameof(arenaPalette));
        Text=text; SoundOutput=sound;
        Overlay=new BattlingOverlay(program,vram,program.Disc.Executable());
        LoadFrames=gear => (int)Math.Ceiling(program.GearFileSectors(gear)/150.0*59.94/2-1e-9)+1;
    }

    /// <summary>
    /// The launch set-up 80085654..800857f4. 800928c4 and the arena colour index start at 0; launch 1 opens the
    /// program's own menu (800809d8; the outer loop runs it, the launch byte kept). Launch 2 sets 800928c4 = 1 (the scripted
    /// bout) and clears the tether 80092884. Otherwise level 80099d98 and round wins 80099d9f come from the request, the
    /// launch byte is cleared and player 1 is not computer-driven; rule 0: player 2 computer-driven, program state 1, game
    /// kind 1 (and the STIER arena colour); rule 1 (practice): player 2 computer-driven, state 1, kind 4; rule 2
    /// (tutorial): player 2 not computer-driven, state 7, kind 5 and the tutorial start 800719f0. Then both Gears load
    /// (8008509c) and the first round starts (80085ae8, which leaves the program state alone).
    /// </summary>
    public void Start(in BattlingRequest request, uint seed)
    {
        if ((byte)request.Rule>2) throw new NotSupportedException($"Battling rule {(int)request.Rule} selects no mode (800856f8 falls through).");
        Request=request; _seed=seed; _launch=(byte)request.Launch;
        // 80085624: the menu's fire is set up at the program start.
        Overlay.FireStart();
        if (SoundOutput!=null) { Sounds=new BattlingSound(Program,SoundOutput); Sounds.Reset(); }
        // 800852c4..80085560: the menu's tables, the Gear list (filtered by progress for launch 1), the options.
        Menu=new BattlingMenu(Program) { Launch=_launch,Progress=Progress,OptionWord=OptionWord };
        Menu.Initialise(); Menu.BuildGearList(); Menu.LoadOptions(); OptionWord=Menu.OptionWord;
        if (request.Launch==BattlingLaunch.Menu)
        {
            Menu.Open(); MenuLoop=true;
            // The menu loop draws no arena (80084a64); the match of the menu's Gears holds the generator until a mode starts.
            Begin(Menu.PlayerGears[0],Menu.PlayerGears[1],1,1);
            Effects.Start(ref Match.State.Random);
            Match.Traverse(); GearsChanged?.Invoke(0);
            Match.Program=0; Match.State.ProgramState=0;
            Present(true);
            return;
        }
        _launch=0;
        Begin(request.PlayerGear,request.OpponentGear,request.Rounds,request.Level);
        Effects.Start(ref Match.State.Random);
        Match.State.HpFloor=0;
        if (request.Launch==BattlingLaunch.ScriptedBout) { Match.State.HpFloor=1; Match.State.Tether=0; }
        Match.FirstComputer=0;
        int program;
        switch (request.Rule)
        {
            case BattlingRule.Bout: Match.SecondComputer=1; Match.State.GameKind=1; program=1; break;
            case BattlingRule.Practice: Match.SecondComputer=1; Match.State.GameKind=4; program=1; break;
            default: Match.SecondComputer=0; Script.StartTutorial(Match); program=7; break;
        }
        int palette=_arenaPalette((int)request.Rule,request.OpponentGear);
        // 80085800..80085818 -> 800859d4: practice and the tutorial wait for the load without the versus screen, and the
        // fire's fade 80092780 is dropped.
        if (request.Rule!=BattlingRule.Bout) { _fade=0; FirstRound(program,palette); return; }
        // 80085750 -> 80080644(A, B): both portraits uploaded, the list cursors on the two Gears (the field's list is all 49
        // in order, 8007eee8(0)), both chosen; the versus screen shows while player 2's Gear loads (80085264 is 0).
        Menu.FirstCursor=Menu.StartFirst=request.PlayerGear; Menu.SecondCursor=Menu.StartSecond=request.OpponentGear; Menu.Chosen=3;
        Overlay.LoadPortraits([request.PlayerGear,request.OpponentGear]);
        BeginLoading(program,palette,true);
    }

    /// <summary>The frames of the outer loop while player 2's Gear file loads (80085958..80085988, one more than the read
    /// takes, the poll's last frame included), then, with the versus screen, the four frames of 80084ae0 after it.</summary>
    int _loadingFrames, _afterLoad, _pendingProgram, _pendingPalette;
    bool _versus;
    /// <summary>The loop's frames for player 2's Gear (the read starts as the loop's first poll runs): 8008509c's asynchronous
    /// read of the stored file at double speed (CdlSetmode 0xa0, 150 sectors a second, 8002a428), one frame being two
    /// vertical blanks at 59.94 Hz; seek and spin-up are the drive's and not modelled. A retail oracle's machine reads at
    /// once (one frame).</summary>
    public Func<int,int> LoadFrames;
    public bool Loading=>_loadingFrames>0 || _afterLoad>0;

    void BeginLoading(int program, int palette, bool versus)
    {
        _pendingProgram=program; _pendingPalette=palette; _versus=versus;
        _loadingFrames=LoadFrames(Match.Second.Gear.Id);
        // 800859d4: without the versus screen the fade word is cleared; 80084ae0's frames run while it is set.
        if (!versus) _fade=0;
        _afterLoad=_fade!=0?4:0;
        GearsChanged?.Invoke(palette);
    }

    /// <summary>
    /// One frame of the load wait: in the loop (versus screen: 80085970 the fire step, 8007f258) the draw 80084a64 (the fire,
    /// the printer's glyphs and help lines, the splice, the clear TILE); after it 80084ae0 (the fire step, 8007f258, the
    /// glyphs 80080d20 and the fire with its darkening TILE 8008e3cc(0xc0, 1), all in 80092938, no splice). The first
    /// round (80085ae8) follows the last.
    /// </summary>
    void LoadingFrame()
    {
        if (_loadingFrames>0)
        {
            _loadingFrames--;
            if (_versus) { Overlay.FireStep(ref Match.State.Random); Menu.VersusScreen(); Overlay.Portraits(Menu.Portraits); }
            Overlay.MenuLoop(Menu); Menu.ClearGlyphs();
        }
        else
        {
            _afterLoad--;
            Overlay.FireStep(ref Match.State.Random); Menu.VersusScreen(); Overlay.Portraits(Menu.Portraits);
            Overlay.MenuDraw(Menu); Menu.ClearGlyphs();
            Overlay.Fire(0xc0,1);
            Overlay.ClearTile();
        }
        Presented?.Invoke(false);
        Sounds?.Refresh();
        // 80085ae8: the first round starts at the top of the next frame's run, before its state's frame.
        if (!Loading) _roundPending=true;
    }
    bool _roundPending;
    /// <summary>s16 [80092780]: the fire's fade over the first round after the versus screen (0xff from the program start,
    /// 80085610).</summary>
    int _fade=0xff;

    /// <summary>80084b48 (the fight loop's top, every state): while the fade word is set it falls by 4 and the fire is drawn
    /// at that level with its darkening TILE (8008e3cc(level, 1)) into 80092938; at 0 the motion speed goes back to 0x100,
    /// the fire's buffers are freed (8008e064) and the music tempo is restored (8003a838, no music in this build).</summary>
    void FadeStep()
    {
        if (_fade==0) return;
        _fade-=4;
        if (_fade>0) { Overlay.Fire(_fade,1); return; }
        _fade=0; Match.State.MotionSpeed=0x100; Overlay.FireEnd();
    }

    /// <summary>The match and its script machine for two Gears (8008509c both players), bound to the fight update's
    /// event sequence and pause test.</summary>
    void Begin(int first, int second, byte rounds, byte level)
    {
        // The kernel generator is never reseeded: a later match continues from the last one's seed.
        Match=new BattlingMatch(Content,Terrain,first,second,Match?.State.Random.Seed??_seed) { Rounds=rounds,Level=level };
        // 8008509c: each Gear's file brings its HUD icon and name plate into the VRAM.
        Overlay.GearHud(new BattlingGearFile(first,Program.GearFile(first)),new BattlingGearFile(second,Program.GearFile(second)));
        Script=new BattlingScript(Program,Match); Script.ProgramStart();
        Match.Sequence=()=>Script.EventFrame(Match,_pressed);
        Match.PauseTest=PauseTest;
    }

    /// <summary>The first round (80085ae8) in the program state the set-up chose.</summary>
    void FirstRound(int program, int palette, bool present=true)
    {
        _palette=palette;
        Match.StartRound(); Sounds?.Reset();
        Match.Program=program; Match.State.ProgramState=program;
        Match.Traverse();
        GearsChanged?.Invoke(palette);
        if (present) Present(true);
    }

    /// <summary>79f50..8007a044 for one sample: a pause request opens the bout's or practice's pause menu (80080c48).</summary>
    void PauseTest(ushort first, ushort second)
    {
        ToMenu();
        // 80079f8c..80079fbc: the ports' pad types (80035734) from the pad driver.
        int mode=Menu.PauseRequest(first,second,Match.Countdown,_type0,_type1,Match.SecondComputer!=0,Match.State.HpFloor,Match.State.GameKind);
        if (mode==0) return;
        Menu.Pause(mode); MenuEvents();
    }

    /// <summary>The menu's requests: program states, the fighters' marks, the tutorial, the exit; its options into the
    /// program globals they name (level, rounds, motion speed, practice behaviour).</summary>
    void MenuEvents()
    {
        foreach (var e in Menu.Events)
            switch (e.Kind)
            {
                case BattlingMenuEventKind.Sound: Sounds?.Effect(e.A,VerticalBlanks(Frames)); break;
                case BattlingMenuEventKind.Help: if (Text!=null) Overlay.Help(e.A,e.B,Text); break;
                case BattlingMenuEventKind.StopSounds: SoundOutput?.StopAllSounds(); break;
                case BattlingMenuEventKind.ProgramState: if (!MenuLoop) Match.Program=e.A; break;
                case BattlingMenuEventKind.Marks: Match.First.Marks|=(BattlingFighterMarks)e.A; Match.Second.Marks|=(BattlingFighterMarks)e.A; break;
                // 80080b58 / 80080ae8: the pause's capture of the displayed frame and its blur.
                case BattlingMenuEventKind.Capture: if (FrameGrabber?.Invoke() is { } frame) Overlay.Capture(frame); break;
                case BattlingMenuEventKind.Backdrop: Overlay.BlurBackdrop(); break;
                case BattlingMenuEventKind.Versus: Menu.VersusScreen(); Overlay.Portraits(Menu.Portraits); break;
                case BattlingMenuEventKind.Pictures: Overlay.LoadPortraits(System.Linq.Enumerable.Range(0,BattlingProgram.GearCount)); break;
                case BattlingMenuEventKind.Exit: OptionWord=Menu.OptionWord; Match.Result=0; Finish(); return;
            }
        if (!MenuLoop) { Match.Level=Menu.Level; Match.Rounds=Menu.Rounds; Match.State.MotionSpeed=Menu.MotionSpeed; Match.Computer.PracticeBehaviour=Menu.Practice; Match.RoundNumber=Menu.RoundsStarted; }
    }

    /// <summary>The program globals the menu shares with the fight (one copy each in retail): level 80099d98, round wins
    /// 80099d9f, rounds started 80092950, game kind 800928c8, computer flags, practice behaviour 80099da2.</summary>
    void ToMenu()
    {
        if (MenuLoop) return;
        Menu.Level=Match.Level; Menu.Rounds=Match.Rounds; Menu.RoundsStarted=Match.RoundNumber; Menu.GameKind=Match.State.GameKind;
        Menu.FirstComputer=Match.FirstComputer; Menu.SecondComputer=Match.SecondComputer; Menu.Practice=Match.Computer.PracticeBehaviour; Menu.MotionSpeed=Match.State.MotionSpeed;
    }

    /// <summary>8008582c..80085ae8 after the menu started a mode (80092924): the Gears the menu chose load, the computer
    /// flags, game kind, tether, level and round wins as the menu left them; the tutorial (80080920) starts its lessons.</summary>
    void BeginFromMenu()
    {
        bool tutorial=false; foreach (var e in Menu.Events) if (e.Kind==BattlingMenuEventKind.Tutorial) tutorial=true;
        Begin(Menu.PlayerGears[0],Menu.PlayerGears[1],Menu.Rounds,Menu.Level);
        Match.FirstComputer=Menu.FirstComputer; Match.SecondComputer=Menu.SecondComputer; Match.State.GameKind=Menu.GameKind; Match.State.Tether=Menu.Tether;
        Match.State.MotionSpeed=Menu.MotionSpeed; Match.Computer.PracticeBehaviour=Menu.Practice;
        int program=1;
        if (tutorial) { Script.StartTutorial(Match); program=7; }
        Menu.Start=0; MenuLoop=false;
        // 80085264: the tutorial's load shows the menu loop's draw without the versus screen and its four frames.
        BeginLoading(program,0,!tutorial);
    }

    /// <summary>The frame's draw: the pause menu (program state 0, 800849e0) draws the menu (80080d20) into 80092938; the
    /// presenter shows the layer; then the frame's sound requests.</summary>
    void Present(bool cut, bool fight=false)
    {
        if (!MenuLoop && Match.State.ProgramState==0) PauseDraw();
        else if (fight) FightDraw();
        Presented?.Invoke(cut);
        PlaySounds();
        Match.State.ClearEvents();
    }

    int _palette;
    BattlingArenaColours[]? _colours;
    int _horizon;

    /// <summary>
    /// The fight draw 800840cc (program states 1, 4, 7 and 8) as far as 80092938 goes: the HUD 80087068 unless the replay or
    /// the victory text runs (80084110..80084138) or in practice (whose readout 8007661c is not ported), the printer's
    /// glyphs and the menu's help lines (80080d20, the glyph count then cleared), the scene's splice (8008ae1c), the draw
    /// mode, the sky and the clear TILE in the arena's colours.
    /// </summary>
    /// <summary>The frame drew the arena (800840cc): its scene table holds the 3-D, not 2-D packets.</summary>
    public bool ArenaDrawn { get; private set; }

    void FightDraw()
    {
        ArenaDrawn=true;
        var state=Match.State;
        // 80084110..800841a4: practice shows player 1's combo read-out (8007661c; player 2's only with 800911d4, never set)
        // instead of the HUD; the replay and the victory text show neither.
        if (state.GameKind==4) Menu.Readout(state.Readouts[0],false,true);
        else if (state.ProgramState!=4 && state.ProgramState!=8) Overlay.Hud(Match.First,Match.Second,Match.FirstWins,Match.SecondWins,VerticalBlanks(Frames));
        Overlay.MenuDraw(Menu); Menu.ClearGlyphs();
        // The effects' lines (the rubber band) in the scene's table by depth (8007e3cc).
        if (state.DrawnLines.Count!=0) Overlay.Lines(state.DrawnLines,new BattlingListener(Match.Camera.Eye,Match.Camera.Reference));
        Overlay.Splice();
        _colours??=Program.ArenaColours(); if (_horizon==0) _horizon=Program.Horizon();
        Overlay.FrameStart(_colours[_palette],_horizon);
    }

    /// <summary>800849e0, the pause menu's draw (program state 0): the menu (80080d20) into the scene's entry 1, the splice
    /// (8008ae1c), the draw mode e1000020 (80086e24); the main loop's clear TILE in the arena's horizon colour.</summary>
    void PauseDraw()
    {
        Overlay.Entry=1; Overlay.MenuDraw(Menu); Overlay.Entry=-1;
        Overlay.Splice();
        _colours??=Program.ArenaColours(); if (_horizon==0) _horizon=Program.Horizon();
        Overlay.PauseStart(_colours[_palette],_horizon);
    }

    /// <summary>800751c8's announcer at the cursor (0xa0, 0x64), centred (8007ec54); with the tether 80092884 a blank line and
    /// RUBBER BAND BATTLE (MODE in practice) follow the round and ready lines.</summary>
    void Announcer()
    {
        if (Match.Announcement is not { } line) return;
        string text=BattlingAnnouncements.Text(line,Match.RoundNumber);
        bool tethered=Match.State.Tether!=0 && line is BattlingAnnouncement.Round or BattlingAnnouncement.Ready or BattlingAnnouncement.Practice or BattlingAnnouncement.Start;
        if (tethered) Menu.PrintCentred(0xa0,0x64,text,"",Match.State.GameKind==4?"RUBBER BAND MODE":"RUBBER BAND BATTLE");
        else Menu.PrintCentred(0xa0,0x64,text);
    }

    /// <summary>The frame's sound requests in call order (8008eb4c, 8008eb88, 8008ebd0, 8008ed6c, 80071f8c(0)), the positional
    /// update of the fight draw (8008e8b0 from 800840cc, program states 1 and 7) and the frame end's refresh (8008eadc).</summary>
    void PlaySounds()
    {
        if (Sounds==null) return;
        var state=Match.State;
        for (int index=0;index<state.EventCount;index++)
        {
            ref readonly var e=ref state.Events[index];
            var fighter=e.Fighter==BattlingPresentationEvent.NoFighter?null:e.Fighter==0?Match.First:Match.Second;
            BattlingVector? point=null; Func<BattlingVector>? anchor=null;
            switch (e.Anchor)
            {
                case BattlingAnchor.Point: point=e.Point; break;
                case BattlingAnchor.Position: { var f=fighter!; anchor=()=>f.Position; break; }
                case BattlingAnchor.BodyTop: { var f=fighter!; anchor=()=>f.BodyTop; break; }
            }
            switch (e.Kind)
            {
                case BattlingPresentationKind.Sound: Sounds.Effect(e.Parameter,VerticalBlanks(Frames)); break;
                // 8008ec00: event 0 (an unguarded hit's volume sound, which nothing writes) picks event rand % 6 + 1; the draw is
                // served from the cosmetic stream, as the port keeps presentation draws apart from the rules.
                case BattlingPresentationKind.GearSound: Sounds.GearSound(fighter!,e.Parameter!=0?e.Parameter:state.CosmeticRandom.Next()%6+1,e.Flag,point,anchor); break;
                case BattlingPresentationKind.GearCue: Sounds.Cue(fighter!,e.Parameter,e.Flag,point,anchor); break;
                case BattlingPresentationKind.StopGearSound: Sounds.StopGearSound(fighter!,e.Parameter); break;
                // 80071f8c(0): the program's music (never started: 800917f0 is 0) and every sound stop.
                case BattlingPresentationKind.StopSounds: SoundOutput!.StopAllSounds(); break;
            }
        }
        if (Match.Program is 1 or 7) Sounds.Update(new BattlingListener(Match.Camera.Eye,Match.Camera.Reference));
        Sounds.Refresh();
    }

    /// <summary>One retail main-loop frame with these pad words (port 1, port 2).</summary>
    public void Step(ushort first, ushort second)
    {
        if (Finished) return;
        Span<BattlingPadSample> samples=stackalloc BattlingPadSample[2];
        // Two vertical blanks queue two samples a frame; the edge falls in the first.
        samples[0].First=new BattlingPad { Held=first,Pressed=(ushort)(first&~_previousFirst) }; samples[0].Second=new BattlingPad { Held=second,Pressed=(ushort)(second&~_previousSecond) };
        samples[1].First=new BattlingPad { Held=first }; samples[1].Second=new BattlingPad { Held=second };
        _previousFirst=first; _previousSecond=second;
        // The kernel pad driver polls twice a frame (two vertical blanks); the program reads its pressed and repeat words.
        if (PadDriver!=null) { var pad=PadDriver(first); _pressed=pad.Pressed; _repeat=pad.Repeat; _type0=pad.Type0; _type1=pad.Type1; }
        else { _pad.Poll(first); _pad.Poll(first); _pad.BeginFrame(); _pressed=_pad.FramePressed; _repeat=_pad.FrameRepeat; }
        Frames++;
        Overlay.BeginFrame(); Overlay.Buffer=FrameCounter&1; ArenaDrawn=false;
        if (!PadSamples) samples=samples[..0];
        try { StepProgram(first,second,samples); }
        finally { FrameCounter++; }
    }

    void StepProgram(ushort first, ushort second, Span<BattlingPadSample> samples)
    {
        if (Loading) { LoadingFrame(); return; }
        if (_roundPending)
        {
            _roundPending=false; FirstRound(_pendingProgram,_pendingPalette,false);
            // 80085aa0..80085ad8: with the fade pending the round starts at motion speed 0x200 (and the music tempo 0x158).
            if (_fade!=0) Match.State.MotionSpeed=0x200;
        }
        if (MenuLoop)
        {
            // 80085908: the outer loop's menu; a started mode leaves it (80092924). Every other frame (the first one on) the fire steps
            // (80085930..80085948); then the loop's draw 80084a64.
            Menu.Frame(MenuPad(first)); MenuEvents();
            if (Finished) return;
            if (Menu.Start!=0) { BeginFromMenu(); return; }
            if ((FrameCounter&1)==0) Overlay.FireStep(ref Match.State.Random);
            Overlay.MenuLoop(Menu);
            Present(false);
            return;
        }
        // 80085b54..80085b74: the state word 80092790 follows the program state 80092794 at the loop's top.
        Match.State.ProgramState=Match.Program;
        FadeStep();
        // 80085b98: the message window's renderer runs every frame of the fight loop, linked into 80092938.
        if (Text!=null) Overlay.Text(Script.Window,Text);
        switch (Match.Program)
        {
            case 0:
                // 80085cdc: the pause menu inside the fight loop.
                ToMenu(); Menu.Frame(MenuPad(first)); MenuEvents();
                if (!Finished) Present(false);
                break;
            case 1:
                Match.Frame(samples);
                Announcer();
                if (Script.ProgramRequest==BattlingScriptRequests.Leave) { Match.Program=3; break; }
                Present(false,true);
                break;
            case 7:
                // 80085c18: the tutorial frame 80071ad0, then the draw; a script's leave request (op 1e) ends it.
                if (Text==null) throw new InvalidOperationException("The Battling tutorial needs the kernel text source.");
                Match.State.FrameCounter++;
                Script.TutorialFrame(Match,samples,_pressed,_repeat,Text,Overlay,Overlay.Buffer);
                Match.Traverse();
                Announcer();
                if (Script.ProgramRequest==3) { Match.Program=3; Script.ProgramRequest=-1; }
                Present(false,true);
                break;
            case 4:
                // 80085c5c: the replay step, the orbit camera and the fight draw (no HUD); "REPLAY" blinks at (0x10, 0x10).
                Match.ReplayFrame(samples);
                if ((Match.State.FrameCounter&8)!=0) Menu.PrintLeft(0x10,0x10,"REPLAY");
                Present(false,true);
                break;
            case 8:
                // 80085cac: the victory text; its first frame ends the effects and resets the sound manager (8007a884).
                if (Match.ReplayTimer==0x95) Sounds?.Reset();
                Match.VictoryFrame(samples);
                Menu.PrintCentred(0xa0,0xa0,Match.VictoryLines());
                Present(false,true);
                break;
            case 2:
                Between();
                break;
            case 6:
                ResultFrame(samples);
                break;
            case 3:
                // 80085d44: a field launch (launch byte 0) leaves; the program's own menu opens again otherwise (800809d8).
                if (_launch==0) Finish();
                else { Menu.Open(); MenuEvents(); MenuLoop=true; Present(false); }
                break;
        }
    }

    /// <summary>The menu's pad words for this frame: port 1 from the pad model (held 80059570, repeat 800594a4, pressed
    /// 8005948c), port 2 empty; a digital pad (type 4) in port 1, none in port 2.</summary>
    BattlingMenuPad MenuPad(ushort held)=>new() { Held0=held,Repeat0=(ushort)_repeat,Pressed0=(ushort)_pressed,StickX0=0x80,StickY0=0x80,StickX1=0x80,StickY1=0x80,Type0=_type0,Type1=_type1,Vsync=VerticalBlanks(Frames) };

    /// <summary>80085d70: with no round count every round is followed by another; a player who reached the round wins
    /// ends the bout: the program leaves at once when that player is computer-driven, else shows the result table.</summary>
    void Between()
    {
        int rounds=Match.Rounds;
        if (rounds!=0 && Match.FirstWins==rounds) { if (Match.FirstComputer!=0) Match.Program=3; else ResultStart(); return; }
        if (rounds!=0 && Match.SecondWins==rounds) { if (Match.SecondComputer!=0) Match.Program=3; else ResultStart(); return; }
        // 80085dd4: program state 1, then the round start 80085ae8.
        Match.StartRound(); Sounds?.Reset(); Match.Program=1; Match.State.ProgramState=1; Match.Traverse(); Present(true);
    }

    /// <summary>[80092614]: the result table's winner; [80092618]: its text shown (bit 0).</summary>
    BattlingFighter? _resultWinner;
    int _resultText;
    /// <summary>The result table draws in the 640 x 218 mode (8008976c(0x280, 0xda)).</summary>
    public bool WideScreen { get; private set; }

    /// <summary>80083c0c(6) -> 800725b0: the winner (player 2 when it won more rounds), the 640-wide screen, the text shown.
    /// The winner's model turning in the middle (its clone 8008c2c0 and the spin words +0x14..+0x1e) is not drawn.</summary>
    void ResultStart()
    {
        Match.Program=6;
        _resultWinner=Match.FirstWins<Match.SecondWins?Match.Second:Match.First;
        _resultText=1; WideScreen=true;
        // 800725b0: the winner's record reset (80078f00), its model's turn and placement from its parameter words.
        var gear=_resultWinner.Body.Gear; Match.ResetFighter(_resultWinner);
        ResultTilt=gear.ResultTilt; ResultSpin=gear.ResultSpin; ResultY=gear.ResultY; ResultZ=gear.ResultZ; ResultScale=gear.ResultScale; ResultTurn=(ushort)gear.ResultTurn;
    }

    /// <summary>[80092614] the result table's winner; [8009261c] its tilt, [80092620] its spin a frame (held left / right
    /// change it within ±0x80, not for SIEBZEHN, Gear 7), [80092624] / [80092628] its height and depth, [8009262c] its
    /// scale, u16 [80092632] its turn.</summary>
    public BattlingFighter? ResultWinner=>_resultWinner;
    public int ResultTilt, ResultSpin, ResultY, ResultZ, ResultScale;
    public ushort ResultTurn;

    /// <summary>The winner's model each result frame (80072858's tail): the turn advances by the spin; animation 0 at rate 0x10
    /// and motion speed 0x100 (8007b210), its clock and events; the model at the origin, unturned, at the result scale, then
    /// traversed.</summary>
    void ResultModel(ushort held)
    {
        var winner=_resultWinner!;
        if (winner.Body.Gear.Id!=7) { if ((held&0x2000)!=0) ResultSpin--; if ((held&0x8000)!=0) ResultSpin++; }
        ResultSpin=Math.Clamp(ResultSpin,-0x80,0x80);
        ResultTurn=(ushort)(ResultTurn+ResultSpin);
        winner.Current=winner.Next=0; winner.AnimationRate=0x10; winner.Animation=0; winner.WalkRate=0; Match.State.MotionSpeed=0x100;
        BattlingAttackRules.AnimationClock(winner,Content,Match.State.AnimationTypes);
        BattlingAttackRules.Events(winner,Match.State,Content,winner.AnimationFrame,winner.FramesAdvanced);
        var pose=winner.Body.Pose; pose.ScaleX=pose.ScaleY=pose.ScaleZ=(short)ResultScale;
        winner.Body.Traverse(0);
    }

    /// <summary>
    /// 80072858: the winner's circle leaves (800726b4: the 320-wide screen again, scale 0x100, state 3); its select toggles
    /// the text. The text at scale 0x1c0: WINNER, LEVEL (not for game kinds 2 and 3, whose lines start at 0x9a, else 0x86),
    /// MATCHES and TIME at x 0x18; at x 0xa8 the winner's name, the level's name, "wins/rounds VS opponent" and the match
    /// clock 80083ce8 (minutes, seconds, hundredths of the 30 Hz ticks); then 80080d20 links the glyphs.
    /// </summary>
    void ResultFrame(Span<BattlingPadSample> samples)
    {
        var winner=_resultWinner??Match.First;
        ushort pressed=Match.HumanWinner==1?samples[0].Second.Pressed:samples[0].First.Pressed;
        if ((pressed&0x20)!=0)
        {
            WideScreen=false; Menu.TextScale=0x100; Menu.ClearGlyphs(); Match.Program=3;
            Present(false);
            return;
        }
        if ((pressed&1)!=0) _resultText++;
        // 80072874..: the spin reads port 1's held word (80059570) whoever won.
        ResultModel(samples[0].First.Held);
        if ((_resultText&1)!=0)
        {
            int kind=Match.State.GameKind; bool pair=kind is 2 or 3; short y=(short)(pair?0x9a:0x86);
            Menu.TextScale=0x1c0;
            var labels=pair?new[] { "WINNER","MATCHES","TIME" }:new[] { "WINNER","LEVEL","MATCHES","TIME" };
            Menu.PrintLeft(0x18,y,labels);
            int t=Match.MatchClock; var invariant=System.Globalization.CultureInfo.InvariantCulture;
            string clock=string.Format(invariant,"{0:00}'{1:00}''{2:00}",t/1800,t%1800/30,t%30*99/30);
            int wins=winner==Match.First?Match.FirstWins:Match.SecondWins;
            string matches=string.Format(invariant,"{0}/{1} VS {2}",wins,Match.RoundNumber,winner.Opponent.Body.Gear.Name);
            var values=pair?new[] { winner.Body.Gear.Name,matches,clock }:new[] { winner.Body.Gear.Name,Menu.LevelName(Match.Level),matches,clock };
            Menu.PrintLeft(0xa8,y,values);
        }
        Overlay.MenuDraw(Menu); Menu.ClearGlyphs();
        Present(false);
    }

    void Finish()
    {
        Finished=true;
        Left?.Invoke();
    }
}
