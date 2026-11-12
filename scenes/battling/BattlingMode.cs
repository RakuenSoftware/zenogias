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
    /// <summary>The kernel pad driver's words for this frame (8005948c pressed, 800594a4 repeat), from the one pad model.</summary>
    readonly Xeno.FieldInputState _pad=new();
    int _pressed, _repeat;

    /// <summary>
    /// The launch set-up 80085654..800857f4. 800928c4 and the arena colour index start at 0; launch 1 opens the
    /// program's own menu (program state 0, the launch byte kept). Launch 2 sets 800928c4 = 1 (the scripted bout) and
    /// clears the tether 80092884. Otherwise level 80099d98 and round wins 80099d9f come from the request, the launch
    /// byte is cleared and player 1 is not computer-driven; rule 0: player 2 computer-driven, program state 1, game kind
    /// 1 (and the STIER arena colour); rule 1 (practice): player 2 computer-driven, state 1, kind 4; rule 2 (tutorial):
    /// player 2 not computer-driven, state 7, kind 5 and the tutorial start 800719f0. Then both Gears load
    /// (8008509c) and the first round starts (80085ae8, which leaves the program state alone).
    /// </summary>
    public void Start(BattlingInstallation installation, in BattlingRequest request, uint seed)
    {
        if (request.Launch==BattlingLaunch.Menu) throw new NotSupportedException("The Battling program's own menu (launch 1, program state 0 at 80081d2c) is not ported yet.");
        if ((byte)request.Rule>2) throw new NotSupportedException($"Battling rule {(int)request.Rule} selects no mode (800856f8 falls through).");
        Request=request;
        Installation=installation;
        Match=new BattlingMatch(installation.Content,Installation.Terrain,request.PlayerGear,request.OpponentGear,seed) { Rounds=request.Rounds,Level=request.Level };
        Script=new BattlingScript(installation.Program,Match); Script.ProgramStart();
        Match.Sequence=()=>Script.EventFrame(Match,_pressed);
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
        Match.StartRound();
        Match.Program=program; Match.State.ProgramState=program;
        Match.Traverse();
        Scene=new BattlingScene(Installation.Terrain,Installation.Arctangent);
        Sync();
        View=new BattlingView { Name="View" }; AddChild(View);
        View.Open(Installation,Scene,request.PlayerGear,request.OpponentGear,Installation.ArenaPalette((int)request.Rule,request.OpponentGear));
        Present(true);
    }

    public override void _Ready()
    {
        _loop=GetNodeOrNull<TitleLoop>("/root/TitleLoop");
        if (_loop?.ActiveBattling is { } request)
        {
            try { Text=_loop.BattlingText; Start(Installed(GetNode<XenogearsAssets>("/root/XenogearsAssets")),request,(uint)(_loop.Campaign?.RandomSeed??0)); }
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
        View.ShowGauges(Match.First,Match.Second);
        View.ShowAnnouncement(Match.Announcement is { } line?BattlingAnnouncements.Text(line,Match.RoundNumber):null);
        View.ShowText("battling_message",Script.Window.Shown().Trim().Length>0?Script.Window:null);
        View.ShowText("battling_lessons",Script.LessonList?Script.List:null);
        View.Present(cut);
        Match.State.ClearEvents();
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
        // 80085b98: the message window's renderer runs every main-loop frame.
        if (Text!=null) Script.Window.Frame(Text);
        switch (Match.Program)
        {
            case 1:
                Match.Frame(samples);
                if (Script.ProgramRequest==BattlingScriptRequests.Leave) { Match.Program=3; break; }
                Present(false);
                break;
            case 7:
                // 80085c18: the tutorial frame 80071ad0, then the draw; a script's leave request (op 1e) ends it.
                if (Text==null) throw new InvalidOperationException("The Battling tutorial needs the kernel text source.");
                Match.State.FrameCounter++;
                Script.TutorialFrame(Match,samples,_pressed,_repeat,Text);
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
                Finish();
                break;
        }
    }

    /// <summary>80085d70: with no round count every round is followed by another; a player who reached the round wins
    /// ends the bout: the program leaves at once when that player is computer-driven, else shows the result table.</summary>
    void Between()
    {
        int rounds=Match.Rounds;
        if (rounds!=0 && Match.FirstWins==rounds) { Match.Program=Match.FirstComputer!=0?3:6; return; }
        if (rounds!=0 && Match.SecondWins==rounds) { Match.Program=Match.SecondComputer!=0?3:6; return; }
        // 80085dd4: program state 1, then the round start 80085ae8.
        Match.StartRound(); Match.Program=1; Match.State.ProgramState=1; Match.Traverse(); Present(true);
    }

    void Finish()
    {
        _finished=true;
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
