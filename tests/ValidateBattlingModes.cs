using System;
using System.Linq;
using Godot;
using Xeno.Battling;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// Rendered check of the Battling program's modes other than the plain bout, each launched as a field's fe bf launches it
/// and played at the pad until the program leaves for the field:
/// tutorial (fe bf 0 2 0 28 0 0, fields 221 / 222 / 223): circle through the intro lesson's messages, then on the lesson list
/// down to the last line (the lesson that leaves) and circle through it;
/// practice (0 1 0 28 0 0): fight a while, then start opens the practice pause menu, down to EXIT PRACTICE MODE, circle;
/// menu (1 0 0 0 0 0, fields 222 / 728): the program's own menu; up to EXIT, circle;
/// rubber (2 0 0 17 0 n, fields 223 / 728): the scripted bout against GANADOR, fought like ValidateBattlingBout until the
/// event script plays out (player 1's Gear self-destructs, result 0x7f).
/// Nothing is injected: every change comes from the program's own rules and the pad.
/// Arguments: --discs=&lt;disc copy root&gt; --mode=tutorial|practice|menu|rubber [--level=n] [--max-frames=N] [--capture=&lt;prefix&gt;]
/// [--capture-every=N] [--seed=hex].
/// </summary>
public partial class ValidateBattlingModes : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        int code=1;
        try
        {
            string directory="", capture="", which="tutorial"; int maxFrames=20000, every=0, level=0; uint seed=0x1234;
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--discs=")) directory=argument[8..];
                else if (argument.StartsWith("--capture=")) capture=argument[10..];
                else if (argument.StartsWith("--capture-every=")) every=int.Parse(argument[16..]);
                else if (argument.StartsWith("--mode=")) which=argument[7..];
                else if (argument.StartsWith("--level=")) level=int.Parse(argument[8..]);
                else if (argument.StartsWith("--max-frames=")) maxFrames=int.Parse(argument[13..]);
                else if (argument.StartsWith("--seed=")) seed=Convert.ToUInt32(argument[7..],16);
            }
            if (directory=="") throw new ArgumentException("--discs=<disc copy root> is required.");
            using var discs=XenoDiscSet.Open(directory); var disc=discs.Disc(1);
            var request=which switch
            {
                "tutorial"=>new BattlingRequest(BattlingLaunch.Bout,BattlingRule.Tutorial,0,28,0,0),
                "practice"=>new BattlingRequest(BattlingLaunch.Bout,BattlingRule.Practice,0,28,0,0),
                "menu"=>new BattlingRequest(BattlingLaunch.Menu,BattlingRule.Bout,0,0,0,0),
                "rubber"=>new BattlingRequest(BattlingLaunch.ScriptedBout,BattlingRule.Bout,0,17,0,(byte)level),
                // One round between two computer-driven Gears (the menu's COM VS COM): the knock-out, its replay, the victory text.
                "com"=>new BattlingRequest(BattlingLaunch.Bout,BattlingRule.Bout,0,5,1,2),
                // One round against TIN ROBO at level 0, played as a player plays: a win shows the result table (state 6).
                "result"=>new BattlingRequest(BattlingLaunch.Bout,BattlingRule.Bout,0,28,1,0),
                _=>throw new ArgumentException("--mode is tutorial, practice, menu, rubber, com or result."),
            };
            // The kernel text as a field leaves it resident: the font (directory 1 file 4) and the system text (file 5).
            var text=new FieldTextSource(XenoFont.Load(disc),XenoDisc.Unpack(disc.DirectoryFile(1,5)),static slot => [],static code => 0,FieldTextSource.ButtonMap(disc.Executable()));
            var mode=new BattlingMode { Name="Battling",Driven=true,Text=text }; AddChild(mode);
            mode.Start(BattlingInstallation.For(disc),request,seed);
            if (which=="com") mode.Match.FirstComputer=1;
            bool sawReplay=false, sawVictory=false, sawResult=false; int resultFrames=0;
            GD.Print($"BATTLING_MODES start mode={which} launch={request.Launch} rule={request.Rule} gears={request.PlayerGear}:{request.OpponentGear} program={mode.Match.Program} kind={mode.Match.State.GameKind}");
            ushort[] directions=[0x1000,0x2000,0x4000,0x8000,0x3000,0x6000,0xc000,0x9000];
            int direction=0, trial=0, trialStart=0, best=int.MaxValue; bool settled=false;
            int lessons=0, eventFrames=0, pauses=0; bool sawList=false, sawEvent=false, sawMenu=false, tutorialFromMenu=false;
            ushort Fight(BattlingMatch match, int frame)
            {
                int distance=match.State.DistanceXZ;
                if (distance>0x1c0)
                {
                    if (!settled && frame-trialStart>=20)
                    {
                        if (distance<best) { best=distance; direction=trial; }
                        trial++; trialStart=frame;
                        if (trial==directions.Length) { settled=true; trial=direction; }
                    }
                    if (settled && frame%240==0) { settled=false; trial=0; trialStart=frame; best=int.MaxValue; }
                    return directions[settled?direction:trial];
                }
                int phase=frame%12;
                return phase is 0 or 4?(ushort)0x10:phase==8?(ushort)0x20:(ushort)0;
            }
            int menuStep=0, stepFrame=0;
            // A press is a one-frame hold followed by a release frame (the kernel's pressed word is the edge).
            ushort Tap(int frame, ushort button)=>frame%4==0?button:(ushort)0;
            mode.ScriptedPads=frame =>
            {
                var match=mode.Match; var script=mode.Script; var menu=mode.Menu;
                switch (which)
                {
                    case "tutorial":
                        if (match.Program!=7) return (Tap(frame,0x20),0);
                        if (script.LessonList)
                        {
                            sawList=true;
                            // The lesson list: down to the last line (7), then circle.
                            if (script.LessonCursor!=7) return (Tap(frame,0x4000),0);
                            return (Tap(frame,0x20),0);
                        }
                        return (Tap(frame,0x20),0);
                    case "practice":
                        if (match.Program==1)
                        {
                            if (frame<900) return (Fight(match,frame),0);
                            return (Tap(frame,0x800),0);
                        }
                        if (match.Program==0)
                        {
                            sawMenu=true;
                            // The practice pause (record 7): down to EXIT PRACTICE MODE (3), circle.
                            if (menu.Current==BattlingMenu.PracticeMenu && menu.Menus[menu.Current].Cursor!=3) return (Tap(frame,0x4000),0);
                            return (Tap(frame,0x20),0);
                        }
                        return (Tap(frame,0x20),0);
                    case "menu":
                        if (match.Program==7)
                        {
                            // TUTORIAL from the menu: the lesson list's last line leaves back to the menu.
                            tutorialFromMenu=true;
                            if (script.LessonList && script.LessonCursor!=7) return (Tap(frame,0x4000),0);
                            return (Tap(frame,0x20),0);
                        }
                        if (menu.Current==BattlingMenu.Main)
                        {
                            sawMenu=true;
                            // The main record: first TUTORIAL (3), after it EXIT (4); circle.
                            int goal=tutorialFromMenu?4:3;
                            if (menu.Menus[menu.Current].Cursor!=goal) return (Tap(frame,0x4000),0);
                            return (Tap(frame,0x20),0);
                        }
                        return (Tap(frame,0x20),0);
                    case "result":
                        if (match.Program==6) { sawResult=true; return (resultFrames++>40?Tap(frame,0x20):(ushort)0,0); }
                        if (match.Program==1) return (Fight(match,frame),0);
                        return (0,0);
                    case "com":
                        if (match.Program==4) sawReplay=true;
                        if (match.Program==8) sawVictory=true;
                        return (0,0);
                    default:
                        if (match.State.EventRunning!=0) { sawEvent=true; eventFrames++; return (Tap(frame,0x20),0); }
                        if (match.Program==1) return (Fight(match,frame),0);
                        return (Tap(frame,0x20),0);
                }
            };
            int frames=0, pauseFrames=0;
            while (frames<maxFrames && !mode.Finished)
            {
                bool before=mode.Script.LessonList;
                mode.Step(); frames++;
                if (!before && mode.Script.LessonList) lessons++;
                if (mode.Match.Program==0 && pauses==0 && which=="practice") pauses++;
                if (capture!="" && mode.Match.Program==6 && resultFrames==20)
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using var result=GetViewport().GetTexture().GetImage(); result.SavePng($"{capture}-{which}-result.png");
                }
                // The pause menu's frames (its captured backdrop): the third one saved once.
                if (capture!="" && mode.Match.Program==0 && ++pauseFrames==3)
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using var paused=GetViewport().GetTexture().GetImage(); paused.SavePng($"{capture}-{which}-pause.png");
                }
                if (capture!="" && every>0 && frames%every==0)
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using var image=GetViewport().GetTexture().GetImage(); image.SavePng($"{capture}-{which}-{frames:D6}.png");
                    var m=mode.Match;
                    GD.Print($"BATTLING_MODES frame={frames} program={m.Program} list={mode.Script.LessonList} menu={mode.Menu.Current} event={m.State.EventRunning} phase={m.State.EventPhase} hp={m.First.Hp}/{m.Second.Hp} message=0x{mode.Script.Message:x2} text=\"{mode.Script.Window.Shown().Replace('\n',' ').Trim()}\"");
                }
                else if (frames%200==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            var match=mode.Match;
            bool pass=mode.Finished && which switch
            {
                "tutorial"=>sawList && lessons>=1,
                "practice"=>sawMenu,
                "menu"=>sawMenu && tutorialFromMenu,
                "com"=>sawReplay && sawVictory,
                "result"=>sawResult,
                _=>sawEvent && match.Result==0x7f,
            };
            GD.Print($"XENO_BATTLING_MODES {(pass?"PASS":"FAIL")} mode={which} finished={mode.Finished} frames={frames} result=0x{match.Result:x2} rounds={match.RoundNumber} hp={match.First.Hp}/{match.Second.Hp} lesson_lists={lessons} event_frames={eventFrames} menu={sawMenu} tutorial_from_menu={tutorialFromMenu}");
            code=pass?0:2;
        }
        catch (Exception error) { GD.PrintErr("BATTLING_MODES error "+error); }
        GetTree().Quit(code);
    }
}
