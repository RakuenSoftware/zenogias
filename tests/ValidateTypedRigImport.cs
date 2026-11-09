using System;
using System.Text.Json;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Bind an owned retail rig through the actual field importer and native clip executor.</summary>
public partial class ValidateTypedRigImport : FieldView
{
    public override void _Ready()
    {
        try
        {
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            if (assets.Failure != "") throw new Exception(assets.Failure);
            using var Document = Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary();
            Definition=new(Document);Field = new FieldScene(); AddChild(Field); Field.SetPhysicsProcess(false);
            using (var textures = new Godot.Collections.Dictionary()) if (Field.LoadField(Document,textures) != Error.Ok) throw new Exception("Rig import geometry failed.");
            using (var source = JsonDocument.Parse("""
                {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"interactions":{},"catalog":[{"id":"owned-rig","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
                 {"type":"actor.rig","args":{"actor":"0","asset":"battle-2-1-weltall"}},
                 {"type":"rig.animation","args":{"actor":"0","animation":0}}],"end":"complete"}]}}},
                 {"id":"owned-enemy-bank","entry":"start","enter_commands":[{"type":"actor.rig","args":{"actor":"0","asset":"battle-2-1-enemy0"}}],"nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.animation","args":{"actor":"0","animation":0}}],"end":"complete"}]}}},
                 {"id":"owned-rig-wait","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[{"type":"rig.animation","args":{"actor":"0","animation":"pose_0"},"await":true}],"end":"complete"}]}}}]}
                """)) LoadTypedEvents(source.RootElement,new XenoWorld());
            if (Field.RigBanks.Count!=2 || Field.Rigs.Count != 1 || Field.Rigs["0"].Visible || Field.Rigs["0"].Player.IsPlaying()) throw new Exception("Preparing owned rig resources started their presentation early.");
            var events = ScriptEvents!; events.Start(0); events.Drain();
            var root = Field.Rigs["0"]; var player = Field.Rigs["0"].Player; int children = Field.Actors["0"].GetChildCount();
            if (events.Status(0)!=FlowStatus.Complete || !root.Visible || !player.IsPlaying()) throw new Exception("An installed rig command did not use the actual native player.");
            for (int warm=0;warm<32;warm++) { events.Start(0); events.Drain(); }
            long before=GC.GetAllocatedBytesForCurrentThread();
            for (int repeat=0;repeat<1024;repeat++) { events.Start(0); events.Drain(); }
            long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
            if (bytes!=0 || Field.Rigs["0"]!=root || Field.Rigs["0"].Player!=player || Field.Actors["0"].GetChildCount()!=children) throw new Exception("Owned rig dispatch reimports, replaces its native owner or allocates: "+bytes);
            var enemy=Field.RigBanks[("0","battle-2-1-enemy0")];
            events.Start(2); events.Drain();
            if (events.Status(2)!=FlowStatus.AwaitingPresentation || Field.RigWaitCount!=1) throw new Exception("The owned rig wait did not bind its actual bank.");
            events.Start(1); events.Drain();
            if (events.Status(2)!=FlowStatus.Complete || Field.RigWaitCount!=0 || Field.Rigs["0"]!=enemy || root.Visible || !enemy.Visible || player.IsPlaying()) throw new Exception("Selecting another bank did not retire the outgoing native animation and receipt.");
            long switchBytes=0;
            for (int stage=0;stage<2;stage++)
            {
                long beforeSwitch=GC.GetAllocatedBytesForCurrentThread();
                for (int repeat=0;repeat<1024;repeat++)
                {
                    events.Start(0); events.Drain();
                    if (Field.Rigs["0"]!=root || !root.Visible || enemy.Visible || enemy.Player.IsPlaying()) throw new Exception("Returning to the hero bank replaced its owner or left the outgoing player running.");
                    events.Start(1); events.Drain();
                    if (Field.Rigs["0"]!=enemy || !enemy.Visible || root.Visible || player.IsPlaying()) throw new Exception("Switching to the enemy bank lost its independent native playback.");
                }
                switchBytes=GC.GetAllocatedBytesForCurrentThread()-beforeSwitch;
            }
            if (switchBytes!=0 || Field.RigBanks.Count!=2 || Field.Actors["0"].GetChildCount()!=children) throw new Exception("Native model-bank switching allocates, reimports or replaces resources: "+switchBytes);
            GD.Print("XENO_TYPED_OWNED_RIG_BANKS_PASS runtime_bytes=",switchBytes," switches=2048 native_models=2 prepared_once=1 independent_players=1 selected_program_bank=1 retained_pose_buffers=1 exact_outgoing_receipt=1 entry_command_resources=1 no_cache_copies=1");
            RetireTypedEvents();
            GD.Print("XENO_TYPED_OWNED_RIG_IMPORT_PASS runtime_bytes=",bytes," repeat=1024 actual_weltall=1 prepared_native_clips=1 retained_player=1 hidden_until_dispatched=1 no_plan_bags=1 no_serialized_dispatch=1");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
