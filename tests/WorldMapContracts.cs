// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Xeno.Tests;

/// <summary>Runs the typed world-map package and encounter owner against results the retail routines produced in
/// tests/validate_worldmap_encounters.py --export-cases. Arguments: --cases=&lt;file&gt; --discs=&lt;installed disc root
/// (disc1/, disc2/)&gt;; the packages are decoded from the disc files.</summary>
public partial class WorldMapContracts : Node
{
    public override void _Ready()
    {
        try
        {
            string casesFile="",discsRoot="",controlsFile="",yggdrasilFile="",arrivalsFile="";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--cases=")) casesFile=argument[8..];
                else if (argument.StartsWith("--discs=")) discsRoot=argument[8..];
                else if (argument.StartsWith("--controls=")) controlsFile=argument[11..];
                else if (argument.StartsWith("--yggdrasil=")) yggdrasilFile=argument[12..];
                else if (argument.StartsWith("--arrivals=")) arrivalsFile=argument[11..];
            }
            if (casesFile=="" || discsRoot=="") throw new ArgumentException("World-map contracts need --cases and --discs (the installed disc root).");
            // Every package is decoded from the installed Disc 1 files, as the game does.
            using var discs=Xeno.Disc.XenoDiscSet.Open(discsRoot);
            var program=WorldMapProgram.Load(discs.Disc(1));
            var packages=new Dictionary<int,WorldMapPackage>();
            WorldMapPackage Package(int configuration)
            {
                if (packages.TryGetValue(configuration,out var loaded)) return loaded;
                loaded=WorldMapPackage.Load(discs,1,configuration,program);
                if (loaded.Configuration!=configuration) throw new Exception("A package names another configuration.");
                packages.Add(configuration,loaded); return loaded;
            }
            using var cases=JsonDocument.Parse(System.IO.File.ReadAllText(casesFile)); var root=cases.RootElement;
            for (int configuration=0;configuration<9;configuration++) Package(configuration);

            // 80093f18 / 80093e8c over the slide vectors the ship's sea state tests (8008f64c): no bound, chunk 0.
            int slides=0;
            if (root.TryGetProperty("slide_lookups",out var slideCases)) foreach (var item in slideCases.EnumerateArray())
            {
                var package=Package(item.GetProperty("configuration").GetInt32()); int x=item.GetProperty("x").GetInt32(),z=item.GetProperty("z").GetInt32();
                if (package.TerrainType(x,z)!=item.GetProperty("terrain").GetInt32()) throw new Exception($"Terrain lookup of slide vector {x},{z} differs from retail.");
                slides++;
            }
            int lookups=0;
            foreach (var item in root.GetProperty("lookups").EnumerateArray())
            {
                var package=Package(item.GetProperty("configuration").GetInt32()); int x=item.GetProperty("x").GetInt32(),z=item.GetProperty("z").GetInt32();
                if (package.TerrainType(x,z)!=item.GetProperty("terrain").GetInt32() || package.Region(x,z)!=item.GetProperty("region").GetInt32() || package.EncounterRegion(x,z)!=item.GetProperty("encounter_region").GetInt32()) throw new Exception($"Terrain lookup differs from retail at {x},{z}.");
                for (int group=0;group<4;group++)
                {
                    int expected=item.GetProperty("exits")[group].GetInt32(),index=package.ExitAt(group,x,z);
                    // The retail result is -1 inside a message region, which names no exit.
                    if (index>=0 && package.ExitGroups[group][index].Kind==WorldMapExitKind.Message) index=-1;
                    if (index!=expected) throw new Exception($"Exit lookup differs from retail at {x},{z}.");
                }
                lookups++;
            }

            int selections=0;
            foreach (var item in root.GetProperty("selections").EnumerateArray())
            {
                var owner=new WorldMapEncounters(Package(item.GetProperty("configuration").GetInt32()),true); var random=new XenoWorld { RandomSeed=item.GetProperty("seed").GetUInt32() };
                bool started=owner.Select(item.GetProperty("x").GetInt32(),item.GetProperty("z").GetInt32(),item.GetProperty("progress").GetInt32(),random.NextRandom,out int region,out int formation);
                if (started!=item.GetProperty("started").GetBoolean() || region!=item.GetProperty("region").GetInt32() || formation!=item.GetProperty("formation").GetInt32() || random.RandomSeed!=item.GetProperty("final_seed").GetUInt32()) throw new Exception("An encounter selection differs from retail 80075e7c.");
                selections++;
            }

            int timers=0,steps=0;
            foreach (var item in root.GetProperty("timers").EnumerateArray())
            {
                var owner=new WorldMapEncounters(Package(0),true); var random=new XenoWorld { RandomSeed=item.GetProperty("seed").GetUInt32() }; owner.Reset(item.GetProperty("flags").GetUInt16());
                if (owner.Period!=item.GetProperty("period").GetInt32() && !item.TryGetProperty("count",out _) || owner.Count!=1 || owner.Countdown!=1) throw new Exception("The timer reset differs from retail 80075228.");
                if (item.TryGetProperty("count",out var count)) { owner.Count=count.GetInt32(); owner.Period=item.GetProperty("period").GetInt32(); }
                var due=new List<int>(); int total=item.GetProperty("steps").GetInt32();
                for (int step=1;step<=total;step++) { owner.Step(random.NextRandom); if (owner.Due!=0) due.Add(step); steps++; }
                var expected=item.GetProperty("timers");
                for (int timer=0;timer<expected.GetArrayLength();timer++) if (owner.Timers[timer]!=expected[timer].GetUInt16()) throw new Exception("A step timer differs from retail 8007528c.");
                if (owner.Countdown!=item.GetProperty("countdown").GetInt32() || random.RandomSeed!=item.GetProperty("final_seed").GetUInt32()) throw new Exception("The timer countdown or seed differs from retail 8007528c.");
                if (item.GetProperty("due").ValueKind==JsonValueKind.Array)
                {
                    var retail=item.GetProperty("due"); if (retail.GetArrayLength()!=due.Count) throw new Exception("The due steps differ from retail.");
                    for (int index=0;index<due.Count;index++) if (retail[index].GetInt32()!=due[index]) throw new Exception("A due step differs from retail.");
                }
                timers++;
            }

            // The map loop's start check: Lahan's entry point on the opening map lies south of the village's exit
            // region, outside every region, in encounter region 0.
            var opening=Package(0); var (entryX,entryZ)=opening.Entry(1); int outside=entryZ+(40<<12);
            var village=Array.Find(opening.ExitGroups[0],exit=>opening.Names[exit.Name]=="Lahan Village"); int villageX=village.X+village.Width/2<<12,villageZ=village.Z+village.Depth/2<<12;
            if (village.Field!=1 || village.Entry!=9 || village.Kind!=WorldMapExitKind.Confirm || opening.ExitAt(0,villageX,villageZ)<0 || opening.ExitAt(0,entryX,entryZ)>=0 || opening.ExitAt(0,entryX,outside)>=0 || opening.EncounterRegion(entryX,outside)!=0) throw new Exception("The opening map's Lahan region is not where retail has it.");
            var border=Package(2); int borderX=24000<<12,borderZ=8000<<12; int message=border.ExitAt(0,borderX,borderZ);
            if (message<0 || border.ExitGroups[0][message].Kind!=WorldMapExitKind.Message) throw new Exception("The Kislev border message region is missing.");
            int checks=0;
            foreach (var item in root.GetProperty("checks").EnumerateArray())
            {
                bool inExit=item.GetProperty("in_exit").GetBoolean(),inMessage=item.GetProperty("in_message").GetBoolean();
                if (inExit && inMessage) continue; // 80094238 reports one or the other.
                var owner=new WorldMapEncounters(inMessage?border:opening,true); owner.Reset(0); owner.Enter();
                owner.FadeFrames=item.GetProperty("fading").GetBoolean()?1:0; owner.Enabled=item.GetProperty("enabled").GetBoolean(); owner.Due=item.GetProperty("due").GetBoolean()?1:0;
                var random=new XenoWorld { RandomSeed=99 }; bool started=owner.Check(inMessage?borderX:inExit?villageX:entryX,inMessage?borderZ:inExit?villageZ:outside,7,item.GetProperty("menu").GetBoolean(),random.NextRandom);
                bool expected=item.GetProperty("starts").GetBoolean();
                if (started!=expected || (random.RandomSeed!=99)!=expected || owner.Enabled!=(!expected && item.GetProperty("enabled").GetBoolean()) || (owner.Formation>=0)!=expected) throw new Exception("The start check differs from retail 80071774.");
                checks++;
            }

            // The whole frame: an unarmed map draws nothing; an armed one meets the exported first encounter.
            int rendered=0;
            foreach (var item in root.GetProperty("rendered").EnumerateArray())
            {
                var world=new XenoWorld { RandomSeed=item.GetProperty("seed").GetUInt32() };
                var idle=new WorldMapEncounters(opening,false);
                for (int tick=0;tick<500;tick++) if (idle.Advance(world,entryX+tick*4096,outside,0,false)) throw new Exception("An unarmed map started a battle.");
                if (world.RandomSeed!=item.GetProperty("seed").GetUInt32() || idle.Steps!=0) throw new Exception("An unarmed map used the campaign's random seed.");
                var owner=new WorldMapEncounters(opening,true); int started=-1;
                for (int tick=0;tick<500 && started<0;tick++) if (owner.Advance(world,entryX+tick*4096,outside,0,false)) started=owner.Steps;
                if (started!=item.GetProperty("due_step").GetInt32() || owner.Formation!=item.GetProperty("formation").GetInt32() || owner.Region!=0 || owner.Source!=0x800 || owner.Enabled) throw new Exception($"The first encounter differs from retail: step {started}, formation {owner.Formation}.");
                uint frozen=world.RandomSeed; int halted=owner.Steps;
                if (owner.Advance(world,entryX,outside,0,false) || world.RandomSeed!=frozen || owner.Steps!=halted) throw new Exception("A chosen battle did not freeze the map.");
                owner.Enter(); if (!owner.Enabled || owner.Formation!=-1 || owner.FadeFrames!=opening.FadeFrames || owner.Timers[0]!=0) throw new Exception("The battle return lost the map's timers or did not restart its fade.");
                // An encounter that falls due during the fade is lost (80071868).
                var early=new WorldMapEncounters(opening,true); var second=new XenoWorld { RandomSeed=item.GetProperty("seed").GetUInt32() }; bool battle=false;
                early.Advance(second,entryX,outside,0,false); early.Timers[0]=0; early.Countdown=1;
                var probe=new XenoWorld { RandomSeed=second.RandomSeed }; int first=probe.NextRandom()%early.Period+1;
                if (first<opening.FadeFrames-1) { for (int tick=1;tick<=first+1;tick++) battle|=early.Advance(second,entryX+tick*4096,outside,0,false); if (battle) throw new Exception("An encounter started behind the fade."); }
                rendered++;
            }
            // Menu and minimap buttons against tests/validate_worldmap_controls.py --export-cases.
            int requests=0,dispatches=0;
            if (controlsFile!="")
            {
                using var controlsDocument=JsonDocument.Parse(System.IO.File.ReadAllText(controlsFile)); var controls=controlsDocument.RootElement;
                foreach (var item in controls.GetProperty("requests").EnumerateArray())
                {
                    bool inExit=item.GetProperty("in_exit").GetBoolean(),inMessage=item.GetProperty("in_message").GetBoolean();
                    var owner=new WorldMapEncounters(inMessage?border:opening,false);
                    owner.Advance(new XenoWorld(),inMessage?borderX:inExit?villageX:entryX,inMessage?borderZ:inExit?villageZ:outside,0,false);
                    if (owner.MenuRequested(item.GetProperty("pressed").GetInt32(),false)!=item.GetProperty("requested").GetBoolean()) throw new Exception("A menu request differs from retail 80090b88.");
                    if (owner.MenuRequested(item.GetProperty("pressed").GetInt32(),true)) throw new Exception("A pending menu request was raised twice.");
                    requests++;
                }
                foreach (var item in controls.GetProperty("dispatches").EnumerateArray())
                {
                    var travel=new WorldMapTravelState { Minimap=(ushort)item.GetProperty("minimap").GetInt32() }; travel.ToggleMinimap(item.GetProperty("pressed").GetInt32());
                    if (travel.Minimap!=item.GetProperty("minimap_after").GetInt32()) throw new Exception("The minimap toggle differs from retail 8007186c.");
                    var owner=new WorldMapEncounters(opening,false); owner.Reset(0); owner.Enter();
                    owner.FadeFrames=item.GetProperty("fading").GetBoolean()?1:0; owner.Enabled=item.GetProperty("enabled").GetBoolean(); int mode=item.GetProperty("mode").GetInt32();
                    bool menu=item.GetProperty("menu").GetBoolean();
                    if (mode<=3)
                    {
                        if ((menu && owner.MenuDispatchable(mode))!=item.GetProperty("opened").GetBoolean()) throw new Exception("The menu dispatch differs from retail 800718b8.");
                    }
                    else
                    {
                        bool refused=false; try { owner.MenuDispatchable(mode); } catch (InvalidOperationException) { refused=true; }
                        if (!refused) throw new Exception("The Yggdrasil bridge return was not refused.");
                    }
                    dispatches++;
                }
                if (requests==0 || dispatches==0) throw new Exception("The control cases are empty.");
            }
            // The scripted Yggdrasil departure against tests/validate_worldmap_yggdrasil.py --export-cases.
            int flightFrames=0;
            if (yggdrasilFile!="")
            {
                using var flightDocument=JsonDocument.Parse(System.IO.File.ReadAllText(yggdrasilFile)); var flight=flightDocument.RootElement;
                var rules=Package(2).Yggdrasil??throw new Exception("The configuration-2 package has no Yggdrasil rules.");
                var start=flight.GetProperty("start"); var ship=new WorldMapYggdrasil(rules,3,start[0].GetInt32(),start[1].GetInt32(),start[2].GetInt32(),flight.GetProperty("kind").GetInt32());
                foreach (var frame in flight.GetProperty("frames").EnumerateArray())
                {
                    bool done=ship.Advance();
                    if ((ship.X>>12)!=frame[0].GetInt32() || (ship.Z>>12)!=frame[1].GetInt32() || ship.Heading!=frame[2].GetInt32() || ship.State!=frame[3].GetInt32()) throw new Exception($"Yggdrasil frame {flightFrames} differs from retail: {ship.X>>12},{ship.Z>>12} heading {ship.Heading} state {ship.State}.");
                    flightFrames++;
                    if (done!=(flightFrames==flight.GetProperty("frames").GetArrayLength())) throw new Exception("The departure ended on another frame than retail.");
                }
                if (ship.Departure.Field!=flight.GetProperty("field").GetInt32() || ship.Departure.Entry!=flight.GetProperty("entry").GetInt32()) throw new Exception("The departure names another field.");
            }
            // The arrival against tests/validate_worldmap_arrival.py --export-cases (80073300, 800723d4, 80073398, 80073448).
            int arrivals=0;
            if (arrivalsFile!="")
            {
                using var arrivalDocument=JsonDocument.Parse(System.IO.File.ReadAllText(arrivalsFile));
                foreach (var item in arrivalDocument.RootElement.GetProperty("cases").EnumerateArray())
                {
                    var package=Package(item.GetProperty("configuration").GetInt32()); var expected=item.GetProperty("expected");
                    var travel=new WorldMapTravelState { Flags=item.GetProperty("flags").GetUInt16(), Resume=item.GetProperty("resume").GetUInt16() };
                    int index=0; foreach (var word in item.GetProperty("saved").EnumerateArray()) travel.Saved[index++]=word.GetUInt16();
                    var ygg=item.GetProperty("yggdrasil"); (travel.YggdrasilX,travel.YggdrasilY,travel.YggdrasilZ,travel.YggdrasilHeading)=(ygg[0].GetUInt16(),ygg[1].GetUInt16(),ygg[2].GetUInt16(),ygg[3].GetUInt16());
                    bool mounted=false; foreach (var gear in item.GetProperty("gears").EnumerateArray()) mounted|=gear.GetInt32()!=0;
                    int mode=travel.EntryTravelMode(mounted);
                    var place=WorldMapArrivalRoutine.Resolve(travel,package,item.GetProperty("position").GetInt32(),item.GetProperty("heading").GetInt32(),item.GetProperty("battle").GetBoolean(),mode);
                    int? Expected(string name)=>expected.GetProperty(name).ValueKind==JsonValueKind.Null?null:expected.GetProperty(name).GetInt32();
                    bool placed=place.Source is not (WorldMapArrivalSource.Unplaced or WorldMapArrivalSource.BattleReturn);
                    if (mode!=expected.GetProperty("mode").GetInt32() || travel.Resume!=expected.GetProperty("resume").GetInt32() || travel.Flags!=expected.GetProperty("flags").GetInt32()
                        || place.Source.ToString()!=expected.GetProperty("source").GetString() || place.Heading!=expected.GetProperty("heading").GetInt32()
                        || (placed?place.X:null)!=Expected("x") || (placed?place.Z:null)!=Expected("z") || (placed?place.Y:null)!=Expected("y"))
                        throw new Exception($"Arrival case {arrivals} differs from retail: configuration {package.Configuration} position {item.GetProperty("position")} got {place} mode {mode}, retail {expected}.");
                    arrivals++;
                }
                if (arrivals==0) throw new Exception("The arrival cases are empty.");
            }
            if (opening.FadeFrames!=63 || opening.FootPeriod!=0x180 || opening.AboardPeriod!=0x300 || !opening.MayEnter(1,4) || opening.MayEnter(2,4) || opening.MayEnter(4,0) || !opening.MayEnter(5,2)) throw new Exception("The installed rules differ from the retail tables.");
            GD.Print($"XENO_WORLDMAP_CONTRACT_PASS packages={packages.Count} lookups={lookups} slide_lookups={slides} selections={selections} timer_cases={timers} timer_steps={steps} start_checks={checks} first_encounters={rendered} unarmed_draws=0 fade_frames={opening.FadeFrames} menu_requests={requests} menu_dispatches={dispatches} yggdrasil_frames={flightFrames} arrivals={arrivals}");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
