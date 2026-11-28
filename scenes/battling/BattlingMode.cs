// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;
using Wol.Engine;
using Xeno.Battling;

namespace Xeno;

/// <summary>
/// The Battling program (kernel module 4) as a scene: <see cref="BattlingSession"/> runs the program at its 30 Hz in place
/// of the field, the view presents each frame it draws, and the result byte goes back to the suspended field
/// (TitleLoop.FinishBattling).
/// </summary>
public sealed partial class BattlingMode : Node3D
{
    public const int TickHz=30;
    public BattlingSession Session { get; private set; } = null!;
    public BattlingMatch Match=>Session.Match;
    public BattlingScript Script=>Session.Script;
    public BattlingMenu Menu=>Session.Menu;
    public BattlingOverlay Overlay=>Session.Overlay;
    public BattlingSound? Sounds=>Session.Sounds;
    public BattlingView View { get; private set; } = null!;
    public BattlingScene Scene { get; private set; } = null!;
    public BattlingInstallation Installation { get; private set; } = null!;
    public BattlingRequest Request=>Session.Request;
    /// <summary>Retail main-loop frames run since the program started.</summary>
    public int Frames=>Session.Frames;
    /// <summary>The pad words the next frame uses; null reads the shared input actions (a test may script them).</summary>
    public Func<int,(ushort First,ushort Second)>? ScriptedPads;
    /// <summary>A test steps the frames itself; the physics clock leaves them alone.</summary>
    public bool Driven;
    /// <summary>The program left (state 3 ran).</summary>
    public bool Finished=>_finished;
    double _accumulator;
    bool _finished;
    TitleLoop? _loop;
    /// <summary>The kernel's text renderer source for the program's windows; null leaves the windows unframed (a test without text).</summary>
    public Xeno.Field.IFieldTextSource? Text;
    /// <summary>The one sound service (null: a test without sound). The program registers its set on it (80085448) and
    /// unregisters it on leaving (800851e4).</summary>
    public Xeno.Sound.XenoSound? SoundService;
    /// <summary>The story progress the program's Gear list compares with (kernel u16 8006ef64: variable 0).</summary>
    public ushort Progress;
    uint _soundSet;

    /// <summary>The Battling program of the installed discs: kernel module 4 and its data, read from the disc copy.</summary>
    public static BattlingInstallation Installed(XenogearsAssets assets)=>BattlingInstallation.For(assets.Discs.Disc(1));

    public void Start(BattlingInstallation installation, in BattlingRequest request, uint seed)
    {
        Installation=installation;
        // 80085448: the program's set registered.
        if (SoundService!=null) _soundSet=SoundService.RegisterSet(installation.Program.SoundSet()).Handle;
        Session=new BattlingSession(installation.Program,installation.Content,installation.Terrain,installation.Pictures.Vram,installation.ArenaPalette,Text,SoundService) { Progress=Progress };
        Session.GearsChanged=OpenView; Session.Presented=Present; Session.Left=Finish; Session.FrameGrabber=()=>View?.Grab();
        Session.Start(request,seed);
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

    /// <summary>The view for the match's two Gears (rebuilt when the menu chose others).</summary>
    void OpenView(int palette)
    {
        if (View!=null) { RemoveChild(View); View.QueueFree(); }
        Scene=new BattlingScene(Installation.Terrain,Installation.Arctangent);
        Sync();
        View=new BattlingView { Name="View" }; AddChild(View);
        View.Open(Installation,Scene,Match.First.Gear.Id,Match.Second.Gear.Id,palette);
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
        // The result table (state 6) draws no arena (80085c08 has no 800840cc).
        View.ShowScene(!Session.MenuLoop && !Session.Loading && !Session.WideScreen);
        View.Projection=Match.Program==6?0x400:Match.ProjectionDistance;
        // 80072858: the winner's model alone before a still camera (800725b0: SetGeomScreen(0x400)).
        var result=Match.Program==6?Session.ResultWinner:null;
        if (result!=null)
        {
            Scene.Camera.Eye=default; Scene.Camera.Reference=new(0,0,0x1000);
            var placed=new BattlingVector(0,Session.ResultY,Session.ResultZ);
            if (result==Match.First) Scene.First=placed; else Scene.Second=placed;
        }
        View.ShowOverlay(Session.Overlay,Session.WideScreen?0x280:0x140);
        View.Present(cut);
        if (result!=null) View.ShowResultModel(result==Match.First?0:1,Session.ResultTilt,Session.ResultTurn,Session.ResultY,Session.ResultZ,Session.ResultScale);
    }

    static ushort Pad()=>(ushort)TitleLoop.SourceButtons();

    /// <summary>One retail main-loop frame of the program.</summary>
    public void Step()
    {
        if (_finished) return;
        var (first,second)=ScriptedPads?.Invoke(Frames) ?? (Pad(),(ushort)0);
        Session.Step(first,second);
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
        if (Session==null || _finished || Driven || GetTree().Paused) return;
        try
        {
            _accumulator+=delta*TickHz;
            while (_accumulator>=1-1e-6 && !_finished) { _accumulator-=1; Step(); }
        }
        catch (Exception error) { _finished=true; _loop?.FieldFailed("Battling failed: "+error); if (_loop==null) throw; }
    }
}
