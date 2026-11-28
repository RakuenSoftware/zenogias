// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;
using Xeno.Disc;

namespace Xeno.Tests;

/// <summary>Replays tests/validate_battling_menu.py: the Battling menu owner (BattlingMenu) against the retail state
/// handler 80081d2c frame by frame from the same start (the program's own menu 800809d8, the bout pause 80080c48(1), the
/// practice pause 80080c48(2)) on the same pad words: after every frame every global, record and item, the events in
/// call order and every printed glyph must equal retail's.</summary>
public static class BattlingMenuContracts
{
    sealed record Accessor(Func<BattlingMenu,long> Get, Action<BattlingMenu,long> Set);

    static Dictionary<string,Accessor> Accessors()=>new(StringComparer.Ordinal)
    {
        ["level"]=new(m=>m.Level,(m,v)=>m.Level=(byte)v), ["frame_rate"]=new(m=>m.FrameRate,(m,v)=>m.FrameRate=(byte)v),
        ["first_vibration"]=new(m=>m.FirstVibration,(m,v)=>m.FirstVibration=(byte)v), ["second_vibration"]=new(m=>m.SecondVibration,(m,v)=>m.SecondVibration=(byte)v),
        ["first_computer"]=new(m=>m.FirstComputer,(m,v)=>m.FirstComputer=(byte)v), ["second_computer"]=new(m=>m.SecondComputer,(m,v)=>m.SecondComputer=(byte)v),
        ["rounds"]=new(m=>m.Rounds,(m,v)=>m.Rounds=(byte)v), ["motion_option"]=new(m=>m.MotionOption,(m,v)=>m.MotionOption=(byte)v),
        ["practice"]=new(m=>m.Practice,(m,v)=>m.Practice=(byte)v), ["tether"]=new(m=>m.Tether,(m,v)=>m.Tether=(byte)v),
        ["reader"]=new(m=>m.Reader,(m,v)=>m.Reader=(byte)v), ["notice"]=new(m=>m.Notice,(m,v)=>m.Notice=(byte)v),
        ["backdrop"]=new(m=>m.Backdrop,(m,v)=>m.Backdrop=(byte)v), ["capture"]=new(m=>m.Capture,(m,v)=>m.Capture=(byte)v),
        ["fade"]=new(m=>m.Fade,(m,v)=>m.Fade=(byte)v), ["first_help"]=new(m=>m.FirstHelp,(m,v)=>m.FirstHelp=(int)v),
        ["second_help"]=new(m=>m.SecondHelp,(m,v)=>m.SecondHelp=(int)v), ["launch"]=new(m=>m.Launch,(m,v)=>m.Launch=(byte)v),
        ["game_kind"]=new(m=>m.GameKind,(m,v)=>m.GameKind=(int)v), ["start"]=new(m=>m.Start,(m,v)=>m.Start=(int)v),
        ["program_state"]=new(m=>m.ProgramState,(m,v)=>m.ProgramState=(int)v), ["pictures_loaded"]=new(m=>m.PicturesLoaded,(m,v)=>m.PicturesLoaded=(int)v),
        ["chosen"]=new(m=>m.Chosen,(m,v)=>m.Chosen=(int)v), ["first_cursor"]=new(m=>m.FirstCursor,(m,v)=>m.FirstCursor=(int)v),
        ["second_cursor"]=new(m=>m.SecondCursor,(m,v)=>m.SecondCursor=(int)v), ["second_active"]=new(m=>m.SecondActive,(m,v)=>m.SecondActive=(int)v),
        ["start_first"]=new(m=>m.StartFirst,(m,v)=>m.StartFirst=(int)v), ["start_second"]=new(m=>m.StartSecond,(m,v)=>m.StartSecond=(int)v),
        ["pending_help"]=new(m=>m.PendingHelp,(m,v)=>m.PendingHelp=(int)v), ["first_on_gear"]=new(m=>m.FirstOnGear,(m,v)=>m.FirstOnGear=(int)v),
        ["second_on_gear"]=new(m=>m.SecondOnGear,(m,v)=>m.SecondOnGear=(int)v), ["rounds_started"]=new(m=>m.RoundsStarted,(m,v)=>m.RoundsStarted=(int)v),
        ["continued"]=new(m=>m.Continued,(m,v)=>m.Continued=(int)v), ["motion_speed"]=new(m=>m.MotionSpeed,(m,v)=>m.MotionSpeed=(int)v),
        ["port"]=new(m=>m.Port,(m,v)=>m.Port=(int)v), ["option_word"]=new(m=>m.OptionWord,(m,v)=>m.OptionWord=(uint)v),
        ["motion_speed_half"]=new(m=>m.MotionSpeedHalf,(m,v)=>m.MotionSpeedHalf=(short)v),
        ["first_gear"]=new(m=>m.PlayerGears[0],(m,v)=>m.PlayerGears[0]=(int)v), ["second_gear"]=new(m=>m.PlayerGears[1],(m,v)=>m.PlayerGears[1]=(int)v),
        ["current"]=new(m=>m.Current,(m,v)=>m.Current=(int)v), ["previous"]=new(m=>m.Previous,(m,v)=>m.Previous=(int)v),
    };

    static readonly Dictionary<string,BattlingMenuEventKind> Kinds=new()
    {
        ["sound"]=BattlingMenuEventKind.Sound, ["load_gear"]=BattlingMenuEventKind.LoadGear, ["release_gear"]=BattlingMenuEventKind.ReleaseGear,
        ["help"]=BattlingMenuEventKind.Help, ["backdrop"]=BattlingMenuEventKind.Backdrop, ["capture"]=BattlingMenuEventKind.Capture,
        ["stop_sounds"]=BattlingMenuEventKind.StopSounds, ["versus"]=BattlingMenuEventKind.Versus, ["tutorial"]=BattlingMenuEventKind.Tutorial,
        ["exit"]=BattlingMenuEventKind.Exit, ["program_state"]=BattlingMenuEventKind.ProgramState, ["pictures"]=BattlingMenuEventKind.Pictures,
        ["marks"]=BattlingMenuEventKind.Marks,
    };

    public static void Run(string file, string discRoot)
    {
        using var discs=XenoDiscSet.Open(discRoot);
        var program=new BattlingProgram(discs.Disc(1));
        using var document=JsonDocument.Parse(File.ReadAllBytes(file)); var root=document.RootElement;
        if (root.GetProperty("schema").GetInt32()!=1) throw new Exception("Unsupported Battling menu cases.");
        var accessors=Accessors(); int scenarios=0, frames=0, glyphs=0, events=0; long values=0;
        // Values the marks event stands for on the fighter records.
        string[] skipped=["first_marks","second_marks"];
        foreach (var scenario in root.GetProperty("scenarios").EnumerateArray())
        {
            string kind=scenario.GetProperty("kind").GetString()!; var start=scenario.GetProperty("start");
            var menu=new BattlingMenu(program) { Launch=(byte)start.GetProperty("launch").GetInt32(),Progress=(ushort)start.GetProperty("progress").GetInt32() };
            menu.Initialise();
            // The globals the start (800809d8 / 80080c48) does not write are the scenario's own; the ones it writes are
            // compared after it.
            foreach (var (name,accessor) in accessors) accessor.Set(menu,start.GetProperty(name).GetInt64());
            menu.TextX=0; menu.TextY=0;
            menu.BuildGearList();
            var gears=start.GetProperty("gears").EnumerateArray().Select(static value => value.GetInt32()).ToArray();
            if (!gears.SequenceEqual(menu.Gears)) throw new Exception($"Battling menu {scenarios}: the Gear list differs (retail {string.Join(',',gears)}, owner {string.Join(',',menu.Gears)}).");
            if (kind=="open") menu.Open();
            else if (kind=="options") { menu.Pause(1); menu.Go(BattlingMenu.OptionsMenu); }
            else menu.Pause(kind=="bout"?1:2);
            string at=$"scenario {scenarios} ({kind}) start";
            Compare(menu,start,accessors,skipped,at,ref values);
            CompareEvents(menu,scenario.GetProperty("start_events"),at,ref events);
            int frame=0;
            foreach (var step in scenario.GetProperty("steps").EnumerateArray())
            {
                at=$"scenario {scenarios} ({kind}) frame {frame}";
                var p=step.GetProperty("pad");
                var pad=new BattlingMenuPad { Held0=(ushort)p.GetProperty("held0").GetInt32(),Repeat0=(ushort)p.GetProperty("repeat0").GetInt32(),Pressed0=(ushort)p.GetProperty("pressed0").GetInt32(),
                    Held1=(ushort)p.GetProperty("held1").GetInt32(),Repeat1=(ushort)p.GetProperty("repeat1").GetInt32(),Pressed1=(ushort)p.GetProperty("pressed1").GetInt32(),
                    StickX0=(byte)p.GetProperty("stick_x0").GetInt32(),StickY0=(byte)p.GetProperty("stick_y0").GetInt32(),StickX1=(byte)p.GetProperty("stick_x1").GetInt32(),StickY1=(byte)p.GetProperty("stick_y1").GetInt32(),
                    Type0=(byte)p.GetProperty("type0").GetInt32(),Type1=(byte)p.GetProperty("type1").GetInt32(),Vsync=p.GetProperty("vsync").GetInt32() };
                menu.Frame(pad);
                CompareEvents(menu,step.GetProperty("events"),at,ref events);
                var drawn=step.GetProperty("glyphs").EnumerateArray().ToArray();
                if (drawn.Length!=menu.Glyphs.Count) throw new Exception($"Battling menu {at}: {drawn.Length} glyphs retail, {menu.Glyphs.Count} owner ({string.Concat(menu.Glyphs.Select(g=>g.Code))} vs {string.Concat(drawn.Select(g=>(char)g[0].GetInt32()))}).");
                for (int index=0;index<drawn.Length;index++)
                {
                    var g=menu.Glyphs[index]; var r=drawn[index];
                    if (r[0].GetInt32()!=g.Code || r[1].GetInt32()!=g.X || r[2].GetInt32()!=g.Y || r[3].GetInt32()!=g.Red || r[4].GetInt32()!=g.Green || r[5].GetInt32()!=g.Blue)
                        throw new Exception($"Battling menu {at}: glyph {index} retail {r.GetRawText()}, owner [{(int)g.Code},{g.X},{g.Y},{g.Red},{g.Green},{g.Blue}].");
                    glyphs++;
                }
                Compare(menu,step.GetProperty("state"),accessors,skipped,at,ref values);
                frame++; frames++;
            }
            scenarios++;
        }
        int pauses=0, paused=0; var pauseMenu=new BattlingMenu(program);
        foreach (var c in root.GetProperty("pauses").EnumerateArray())
        {
            pauseMenu.Reader=(byte)c.GetProperty("reader").GetInt32();
            int mode=pauseMenu.PauseRequest((ushort)c.GetProperty("pressed0").GetInt32(),(ushort)c.GetProperty("pressed1").GetInt32(),c.GetProperty("countdown").GetInt32(),
                c.GetProperty("type0").GetInt32(),c.GetProperty("type1").GetInt32(),c.GetProperty("second_computer").GetInt32()!=0,(byte)c.GetProperty("hp_floor").GetInt32(),c.GetProperty("game_kind").GetInt32());
            if (mode!=c.GetProperty("mode").GetInt32() || pauseMenu.Reader!=c.GetProperty("result_reader").GetInt32())
                throw new Exception($"Battling pause request {pauses}: retail mode {c.GetProperty("mode").GetInt32()} reader {c.GetProperty("result_reader").GetInt32()}, owner mode {mode} reader {pauseMenu.Reader} ({c.GetRawText()}).");
            pauses++; if (mode!=0) paused++;
        }
        Console.WriteLine($"XENO_BATTLING_MENU_PASS scenarios={scenarios} frames={frames} glyphs={glyphs} events={events} values={values} pauses={pauses} paused={paused}");
    }

    static void CompareEvents(BattlingMenu menu, JsonElement expected, string at, ref int count)
    {
        var retail=expected.EnumerateArray().Select(e=>(Kinds[e[0].GetString()!],e[1].GetInt32(),e[2].GetInt32())).ToArray();
        var owner=menu.Events.Select(e=>(e.Kind,e.A,e.B)).ToArray();
        if (!retail.SequenceEqual(owner)) throw new Exception($"Battling menu {at}: events retail [{string.Join(' ',retail)}], owner [{string.Join(' ',owner)}].");
        count+=retail.Length;
    }

    static void Compare(BattlingMenu menu, JsonElement state, Dictionary<string,Accessor> accessors, string[] skipped, string at, ref long values)
    {
        foreach (var (name,accessor) in accessors)
        {
            long expected=state.GetProperty(name).GetInt64(), actual=accessor.Get(menu);
            if (name is "first_help" or "second_help") actual&=0xff;
            if (expected!=actual) throw new Exception($"Battling menu {at}: {name} retail {expected}, owner {actual}.");
            values++;
        }
        var text=state.GetProperty("text");
        long[] owned=[menu.TextX,menu.TextY,menu.TextRed,menu.TextGreen,menu.TextBlue];
        for (int index=0;index<5;index++) { if (text[index].GetInt64()!=owned[index]) throw new Exception($"Battling menu {at}: text state {index} retail {text[index].GetInt64()}, owner {owned[index]}."); values++; }
        int record=0;
        foreach (var r in state.GetProperty("records").EnumerateArray())
        {
            var m=menu.Menus[record];
            long[] fields=[m.Parent,m.Cursor,m.Top,m.Left,m.BoxX,m.BoxY,m.BoxWidth,m.BoxHeight];
            for (int index=0;index<fields.Length;index++) { if (r[index].GetInt64()!=fields[index]) throw new Exception($"Battling menu {at}: record {record} field {index} retail {r[index].GetInt64()}, owner {fields[index]}."); values++; }
            record++;
        }
        int item=0;
        foreach (var i in state.GetProperty("items").EnumerateArray())
        {
            var it=menu.Items[item];
            long[] fields=[it.Flags,it.Help,it.HalfWidth];
            for (int index=0;index<fields.Length;index++) { if (i[index].GetInt64()!=fields[index]) throw new Exception($"Battling menu {at}: item {item} field {index} retail {i[index].GetInt64()}, owner {fields[index]}."); values++; }
            item++;
        }
    }
}
