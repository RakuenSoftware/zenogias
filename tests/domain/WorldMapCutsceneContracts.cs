using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Xeno.Tests.Domain;

/// <summary>The typed cutscene modes (runtime/worldmap/WorldMapCutscene.cs) against the retail program run by
/// tests/validate_worldmap_cutscenes.py --export-cases: per mode and pad script the set-up's task list, then every frame
/// every task slot's whole 0x80-byte record and the program's shared words (angles, camera record, up vector, focus, target,
/// distance, fader step and blend, fading, frame hook, draw clock, loop enabled, exit code), then the free routine's
/// destination. The program is the installed disc's.</summary>
internal static class WorldMapCutsceneContracts
{
    public static void Run(string path, string discs)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        using var set = Xeno.Disc.XenoDiscSet.Open(discs);
        var program = WorldMapProgram.Load(set.Disc(1));
        int cases = 0, frames = 0, slots = 0; var modes = new System.Collections.Generic.SortedSet<int>();
        foreach (var expected in document.RootElement.EnumerateArray())
        {
            int mode = expected.GetProperty("mode").GetInt32(); string script = expected.GetProperty("script").GetString()!;
            var map = WorldMapCutscene.Start(program, mode);
            if (map.Routines.Update != expected.GetProperty("setup").GetUInt32() || map.Routines.Free != expected.GetProperty("free").GetUInt32()) throw new Exception($"Mode {mode}: routines {map.Routines.Update:x8}/{map.Routines.Free:x8} differ from the oracle's.");
            var registered = map.Tasks.Where(slot => slot.Update != 0).Select(slot => (slot.Init, slot.Update)).ToArray();
            var tasks = expected.GetProperty("tasks").EnumerateArray().Select(pair => (pair[0].GetUInt32(), pair[1].GetUInt32())).ToArray();
            if (!registered.SequenceEqual(tasks)) throw new Exception($"Mode {mode}: tasks {string.Join(' ', registered.Select(t => $"{t.Init:x8}/{t.Update:x8}"))} differ from the set-up's.");
            int frame = 0;
            foreach (var row in expected.GetProperty("frames").EnumerateArray())
            {
                map.Advance(row.GetProperty("held").GetInt32(), row.GetProperty("pressed").GetInt32());
                string where = $"mode {mode} script {script} frame {frame}";
                var records = row.GetProperty("slots").EnumerateArray().Select(slot => Convert.FromHexString(slot.GetString()!)).ToArray();
                for (int slot = 0; slot < records.Length; slot++)
                {
                    var mine = map.Tasks[slot].Record;
                    for (int offset = 0; offset < 0x80; offset++)
                        if (mine[offset] != records[slot][offset]) throw new Exception($"{where}: task slot {slot} ({map.Tasks[slot].Init:x8}/{map.Tasks[slot].Update:x8}) byte +{offset:x2} is {mine[offset]:x2}, retail {records[slot][offset]:x2}.");
                    slots++;
                }
                if (map.Tasks[records.Length].Update != 0) throw new Exception($"{where}: slot {records.Length} holds a task retail does not.");
                var words = row.GetProperty("words");
                void Check(string name, int[] mine)
                {
                    var retail = words.GetProperty(name).EnumerateArray().Select(value => value.GetInt32()).ToArray();
                    if (!mine.SequenceEqual(retail)) throw new Exception($"{where}: {name} [{string.Join(',', mine)}], retail [{string.Join(',', retail)}].");
                }
                void One(string name, int mine) { int retail = (int)words.GetProperty(name).GetInt64(); if (mine != retail) throw new Exception($"{where}: {name} {mine}, retail {retail}."); }
                Check("angles", [map.Pitch, map.Yaw, map.Roll]); Check("camera", map.Camera.Select(value => (int)value).ToArray()); Check("up", map.Up);
                Check("focus", map.Focus); Check("target", map.Target);
                One("distance", map.Distance); One("fade_step", map.FadeStep); One("fade_colour", map.FadeBlend); One("fading", map.Fading);
                if ((uint)map.Hook != words.GetProperty("hook").GetUInt32()) throw new Exception($"{where}: hook {map.Hook:x8}.");
                One("clock", map.Clock); One("enabled", map.Enabled); One("exit_code", map.ExitCode);
                frame++; frames++;
            }
            if (!map.Ended) throw new Exception($"Mode {mode} script {script}: the loop did not end where retail's did.");
            var exit = map.Leave(); var retailExit = expected.GetProperty("exit");
            if (exit.Field != retailExit.GetProperty("field").GetInt32() || exit.Heading != retailExit.GetProperty("heading").GetInt32() || exit.Entry != retailExit.GetProperty("entry").GetInt32() || exit.Keep != (retailExit.GetProperty("keep").GetInt32() != 0))
                throw new Exception($"Mode {mode} script {script}: exit {exit} differs from retail {retailExit}.");
            cases++; modes.Add(mode);
        }
        Console.WriteLine($"XENO_WORLDMAP_CUTSCENE_CONTRACT_PASS cases={cases} frames={frames} task_records={slots} modes={string.Join(',', modes)}");
    }
}
