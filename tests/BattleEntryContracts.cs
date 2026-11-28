// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Text.Json;

namespace Xeno.Tests;

/// <summary>Replays the cases tests/validate_battle_entry.py exports from the retail entry routines (--cases=path)
/// against BattleEntryTransition, then checks each routine's frame count, blend and clear colour.</summary>
public partial class BattleEntryContracts : Node
{
    public override void _Ready()
    {
        try
        {
            string? path=null, image=null;
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--cases=",StringComparison.Ordinal)) path=argument[8..];
                if (argument.StartsWith("--image=",StringComparison.Ordinal)) image=argument[8..];
            }
            if (path==null || image==null) throw new ArgumentException("Supply --cases= from tests/validate_battle_entry.py and --image= (disc 1).");
            using var disc=Xeno.Disc.XenoDisc.OpenImage(image);
            // The standard pieces as 800b7424 lays them out (the ratan2 octant and launch vector from the disc).
            Xeno.Combat.BattleEntryCapture Pieces0(uint seed)=>Xeno.Combat.BattleEntryCapture.Initialize(disc,Generator(seed));
            using var document=JsonDocument.Parse(System.IO.File.ReadAllText(path)); var root=document.RootElement;
            int pieces=Pieces(root.GetProperty("standard"),new(BattleEntryMode.Encounter,Pieces0(root.GetProperty("seed").GetUInt32())))
                +Pieces(root.GetProperty("standard"),new(BattleEntryMode.Scripted,Pieces0(root.GetProperty("seed").GetUInt32())))
                +Pieces(root.GetProperty("tiles"),new(BattleEntryMode.Zoom,null))+Pieces(root.GetProperty("still_tiles"),new(BattleEntryMode.Fade,null));
            int corners=Wave(root.GetProperty("spin"),new(BattleEntryMode.Bulge,null))+Wave(root.GetProperty("tumble"),new(BattleEntryMode.Ripple,null));
            // 800b7878 / 801e8590 / 801e91f0 count 56 and 52 frames; 800b7990 clears white, 801e86a8 and 801e9308 black.
            foreach (BattleEntryMode mode in Enum.GetValues<BattleEntryMode>())
            {
                bool standard=mode is BattleEntryMode.Encounter or BattleEntryMode.Scripted; var transition=new BattleEntryTransition(mode,standard?Pieces0(1):null);
                if (transition.Frames!=(standard?86:82) || transition.TriangleCount!=(mode is BattleEntryMode.Zoom or BattleEntryMode.Fade?140:560)) throw new Exception($"Entry {mode} has the wrong extent.");
                if (transition.Blend!=(standard?BattleEntryBlend.Opaque:mode is BattleEntryMode.Zoom or BattleEntryMode.Fade?BattleEntryBlend.Add:BattleEntryBlend.Average)) throw new Exception($"Entry {mode} has the wrong blend.");
                for (int frame=1;frame<=transition.Frames;frame++)
                {
                    transition.Advance();
                    // Each draw buffer's clear colour loses 12 per use, and the buffers alternate.
                    int expected=standard?Math.Max(0,255-12*((frame+1)/2)):0;
                    if (transition.Clear!=expected) throw new Exception($"Entry {mode} clears {transition.Clear} at frame {frame}, not {expected}.");
                }
                if (!transition.Finished) throw new Exception($"Entry {mode} did not finish.");
            }
            try { _=new BattleEntryTransition((BattleEntryMode)6,null); throw new Exception("An unknown entry mode was accepted."); } catch (ArgumentOutOfRangeException) { }
            GD.Print($"XENO_BATTLE_ENTRY_CONTRACTS_PASS pieces={pieces} corners={corners}"); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError("XENO_BATTLE_ENTRY_CONTRACTS_FAIL "+error); GetTree().Quit(1); }
    }
    /// <summary>The campaign's one generator (8003fa38) at the oracle's seed.</summary>
    private static Func<int> Generator(uint seed) { var world=new XenoWorld { RandomSeed=seed }; return world.NextRandom; }
    private static int Pieces(JsonElement cases,BattleEntryTransition transition)
    {
        int compared=0;
        foreach (var sample in cases.EnumerateArray())
        {
            int frame=sample.GetProperty("frame").GetInt32(); while (transition.Frame<frame) transition.Advance();
            int index=0;
            foreach (var retail in sample.GetProperty("pieces").EnumerateArray())
            {
                var piece=transition.PieceAt(index);
                var expected=new BattleEntryTransition.Piece(retail[0].GetInt32(),retail[1].GetInt32(),retail[2].GetInt32(),retail[3].GetInt16(),retail[4].GetInt16(),retail[5].GetInt16(),retail[6].GetByte(),retail[7].GetByte());
                if (piece!=expected) throw new Exception($"Entry {transition.Mode} piece {index} at frame {frame} is {piece}, retail {expected}.");
                index++; compared++;
            }
            if (index!=transition.TriangleCount) throw new Exception("The retail case has another piece count.");
        }
        return compared;
    }
    private static int Wave(JsonElement cases,BattleEntryTransition transition)
    {
        int compared=0;
        foreach (var sample in cases.EnumerateArray())
        {
            int frame=sample.GetProperty("frame").GetInt32(), depth=sample.GetProperty("depth").GetInt32(); while (transition.Frame<frame) transition.Advance();
            var corners=sample.GetProperty("corners"); var shades=sample.GetProperty("shades");
            if (corners.GetArrayLength()!=transition.TriangleCount*3 || shades.GetArrayLength()!=transition.TriangleCount*3) throw new Exception("The retail case has another corner count.");
            for (int triangle=0;triangle<transition.TriangleCount;triangle++)
            {
                int sum=0;
                for (int corner=triangle*3;corner<triangle*3+3;corner++)
                {
                    var retail=corners[corner]; int z=depth+retail[2].GetInt32(); sum+=z;
                    if (transition.Shade[corner]!=shades[corner].GetByte()) throw new Exception($"Entry {transition.Mode} corner {corner} at frame {frame} is shaded {transition.Shade[corner]}, retail {shades[corner].GetByte()}.");
                    // The routine projects through 512 about 160,112; a depth of 256 or less saturates the divide.
                    if (z*2>512)
                    {
                        float x=Math.Clamp(160+retail[0].GetInt32()*512f/z,-1024,1023), y=Math.Clamp(112+retail[1].GetInt32()*512f/z,-1024,1023);
                        if (Math.Abs(transition.X[corner]-x)>.001f || Math.Abs(transition.Y[corner]-y)>.001f) throw new Exception($"Entry {transition.Mode} corner {corner} at frame {frame} projects to {transition.X[corner]},{transition.Y[corner]}, retail {x},{y}.");
                    }
                    else if (transition.Drawn[triangle]) throw new Exception($"Entry {transition.Mode} draws triangle {triangle} at frame {frame} behind the projection limit.");
                    compared++;
                }
                if (transition.Depth[triangle]!=sum) throw new Exception($"Entry {transition.Mode} triangle {triangle} at frame {frame} has depth {transition.Depth[triangle]}, retail {sum}.");
            }
        }
        return compared;
    }
}
