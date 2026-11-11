using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Retail field registers that scripts read back, run through compiled instructions against the shared scene
/// and audio owners: the d5 button mask (800b217a), the 99 / fe 6d camera snapshot (800af938 / 800af936 / 800af930),
/// the camera goals read by ad/ae/60/64 (800af8c0 / 800af8b0) and a 74 sound selected by a variable.</summary>
public partial class FieldRegisterContracts : Node, IFlowPresentation<XenoPresentation>
{
    public override async void _Ready()
    {
        try
        {
            Run(this);
            // Audio playback retires on the host mixer. Keep its buses alive across that retirement.
            await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout);
            _audio.Free();
            await ToSignal(GetTree().CreateTimer(.1), SceneTreeTimer.SignalName.Timeout); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    public void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        if (command.Execute(_events.World, receipt) != Error.Ok) throw new Exception("A bound scene command failed.");
        if (receipt.Awaited && !command.OwnsCompletion && !_events.Complete(receipt)) throw new Exception("An immediate scene command lost its owner.");
    }
    public void Cancel(in PresentationReceipt receipt) { }
    public void Run(Node host)
    {
        _audio = new AudioDirector(); host.AddChild(_audio); _audio.PresentationHz = 30;
        using var stream = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = 6000, Data = new byte[400] };
        var world = new XenoWorld(); world.Roster.AddInactive(new CharacterState(0) { Hp = 10000, MaxHp = 10000 }); world.Roster.SetActive(new[] { 0 });
        var registerScene=new FieldScene(); host.AddChild(registerScene); registerScene.SetPhysicsProcess(false);
        using (var geometry=Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[{"vertices":[[-100,0,-100],[100,0,-100],[100,0,100],[-100,0,100]],"triangles":[{"vertices":[0,2,1]},{"vertices":[0,3,2]}]}]}""").AsGodotDictionary())
        using (var images=new Godot.Collections.Dictionary()) if (registerScene.LoadField(geometry,images)!=Error.Ok) throw new Exception("Register geometry did not load.");
        XenoFieldState registers; XenoSceneBindings registerBindings; int registerLoads=0;
        using (var source=JsonDocument.Parse("""
            {"source":{"variable_signed":{"1024":true,"1026":true,"1028":true,"1030":true,"1032":true,"1034":true,"1036":true}},
             "world":{"vars":{"1024":0,"1026":0,"1028":0,"1030":0,"1032":0,"1034":0,"1036":0},"entities":{
              "0":{"initialized":true,"enabled":true,"update_tick":0,"flags0":16384,"flags4":0,"destination":{"x":0,"z":0},"dialogue_style":{"x":0,"y":0,"width":0,"height":0,"flags":0}}}},
             "catalog":[
              {"id":"mask-right","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["input","enabled_mask"],"value":57215}],"end":"complete"}]}}},
              {"id":"mask-all","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["input","enabled_mask"],"value":0}],"end":"complete"}]}}},
              {"id":"mask-none","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"effects":[{"op":"set","path":["input","enabled_mask"],"value":65535}],"end":"complete"}]}}},
              {"id":"player","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"actor.update","args":{"actor":"0","continuous":true}}],"end":"complete"}]}}},
              {"id":"rotate","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.orbit_control","args":{"enabled":true,"step_radians":0.7853981633974483,"ticks":8}}],"end":"complete"}]}}},
              {"id":"snapshot","entry":"start","nodes":{
               "start":{"transitions":[{"automatic":true,"commands":[{"type":"camera.geometry","args":{"sector":1,"pitch":25,"focal":512}}],"to":"take"}]},
               "take":{"transitions":[{"automatic":true,"effects":[
                {"op":"copy","path":["presentation","camera","snapshot","heading"],"value_path":["presentation","camera","follow","heading"]},
                {"op":"copy","path":["presentation","camera","snapshot","pitch"],"value_path":["presentation","camera","follow","pitch"]},
                {"op":"copy","path":["presentation","camera","snapshot","distance"],"value_path":["presentation","camera","follow","distance"]},
                {"op":"copy","path":["vars","1024"],"value_path":["presentation","camera","snapshot","heading"],"rounding":"floor","bits":16,"signed":true},
                {"op":"copy","path":["vars","1026"],"value_path":["presentation","camera","snapshot","pitch"],"rounding":"floor","bits":16,"signed":true},
                {"op":"copy","path":["vars","1028"],"value_path":["presentation","camera","snapshot","distance"],"rounding":"floor","bits":16,"signed":true}],"end":"complete"}]}}},
              {"id":"restore","entry":"start","nodes":{
               "start":{"transitions":[{"automatic":true,"effects":[
                {"op":"set","path":["presentation","camera","snapshot","distance"],"value":384},
                {"op":"set","path":["presentation","camera","snapshot","heading"],"value":-512},
                {"op":"copy","path":["vars","1030"],"value_path":["presentation","camera","snapshot","distance"],"rounding":"floor","bits":16,"signed":true}],"to":"apply"}]},
               "apply":{"transitions":[{"automatic":true,"commands":[{"type":"camera.geometry","args":{"sector":0,"pitch":30},"args_from":{"focal":["vars","1030"]}}],"end":"complete"}]}}},
              {"id":"goal-track","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
               {"type":"camera.response","args":{"target":12,"eye":12,"quantum":0.015625,"fraction_bits":16,"invert_y":true}},
               {"type":"camera.script","args":{"enabled":true}},{"type":"camera.snap","args":{"component":"target","destination":{"x":0,"y":0,"z":0}}},
               {"type":"camera.point","args":{"component":"target","role":"start","position":{"x":0,"y":0,"z":0}}},
               {"type":"camera.point","args":{"component":"target","role":"end","position":{"x":12,"y":0,"z":0}}},
               {"type":"camera.interpolate","args":{"component":"target","ticks":4}}],"end":"complete"}]}}},
              {"id":"goal-read","entry":"start","nodes":{
               "start":{"transitions":[{"automatic":true,"effects":[
                {"op":"copy","path":["vars","1032"],"value_path":["presentation","camera","target","goal","x"],"scale":64,"rounding":"floor","bits":16,"signed":true},
                {"op":"copy","path":["vars","1034"],"value_path":["presentation","camera","target","current","x"],"scale":64,"rounding":"floor","bits":16,"signed":true}],
                "commands":[{"type":"camera.capture","args":{"target":true,"position":false},"await":true}],"to":"captured"}]},
               "captured":{"transitions":[{"action":"event.complete","when":{"scope":"facts","path":["command_id"],"value_path":["_event_pending","goal-read"]},
                "effects":[{"op":"copy","scope":"facts","path":["presentation","camera","target","end"],"value_path":["target"]}],"end":"complete"}]}}},
              {"id":"variable-sound","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
               {"type":"sound.play","args":{"assets":{"2":"field-bank-3.2","5":5},"channel":3,"volume":1.0,"pan":0.0},"args_from":{"asset":["vars","1036"]}}],"end":"complete"}]}}}]}
            """))
        {
            registerBindings=new XenoSceneBindings(source.RootElement,registerScene,_audio,(family,id)=>{registerLoads++;return family=="sound" && id is "field-bank-3.2" or "5"?stream:null;});
            var catalog=source.RootElement.GetProperty("catalog"); var compiled=new FlowProgram<XenoWorld,XenoPresentation>[catalog.GetArrayLength()];
            for (int slot=0;slot<compiled.Length;slot++) compiled[slot]=FlowProgram<XenoWorld,XenoPresentation>.Compile(catalog[slot],registerBindings);
            registerBindings.Seal(); _events=new(world,compiled,this,registerBindings.ClockObservers); registers=registerBindings.Field; registers.Events=_events;
        }
        const int MaskRight=0,MaskAll=1,MaskNone=2,Player=3,Rotate=4,Snapshot=5,Restore=6,GoalTrack=7,GoalRead=8,VariableSound=9;
        if (registers.Input.EnabledMask!=0xffff || registerLoads!=2) throw new Exception("A field must start with every button enabled and resolve a variable sound's table once: "+registerLoads);
        if (registerScene.AttachPlayer("0",registerScene.WalkmeshLayers[0],0)!=Error.Ok) throw new Exception("The masked controller could not attach its body.");
        registerScene.ControlEnabled=true; registerScene.CameraScriptMode=true; registerScene.Camera.GlobalTransform=Transform3D.Identity;
        // d5 df7f: right (0x2000) and jump (0x80) are masked out of held, pressed and accumulated words.
        _events.Start(MaskRight); _events.Drain(); registerBindings.InputButtons(world,0x20a0);
        if (registers.Input.Buttons!=0x20 || registers.Input.Pressed!=0x20 || registers.Input.Accumulated!=0x20 || registers.Input.Raw!=0x20a0) throw new Exception("The button mask did not filter the source pad word.");
        _events.Start(Player); _events.Drain(); registerScene.AdvancePresentation(); registerBindings.ClearInputEdges(world);
        if (registerScene.Actors["0"].Position!=Vector3.Zero) throw new Exception("A masked direction still moved the controlled actor.");
        // Retail masks the press word too (80074754): a button held through the unmask is held, not pressed.
        _events.Start(MaskNone); _events.Drain(); registerBindings.InputButtons(world,0x20a0);
        if (registers.Input.Buttons!=0x20a0 || registers.Input.Pressed!=0 || registers.Input.Accumulated!=0x20a0) throw new Exception("Unmasking fabricated a press edge for a held button.");
        _events.Start(Player); _events.Drain(); registerScene.AdvancePresentation(); registerBindings.ClearInputEdges(world);
        if (registerScene.Actors["0"].Position.X<=0) throw new Exception("An enabled direction did not reach the controlled actor.");
        registerBindings.InputButtons(world,0x2020); registerBindings.InputButtons(world,0x20a0);
        if (registers.Input.Pressed!=0x80) throw new Exception("A fresh press under an open mask lost its edge.");
        registerBindings.InputButtons(world,0); registerBindings.ClearInputEdges(world);
        // Manual rotation reads the masked pad in retail; the script's request survives the mask.
        _events.Start(MaskAll); _events.Drain(); _events.Start(Rotate); _events.Drain();
        if (registerScene.CameraOrbitControlEnabled || !registers.CameraOrbitControl.Enabled) throw new Exception("A fully masked pad still rotated the camera or forgot the script's request.");
        _events.Start(MaskNone); _events.Drain(); _events.Start(Rotate); _events.Drain();
        if (!registerScene.CameraOrbitControlEnabled) throw new Exception("An open mask blocked camera rotation.");
        // a0 sector 1 stores ((1+4)&7)<<9 at 800af9e6; 99 / fe 6d copy heading, pitch and distance*zoom>>12.
        _events.Start(Snapshot); _events.Drain();
        if (registers.Variables.Read(1024,true)!=0xa00 || registers.Variables.Read(1026,true)!=25 || registers.Variables.Read(1028,true)!=512) throw new Exception("The camera snapshot is not in retail units: "+registers.Variables.Read(1024,true)+" "+registers.Variables.Read(1026,true)+" "+registers.Variables.Read(1028,true));
        registerScene.CameraScale=.5f; _events.Start(Snapshot); _events.Drain();
        if (registers.Variables.Read(1028,true)!=256 || registers.Camera.SnapshotDistance!=256) throw new Exception("The snapshot distance ignored the camera zoom.");
        registerScene.CameraScale=1;
        // b1 overwrites the distance register; a0 with that variable restores it as the projection distance.
        _events.Start(Restore); _events.Drain();
        if (registers.Camera.SnapshotDistance!=384 || registers.Camera.SnapshotHeading!=-512 || registers.Variables.Read(1030,true)!=384 || registerScene.CameraDistance!=12 || registerScene.OrbitHeading!=Mathf.Pi || !Mathf.IsEqualApprox(registerScene.OrbitPitch,Mathf.DegToRad(30f))) throw new Exception("A snapshot register did not restore the camera through a0.");
        // The track moves the goal (800af8c0); the drawn target (800af890) eases after it at the response rate.
        _events.Start(GoalTrack); _events.Drain(); registerScene.AdvancePresentation(); registerScene.AdvancePresentation();
        if (registerScene.CameraTargetGoal!=new Vector3(6,0,0) || registerScene.CameraTarget.X<=0 || registerScene.CameraTarget.X>=6) throw new Exception("The camera goal and its eased position are not distinct: "+registerScene.CameraTargetGoal+" "+registerScene.CameraTarget);
        _events.Start(GoalRead); _events.Drain();
        long goalWord=registers.Variables.Read(1032,true),drawnWord=registers.Variables.Read(1034,true);
        if (goalWord!=384 || drawnWord<=0 || drawnWord>=384 || registerScene.CameraPoints[(int)CameraPart.Target]!=new CameraPoint(new(6,0,0),new(6,0,0)) || _events.Status(GoalRead)!=FlowStatus.Complete) throw new Exception("ad or a 60 capture read the eased camera instead of its goal: "+goalWord+" "+drawnWord);
        // 74 with a variable: the table is prepared at load; zero releases the channel like retail's voiceless sound.
        long played=_audio.SoundSerial;
        registers.Variables.Write(1036,5); _events.Start(VariableSound); _events.Drain();
        registers.Variables.Write(1036,2); _events.Start(VariableSound); _events.Drain();
        if (_audio.SoundSerial!=played+2) throw new Exception("A variable sound did not play its selected installed sound.");
        registers.Variables.Write(1036,0); _events.Start(VariableSound); _events.Drain();
        if (_audio.SoundSerial!=played+2 || registerLoads!=2) throw new Exception("Sound zero played a voice or a variable sound loaded at dispatch.");
        long registerBytes=0;
        for (int stage=0;stage<2;stage++)
        {
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++)
            {
                _events.Start(repeat%2==0?MaskRight:MaskNone); _events.Drain(); registerBindings.InputButtons(world,repeat%4<2?0x20a0:0); registerBindings.ClearInputEdges(world);
                _events.Start(Snapshot); _events.Drain(); _events.Start(Restore); _events.Drain(); _events.Start(GoalRead); _events.Drain();
                registers.Variables.Write(1036,repeat%3==0?0:repeat%3==1?2:5); _events.Start(VariableSound); _events.Drain();
            }
            registerBytes=GC.GetAllocatedBytesForCurrentThread()-before;
        }
        if (registerBytes!=0) throw new Exception("Button masks, camera registers or variable sounds allocate: "+registerBytes);
        // A value outside the proven table is a conversion fault, never a silent substitute.
        registers.Variables.Write(1036,3); bool rejected=false;
        try { _events.Start(VariableSound); _events.Drain(); } catch (Exception) { rejected=true; }
        if (!rejected) throw new Exception("An uninstalled variable sound was accepted.");
        GD.Print("XENO_TYPED_FIELD_REGISTERS_PASS runtime_bytes=",registerBytes," repeat=1024 button_mask=1 raw_press_edges=1 masked_movement=1 masked_rotation=1 snapshot_retail_units=1 zoomed_distance=1 register_restore=1 goal_not_drawn=1 goal_capture=1 variable_sound_table=1 sound_zero_release=1 unknown_sound_rejected=1 released_json=1");
        registers.Events=null; _audio.StopSound(3); registerScene.Free();
        GD.Print("XENO_FIELD_REGISTER_CONTRACT_OK");
    }
}
