// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;
using Xeno.Battling;

namespace Xeno.Tests;

/// <summary>
/// Rendered check of a whole field bout through the Battling mode: the request a field's fe bf makes (default: field
/// 221's first registered bout, WELTALL vs STIER, three round wins, level 1), player 2 the ported computer opponent,
/// player 1 driven like a player at the pad: it tries a stick direction for a while and keeps the one that closes the
/// distance it sees, and at close range presses the attack buttons in strings. Runs until the program leaves and prints
/// the result byte, the round wins and frames; captures the fight at --capture-every frames.
/// Arguments: --discs=&lt;disc copy root (disc1/, disc2/)&gt; [--player=0] [--opponent=5] [--rounds=3] [--level=1] [--seed=hex]
/// [--max-frames=20000] [--capture=&lt;prefix&gt;] [--capture-every=600] [--require-win].
/// </summary>
public partial class ValidateBattlingBout : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        try
        {
            string directory="", capture=""; int player=0, opponent=5, rounds=3, level=1, maxFrames=20000, every=600; uint seed=0x1234; bool requireWin=false;
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--discs=")) directory=argument[8..];
                else if (argument.StartsWith("--capture=")) capture=argument[10..];
                else if (argument.StartsWith("--capture-every=")) every=int.Parse(argument[16..]);
                else if (argument.StartsWith("--player=")) player=int.Parse(argument[9..]);
                else if (argument.StartsWith("--opponent=")) opponent=int.Parse(argument[11..]);
                else if (argument.StartsWith("--rounds=")) rounds=int.Parse(argument[9..]);
                else if (argument.StartsWith("--level=")) level=int.Parse(argument[8..]);
                else if (argument.StartsWith("--max-frames=")) maxFrames=int.Parse(argument[13..]);
                else if (argument.StartsWith("--seed=")) seed=Convert.ToUInt32(argument[7..],16);
                else if (argument=="--require-win") requireWin=true;
            }
            if (directory=="") throw new ArgumentException("--discs=<disc copy root> is required.");
            using var discs=Xeno.Disc.XenoDiscSet.Open(directory);
            var mode=new BattlingMode { Name="Battling",Driven=true }; AddChild(mode);
            mode.Start(BattlingInstallation.For(discs.Disc(1)),new BattlingRequest(BattlingLaunch.Bout,BattlingRule.Bout,(byte)player,(byte)opponent,(byte)rounds,(byte)level),seed);
            var match=mode.Match;
            var padPlayer=new RouteBattlePlayer.BattlingPlayer(); int hitsGiven=0, hitsTaken=0;
            mode.ScriptedPads=_ => (padPlayer.Step(mode.Session),(ushort)0);
            int frames=0; short firstHp=match.First.Hp, secondHp=match.Second.Hp;
            while (frames<maxFrames && match.Program!=3 && !IsQueuedForDeletion())
            {
                short before0=match.Second.HitsTaken, before1=match.First.HitsTaken;
                mode.Step(); frames++;
                if (match.Second.HitsTaken!=before0) hitsGiven++;
                if (match.First.HitsTaken!=before1) hitsTaken++;
                if (capture!="" && every>0 && frames%every==0)
                {
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using var image=GetViewport().GetTexture().GetImage(); image.SavePng($"{capture}-{frames:D6}.png");
                    GD.Print($"BATTLING_BOUT_FRAME frame={frames} program={match.Program} round={match.RoundNumber} wins={match.FirstWins}:{match.SecondWins} hp={match.First.Hp}/{match.Second.Hp} distance={match.State.DistanceXZ}");
                }
                else if (frames%200==0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            }
            // The program leaves through state 3 one frame later.
            mode.Step();
            bool passed=match.Program==3 && (!requireWin || match.Result==1);
            GD.Print($"XENO_BATTLING_BOUT {(passed?"PASS":match.Program==3?"FAIL":"INCOMPLETE")} frames={frames} rounds={match.RoundNumber} wins={match.FirstWins}:{match.SecondWins} draws={match.Draws} result=0x{match.Result:x2} hits_given={hitsGiven} hits_taken={hitsTaken} attack_strings={padPlayer.AttackStrings} require_win={requireWin} seed=0x{match.State.Random.Seed:x8}");
            GetTree().Quit(passed?0:2);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
