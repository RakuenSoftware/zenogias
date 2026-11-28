// SPDX-License-Identifier: AGPL-3.0-only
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
/// Arguments: --discs=&lt;disc copy root&gt; --mode=tutorial|practice|menu|menu-exit|rubber [--level=n] [--max-frames=N] [--capture=&lt;prefix&gt;]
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
                "menu" or "menu-exit"=>new BattlingRequest(BattlingLaunch.Menu,BattlingRule.Bout,0,0,0,0),
                "rubber"=>new BattlingRequest(BattlingLaunch.ScriptedBout,BattlingRule.Bout,0,17,0,(byte)level),
                // One round between two computer-driven Gears (the menu's COM VS COM): the knock-out, its replay, the victory text.
                "com"=>new BattlingRequest(BattlingLaunch.Bout,BattlingRule.Bout,0,5,1,2),
                // One round against TIN ROBO at level 0, played as a player plays: a win shows the result table (state 6).
                "result"=>new BattlingRequest(BattlingLaunch.Bout,BattlingRule.Bout,0,28,1,0),
                _=>throw new ArgumentException("--mode is tutorial, practice, menu, menu-exit, rubber, com or result."),
            };
            // The kernel text as a field leaves it resident: the font (directory 1 file 4) and the system text (file 5).
            var text=new FieldTextSource(XenoFont.Load(disc),XenoDisc.Unpack(disc.DirectoryFile(1,5)),static slot => [],static code => 0,FieldTextSource.ButtonMap(disc.Executable()));
            var mode=new BattlingMode { Name="Battling",Driven=true,Text=text }; AddChild(mode);
            mode.Start(BattlingInstallation.For(disc),request,seed);
            if (which=="com") mode.Match.FirstComputer=1;
            GD.Print($"BATTLING_MODES start mode={which} launch={request.Launch} rule={request.Rule} gears={request.PlayerGear}:{request.OpponentGear} program={mode.Match.Program} kind={mode.Match.State.GameKind}");
            var player=new RouteBattlePlayer.BattlingPlayer(menuTutorial:which=="menu",observeOnly:which=="com");
            mode.ScriptedPads=_ => (player.Step(mode.Session),(ushort)0);
            int lessons=0, pauses=0;
            int frames=0, pauseFrames=0;
            while (frames<maxFrames && !mode.Finished)
            {
                bool before=mode.Script.LessonList;
                mode.Step(); frames++;
                if (!before && mode.Script.LessonList) lessons++;
                if (mode.Match.Program==0 && pauses==0 && which=="practice") pauses++;
                if (capture!="" && mode.Match.Program==6 && player.ResultFrames==20)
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
                "tutorial"=>player.SawTutorialList && lessons>=1,
                "practice"=>player.SawMenu,
                "menu"=>player.SawMenu && player.TutorialFromMenu,
                "menu-exit"=>player.SawMenu && !player.TutorialFromMenu,
                "com"=>player.SawReplay && player.SawVictory,
                "result"=>player.SawResult,
                _=>player.SawEvent && match.Result==0x7f,
            };
            GD.Print($"XENO_BATTLING_MODES {(pass?"PASS":"FAIL")} mode={which} finished={mode.Finished} frames={frames} result=0x{match.Result:x2} rounds={match.RoundNumber} hp={match.First.Hp}/{match.Second.Hp} lesson_lists={lessons} event_frames={player.EventFrames} menu={player.SawMenu} tutorial_from_menu={player.TutorialFromMenu}");
            code=pass?0:2;
        }
        catch (Exception error) { GD.PrintErr("BATTLING_MODES error "+error); }
        GetTree().Quit(code);
    }
}
