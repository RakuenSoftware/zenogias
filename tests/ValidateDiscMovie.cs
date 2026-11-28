// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// A disc field's movie through the field movie loop: the disc path enters field --field=N (default 41, whose startup
/// requests movie file 6 with fe 60) and runs at 30 Hz in real time until --movies=K movie loops have ended or
/// --seconds=S pass. The movie plays through the one movie player (XenoMoviePlayer) and the one sound service.
/// Args: --disc-root=PATH --field=N --movies=K --seconds=S [--skip=fe50,fe52,...]: opcodes another lane implements
/// that the field needs before its movie are skipped by their length (analysis only, reported as DISC_MOVIE skipped).
/// </summary>
public partial class ValidateDiscMovie : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int field = 41, movies = 1; double seconds = 90;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
                if (arg.StartsWith("--movies=", StringComparison.Ordinal)) movies = int.Parse(arg[9..]);
                if (arg.StartsWith("--seconds=", StringComparison.Ordinal)) seconds = double.Parse(arg[10..], System.Globalization.CultureInfo.InvariantCulture);
            }
            var skipped = new System.Collections.Generic.SortedDictionary<string, int>();
            foreach (string arg in OS.GetCmdlineUserArgs())
                if (arg.StartsWith("--skip=", StringComparison.Ordinal))
                {
                    var names = arg[7..].Split(',');
                    DiscFieldView.InterpreterCreated = vm =>
                    {
                        foreach (var info in FieldOpcodes.All)
                            if (Array.IndexOf(names, info.Name) >= 0 && !vm.IsImplemented(info.Code))
                            {
                                string name = info.Name;
                                vm.Register(info.Code, machine => { skipped[name] = skipped.GetValueOrDefault(name) + 1; machine.Advance(FieldOpcodes.Decode(machine.Code, machine.Entity.Pc).Length); });
                            }
                    };
                }
            var loop = GetNode<TitleLoop>("/root/TitleLoop");
            loop.ChangeField(field);
            ulong start = Time.GetTicksMsec(); int ended = 0; bool running = false; long lastFrame = -1;
            while ((Time.GetTicksMsec() - start) / 1000.0 < seconds)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (loop.Failure != "") { GD.Print("DISC_MOVIE stop field=" + loop.FieldId + " reason=" + loop.Failure.Split('\n')[0]); break; }
                if (!IsInstanceValid(loop.DiscField) || loop.DiscField!.Movies == null) continue;
                var view = loop.DiscField; var movie = view.State.ScriptMovie;
                if (view.Movies.Running && !running) { running = true; GD.Print($"DISC_MOVIE loop field={view.FieldId} file={movie.File + 2} state={movie.State} t={(Time.GetTicksMsec() - start) / 1000.0:0.0}s"); }
                if (running && movie.Frame / 75 != lastFrame / 75) { lastFrame = movie.Frame; GD.Print($"DISC_MOVIE frame={movie.Frame} t={(Time.GetTicksMsec() - start) / 1000.0:0.0}s executed={view.Interpreter.Executed}"); }
                if (!view.Movies.Running && running)
                {
                    running = false; ended++;
                    GD.Print($"DISC_MOVIE ended field={view.FieldId} movie_frame={movie.Frame} state={movie.State} request={movie.Request} cues={movie.CueList} t={(Time.GetTicksMsec() - start) / 1000.0:0.0}s");
                    if (ended >= movies) { code = 0; break; }
                }
            }
            if (ended < movies) GD.Print($"DISC_MOVIE incomplete ended={ended}");
            if (skipped.Count > 0) GD.Print("DISC_MOVIE skipped (analysis only): " + string.Join(" ", System.Linq.Enumerable.Select(skipped, kv => $"{kv.Key}x{kv.Value}")));
            // Let the script continue past its wait (fe 61) for a few frames.
            for (int i = 0; i < 20 && code == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (IsInstanceValid(loop.DiscField)) GD.Print($"DISC_MOVIE after started={loop.DiscField!.State.ScriptMovie.Started} executed={loop.DiscField.Interpreter.Executed} failure={(loop.Failure == "" ? "none" : loop.Failure.Split('\n')[0])}");
        }
        catch (Exception error) { GD.PrintErr("DISC_MOVIE error " + error); }
        GetTree().Quit(code);
    }
}
