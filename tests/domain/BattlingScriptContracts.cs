// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>Replays tests/validate_battling_script.py: the script machine 8007107c on random scripts of its own opcodes,
/// written at the program's script area 80090f38 in both machines, from the retail match state after a round init with
/// randomised fighters. After every step the whole match state (the lockstep oracle's names) and the machine's globals
/// must equal retail's; the kernel window's confirm, the program-state request (op 1e) and the sound stop (16 00) are
/// compared with the calls retail made.</summary>
public static class BattlingScriptContracts
{
    public static void Run(string file, string discRoot)
    {
        using var discs=Xeno.Disc.XenoDiscSet.Open(discRoot);
        var program=new BattlingProgram(discs.Disc(1)); var content=new BattlingContent(program);
        using var fixture=JsonDocument.Parse(File.ReadAllBytes(file)); var root=fixture.RootElement;
        if (root.GetProperty("schema").GetInt32()!=1) throw new Exception("Unsupported Battling script cases.");
        var cells=root.GetProperty("terrain").EnumerateArray().Select(static value => value.GetUInt32()).ToArray();
        var terrain=new BattlingTerrain(cells);
        int cases=0, steps=0, values=0; var ops=new System.Collections.Generic.HashSet<int>();
        foreach (var item in root.GetProperty("cases").EnumerateArray())
        {
            var gears=item.GetProperty("gears"); var names=item.GetProperty("names");
            var match=new BattlingMatch(content,terrain,gears[0].GetInt32(),gears[1].GetInt32(),0);
            var all=BattlingMatchContracts.Accessors(match); var accessors=new BattlingMatchContracts.Accessor[names.GetArrayLength()];
            for (int index=0;index<accessors.Length;index++) if (!all.TryGetValue(names[index].GetString()!,out accessors[index]!)) throw new Exception("The script contract does not model "+names[index].GetString()+".");
            var expected=item.GetProperty("before").EnumerateArray().Select(static value => value.GetInt64()).ToArray();
            for (int index=0;index<accessors.Length;index++) accessors[index].Set(match,expected[index]);
            var bytes=item.GetProperty("script").EnumerateArray().Select(static value => (byte)value.GetInt32()).ToArray();
            int area=(int)(0x80090f38-BattlingProgram.Base);
            Array.Clear(program.Image,area,0x124); bytes.CopyTo(program.Image,area);
            var script=new BattlingScript(program,match);
            var vm=item.GetProperty("vm");
            script.Pc=vm.GetProperty("pc").GetUInt32(); script.Counter=vm.GetProperty("counter").GetInt32(); script.Actor=vm.GetProperty("actor").GetInt32();
            script.Message=vm.GetProperty("message").GetInt32(); script.WindowGoalX=vm.GetProperty("goal_x").GetInt32(); script.WindowGoalY=vm.GetProperty("goal_y").GetInt32();
            script.WindowX=vm.GetProperty("current_x").GetInt32(); script.WindowY=vm.GetProperty("current_y").GetInt32(); script.WindowMoving=vm.GetProperty("moving").GetInt32()!=0;
            script.CameraMode=vm.GetProperty("camera_mode").GetInt32(); script.EventState=vm.GetProperty("event").GetInt32(); script.HeatPin=(short)vm.GetProperty("pin").GetInt32();
            int stepIndex=0;
            foreach (var step in item.GetProperty("steps").EnumerateArray())
            {
                int stop=step.GetProperty("stop").GetInt32();
                // 80033cd0 at its interface: the stop reason while stopped (+0x10 bit 8), cleared by a confirm.
                script.Window.Flags=(ushort)(stop!=0?script.Window.Flags|8:script.Window.Flags&~8); script.Window.Stop=(byte)stop;
                // The timed-close bit 0x200 marks the step: only a confirm (800345e0) clears it here.
                script.Window.Flags|=0x200;
                script.ProgramRequest=-1; match.State.ClearEvents();
                ops.Add(program.Image[(int)(script.Pc-BattlingProgram.Base)]);
                script.Step(match,step.GetProperty("pressed").GetInt32());
                string at=$"case {cases} step {stepIndex}";
                var calls=step.GetProperty("calls").EnumerateArray().Select(static call => call[0].GetUInt32()).ToList();
                bool confirmed=calls.Contains(0x800345e0u), left=step.GetProperty("calls").EnumerateArray().Any(static call => call[0].GetUInt32()==0x80083c0c && call[1].GetInt32()==3), stopped=calls.Contains(0x80039ff8u);
                bool portConfirmed=(script.Window.Flags&0x200)==0;
                if (confirmed!=portConfirmed) throw new Exception($"Battling script {at}: retail confirmed the window {confirmed}, the port {portConfirmed}.");
                if (left!=(script.ProgramRequest==3)) throw new Exception($"Battling script {at}: retail requested state 3 {left}, the port {script.ProgramRequest}.");
                bool portStopped=false; for (int index=0;index<match.State.EventCount;index++) if (match.State.Events[index].Kind==BattlingPresentationKind.StopSounds) portStopped=true;
                if (stopped!=portStopped) throw new Exception($"Battling script {at}: retail stopped the sounds {stopped}, the port {portStopped}.");
                var g=step.GetProperty("globals");
                void Same(string name, long port) { long retail=g.GetProperty(name).GetInt64(); values++; if (retail!=port) throw new Exception($"Battling script {at}: {name} retail {retail}, port {port}."); }
                Same("pc",script.Pc); Same("counter",script.Counter); Same("actor",script.Actor); Same("message",script.Message); Same("goal_x",script.WindowGoalX); Same("goal_y",script.WindowGoalY);
                Same("current_x",script.WindowX); Same("current_y",script.WindowY); Same("moving",script.WindowMoving?1:0); Same("camera_mode",script.CameraMode); Same("event",script.EventState); Same("pin",script.HeatPin);
                expected=step.GetProperty("state").EnumerateArray().Select(static value => value.GetInt64()).ToArray();
                BattlingMatchContracts.Check(match,accessors,names,expected,cases,stepIndex,"script");
                values+=accessors.Length; steps++; stepIndex++;
            }
            cases++;
        }
        Console.WriteLine($"XENO_BATTLING_SCRIPT_PASS cases={cases} steps={steps} opcodes_fetched_first={ops.Count} values={values}");
    }
}
