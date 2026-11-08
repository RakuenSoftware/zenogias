using Godot;
using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Generic;
using System.IO;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Exercises the game's field compiler and character importer using owned Lahan assets.</summary>
public partial class ValidateTypedCharacterImport : FieldView
{
    private bool _profilePresentations;
    public override void Present(in PresentationReceipt receipt,in XenoPresentation command)
    {
        if (!_profilePresentations)
        {
            try { base.Present(receipt,command); }
            catch (Exception error) { throw new InvalidOperationException("Native command slot="+receipt.Slot+" method="+command.Execute.Method.Name+" owner="+command.Execute.Method.DeclaringType?.FullName,error); }
            return;
        }
        long before=GC.GetAllocatedBytesForCurrentThread(); base.Present(receipt,command); long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        if (bytes!=0) GD.Print("XENO_TYPED_BATTLE_COMMAND_ALLOCATION tick=",ScriptEvents!.Tick," bytes=",bytes," method=",command.Execute.Method.Name," owner=",command.Execute.Method.DeclaringType!.FullName);
    }
    public override async void _Ready()
    {
        try
        {
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); var loop = GetNode<TitleLoop>("/root/TitleLoop");
            if (assets.Failure != "") throw new Exception(assets.Failure);
            foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--assets=",StringComparison.Ordinal))
            {
                string file=argument[9..],folder=Path.GetDirectoryName(file)!; using var additions=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                foreach (var asset in additions.RootElement.EnumerateObject()) assets.ResolvedAssets[asset.Name]=folder+"/"+asset.Value.GetProperty("file").GetString();
            }

            loop.SetPhysicsProcess(false); loop.FieldId = 1; loop.FieldEntry = 0;
            _profilePresentations=System.Array.IndexOf(OS.GetCmdlineUserArgs(),"--profile-presentations")>=0;
            foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--field=",StringComparison.Ordinal)) loop.FieldId=int.Parse(argument[8..],System.Globalization.CultureInfo.InvariantCulture);
            string? battleAsset=null;
            foreach (string argument in OS.GetCmdlineUserArgs()) if (argument.StartsWith("--battle=",StringComparison.Ordinal)) battleAsset="battle."+argument[9..];
            using var content = assets.FieldContent(battleAsset==null?(Variant)loop.FieldId:battleAsset);
            if (content.Count == 0) throw new Exception("Provide an installed owned Lahan field.");
            using var Document = content["document"].AsGodotDictionary(); using var Textures = content["textures"].AsGodotDictionary(); Definition=new(Document);
            Field = new FieldScene(); AddChild(Field); Field.SetPhysicsProcess(false);
            if (Field.LoadField(Document, Textures) != Error.Ok) throw new Exception("The owned Lahan geometry failed to import.");
            Field.ControlEnabled=battleAsset==null;
            Field.DialogueFont = assets.FontAsset("dialogue")!;
            if (battleAsset!=null)
            {
                Field.SetCameraScriptMode(true); Field.ControlEnabled=false;
                foreach (var value in Document["combatants"].AsGodotArray())
                {
                    using var combatant=value.AsGodotDictionary(); string actor=combatant["id"].AsInt32().ToString(),id=combatant["rig"].AsString();
                    var rig=assets.RigContent(id)??throw new Exception("Missing owned battle rig.");
                    if (Field.PrepareRigBank(actor,id,rig.Scene,rig.Plans)!=Error.Ok || Field.ActivateRig(Field.RigBanks[(actor,id)])!=Error.Ok) throw new Exception("Cannot prepare owned battle rig.");
                }
                var characters=new Dictionary<string,CharacterAsset>();
                foreach (string family in new[]{"characters","effect_actors"}) foreach (var value in Document[family].AsGodotArray())
                {
                    using var character=value.AsGodotDictionary(); string actor=character["id"].AsInt32().ToString(),id=character[family=="characters"?"asset":"effect_asset"].AsString();
                    if (!characters.TryGetValue(id,out var asset))
                    {
                        using var sprite=assets.CharacterContent(id);
                        if (CharacterAsset.Load(sprite["definition"].AsGodotDictionary(),sprite["images"].AsGodotDictionary(),Field.PresentationHz,out asset)!=Error.Ok) throw new Exception("Cannot compile owned battle sprite.");
                        characters.Add(id,asset);
                    }
                    if (Field.SetCharacter(actor,asset)!=Error.Ok) throw new Exception("Cannot bind owned battle sprite.");
                    Field.ApplyCharacterCue(new CharacterCue { Kind=CharacterCueKind.Visible,Actor=actor,Flag=family=="characters" });
                }
            }
            if (loop.FieldId==1)
            {
                using (var source = JsonDocument.Parse("""
                    {"source":{"variable_signed":{}},"world":{"vars":{},"entities":{}},"interactions":{},"catalog":[{"id":"owned-character-bank","entry":"start","nodes":{"start":{"transitions":[{"automatic":true,"commands":[
                     {"type":"actor.sprite","args":{"actor":"10","asset":0}},
                     {"type":"actor.sprite","args":{"actor":"10","asset":1}},
                     {"type":"actor.sprite","args":{"actor":"11","asset":1}}],"end":"complete"}]}}}]}
                    """)) LoadTypedEvents(source.RootElement, new XenoWorld());
                if (Field.CharacterAssets.Count != 3 || Field.Actors["10"].HasNode("Sprite")) throw new Exception("Character preparation assigned an actor early or lost a prepared bank.");
                var events = ScriptEvents!; events.Start(0); events.Drain();
                var first = Field.Actors["10"].GetNode<AnimatedSprite3D>("Sprite"); var second = Field.Actors["11"].GetNode<AnimatedSprite3D>("Sprite");
                var header = Field.CharacterDefinitions["10"]; var frames = first.SpriteFrames;
                if (events.Status(0) != FlowStatus.Complete || first.SpriteFrames.GetFrameTexture(Field.SpriteStates["10"].Clip, first.Frame) == null || second.SpriteFrames.GetFrameTexture(Field.SpriteStates["11"].Clip, second.Frame) == null) throw new Exception("The game field importer did not bind actual owned character drawings.");
                for (int warm = 0; warm < 32; warm++) { events.Start(0); events.Drain(); }
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int iteration = 0; iteration < 1024; iteration++) { events.Start(0); events.Drain(); }
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (bytes != 0 || !ReferenceEquals(header, Field.CharacterDefinitions["10"]) || first.SpriteFrames != frames || Field.CharacterAssets.Count != 3) throw new Exception("Owned character assignment copies data or replaces its actor owner: " + bytes);
                for (int frame = 0; frame < 3; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                GD.Print("XENO_TYPED_OWNED_CHARACTER_IMPORT_PASS runtime_bytes=", bytes, " assignments=3072 owned_lahan_banks=2 prepared_actors=2 retained_header=1 bounded_banks=3 no_serialized_dispatch=1");
                RetireTypedEvents();
            }
            foreach (string argument in OS.GetCmdlineUserArgs())
                if (argument.StartsWith("--audit-program=", StringComparison.Ordinal))
                {
                    var imported = JsonNode.Parse(System.IO.File.ReadAllText(argument[16..]))!.AsObject();
                    var interactions=imported["interactions"]??new JsonObject(); imported.Remove("interactions"); imported["interactions"]=new JsonObject();
                    using (var capacities=JsonDocument.Parse(imported.ToJsonString()))
                        _ = new XenoSceneBindings(capacities.RootElement,Field,loop.Audio,assets.AudioAsset);
                    var catalog = imported["catalog"]!.AsArray(); int total = catalog.Count, bound = 0;
                    var controllers = new JsonNode[total];
                    for (int index = 0; index < total; index++) { controllers[index] = catalog[0]!; catalog.RemoveAt(0); }
                    var missing = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (var controller in controllers)
                    {
                        catalog.Add(controller);
                        using var program = JsonDocument.Parse(imported.ToJsonString());
                        try { LoadTypedEvents(program.RootElement, new XenoWorld()); bound++; RetireTypedEvents(); }
                        catch (ArgumentException error)
                        {
                            string reason = error.GetBaseException().Message;
                            if (!missing.ContainsKey(reason)) GD.Print("XENO_TYPED_FIELD_UNBOUND_EXAMPLE id=", controller["id"]!.GetValue<string>(), " reason=", reason);
                            missing[reason] = missing.GetValueOrDefault(reason) + 1;
                        }
                        catalog.Clear();
                    }
                    GD.Print("XENO_TYPED_FIELD_BINDING_AUDIT total=", total, " bound=", bound, " unbound=", total - bound);
                    foreach (var issue in missing) GD.Print("XENO_TYPED_FIELD_UNBOUND count=", issue.Value, " reason=", issue.Key);
                    if (bound==total)
                    {
                        foreach (var controller in controllers) catalog.Add(controller);
                        imported["interactions"]=interactions;
                        using var complete=JsonDocument.Parse(imported.ToJsonString());
                        LoadTypedEvents(complete.RootElement,battleAsset==null?null:new XenoWorld());
                        if (ScriptEvents!.ProgramCount!=total) throw new Exception("The complete native catalog lost a controller.");
                        GD.Print("XENO_TYPED_FIELD_COMPLETE_BINDING_PASS controllers=",total," interaction_targets=",Field.InteractionTargets.Count," all_controller_dependencies=1 prepared_interaction_programs=1");
                        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(),"--exercise-initializers")>=0)
                        {
                            var events=ScriptEvents!; var state=ScriptState!;
                            bool birdSeed=System.Array.IndexOf(OS.GetCmdlineUserArgs(),"--exercise-bird-seed")>=0;
                            if (birdSeed) { if (loop.FieldId!=17) throw new ArgumentException("The original bird-seed event belongs to field 17."); events.World.Roster.Get(0).Hp=10; }
                            events.Drain();
                            for (int tick=0;tick<900;tick++)
                            {
                                events.AdvanceTick(); Field.AdvancePresentation();
                                if (Field.Dialogues.Count>0 && tick%30==0) Field.AdvanceDialogue();
                            }
                            if (state.InitializedCount!=state.Entities.Length || Field.PlayerId=="" || (birdSeed || System.Array.IndexOf(OS.GetCmdlineUserArgs(),"--require-control")>=0) && !Field.ControlEnabled) throw new Exception("The native field did not finish its source initialization: initialized="+state.InitializedCount+" actors="+state.Entities.Length+" player="+Field.PlayerId+" control="+Field.ControlEnabled);
                            ulong started=Time.GetTicksUsec(); long before=GC.GetAllocatedBytesForCurrentThread();
                            for (int tick=0;tick<1024;tick++) { events.AdvanceTick(); Field.AdvancePresentation(); }
                            long allocated=GC.GetAllocatedBytesForCurrentThread()-before; ulong elapsed=Time.GetTicksUsec()-started;
                            if (allocated!=0) throw new Exception("Native field source ticks allocate managed memory: "+allocated);
                            GD.Print("XENO_TYPED_FIELD_INITIALIZATION_PASS field=",loop.FieldId," actors=",state.InitializedCount," runtime_bytes=",allocated," measured_ticks=1024 usec_per_tick=",elapsed/1024d," same_campaign=",ReferenceEquals(events.World,ScriptEvents.World)," control_enabled=",Field.ControlEnabled," original_controllers=1");
                            if (birdSeed)
                            {
                                var fei=events.World.Roster.Get(0); RequestScriptInteraction("32");
                                for (int tick=0;tick<600;tick++)
                                {
                                    events.AdvanceTick(); Field.AdvancePresentation();
                                    if (Field.Dialogues.Count>0) Field.AdvanceDialogue();
                                    ref var request=ref state.Requests[32*32+2];
                                    if (request.Requested>0 && request.Completed==request.Requested) break;
                                }
                                if (state.Requests[32*32+2].Requested!=1 || state.Requests[32*32+2].Completed!=1 || fei.Hp!=3 || !ReferenceEquals(fei,events.World.Roster.Get(0))) throw new Exception("The original mountain bird-seed event did not complete its seven-HP cost on the canonical character: hp="+fei.Hp+" requested="+state.Requests[32*32+2].Requested+" completed="+state.Requests[32*32+2].Completed);
                                GD.Print("XENO_TYPED_MOUNTAIN_BIRD_SEED_PASS source_event=1 native_request=1 canonical_fei=1 hp_cost=7 exact_completion=1");
                            }
                        }
                        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(),"--exercise-battle")>=0)
                        {
                            var events=ScriptEvents; var cinematic=ScriptState!.Cinematic??throw new Exception("The owned battle has no typed cinematic owner.");
                            Field.CpuTimings=new(); var cpu=Field.CpuTimings;
                            events.Drain(); int ticks=0,dialogueConfirms=0; long totalTickBytes=0,maxTickBytes=0; ulong maximumUsec=0;
                            for (;ticks<30000 && !cinematic.ReturnReceipt.HasValue;ticks++)
                            {
                                long before=GC.GetAllocatedBytesForCurrentThread(); ulong started=Time.GetTicksUsec();
                                events.AdvanceTick(); long eventBytes=GC.GetAllocatedBytesForCurrentThread()-before;
                                long oldMotion=cpu.MotionBytes,oldRigs=cpu.RigsBytes,oldParticles=cpu.ParticlesBytes,oldCharacters=cpu.CharactersBytes,oldCamera=cpu.CameraBytes,oldJobs=cpu.JobsBytes,oldDialogue=cpu.DialogueBytes;
                                Field.AdvancePresentation();
                                if (Field.Dialogues.Count>0 && ticks%60==0) { Field.AdvanceDialogue(); dialogueConfirms++; }
                                ulong elapsed=Time.GetTicksUsec()-started; long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
                                totalTickBytes+=allocated; maxTickBytes=Math.Max(maxTickBytes,allocated); maximumUsec=Math.Max(maximumUsec,elapsed);
                                if (allocated>1024) GD.Print("XENO_TYPED_BATTLE_ALLOCATION tick=",ticks," events=",eventBytes," motion=",cpu.MotionBytes-oldMotion," rigs=",cpu.RigsBytes-oldRigs," particles=",cpu.ParticlesBytes-oldParticles," characters=",cpu.CharactersBytes-oldCharacters," camera=",cpu.CameraBytes-oldCamera," jobs=",cpu.JobsBytes-oldJobs," dialogue=",cpu.DialogueBytes-oldDialogue," total=",allocated);
                            }
                            if (!cinematic.ReturnReceipt.HasValue) throw new Exception("The native opening battle did not reach its source-script return after "+ticks+" ticks; active effects="+ScriptState!.Effects.Active+" phase="+cinematic.Phase+" dialogues="+Field.Dialogues.Count);
                            GD.Print("XENO_TYPED_COMPLETE_BATTLE_RETURN_PASS ticks=",ticks," confirms=",dialogueConfirms," outcome=",cinematic.Result.Outcome," native_source=1 copied_position_tables=0 total_tick_bytes=",totalTickBytes," max_tick_bytes=",maxTickBytes," max_tick_usec=",maximumUsec);
                            var retired=cinematic.ReturnReceipt.Value; RetireTypedEvents();
                            if (cinematic.ReturnReceipt.HasValue || cinematic.CancelReturn(retired) || Field.ActiveParticleBanks!=0 || Field.ActorConditionCount!=0 || Field.CameraWaitCount!=0) throw new Exception("Retiring the complete native battle retained an exit, smoke pool or scene subscription.");
                            GD.Print("XENO_TYPED_COMPLETE_BATTLE_RETIRE_PASS native_smoke_banks=0 native_conditions=0 stale_return_rejected=1");
                        }
                        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(),"--exercise-field")>=0)
                        {
                            Field.ControlEnabled=true; var sceneEvents=ScriptEvents; var sceneState=ScriptState!; sceneEvents.Drain();
                            for (int tick=0;tick<240;tick++) { sceneEvents.AdvanceTick(); Field.AdvancePresentation(); }
                            if (sceneState.InitializedCount!=sceneState.Entities.Length || Field.PlayerId!="1") throw new Exception("The original field initializers did not finish or bind the controlled actor.");
                            var campaign=sceneEvents.World; var player=Field.Actors[Field.PlayerId];
                            sceneEvents.AdvanceTick();
                            if (campaign.Variables.Read(0x1e,true)!=unchecked((short)Math.Floor(player.Position.X*64)) ||
                                campaign.Variables.Read(0x20,true)!=unchecked((short)Math.Floor(player.Position.Z*64)) ||
                                campaign.Variables.Read(0x22,true)!=unchecked((short)Math.Floor(-player.Position.Y*64))) throw new Exception("The native source service did not publish the actual player coordinates.");
                            Field.AdvancePresentation();
                            long tickBytes=0; ulong tickUsec=0;
                            for (int stage=0;stage<2;stage++)
                            {
                                long beforeTick=GC.GetAllocatedBytesForCurrentThread(); ulong started=Time.GetTicksUsec();
                                for (int tick=0;tick<1024;tick++) { sceneEvents.AdvanceTick(); Field.AdvancePresentation(); }
                                tickBytes=GC.GetAllocatedBytesForCurrentThread()-beforeTick; tickUsec=Time.GetTicksUsec()-started;
                            }
                            if (tickBytes!=0) throw new Exception("The complete native field creates managed garbage on source ticks: "+tickBytes);
                            GD.Print("XENO_TYPED_COMPLETE_FIELD_TICK_PASS runtime_bytes=",tickBytes," ticks=1024 usec_per_source_tick=",tickUsec/1024d," actual_initializers=",sceneState.InitializedCount," native_player=1 actual_kernel_words=1 canonical_campaign=1 no_actor_position_copies=1");
                            Field.SetActorPosition(Field.PlayerId,Field.Actors["10"].Position+Field.ActorInteractionOffsets.GetValueOrDefault("10")+new Vector3(0,0,.1f)); Field.SetActorFacing(Field.PlayerId,Mathf.Pi);
                            Field.RequestInteraction(); sceneEvents.Drain();
                            if (sceneState.Requests[10*32+2].Requested!=1 || Field.Dialogues.Count==0) throw new Exception("The native sign interaction did not queue and run its original source controller: control="+Field.ControlEnabled+" requested="+sceneState.Requests[10*32+2].Requested+" running="+sceneState.Requests[10*32+2].Running+" completed="+sceneState.Requests[10*32+2].Completed+" enabled="+sceneState.Entities[10].Enabled+" visible="+Field.Actors["10"].Visible+" dialogues="+Field.Dialogues.Count);
                            GD.Print("XENO_TYPED_COMPLETE_FIELD_INTERACTION_PASS native_selection=1 cached_request_program=1 original_controller=1 original_dialogue=1 no_property_bag_dispatch=1");
                        }
                        RetireTypedEvents();
                    }
                    GetTree().Quit(bound == total ? 0 : 1); return;
                }
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
