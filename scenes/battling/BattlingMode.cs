using System;
using System.IO;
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
    static BattlingContent? _content; static string? _contentDirectory;

    /// <summary>The installed Battling directory: the folder of the resolved `battling/catalog.json`.</summary>
    public static string Directory(XenogearsAssets assets)
    {
        if (!assets.ResolvedAssets.TryGetValue("battling/catalog.json",out string? catalog)) throw new InvalidOperationException("The installation has no Battling content (battling/catalog.json).");
        return catalog.GetBaseDir();
    }

    public static BattlingContent Content(string directory)
    {
        if (_content!=null && _contentDirectory==directory) return _content;
        _content=new BattlingContent(path=>Godot.FileAccess.GetFileAsBytes(directory+"/"+path) is { Length: >0 } bytes?bytes:throw new FileNotFoundException("Missing installed Battling file: "+path));
        _contentDirectory=directory; return _content;
    }

    /// <summary>80085654..800857dc for launch 0 and rule 0: game kind 1, player 2 computer-driven at the request's level,
    /// the bout decided at the request's round wins; then the first round (80085ae8).</summary>
    public void Start(string directory, in BattlingRequest request, uint seed)
    {
        if (request.Launch!=BattlingLaunch.Bout || request.Rule!=BattlingRule.Bout) throw new NotSupportedException($"Battling launch {request.Launch} rule {request.Rule} is not ported (milestone 7).");
        Request=request;
        Installation=new BattlingInstallation(directory);
        var content=Content(directory);
        Match=new BattlingMatch(content,Installation.Terrain,request.PlayerGear,request.OpponentGear,seed) { FirstComputer=0,SecondComputer=1,Rounds=request.Rounds,Level=request.Level };
        Match.State.GameKind=1;
        Match.StartRound();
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
            try { Start(Directory(GetNode<XenogearsAssets>("/root/XenogearsAssets")),request,(uint)(_loop.Campaign?.RandomSeed??0)); }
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
        View.Present(cut);
        Match.State.ClearEvents();
    }

    static ushort Pad()=>(ushort)TitleLoop.BattlingButtons();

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
        Frames++;
        switch (Match.Program)
        {
            case 1:
                Match.Frame(samples);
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
        Match.StartRound(); Match.Traverse(); Present(true);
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
