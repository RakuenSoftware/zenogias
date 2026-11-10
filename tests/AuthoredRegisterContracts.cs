using Godot;
using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Runs the fe 6a, fe b8, fe 0f, fe d5/d6/d7 and fe d0 lowerings against the real camera, audio and roster owners.</summary>
public partial class AuthoredRegisterContracts : Node, IFlowPresentation<XenoPresentation>
{
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private Error _lastCommand;
    public void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        _lastCommand=command.Execute(_events.World, receipt);
        if (receipt.Awaited && !command.OwnsCompletion && !_events.Complete(receipt)) throw new Exception("An immediate scene command lost its owner.");
    }
    public void Cancel(in PresentationReceipt receipt) { }

    public override async void _Ready()
    {
        try
        {
            string capture=""; foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--capture=",StringComparison.Ordinal)) capture=argument[10..];
            var field=new FieldScene(); AddChild(field);
            using var image=Image.CreateEmpty(8,8,false,Image.Format.Rgba8); image.Fill(new Color(1,0,1)); var sky=ImageTexture.CreateFromImage(image);
            using var document=Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[],"background_layers":[{"mode":"panorama","texture":"sky","reference_size":[320,224],"pixel_size":[320,224],"distance":64,"height":0,"fill_background":true}]}""").AsGodotDictionary();
            using var textures=new Godot.Collections.Dictionary { ["sky"]=sky };
            if (field.LoadField(document,textures)!=Error.Ok) throw new Exception("The contract field failed to load.");
            _audio=new AudioDirector(); AddChild(_audio); _audio.PresentationHz=30;
            using var stream=new AudioStreamWav { Format=AudioStreamWav.FormatEnum.Format16Bits,MixRate=6000,Data=new byte[24000] };
            var world=new XenoWorld();
            for (int id=0;id<11;id++) world.Roster.AddInactive(Filled(id));
            world.Roster.SetActive(new[] {0,2});foreach(var fielded in world.Roster.Active)fielded.Available=true;
            int[] capacities=[150,100,200,100,150]; world.Inventory.Categories=new ItemStack[5][];
            for (int category=0;category<5;category++) world.Inventory.Categories[category]=new ItemStack[capacities[category]];
            var near=Box(field,new(-6,0,-30),6,new Color(0,1,0)); var far=Box(field,new(60,0,-300),60,new Color(0,0,1));
            field.SetCameraScriptMode(true);
            if (field.SnapCamera(CameraPart.Eye,Vector3.Zero)!=Error.Ok || field.SnapCamera(CameraPart.Target,new(0,0,-10))!=Error.Ok) throw new Exception("The contract camera rejected its pose.");
            float unlimited=field.Camera.Far;
            XenoFieldState state; var programs=new FlowProgram<XenoWorld,XenoPresentation>[11];
            using (var source=JsonDocument.Parse("""
                {"source":{"field":2,"variable_signed":{"1024":true,"1026":true,"1028":true,"1030":true}},"world":{"vars":{"1024":3000,"1026":0,"1028":0,"1030":0},"entities":{}},"catalog":[
                 {"id":"authored-limit","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.depth_limit","args":{"slot":640},"await":false}],"end":"complete"}]}}},
                 {"id":"bound-limit","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.depth_limit","args":{},"args_from":{"slot":["vars","1024"]},"await":false}],"end":"complete"}]}}},
                 {"id":"full-table","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.depth_limit","args":{"slot":4095},"await":false}],"end":"complete"}]}}},
                 {"id":"scripted-battle","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"copy","path":["battle_entry","selected"],"value_path":["battle_entry","scripted"]}],"commands":[{"type":"battle.play","args":{"asset":7,"resume":true},"await":true}],"end":"complete"}]}}},
                 {"id":"encounter-battle","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"copy","path":["battle_entry","selected"],"value_path":["battle_entry","encounter"]}],"commands":[{"type":"battle.play","args":{"asset":4,"resume":true},"await":true}],"end":"complete"}]}}},
                 {"id":"entry-modes","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["battle_entry","encounter"],"value":3},{"op":"copy","path":["battle_entry","scripted"],"value_path":["vars","1026"],"bits":8,"signed":false}],"end":"complete"}]}}},
                 {"id":"music","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"music.transpose","args":{"semitones":-2,"ticks":4},"await":false},{"type":"music.tempo","args":{"scale":0.75,"ticks":2},"await":false}],"end":"complete"}]}}},
                 {"id":"records","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,
                   "effects":[{"op":"set","path":["world_map","drift","x"],"value":4660},{"op":"copy","path":["world_map","drift","z"],"value_path":["vars","1024"],"bits":16,"signed":false},{"op":"set","path":["world_map","drift","low_z"],"value":0},{"op":"set","path":["world_map","drift","placed"],"value":0},{"op":"set","path":["world_map","drift","script_mark"],"value":1},{"op":"set","path":["world_map","flags"],"value":24577},{"op":"copy","path":["vars","1030"],"value_path":["world_map","flags"]},
                    {"op":"copy","path":["vars","1028"],"value_path":["world_map","drift","x"]}],
                   "commands":[{"type":"roster.overwrite","args":{"source":2,"destination":9},"await":false}],"end":"complete"}]}}},
                 {"id":"music-restore","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"music.transpose","args":{"semitones":0,"ticks":0},"await":false},{"type":"music.tempo","args":{"scale":1,"ticks":1},"await":false}],"end":"complete"}]}}},
                 {"id":"battling-bout","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"battling.play","args":{"launch":0,"rule":0,"opponent_gear":5,"rounds":3},"args_from":{"player_gear":["vars","1024"],"level":["vars","1026"]},"await":true}],"end":"complete"}]}}},
                 {"id":"battling-result","repeatable":true,"entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"copy","path":["vars","1028"],"value_path":["battling","result"],"bits":16,"signed":true,"rounding":"floor"}],"end":"complete"}]}}}]}
                """))
            {
                var bindings=new XenoSceneBindings(source.RootElement,field,_audio,static (_,_)=>null);
                for (int slot=0;slot<programs.Length;slot++) programs[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[slot],bindings);
                bindings.Seal(); _events=new(world,programs,this,bindings.ClockObservers); state=bindings.Field; state.Events=_events;
            }

            // fe 6a: the ordering-table boundary is the camera's far plane; the panorama stays.
            if (unlimited<1024 || state.DepthLimit!=0x720 || !Mathf.IsEqualApprox(field.Camera.Far,456.25f)) throw new Exception("A disc field must start at retail's field-entry boundary 0x720 (456.25 world units): "+field.Camera.Far);
            for (int tick=0;tick<3;tick++) field.AdvancePresentation();
            var first=await Frame();
            Vector2 scale=new Vector2(first.GetWidth(),first.GetHeight())/GetViewport().GetVisibleRect().Size; // The captured picture may be smaller than the logical viewport.
            Vector2 nearPixel=field.Camera.UnprojectPosition(near.GlobalPosition)*scale,farPixel=field.Camera.UnprojectPosition(far.GlobalPosition)*scale,skyPixel=new(first.GetWidth()/2f,first.GetHeight()*.1f);
            if (!Green(first,nearPixel) || !Blue(first,farPixel) || !Magenta(first,skyPixel)) throw new Exception($"The field-entry boundary lost a box or its panorama: near={Sample(first,nearPixel)} far={Sample(first,farPixel)} sky={Sample(first,skyPixel)}");
            Run(0); if (state.DepthLimit!=640 || !Mathf.IsEqualApprox(field.Camera.Far,160.25f)) throw new Exception("Slot 0x280 must cull beyond 160.25 world units: "+field.Camera.Far);
            var limited=await Frame(); if (capture!="") limited.SavePng(capture);
            if (!Green(limited,nearPixel) || !Magenta(limited,farPixel) || !Magenta(limited,skyPixel)) throw new Exception($"The authored boundary must remove only geometry beyond it and keep the panorama: near={Sample(limited,nearPixel)} far={Sample(limited,farPixel)} sky={Sample(limited,skyPixel)}");
            Run(1); if (state.DepthLimit!=3000 || !Mathf.IsEqualApprox(field.Camera.Far,750.25f)) throw new Exception("A bound boundary must read its variable: "+field.Camera.Far);
            var widened=await Frame(); if (!Blue(widened,farPixel)) throw new Exception("A boundary beyond the far box must draw it: "+Sample(widened,farPixel));
            Run(0); Run(2); if (state.DepthLimit!=4095 || field.Camera.Far!=unlimited) throw new Exception("The full table must restore the scene camera's own far plane.");
            var restored=await Frame(); if (!Green(restored,nearPixel) || !Blue(restored,farPixel) || !Magenta(restored,skyPixel)) throw new Exception("The full ordering table must draw every depth.");
            world.Variables.Write(0,0); state.Variables.Write(1024,5000); _events.Start(1); _events.Drain();
            if (_lastCommand!=Error.InvalidParameter || state.DepthLimit!=4095 || field.Camera.Far!=unlimited) throw new Exception("A boundary outside the 4096 slots must be rejected before it changes the camera.");
            state.Variables.Write(1024,3000);
            GD.Print("XENO_AUTHORED_DEPTH_LIMIT_PASS field_entry_slot_1824_far=456.25 slot_640_far=160.25 bound_slot_3000_far=750.25 full_table_restores=1 far_geometry_culled=1 near_geometry_kept=1 panorama_kept=1 out_of_range_rejected=1");

            // fe b8: the launch copies its own register; a field starts with 0 and 5.
            var handoff=state.BattleHandoff;
            if (state.BattleEntry.Encounter!=BattleEntryMode.Encounter || state.BattleEntry.Scripted!=BattleEntryMode.Scripted) throw new Exception("A field must start with the retail entry registers.");
            Launch(3,handoff,new BattleHandoff(2,7,true,null,BattleEntryMode.Scripted)); Launch(4,handoff,new BattleHandoff(2,4,true,null,BattleEntryMode.Encounter));
            state.Variables.Write(1026,2); Run(5);
            Launch(3,handoff,new BattleHandoff(2,7,true,null,BattleEntryMode.Bulge)); Launch(4,handoff,new BattleHandoff(2,4,true,null,BattleEntryMode.Ripple));
            state.Variables.Write(1026,4); Run(5); _events.Start(3); _events.Drain();
            if (handoff.Active is not { Entry:BattleEntryMode.Fade,KeepsFieldSounds:true,RunsPartyEntry:false }) throw new Exception("Mode 4 must keep the field's sound-effect voices.");
            handoff.Finish(_events,handoff.Receipt); _events.Drain();
            if (new BattleHandoff(2,1,true,null).RunsPartyEntry!=true || new BattleHandoff(2,1,true,null,BattleEntryMode.Scripted).KeepsFieldSounds) throw new Exception("The standard entries lost their retail differences.");
            state.Variables.Write(1026,6); bool rejected=false;
            try { _events.Start(5); _events.Drain(); } catch (ArgumentOutOfRangeException) { rejected=true; }
            if (!rejected || state.BattleEntry.Scripted!=BattleEntryMode.Fade) throw new Exception("An unknown battle entry mode must be rejected without changing the register.");
            if (_events.Status(5)!=FlowStatus.Complete) _events.Cancel(5);
            state.Variables.Write(1026,2);
            GD.Print("XENO_AUTHORED_BATTLE_ENTRY_PASS field_defaults=0,5 scripted_register=1 encounter_register=1 bound_mode=1 fade_keeps_sounds=1 unknown_mode_rejected=1");

            // fe bf / fe c0: the Battling launch carries six byte operands and owns its completion; the result is read-only.
            var battling=state.Battling;
            _lastCommand=Error.Ok; _events.Start(9); _events.Drain();
            // Variable operands store their low byte (800acdec then sb): 3000 & 0xff = 184.
            if (_lastCommand!=Error.Ok || battling.Active!=new BattlingRequest(BattlingLaunch.Bout,BattlingRule.Bout,184,5,3,2) || _events.Status(9)==FlowStatus.Complete) throw new Exception("The Battling launch lost an operand or completed by itself: "+battling.Active);
            var held=battling.Receipt; _events.Start(9); _events.Drain();
            if (battling.Receipt!=held) throw new Exception("A second Battling launch replaced the active one.");
            Run(10); if (state.Variables.Read(1028,false)!=0) throw new Exception("An undecided bout must read result 0.");
            if (!battling.Finish(_events,battling.Receipt,0x86) || battling.Active.HasValue) throw new Exception("The Battling launch lost its owner."); _events.Drain();
            if (_events.Status(9)!=FlowStatus.Complete) throw new Exception("The lobby script did not resume behind its Battling launch.");
            Run(10); if (state.Variables.Read(1028,false)!=0x86) throw new Exception("fe c0 must copy the Battling result byte.");
            state.Variables.Write(1024,3000);
            _events.Start(9); _events.Drain(); var first9=battling.Receipt;
            if (!battling.Cancel(first9) || battling.Active.HasValue || battling.Result!=0x86) throw new Exception("Cancelling a Battling launch must release it and keep the last result.");
            _events.Cancel(9);
            GD.Print("XENO_AUTHORED_BATTLING_PASS literal_operands=4 bound_low_bytes=2 owns_completion=1 result_register=0x86 resumes_script=1 cancel_releases=1");

            // fe 0f: transposition is independent of tempo.
            if (_audio.PlayMusic(stream,"contract")!=Error.Ok) throw new Exception("The contract music did not start.");
            Run(6); for (int tick=0;tick<2;tick++) _audio.AdvancePresentation();
            if (!Mathf.IsEqualApprox(_audio.MusicTranspose,-1f)) throw new Exception("A four-tick ramp must be halfway after two ticks: "+_audio.MusicTranspose);
            for (int tick=0;tick<4;tick++) _audio.AdvancePresentation();
            float interval=MathF.Pow(2,-2/12f);
            if (!Mathf.IsEqualApprox(_audio.MusicTranspose,-2f) || !Mathf.IsEqualApprox(_audio.MusicPitchShift,interval/.75f)) throw new Exception($"Transposition must stay two semitones down at three-quarter tempo: {_audio.MusicTranspose} {_audio.MusicPitchShift}");
            Run(8); for (int tick=0;tick<3;tick++) _audio.AdvancePresentation();
            if (_audio.MusicTranspose!=0 || !Mathf.IsEqualApprox(_audio.MusicPitchShift,1f)) throw new Exception("Restoring pitch and tempo must leave the music unshifted: "+_audio.MusicPitchShift);
            if (_audio.SetMusicTranspose(49)!=Error.InvalidParameter || _audio.SetMusicTranspose(float.NaN)!=Error.InvalidParameter || _audio.SetMusicTranspose(1,-1)!=Error.InvalidParameter) throw new Exception("An invalid transposition was accepted.");
            _audio.SetMusicTranspose(7,1); _audio.AdvancePresentation(); _audio.PlayMusic(stream,"next");
            if (_audio.MusicTranspose!=0 || _audio.MusicPitchShift!=1) throw new Exception("New music must start untransposed.");
            _audio.StopMusic();
            GD.Print("XENO_AUTHORED_MUSIC_TRANSPOSE_PASS semitones=-2 ramp_ticks=4 tempo_independent=1 restored=1 new_music_resets=1 invalid_rejected=1");

            // fe d5/d6/d7 registers and the fe d0 record overwrite.
            var sourceRecord=world.Roster.Get(2); var destinationRecord=world.Roster.Get(9); var untouched=world.Roster.Get(10);
            bool available=destinationRecord.Available,locked=destinationRecord.PartyLocked,mounted=destinationRecord.Mounted; long untouchedHp=untouched.Hp;
            _events.Start(7); _events.Drain();
            if (_lastCommand!=Error.Ok || world.WorldMap.DriftX!=4660 || world.WorldMap.DriftZ!=3000 || world.WorldMap.DriftLowZ!=0 || world.WorldMap.DriftPlaced!=0 || world.WorldMap.DriftScriptMark!=1 || world.WorldMap.ThamesX!=0 || world.WorldMap.ThamesZ!=0 || state.Variables.Read(1028,true)!=4660) throw new Exception("The drifting object's cells lost a stored or loaded word.");
            if (world.WorldMap.Flags!=0x6001 || world.WorldMap.YggdrasilType!=1 || !world.WorldMap.Aboard || !world.WorldMap.ArrivesAtSavedPosition || state.Variables.Read(1030,true)!=0x6001) throw new Exception("The travel flags field 73 stores did not reach the world-map state.");
            if (!ReferenceEquals(world.Roster.Get(9),destinationRecord) || destinationRecord.Id!=9 || world.Roster.Active.Count!=2 || world.Roster.Active[1]!=sourceRecord || world.Roster.Inactive.Count!=9) throw new Exception("The overwrite replaced a record or moved a roster bank.");
            if (destinationRecord.Available!=available || destinationRecord.PartyLocked!=locked || destinationRecord.Mounted!=mounted || untouched.Hp!=untouchedHp) throw new Exception("The overwrite changed state outside the retail records.");
            int compared=Compare(sourceRecord,destinationRecord);
            if (world.RecordOverwrites!=0x2000) throw new Exception("Overwriting record 9 must set bit 0x2000.");
            sourceRecord.Hp--; sourceRecord.Gear.Fuel--; if (destinationRecord.Hp!=sourceRecord.Hp+1 || destinationRecord.Gear.Fuel!=sourceRecord.Gear.Fuel+1) throw new Exception("The overwrite linked two records.");
            world.OverwriteCharacter(0,10); if (world.RecordOverwrites!=0x3000 || Compare(world.Roster.Get(0),untouched)!=compared) throw new Exception("Overwriting record 10 must set bit 0x1000.");
            world.BeginBattle(); bool refused=false; try { world.OverwriteCharacter(2,9); } catch (InvalidOperationException) { refused=true; }
            world.EndBattle(); if (!refused) throw new Exception("A record overwrite during an encounter must be refused.");
            using var bytes=new MemoryStream(); using (var writer=new Utf8JsonWriter(bytes)) world.WriteSave(writer);
            using var saved=JsonDocument.Parse(bytes.GetBuffer().AsMemory(0,(int)bytes.Length)); var loaded=XenoWorld.ReadSave(saved.RootElement);
            if (loaded.WorldMap.DriftX!=4660 || loaded.WorldMap.DriftZ!=3000 || loaded.WorldMap.DriftScriptMark!=1 || loaded.WorldMap.Flags!=0x6001 || loaded.RecordOverwrites!=0x3000 || Compare(loaded.Roster.Get(10),world.Roster.Get(10))!=compared) throw new Exception("A save lost the world-map travel cells, the overwrite flags or an overwritten record.");
            GD.Print("XENO_AUTHORED_RECORDS_PASS world_map_cells=6 loaded_into_variable=1 compared_members=",compared," same_destination_record=1 roster_banks_unchanged=1 outside_state_kept=1 unlinked=1 flags=0x3000 encounter_refused=1 saved=1");

            long repeatBytes=0;
            for (int stage=0;stage<2;stage++)
            {
                long before=GC.GetAllocatedBytesForCurrentThread();
                for (int repeat=0;repeat<1024;repeat++)
                {
                    _events.Start(repeat&1); _events.Drain(); _events.Start(2); _events.Drain(); _events.Start(5); _events.Drain();
                    _events.Start(3+(repeat&1)); _events.Drain(); handoff.Finish(_events,handoff.Receipt); _events.Drain();
                }
                repeatBytes=GC.GetAllocatedBytesForCurrentThread()-before;
            }
            // Music commands are excluded: the shared audio owner resolves its bus by name on each tempo or transposition request.
            if (repeatBytes!=0) throw new Exception("The depth limit or battle entry registers allocate while they repeat: "+repeatBytes);
            GD.Print("XENO_AUTHORED_REGISTER_CONTRACT_OK depth_limit_and_battle_entry_bytes=",repeatBytes," repeat=1024 depth_limit=1 battle_entry=1 music_transpose=1 world_map_travel=1 record_overwrite=1 released_json=1");
            state.Events=null; field.Free();
            await ToSignal(GetTree().CreateTimer(.1),SceneTreeTimer.SignalName.Timeout); _audio.Free();
            await ToSignal(GetTree().CreateTimer(.1),SceneTreeTimer.SignalName.Timeout); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private void Run(int program)
    {
        _lastCommand=Error.Ok; _events.Start(program); _events.Drain();
        if (_lastCommand!=Error.Ok || _events.Status(program)!=FlowStatus.Complete) throw new Exception("A contract program did not complete: "+program+" "+_lastCommand);
    }
    private void Launch(int program,BattleHandoffState handoff,BattleHandoff expected)
    {
        _lastCommand=Error.Ok; _events.Start(program); _events.Drain();
        if (_lastCommand!=Error.Ok || handoff.Active!=expected) throw new Exception("A battle launch carried the wrong entry mode: "+handoff.Active);
        if (!handoff.Finish(_events,handoff.Receipt)) throw new Exception("A battle launch lost its owner."); _events.Drain();
    }
    private async System.Threading.Tasks.Task<Image> Frame()
    {
        for (int frame=0;frame<3;frame++) await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        var picture=GetViewport().GetTexture().GetImage(); picture.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) picture.LinearToSrgb(); return picture;
    }
    private static Color Sample(Image picture,Vector2 pixel)=>picture.GetPixel(Math.Clamp((int)pixel.X,0,picture.GetWidth()-1),Math.Clamp((int)pixel.Y,0,picture.GetHeight()-1));
    private static bool Green(Image picture,Vector2 pixel) { var color=Sample(picture,pixel); return color.G>.6f && color.R<.3f && color.B<.3f; }
    private static bool Blue(Image picture,Vector2 pixel) { var color=Sample(picture,pixel); return color.B>.6f && color.R<.3f && color.G<.3f; }
    private static bool Magenta(Image picture,Vector2 pixel) { var color=Sample(picture,pixel); return color.R>.6f && color.B>.6f && color.G<.3f; }
    private static MeshInstance3D Box(Node3D parent,Vector3 position,float size,Color color)
    {
        var box=new MeshInstance3D { Mesh=new BoxMesh { Size=new(size,size,size) },MaterialOverride=new StandardMaterial3D { ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded,AlbedoColor=color },Position=position };
        parent.AddChild(box); return box;
    }
    private static CharacterState Filled(int id)
    {
        var character=new CharacterState(id); int value=1000+id*1000;
        foreach (var member in typeof(CharacterState).GetFields(BindingFlags.Public|BindingFlags.Instance))
        {
            if (member.FieldType==typeof(int)) member.SetValue(character,value++);
            else if (member.FieldType==typeof(uint)) member.SetValue(character,(uint)value++);
            else if (member.FieldType==typeof(long)) member.SetValue(character,(long)value++);
            else if (member.FieldType==typeof(bool)) member.SetValue(character,((value++^id)&1)!=0);
            else throw new Exception("An uncompared character field was introduced: "+member.Name);
        }
        character.Hp=7+id; character.Ep=3+id;
        foreach (var property in typeof(CharacterState).GetProperties(BindingFlags.Public|BindingFlags.Instance))
        {
            if (property.PropertyType==typeof(int[]) && property.GetValue(character) is int[] words) for (int index=0;index<words.Length;index++) words[index]=value++;
            else if (property.PropertyType==typeof(int) && property.SetMethod?.IsPublic==true) property.SetValue(character,value++);
        }
        foreach (var member in typeof(GearState).GetFields(BindingFlags.Public|BindingFlags.Instance))
        {
            if (member.FieldType==typeof(int)) member.SetValue(character.Gear,value++);
            else if (member.FieldType==typeof(long)) member.SetValue(character.Gear,(long)value++);
            else throw new Exception("An uncompared Gear field was introduced: "+member.Name);
        }
        foreach (var property in typeof(GearState).GetProperties(BindingFlags.Public|BindingFlags.Instance)) if (property.PropertyType==typeof(int) && property.SetMethod?.IsPublic==true) property.SetValue(character.Gear,value++);
        character.Gear.Hp=10+id; character.Gear.Fuel=20+id; return character;
    }
    /// <summary>Every public member of the retail records must match; identity and the state kept outside them must not be compared.</summary>
    private static int Compare(CharacterState source,CharacterState destination)
    {
        int compared=0;
        foreach (var member in typeof(CharacterState).GetFields(BindingFlags.Public|BindingFlags.Instance))
        {
            if (member.Name is nameof(CharacterState.Mounted) or nameof(CharacterState.Available) or nameof(CharacterState.PartyLocked)) continue;
            if (!Equals(member.GetValue(source),member.GetValue(destination))) throw new Exception("The overwrite missed "+member.Name); compared++;
        }
        foreach (var property in typeof(CharacterState).GetProperties(BindingFlags.Public|BindingFlags.Instance))
        {
            if (property.Name is nameof(CharacterState.Id) or nameof(CharacterState.InEncounter) or nameof(CharacterState.Gear)) continue;
            if (property.GetValue(source) is int[] words) { if (!words.AsSpan().SequenceEqual((int[])property.GetValue(destination)!)) throw new Exception("The overwrite missed "+property.Name); }
            else if (!Equals(property.GetValue(source),property.GetValue(destination))) throw new Exception("The overwrite missed "+property.Name);
            compared++;
        }
        foreach (var member in typeof(GearState).GetFields(BindingFlags.Public|BindingFlags.Instance)) { if (!Equals(member.GetValue(source.Gear),member.GetValue(destination.Gear))) throw new Exception("The overwrite missed Gear."+member.Name); compared++; }
        foreach (var property in typeof(GearState).GetProperties(BindingFlags.Public|BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length!=0) continue;
            if (property.GetValue(source.Gear) is int[] words) { if (!words.AsSpan().SequenceEqual((int[])property.GetValue(destination.Gear)!)) throw new Exception("The overwrite missed Gear."+property.Name); }
            else if (!Equals(property.GetValue(source.Gear),property.GetValue(destination.Gear))) throw new Exception("The overwrite missed Gear."+property.Name);
            compared++;
        }
        return compared;
    }
}
