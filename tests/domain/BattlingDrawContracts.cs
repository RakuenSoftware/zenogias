using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xeno.Battling;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Tests.Domain;

/// <summary>
/// The Battling program's 2-D layer against retail (tests/validate_battling_draw.py: the whole program under unicorn from its
/// entry, one scripted pad word a frame). The program's own menu (launch 1) is replayed as BattlingMode runs it: the program
/// start (the menu tables, Gear list, options, the round set-up, the fire), then per frame the menu's state handler on the
/// pad, its help lines, the fire's step on odd frames and the loop's draw 80084a64. Each frame's packets after the frame
/// block's clear and draw environment are compared word for word in the GPU's order, and every VRAM load of the frame.
/// </summary>
public static class BattlingDrawContracts
{
    public static void Run(string file, string discRoot)
    {
        using var document=JsonDocument.Parse(System.IO.File.ReadAllText(file));
        using var discs=XenoDiscSet.Open(discRoot);
        var disc=discs.Disc(1);
        var program=new BattlingProgram(disc); var content=new BattlingContent(program);
        var text=new FieldTextSource(XenoFont.Load(disc),XenoDisc.Unpack(disc.DirectoryFile(1,5)),static slot => [],static code => 0,FieldTextSource.ButtonMap(disc.Executable()));
        int frames=0, packets=0, words=0, uploads=0, soundCalls=0;
        foreach (var scenario in document.RootElement.GetProperty("scenarios").EnumerateArray())
        {
            string name=scenario.GetProperty("name").GetString()!;
            var launch=scenario.GetProperty("launch").EnumerateArray().Select(static x => x.GetInt32()).ToArray();
            if (launch[0]!=1) throw new NotSupportedException($"Draw scenario {name}: only the program's own menu (launch 1) is replayed.");
            var pictures=new BattlingPictures(program);
            var overlay=new BattlingOverlay(program,pictures.Vram,disc.Executable());
            // BattlingMode.Start for launch 1: the menu's tables, Gear list and options; the arena of the menu's Gears as a
            // round start leaves it (its random draws); the fire (80085624).
            var menu=new BattlingMenu(program) { Launch=1,Progress=0,OptionWord=0 };
            menu.Initialise(); menu.BuildGearList(); menu.LoadOptions();
            menu.Open();
            var terrain=program.Terrain();
            var match=new BattlingMatch(content,terrain,menu.PlayerGears[0],menu.PlayerGears[1],scenario.GetProperty("seed").GetUInt32()) { Rounds=1,Level=1 };
            match.StartRound(); match.Traverse();
            overlay.FireStart();
            // The sound manager over a recording driver: 8008e620 at the program start, each frame's requests, 8008eadc.
            var output=new RecordingSound(); var sounds=new BattlingSound(program,output); sounds.Reset();
            var script=scenario.GetProperty("script").EnumerateArray().Select(static x => (ushort)x.GetInt32()).ToArray();
            ushort previous=0; int counter=0, frame=0;
            // The generator as retail's first frame found it: 112 draws (the first fire step) before the seed its draw left.
            // The program start's draws before the menu loop (1176 from the boot's seed 0) are not modelled by the port's
            // start, so the replay starts from retail's state.
            uint seed=scenario.GetProperty("frames")[0].GetProperty("seed").GetUInt32();
            for (int draw=0;draw<112;draw++) seed=unchecked((seed-0x3039)*0xeeb9eb65);
            match.State.Random.Seed=seed;
            foreach (var retail in scenario.GetProperty("frames").EnumerateArray())
            {
                ushort held=frame<script.Length?script[frame]:(ushort)0, pressed=(ushort)(held&~previous); previous=held;
                // The program start's loads (text colours, the fire's colours) belong to the first frame.
                if (frame!=0) overlay.BeginFrame();
                overlay.Buffer=counter&1;
                menu.Frame(new BattlingMenuPad { Held0=held,Repeat0=pressed,Pressed0=pressed,Type0=0,Type1=0 });
                output.Calls.Clear();
                foreach (var e in menu.Events)
                {
                    if (e.Kind==BattlingMenuEventKind.Help) overlay.Help(e.A,e.B,text);
                    if (e.Kind==BattlingMenuEventKind.Sound) sounds.Effect(e.A,0);
                }
                sounds.Refresh();
                var retailSounds=scenario.GetProperty("sounds").EnumerateArray().Where(c => c[0].GetInt32()==frame && c[1].GetString() is "play" or "pan" or "volume" or "stop_channel" or "playing")
                    .Select(static c => c[1].GetString()+" "+string.Join(' ',Enumerable.Range(2,c[1].GetString()=="playing"?1:4).Select(i => (int)c[i].GetInt64()))).ToList();
                if (!retailSounds.SequenceEqual(output.Calls)) throw new Exception($"Battling draw {name} frame {frame} sounds: port [{string.Join(", ",output.Calls)}], retail [{string.Join(", ",retailSounds)}].");
                soundCalls+=output.Calls.Count;
                if ((counter&1)==0) overlay.FireStep(ref match.State.Random);
                overlay.MenuLoop(menu);
                try { Compare(name,frame,retail,overlay,ref packets,ref words,ref uploads); }
                catch (Exception error) { throw new Exception(error.Message+" Port's printed text: "+string.Concat(menu.Glyphs.Select(static g => g.Code)),error); }

                counter++; frame++; frames++;
            }
        }
        Console.WriteLine($"XENO_BATTLING_DRAW_PASS frames={frames} packets={packets} words={words} uploads={uploads} sound_calls={soundCalls}");
    }

    static void Compare(string scenario, int frame, JsonElement retail, BattlingOverlay overlay, ref int packets, ref int words, ref int uploads)
    {
        // Retail's frame: the frame block's clear TILE and E1h, the draw environment's E3h..E5h (DrawOTagEnv), then the layer.
        var expected=retail.GetProperty("packets").EnumerateArray().Select(static p => p.EnumerateArray().Skip(1).Select(static w => (uint)w.GetInt64()).ToArray()).ToList();
        int start=expected.FindLastIndex(static p => p[0]>>24 is 0xe3 or 0xe4 or 0xe5)+1;
        expected=expected.Skip(start).ToList();
        var port=overlay.Drawn().Select(static p => p.Words).ToList();
        if (port.Count!=expected.Count) throw new Exception($"Battling draw {scenario} frame {frame}: port {port.Count} packets, retail {expected.Count}: {Describe(port)} / {Describe(expected)}");
        for (int index=0;index<port.Count;index++)
            if (!port[index].SequenceEqual(expected[index])) throw new Exception($"Battling draw {scenario} frame {frame} packet {index}: port {string.Join(' ',port[index].Select(static w => w.ToString("x8")))}, retail {string.Join(' ',expected[index].Select(static w => w.ToString("x8")))}");
        packets+=port.Count; words+=port.Sum(static p => p.Length);
        // The layer's loads: the text colours (0x140, 0xff), the fire's colours (0, 0x1fd) and picture (0x140, 0x100), the
        // help strip (0x140, 0x30); the textures' loads at the program start are the pictures' (BattlingTableContracts).
        var loads=retail.GetProperty("uploads").EnumerateArray().Select(static u => u.EnumerateArray().Select(static w => w.GetInt32()).ToArray())
            .Where(static l => (l[0],l[1]) is (0x140,0xff) or (0,0x1fd) or (0x140,0x100) or (0x140,0x30)).ToList();
        if (loads.Count!=overlay.Uploads.Count) throw new Exception($"Battling draw {scenario} frame {frame}: port {overlay.Uploads.Count} VRAM loads, retail {loads.Count} ({string.Join(", ",loads.Select(static l => $"{l[0]:x},{l[1]:x} {l[2]:x}x{l[3]:x}"))}).");
        for (int index=0;index<loads.Count;index++)
        {
            var (x,y,width,height,data)=overlay.Uploads[index]; var l=loads[index];
            if (l[0]!=x || l[1]!=y || l[2]!=width || l[3]!=height) throw new Exception($"Battling draw {scenario} frame {frame} load {index}: port {x:x},{y:x} {width:x}x{height:x}, retail {l[0]:x},{l[1]:x} {l[2]:x}x{l[3]:x}.");
            for (int k=0;k<width*height;k++) if (data[k]!=l[4+k]) throw new Exception($"Battling draw {scenario} frame {frame} load {index} ({x:x},{y:x}) word {k}: port {data[k]:x4}, retail {l[4+k]:x4}.");
            uploads++;
        }
    }

    sealed class RecordingSound : IBattlingSoundOutput
    {
        public readonly List<string> Calls=new();
        public void PlayOnChannel(int sound, int driverChannel, int volume, int pan)=>Calls.Add($"play {sound} {driverChannel} {volume} {pan}");
        public void PanChannel(int driverChannel, int pan)=>Calls.Add($"pan {driverChannel} {pan}");
        public void SetChannelVolume(int driverChannel, int volume)=>Calls.Add($"volume {driverChannel} {volume}");
        public void StopChannel(int driverChannel)=>Calls.Add($"stop_channel {driverChannel}");
        public void StopAllSounds() { }
        public int SoundChannels(int sound) { Calls.Add($"playing {sound}"); return 0; }
    }

    static string Describe(List<uint[]> packets)=>string.Join(" ",packets.Select(static p => (p[0]>>24).ToString("x2")+(p.Length>1?"@"+(p[1]&0xffff).ToString("x")+","+(p[1]>>16).ToString("x"):"")));
}
