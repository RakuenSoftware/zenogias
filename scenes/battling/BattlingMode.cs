using System;
using Godot;
using Wol.Engine;
using Xeno.Battling;

namespace Xeno;

/// <summary>
/// The Battling program (kernel module 4) for a field bout (fe bf launch 0, rule 0): the match owner runs at the
/// program's 30 Hz in place of the field, the view presents it, and the result byte goes back to the suspended field
/// (TitleLoop.FinishBattling). Program states as 80092794: 1 fight (80085bd0), 2 between rounds (80085d70), 6 the
/// result table (80072858, waits for the winner's circle press, 80072954..8007296c), 3 leave (80085d44). The
/// knock-out replay (state 4, 8007a344) is not ported; a knock-out goes on to the between-rounds decision directly.
/// </summary>
public sealed partial class BattlingMode : Node3D
{
    public const int TickHz=30;
    public BattlingMatch Match { get; private set; } = null!;
    public BattlingView View { get; private set; } = null!;
    public BattlingScene Scene { get; private set; } = null!;
    public BattlingInstallation Installation { get; private set; } = null!;
    public BattlingRequest Request { get; private set; }
    /// <summary>Retail main-loop frames run since the bout started.</summary>
    public int Frames { get; private set; }
    /// <summary>The pad words the next frame uses; null reads the shared input actions (a test may script them).</summary>
    public Func<int,(ushort First,ushort Second)>? ScriptedPads;
    /// <summary>A test steps the frames itself; the physics clock leaves them alone.</summary>
    public bool Driven;
    /// <summary>The program left (state 3 ran).</summary>
    public bool Finished=>_finished;
    double _accumulator;
    ushort _previousFirst, _previousSecond;
    bool _finished;
    TitleLoop? _loop;

    /// <summary>The Battling program of the installed discs: kernel module 4 and its data, read from the disc copy.</summary>
    public static BattlingInstallation Installed(XenogearsAssets assets)=>BattlingInstallation.For(assets.Discs.Disc(1));

    /// <summary>The script machine (tutorial, scripted event); bound to the match's event sequence.</summary>
    public BattlingScript Script { get; private set; } = null!;
    /// <summary>The kernel's text renderer source for the program's windows; null leaves the windows unframed (a test without text).</summary>
    public Xeno.Field.IFieldTextSource? Text;
    /// <summary>The one sound service (null: a test without sound). The program registers its set on it (80085448) and
    /// unregisters it on leaving (800851e4).</summary>
    public Xeno.Sound.XenoSound? SoundService;
    /// <summary>The program's sound manager (8008e620..8008ee18) over <see cref="SoundService"/>.</summary>
    public BattlingSound? Sounds { get; private set; }
    /// <summary>The program's 2-D layer (fire, menu, help lines, text windows) on its VRAM.</summary>
    public BattlingOverlay Overlay { get; private set; } = null!;
    /// <summary>[800928e8]: the main loop's frame counter (80088f4c, one a frame).</summary>
    int _frameCounter;
    uint _soundSet;
    /// <summary>The kernel pad driver's words for this frame (8005948c pressed, 800594a4 repeat), from the one pad model.</summary>
    readonly Xeno.FieldInputState _pad=new();
    int _pressed, _repeat;

    /// <summary>The program's own menu and pause menus (program state 0, 80081d2c).</summary>
    public BattlingMenu Menu { get; private set; } = null!;
    /// <summary>The kernel word 8006f980 the menu keeps its options in between visits (80088a40 / 80088af8): kernel memory,
    /// kept for the session.</summary>
    static uint _optionWord;
    /// <summary>The story progress the program's Gear list compares with (kernel u16 8006ef64: variable 0).</summary>
    public ushort Progress;
    /// <summary>The launch byte 8005061c as the program keeps it: cleared by the set-up for launches 0 and 2 (800856ac).</summary>
    byte _launch;
    /// <summary>The outer loop runs the menu (80085908, $s0 = 0) until a mode starts (80092924).</summary>
    bool _menuLoop;
    uint _seed;

    /// <summary>
    /// The launch set-up 80085654..800857f4. 800928c4 and the arena colour index start at 0; launch 1 opens the
    /// program's own menu (800809d8; the outer loop runs it, the launch byte kept). Launch 2 sets 800928c4 = 1 (the scripted
    /// bout) and clears the tether 80092884. Otherwise level 80099d98 and round wins 80099d9f come from the request, the
    /// launch byte is cleared and player 1 is not computer-driven; rule 0: player 2 computer-driven, program state 1, game
    /// kind 1 (and the STIER arena colour); rule 1 (practice): player 2 computer-driven, state 1, kind 4; rule 2
    /// (tutorial): player 2 not computer-driven, state 7, kind 5 and the tutorial start 800719f0. Then both Gears load
    /// (8008509c) and the first round starts (80085ae8, which leaves the program state alone).
    /// </summary>
    public void Start(BattlingInstallation installation, in BattlingRequest request, uint seed)
    {
        if ((byte)request.Rule>2) throw new NotSupportedException($"Battling rule {(int)request.Rule} selects no mode (800856f8 falls through).");
        Request=request; Installation=installation; _seed=seed; _launch=(byte)request.Launch;
        Overlay=new BattlingOverlay(installation.Program,installation.Pictures.Vram,installation.Program.Disc.Executable());
        // 80085624: the menu's fire is set up at the program start.
        Overlay.FireStart();
        if (SoundService!=null)
        {
            // 80085448: the program's set registered; 80088e74: the sound manager's start (8008e620).
            _soundSet=SoundService.RegisterSet(installation.Program.SoundSet()).Handle;
            Sounds=new BattlingSound(installation.Program,SoundService); Sounds.Reset();
        }
        // 800852c4..80085560: the menu's tables, the Gear list (filtered by progress for launch 1), the options.
        Menu=new BattlingMenu(installation.Program) { Launch=_launch,Progress=Progress,OptionWord=_optionWord };
        Menu.Initialise(); Menu.BuildGearList(); Menu.LoadOptions(); _optionWord=Menu.OptionWord;
        if (request.Launch==BattlingLaunch.Menu)
        {
            Menu.Open(); _menuLoop=true;
            // Behind the menu the arena of the menu's Gears is drawn as a round start leaves it.
            Begin(Menu.PlayerGears[0],Menu.PlayerGears[1],1,1);
            Match.StartRound(); Match.Traverse(); OpenView(0);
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
        FirstRound(program,Installation.ArenaPalette((int)request.Rule,request.OpponentGear));
    }

    /// <summary>The match and its script machine for two Gears (8008509c both players), bound to the fight update's
    /// event sequence and pause test.</summary>
    void Begin(int first, int second, byte rounds, byte level)
    {
        Match=new BattlingMatch(Installation.Content,Installation.Terrain,first,second,_seed) { Rounds=rounds,Level=level };
        Script=new BattlingScript(Installation.Program,Match); Script.ProgramStart();
        Match.Sequence=()=>Script.EventFrame(Match,_pressed);
        Match.PauseTest=PauseTest;
    }

    /// <summary>The view for the match's two Gears (rebuilt when the menu chose others).</summary>
    void OpenView(int palette)
    {
        if (View!=null) { RemoveChild(View); View.QueueFree(); }
        Scene=new BattlingScene(Installation.Terrain,Installation.Arctangent);
        Sync();
        View=new BattlingView { Name="View" }; AddChild(View);
        View.Open(Installation,Scene,Match.First.Gear.Id,Match.Second.Gear.Id,palette);
    }

    /// <summary>The first round (80085ae8) in the program state the set-up chose.</summary>
    void FirstRound(int program, int palette)
    {
        Match.StartRound(); Sounds?.Reset();
        Match.Program=program; Match.State.ProgramState=program;
        Match.Traverse();
        OpenView(palette);
        Present(true);
    }

    /// <summary>80079f50..8007a044 for one sample: a pause request opens the bout's or practice's pause menu (80080c48).</summary>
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
                case BattlingMenuEventKind.Sound: Sounds?.Effect(e.A,Frames*2); break;
                case BattlingMenuEventKind.Help: if (Text!=null) Overlay.Help(e.A,e.B,Text); break;
                case BattlingMenuEventKind.StopSounds: SoundService?.StopAllSounds(); break;
                case BattlingMenuEventKind.ProgramState: if (!_menuLoop) { Match.Program=e.A; Match.State.ProgramState=e.A; } break;
                case BattlingMenuEventKind.Marks: Match.First.Marks|=(BattlingFighterMarks)e.A; Match.Second.Marks|=(BattlingFighterMarks)e.A; break;
                case BattlingMenuEventKind.Exit: _optionWord=Menu.OptionWord; Match.Result=0; Finish(); return;
            }
        if (!_menuLoop) { Match.Level=Menu.Level; Match.Rounds=Menu.Rounds; Match.State.MotionSpeed=Menu.MotionSpeed; Match.Computer.PracticeBehaviour=Menu.Practice; Match.RoundNumber=Menu.RoundsStarted; }
    }

    /// <summary>The program globals the menu shares with the fight (one copy each in retail): level 80099d98, round wins
    /// 80099d9f, rounds started 80092950, game kind 800928c8, computer flags, practice behaviour 80099da2.</summary>
    void ToMenu()
    {
        if (_menuLoop) return;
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
        Menu.Start=0; _menuLoop=false;
        FirstRound(program,0);
    }

    public override void _Ready()
    {
        _loop=GetNodeOrNull<TitleLoop>("/root/TitleLoop");
        if (_loop?.ActiveBattling is { } request)
        {
            try { Text=_loop.BattlingText; SoundService=_loop.BattlingSound; Progress=(ushort)(_loop.Campaign?.Variables.Read(0,false)??0); Start(Installed(GetNode<XenogearsAssets>("/root/XenogearsAssets")),request,(uint)(_loop.Campaign?.RandomSeed??0)); }
            catch (Exception error) { _loop.FieldFailed("Battling start failed: "+error); }
        }
    }

    // The positions, facings and camera the view reads, and the poses.
    void Sync()
    {
        Scene.First=Match.First.Position; Scene.Second=Match.Second.Position;
        Scene.FirstFacing=Match.First.Facing; Scene.SecondFacing=Match.Second.Facing;
        Scene.Camera.Eye=Match.Camera.Eye; Scene.Camera.Reference=Match.Camera.Reference;
    }

    void Present(bool cut)
    {
        Sync();
        View.ApplyPose(0,Match.First.Body); View.ApplyPose(1,Match.Second.Body);
        if (!_menuLoop) View.ShowGauges(Match.First,Match.Second);
        View.ShowAnnouncement(Match.Announcement is { } line?BattlingAnnouncements.Text(line,Match.RoundNumber):null);
        // The pause menu (program state 0, 800849e0) draws the menu (80080d20) into 80092938.
        if (!_menuLoop && Match.Program==0) Overlay.MenuDraw(Menu);
        View.ShowScene(!_menuLoop);
        View.ShowOverlay(Overlay);
        View.Present(cut);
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
                case BattlingPresentationKind.Sound: Sounds.Effect(e.Parameter,Frames*2); break;
                case BattlingPresentationKind.GearSound: Sounds.GearSound(fighter!,e.Parameter,e.Flag,point,anchor); break;
                case BattlingPresentationKind.GearCue: Sounds.Cue(fighter!,e.Parameter,e.Flag,point,anchor); break;
                case BattlingPresentationKind.StopGearSound: Sounds.StopGearSound(fighter!,e.Parameter); break;
                // 80071f8c(0): the program's music (never started: 800917f0 is 0) and every sound stop.
                case BattlingPresentationKind.StopSounds: SoundService!.StopAllSounds(); break;
            }
        }
        if (Match.Program is 1 or 7) Sounds.Update(new BattlingListener(Match.Camera.Eye,Match.Camera.Reference));
        Sounds.Refresh();
    }

    static ushort Pad()=>(ushort)TitleLoop.SourceButtons();

    /// <summary>One retail main-loop frame of the bout.</summary>
    public void Step()
    {
        if (_finished) return;
        var (first,second)=ScriptedPads?.Invoke(Frames) ?? (Pad(),(ushort)0);
        Span<BattlingPadSample> samples=stackalloc BattlingPadSample[2];
        // Two vertical blanks queue two samples a frame; the edge falls in the first.
        samples[0].First=new BattlingPad { Held=first,Pressed=(ushort)(first&~_previousFirst) }; samples[0].Second=new BattlingPad { Held=second,Pressed=(ushort)(second&~_previousSecond) };
        samples[1].First=new BattlingPad { Held=first }; samples[1].Second=new BattlingPad { Held=second };
        _previousFirst=first; _previousSecond=second;
        // The kernel pad driver polls twice a frame (two vertical blanks); the program reads its pressed and repeat words.
        _pad.Poll(first); _pad.Poll(first); _pad.BeginFrame(); _pressed=_pad.FramePressed; _repeat=_pad.FrameRepeat;
        Frames++;
        Overlay.BeginFrame(); Overlay.Buffer=_frameCounter&1;
        try { StepProgram(first,second,samples); }
        finally { _frameCounter++; }
    }

    void StepProgram(ushort first, ushort second, Span<BattlingPadSample> samples)
    {
        if (_menuLoop)
        {
            // 80085908: the outer loop's menu; a started mode leaves it (80092924). Every other frame (the first one on) the fire steps
            // (80085930..80085948); then the loop's draw 80084a64.
            Menu.Frame(MenuPad(first)); MenuEvents();
            if (_finished) return;
            if (Menu.Start!=0) { BeginFromMenu(); return; }
            if ((_frameCounter&1)==0) Overlay.FireStep(ref Match.State.Random);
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
                if (!_finished) Present(false);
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
                else { Menu.Open(); MenuEvents(); _menuLoop=true; Present(false); }
                break;
        }
    }

    /// <summary>The menu's pad words for this frame: port 1 from the pad model (held 80059570, repeat 800594a4, pressed
    /// 8005948c), port 2 empty; a digital pad (type 4) in port 1, none in port 2.</summary>
    BattlingMenuPad MenuPad(ushort held)=>new() { Held0=held,Repeat0=(ushort)_repeat,Pressed0=(ushort)_pressed,StickX0=0x80,StickY0=0x80,StickX1=0x80,StickY1=0x80,Type0=4,Type1=0,Vsync=Frames*2 };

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
        _finished=true;
        // 800851e4: the set unregistered on leaving.
        if (_soundSet!=0) { SoundService!.UnregisterSet(_soundSet); _soundSet=0; }
        if (_loop?.ActiveBattling!=null) _loop.FinishBattling(this,Match.Result);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Match==null || _finished || Driven || GetTree().Paused) return;
        try
        {
            _accumulator+=delta*TickHz;
            while (_accumulator>=1-1e-6 && !_finished) { _accumulator-=1; Step(); }
        }
        catch (Exception error) { _finished=true; _loop?.FieldFailed("Battling failed: "+error); if (_loop==null) throw; }
    }
}
