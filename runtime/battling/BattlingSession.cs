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
    /// <summary>The kernel's vertical-blank counter 80059488 (two a frame); a retail oracle's machine has no interrupts and
    /// keeps it still.</summary>
    public Func<int,int> VerticalBlanks=static frames => frames*2;

    public BattlingSession(BattlingProgram program, BattlingContent content, BattlingTerrain terrain, PsxVram vram, Func<int,int,int> arenaPalette, IFieldTextSource? text, IBattlingSoundOutput? sound)
    {
        Program=program??throw new ArgumentNullException(nameof(program)); Content=content??throw new ArgumentNullException(nameof(content));
        Terrain=terrain??throw new ArgumentNullException(nameof(terrain)); _arenaPalette=arenaPalette??throw new ArgumentNullException(nameof(arenaPalette));
        Text=text; SoundOutput=sound;
        Overlay=new BattlingOverlay(program,vram,program.Disc.Executable());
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
            // Behind the menu the arena of the menu's Gears is drawn as a round start leaves it.
            Begin(Menu.PlayerGears[0],Menu.PlayerGears[1],1,1);
            Match.StartRound(); Match.Traverse(); GearsChanged?.Invoke(0);
            Match.Program=0; Match.State.ProgramState=0;
            Present(true);
            return;
        }
        _launch=0;
        Begin(request.PlayerGear,request.OpponentGear,request.Rounds,request.Level);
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
        FirstRound(program,_arenaPalette((int)request.Rule,request.OpponentGear));
    }

    /// <summary>The match and its script machine for two Gears (8008509c both players), bound to the fight update's
    /// event sequence and pause test.</summary>
    void Begin(int first, int second, byte rounds, byte level)
    {
        Match=new BattlingMatch(Content,Terrain,first,second,_seed) { Rounds=rounds,Level=level };
        Script=new BattlingScript(Program,Match); Script.ProgramStart();
        Match.Sequence=()=>Script.EventFrame(Match,_pressed);
        Match.PauseTest=PauseTest;
    }

    /// <summary>The first round (80085ae8) in the program state the set-up chose.</summary>
    void FirstRound(int program, int palette)
    {
        Match.StartRound(); Sounds?.Reset();
        Match.Program=program; Match.State.ProgramState=program;
        Match.Traverse();
        GearsChanged?.Invoke(palette);
        Present(true);
    }

    /// <summary>79f50..8007a044 for one sample: a pause request opens the bout's or practice's pause menu (80080c48).</summary>
    void PauseTest(ushort first, ushort second)
    {
        ToMenu();
        int mode=Menu.PauseRequest(first,second,Match.Countdown,1,0,Match.SecondComputer!=0,Match.State.HpFloor,Match.State.GameKind);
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
                case BattlingMenuEventKind.ProgramState: if (!MenuLoop) { Match.Program=e.A; Match.State.ProgramState=e.A; } break;
                case BattlingMenuEventKind.Marks: Match.First.Marks|=(BattlingFighterMarks)e.A; Match.Second.Marks|=(BattlingFighterMarks)e.A; break;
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
        FirstRound(program,0);
    }

    /// <summary>The frame's draw: the pause menu (program state 0, 800849e0) draws the menu (80080d20) into 80092938; the
    /// presenter shows the layer; then the frame's sound requests.</summary>
    void Present(bool cut)
    {
        if (!MenuLoop && Match.Program==0) Overlay.MenuDraw(Menu);
        Presented?.Invoke(cut);
        PlaySounds();
        Match.State.ClearEvents();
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
                case BattlingPresentationKind.GearSound: Sounds.GearSound(fighter!,e.Parameter,e.Flag,point,anchor); break;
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
        Overlay.BeginFrame(); Overlay.Buffer=FrameCounter&1;
        try { StepProgram(first,second,samples); }
        finally { FrameCounter++; }
    }

    void StepProgram(ushort first, ushort second, Span<BattlingPadSample> samples)
    {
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
                if (Script.ProgramRequest==BattlingScriptRequests.Leave) { Match.Program=3; break; }
                Present(false);
                break;
            case 7:
                // 80085c18: the tutorial frame 80071ad0, then the draw; a script's leave request (op 1e) ends it.
                if (Text==null) throw new InvalidOperationException("The Battling tutorial needs the kernel text source.");
                Match.State.FrameCounter++;
                Script.TutorialFrame(Match,samples,_pressed,_repeat,Text,Overlay,Overlay.Buffer);
                Match.Traverse();
                if (Script.ProgramRequest==3) { Match.Program=3; Script.ProgramRequest=-1; }
                Present(false);
                break;
            case 2: case 4:
                Between();
                break;
            case 6:
                // 80072920..8007296c: the winner's circle press leaves; the human winner is player 2 when 800928fc is 1.
                ushort pressed=Match.HumanWinner==1?samples[0].Second.Pressed:samples[0].First.Pressed;
                if ((pressed&0x20)!=0) Match.Program=3;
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
        if (rounds!=0 && Match.FirstWins==rounds) { Match.Program=Match.FirstComputer!=0?3:6; return; }
        if (rounds!=0 && Match.SecondWins==rounds) { Match.Program=Match.SecondComputer!=0?3:6; return; }
        // 80085dd4: program state 1, then the round start 80085ae8.
        Match.StartRound(); Sounds?.Reset(); Match.Program=1; Match.State.ProgramState=1; Match.Traverse(); Present(true);
    }

    void Finish()
    {
        Finished=true;
        Left?.Invoke();
    }
}
