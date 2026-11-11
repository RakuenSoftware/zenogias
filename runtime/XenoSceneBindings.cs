using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

/// <summary>Compiles scene instructions into calls on the shared renderer and audio owners.</summary>
public sealed partial class XenoSceneBindings : XenoFieldBindings<XenoPresentation>, IFlowCompletionBindings<XenoWorld, XenoPresentation>
{
    private readonly FieldScene _scene;
    private readonly AudioDirector _audio;
    private readonly Func<string, string, AudioStream?> _loadAudio;
    private readonly Func<int, bool, Texture2D?>? _loadPortrait;
    private readonly Func<JsonElement, XenoPresentation>? _bindCharacter, _bindRig;
    private readonly IReadOnlyDictionary<int,string>? _partyActors;
    private readonly Dictionary<int, DialoguePortrait> _portraits = new();
    private readonly Dictionary<(string Family, string Id), AudioStream> _streams = new();
    private readonly HashSet<FieldDialogueStyle> _dialogueStyles = new();
    private readonly bool _battlePresentation;
    public XenoSceneBindings(JsonElement program, FieldScene scene, AudioDirector audio, Func<string, string, AudioStream?> loadAudio, Func<int, bool, Texture2D?>? loadPortrait = null, Func<JsonElement, XenoPresentation>? bindCharacter = null, Func<JsonElement, XenoPresentation>? bindRig = null,FieldCheckpointState? checkpoint=null,IReadOnlyDictionary<int,string>? partyActors=null,XenoWorld? campaign=null,IReadOnlyList<string?>? gearSlotActors=null) : base(program,checkpoint:checkpoint)
    {
        _partyActors=partyActors;
        for(int slot=0;slot<3;slot++)
        {
            // The Gear actor that OP5C registered for a party slot (8006f990); 255 while none is.
            int selected=slot;string address="gear_actors/"+slot;
            ReadOnlyInteger(address,_=>gearSlotActors!=null && selected<gearSlotActors.Count && gearSlotActors[selected] is { } actor?int.Parse(actor,CultureInfo.InvariantCulture):255);
            ReadDependency(address,"_event_clock");
        }
        for(int slot=0;slot<3;slot++)
        {
            int selected=slot;string address="party_actors/"+slot;
            ReadOnlyInteger(address,world=>partyActors!=null && partyActors.TryGetValue(world.PartyIdentity(selected),out string? actor)?int.Parse(actor,CultureInfo.InvariantCulture):255);
            ReadDependency(address,"party");ReadDependency(address,"_event_clock");
        }

        _scene = scene; _audio = audio; _loadAudio = loadAudio; _loadPortrait = loadPortrait; _bindCharacter = bindCharacter; _bindRig = bindRig;
        ReadOnlyText("player/id",_=>scene.PlayerId);
        Number("player/position/x",_=>scene.Actors.TryGetValue(scene.PlayerId,out var player)?player.Position.X:0,(_,value)=>{if(scene.Actors.TryGetValue(scene.PlayerId,out var player)){var point=player.Position;point.X=(float)value;player.Position=point;}});
        Number("player/position/y",_=>scene.Actors.TryGetValue(scene.PlayerId,out var player)?player.Position.Y:0,(_,value)=>{if(scene.Actors.TryGetValue(scene.PlayerId,out var player)){var point=player.Position;point.Y=(float)value;player.Position=point;}});
        Number("player/position/z",_=>scene.Actors.TryGetValue(scene.PlayerId,out var player)?player.Position.Z:0,(_,value)=>{if(scene.Actors.TryGetValue(scene.PlayerId,out var player)){var point=player.Position;point.Z=(float)value;player.Position=point;}});
        ReadDependency("player/id","_event_clock");
        foreach(string axis in new[]{"x","y","z"})ReadDependency("player/position/"+axis,"_event_clock");
        var field = Field;
        _battlePresentation=field.Cinematic!=null || program.GetProperty("source").TryGetProperty("battle",out _);
        // The boundary belongs to the field overlay: a converted disc field starts at it, while battles, the world
        // map and programs without a source field keep the scene camera's own far plane.
        if (!_battlePresentation && program.GetProperty("source").TryGetProperty("field",out var sourceField) && sourceField.ValueKind==JsonValueKind.Number && !program.GetProperty("source").TryGetProperty("worldmap",out _)) ApplyDepthLimit(FieldEntryDepthLimit);
        if (_battlePresentation) _dialogueStyles.Add(new() { X=32767,Y=32767,Width=16,Height=8,Flags=496 }); else _dialogueStyles.Add(default);
        if (program.GetProperty("world").TryGetProperty("entities",out var styledActors))
            foreach (var actor in styledActors.EnumerateObject()) _dialogueStyles.Add(FieldDialogueStyle.Load(actor.Value.GetProperty("dialogue_style")));
        if (program.GetProperty("world").TryGetProperty("presentation",out var scenePresentation) && scenePresentation.TryGetProperty("dialogue_style",out var dialogueStyle)) _dialogueStyles.Add(FieldDialogueStyle.Load(dialogueStyle));
        Record("checkpoint/position", _ => new Vector3(field.Checkpoint.Position.X, field.Checkpoint.Position.Y, field.Checkpoint.Position.Z),
            (_, point) => field.Checkpoint.Position = new(point.X, point.Y, point.Z),
            static source =>
            {
                foreach (var property in source.EnumerateObject()) if (property.Name is not ("x" or "y" or "z")) throw new ArgumentException("Unknown checkpoint position component.");
                var point = new Vector3(source.GetProperty("x").GetSingle(), source.GetProperty("y").GetSingle(), source.GetProperty("z").GetSingle());
                if (!point.IsFinite()) throw new ArgumentException("Invalid checkpoint position."); return point;
            }, "checkpoint/position/x", "checkpoint/position/y", "checkpoint/position/z");
        if (program.TryGetProperty("catalog", out var catalog))
        {
            int capacity = 0, rigCapacity = 0, distortionCapacity = 0;
            var particleCapacities=new int[8]; bool hasParticles=false;
            foreach (var flow in catalog.EnumerateArray())
            {
                int peak = 0, rigPeak = 0, distortionPeak = 0;
                var batches = new System.Collections.Generic.List<JsonElement>();
                var effectBatches=new List<JsonElement>();
                if (flow.TryGetProperty("enter",out var entryEffects)) effectBatches.Add(entryEffects);
                if (flow.TryGetProperty("on_end",out var endEffects)) effectBatches.Add(endEffects);
                if (flow.TryGetProperty("enter_commands",out var entryCommands)) batches.Add(entryCommands);
                if (flow.TryGetProperty("end_commands",out var endCommands)) batches.Add(endCommands);
                foreach (var node in flow.GetProperty("nodes").EnumerateObject()) foreach (var edge in node.Value.GetProperty("transitions").EnumerateArray())
                {
                    if (edge.TryGetProperty("commands",out var commands)) batches.Add(commands);
                    if (edge.TryGetProperty("effects",out var effects)) effectBatches.Add(effects);
                }
                foreach (var effectBatch in effectBatches) foreach (var effect in effectBatch.EnumerateArray())
                    if (effect.GetProperty("op").GetString()=="set" && effect.TryGetProperty("path",out var path) && path.GetArrayLength()!=0 && path[path.GetArrayLength()-1].GetString()=="dialogue_style") _dialogueStyles.Add(FieldDialogueStyle.Load(effect.GetProperty("value")));
                foreach (var batch in batches)
                {
                    int active = 0, rigs = 0, distortions = 0;
                    foreach (var command in batch.EnumerateArray())
                    {
                        if (command.GetProperty("type").GetString()=="particles.bank")
                        {
                            var particleArgs=command.GetProperty("args"); int bank=particleArgs.GetProperty("bank").GetInt32(), count=particleArgs.GetProperty("count").GetInt32();
                            if ((uint)bank>=8 || count<0 || count>32767) throw new ArgumentException("Invalid particle bank capacity.");
                            particleCapacities[bank]=Math.Max(particleCapacities[bank],count); hasParticles=true;
                        }
                        if (command.GetProperty("type").GetString() is "actor.motion_wait" or "actor.distance_wait" or "actor.turn_wait") active++;
                        if (command.GetProperty("type").GetString() == "screen.distortion_wait") distortions++;
                        if (command.GetProperty("type").GetString() is "rig.wait" or "rig.animation" or "rig.stop" && command.TryGetProperty("await",out var awaited) && awaited.GetBoolean()) rigs++;
                    }
                    peak = Math.Max(peak,active); rigPeak = Math.Max(rigPeak,rigs); distortionPeak = Math.Max(distortionPeak,distortions);
                }
                capacity = checked(capacity + peak); rigCapacity = checked(rigCapacity + rigPeak); distortionCapacity = checked(distortionCapacity + distortionPeak);
            }
            if (hasParticles && scene.PrepareParticles(particleCapacities)!=Error.Ok) throw new ArgumentException("Cannot prepare installed particle resources.");
            if (capacity != 0) scene.PrepareActorConditions(capacity);
            if (rigCapacity != 0) scene.PrepareRigWaits(rigCapacity);
            if (distortionCapacity != 0) scene.PrepareScreenDistortionWaits(distortionCapacity);
        }
        ReadOnlyInteger("presentation/actor_tick",_=>scene.ActorPresentationTick);
        ReadDependency("presentation/actor_tick","_event_clock");
        ReadOnlyText("encounters/controlled_actor",_=>scene.ControlEnabled?scene.PlayerId:"");
        ReadDependency("encounters/controlled_actor","_event_clock");
        RegisterCameraState(program);RegisterBattleDrawingState(program,campaign);RegisterPlayerControlState();
        if (field.Cinematic!=null)
            foreach (string resource in new[]{"gear_positions","gear_home"})
            {
                if (!program.GetProperty("world").TryGetProperty(resource,out var positions)) continue;
                foreach (var entry in positions.EnumerateObject())
                {
                    if (!scene.Actors.TryGetValue(entry.Name,out var actor)) throw new ArgumentException("No installed cinematic actor: "+entry.Name);
                    var home=new System.Numerics.Vector3(entry.Value.GetProperty("x").GetSingle(),entry.Value.GetProperty("y").GetSingle(),entry.Value.GetProperty("z").GetSingle());
                    string prefix=resource+"/"+entry.Name; bool live=resource=="gear_positions";
                    for (int index=0;index<3;index++)
                    {
                        int axis=index;
                        Number(prefix+"/"+"xyz"[axis],_=>live?actor.Position[axis]:home[axis],(_,_)=>throw new InvalidOperationException("Cinematic coordinate views are read-only."));
                    }
                    Record(prefix,_=>live?new System.Numerics.Vector3(actor.Position.X,actor.Position.Y,actor.Position.Z):home,(_,_)=>throw new InvalidOperationException("Cinematic coordinate views are read-only."),
                        static point=>new System.Numerics.Vector3(point.GetProperty("x").GetSingle(),point.GetProperty("y").GetSingle(),point.GetProperty("z").GetSingle()),prefix+"/x",prefix+"/y",prefix+"/z");
                    if (live) ReadDependency(prefix,"_event_clock");
                }
            }
        ReadDependency("input/buttons","_event_clock"); ReadDependency("input/pressed","_event_clock"); ReadDependency("input/accumulated","_event_clock");
        Number("presentation/particle_values/start_x",_=>field.ParticleOperands.StartX,(_,value)=>field.ParticleOperands.StartX=value);
        Number("presentation/particle_values/start_y",_=>field.ParticleOperands.StartY,(_,value)=>field.ParticleOperands.StartY=value);
        Number("presentation/particle_values/start_z",_=>field.ParticleOperands.StartZ,(_,value)=>field.ParticleOperands.StartZ=value);
        Number("presentation/particle_values/end_x",_=>field.ParticleOperands.EndX,(_,value)=>field.ParticleOperands.EndX=value);
        Number("presentation/particle_values/end_y",_=>field.ParticleOperands.EndY,(_,value)=>field.ParticleOperands.EndY=value);
        Number("presentation/particle_values/end_z",_=>field.ParticleOperands.EndZ,(_,value)=>field.ParticleOperands.EndZ=value);
        Number("presentation/particle_values/speed",_=>field.ParticleOperands.Speed,(_,value)=>field.ParticleOperands.Speed=value);
        Number("presentation/particle_values/gravity_x",_=>field.ParticleOperands.GravityX,(_,value)=>field.ParticleOperands.GravityX=value);
        Number("presentation/particle_values/gravity_y",_=>field.ParticleOperands.GravityY,(_,value)=>field.ParticleOperands.GravityY=value);
        Number("presentation/particle_values/gravity_z",_=>field.ParticleOperands.GravityZ,(_,value)=>field.ParticleOperands.GravityZ=value);
        Number("presentation/particle_values/start_range",_=>field.ParticleOperands.StartRange,(_,value)=>field.ParticleOperands.StartRange=value);
        Number("presentation/particle_values/end_range",_=>field.ParticleOperands.EndRange,(_,value)=>field.ParticleOperands.EndRange=value);
        Number("presentation/particle_values/width",_=>field.ParticleOperands.Width,(_,value)=>field.ParticleOperands.Width=value);
        Number("presentation/particle_values/height",_=>field.ParticleOperands.Height,(_,value)=>field.ParticleOperands.Height=value);
        Number("presentation/particle_values/width_delta",_=>field.ParticleOperands.WidthDelta,(_,value)=>field.ParticleOperands.WidthDelta=value);
        Number("presentation/particle_values/height_delta",_=>field.ParticleOperands.HeightDelta,(_,value)=>field.ParticleOperands.HeightDelta=value);
        Number("presentation/particle_values/red",_=>field.ParticleOperands.Red,(_,value)=>field.ParticleOperands.Red=value);
        Number("presentation/particle_values/green",_=>field.ParticleOperands.Green,(_,value)=>field.ParticleOperands.Green=value);
        Number("presentation/particle_values/blue",_=>field.ParticleOperands.Blue,(_,value)=>field.ParticleOperands.Blue=value);
        Number("presentation/particle_values/red_delta",_=>field.ParticleOperands.RedDelta,(_,value)=>field.ParticleOperands.RedDelta=value);
        Number("presentation/particle_values/green_delta",_=>field.ParticleOperands.GreenDelta,(_,value)=>field.ParticleOperands.GreenDelta=value);
        Number("presentation/particle_values/blue_delta",_=>field.ParticleOperands.BlueDelta,(_,value)=>field.ParticleOperands.BlueDelta=value);

        if (program.GetProperty("world").TryGetProperty("entities",out var sourceEntities)) foreach (var entity in sourceEntities.EnumerateObject())
        {
            string actorId = entity.Name; if (!scene.Actors.TryGetValue(actorId, out var actor)) throw new ArgumentException("Missing installed field actor: " + actorId);
            int sourceActor=int.Parse(actorId,CultureInfo.InvariantCulture); var body=field.Entities[sourceActor];
            if (scene.ActorPhysics.TryGetValue(actorId,out var installedBody))
            {
                body.Ground=installedBody.Ground; body.Elevation=installedBody.Elevation; body.Walkmesh=installedBody.Walkmesh;
                body.MovementClass=installedBody.MovementClass; body.Restitution=installedBody.Restitution;
            }
            scene.ActorPhysics[actorId]=body;
            ReadDependency("entities/"+actorId+"/flags0","_event_clock");
            // fe 05 compares the body's current walkmesh layer (entity +0x10), which the renderer owns.
            ReadOnlyInteger("entities/"+actorId+"/walkmesh_layer",_=>scene.ActorWalkmeshes.GetValueOrDefault(actorId));
            ReadDependency("entities/"+actorId+"/walkmesh_layer","_event_clock");
            // Movement classes are flags0 bits 0x100/0x200/0x400 (8007c298: (flags0>>8)&7 against the material's blocked classes).
            ReadOnlyInteger("entities/"+actorId+"/movement_class",_=>(body.Flags0>>8)&7);
            ReadDependency("entities/"+actorId+"/movement_class","entities/"+actorId+"/flags0");
            ReadOnlyBoolean("encounters/dialogues/"+actorId,_=>scene.Dialogues.ContainsKey(actorId));
            ReadDependency("encounters/dialogues/"+actorId,"_event_clock");
            // Source script coordinates address the actual actor root. No script-position bank is copied each tick.
            string prefix = "entities/" + actorId + "/position/";
            Number(prefix + "x", _ => actor.Position.X, (_, value) => { var position = actor.Position; position.X = (float)value; actor.Position = position; });
            Number(prefix + "y", _ => actor.Position.Y, (_, value) => { var position = actor.Position; position.Y = (float)value; actor.Position = position; });
            Number(prefix + "z", _ => actor.Position.Z, (_, value) => { var position = actor.Position; position.Z = (float)value; actor.Position = position; });
            Record("entities/" + actorId + "/position", _ => actor.Position, (_, value) => actor.Position = value,
                static source =>
                {
                    foreach (var property in source.EnumerateObject()) if (property.Name is not ("x" or "y" or "z")) throw new ArgumentException("Unknown position component: " + property.Name);
                    var point = new Vector3(source.GetProperty("x").GetSingle(), source.GetProperty("y").GetSingle(), source.GetProperty("z").GetSingle());
                    if (!point.IsFinite()) throw new ArgumentException("A position must be finite."); return point;
                }, prefix + "x", prefix + "y", prefix + "z");
            ReadDependency("entities/" + actorId + "/position", "_event_clock");
        }
    }
    public Func<XenoWorld, XenoPresentation> BindPresentation(JsonElement command, JsonElement completionEffects)
    {
        foreach (var property in command.EnumerateObject()) if (property.Name is not ("type" or "args" or "await" or "args_from")) throw new ArgumentException("Unbound result producer property: " + property.Name);
        string type = command.GetProperty("type").GetString()!;
        if (!command.GetProperty("await").GetBoolean()) throw new ArgumentException("A result producer requires an owned awaited receipt.");
        if (type is "actor.motion_wait" or "actor.distance_wait" or "actor.turn_wait") return BindActorCondition(command, completionEffects);
        if (type is "actor.surface_probe" or "actor.surface_material" or "actor.in_view" or "camera.measure_orbit" or "surface.sample" or "actor.facing" or "rig.bone_point") return BindSceneQuery(command, completionEffects);
        if (command.TryGetProperty("args_from", out var queryOperands) && queryOperands.EnumerateObject().MoveNext()) throw new ArgumentException("Unbound result producer operands.");
        if (type == "camera.capture") return BindCameraCapture(command, completionEffects);
        var args = command.GetProperty("args"); foreach (var property in args.EnumerateObject()) if (property.Name != "actor") throw new ArgumentException("Unbound result producer argument: " + property.Name);
        string actorId = args.GetProperty("actor").GetString()!; var scene = _scene; var field = Field;
        bool hasResult = completionEffects.ValueKind != JsonValueKind.Undefined; XenoPresentationAction execute;
        if (type == "actor.heading")
        {
            var apply = hasResult ? BindResultEffects<ActorFacing>(completionEffects, static name => name switch
            {
                "sector" => static facing => facing.Sector,
                _ => throw new ArgumentException("Unbound actor heading result: " + name)
            }) : null;
            execute = (XenoWorld _, in PresentationReceipt receipt) =>
            {
                if (!scene.TryGetActorFacing(actorId, out var facing) || field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return Error.DoesNotExist;
                return (apply == null ? events.Complete(receipt) : events.Complete(receipt, facing, apply)) ? Error.Ok : Error.InvalidData;
            };
        }
        else if (type == "dialogue.wait")
        {
            scene.PrepareDialogueWaits(actorId, capacity: 32);
            var apply = hasResult ? BindResultEffects<DialogueAnswer>(completionEffects, static name => name switch
            {
                "choice" => static answer => answer.Choice,
                _ => throw new ArgumentException("Unbound dialogue result: " + name)
            }, static name => name switch
            {
                "interrupted" => static answer => answer.Interrupted,
                "removed" => static answer => answer.Removed,
                _ => throw new ArgumentException("Unbound boolean dialogue result: " + name)
            }) : null;
            DialogueCompletion completed = (in PresentationReceipt receipt, in DialogueAnswer answer) =>
            {
                if (field.Events is not FlowRuntime<XenoWorld,XenoPresentation> events) return;
                if (apply == null) events.Complete(receipt); else events.Complete(receipt, answer, apply);
            };
            execute = (XenoWorld _, in PresentationReceipt receipt) => scene.WaitForDialogue(actorId, receipt, completed);
        }
        else throw new ArgumentException("Unbound typed result producer: " + type);
        var instruction = new XenoPresentation(execute, OwnsCompletion: true); return _ => instruction;
    }
    public Func<XenoWorld, XenoPresentation> BindPresentation(JsonElement command)
    {
        foreach (var property in command.EnumerateObject()) if (property.Name is not ("type" or "args" or "args_from" or "await")) throw new ArgumentException("Unbound scene instruction property: " + property.Name);
        string type = command.GetProperty("type").GetString()!;
        var args = command.GetProperty("args");
        if (_nativeBattleDrawing && type=="actor.animation" && args.TryGetProperty("animation",out var reactionAnimation) && reactionAnimation.GetInt32() is >1 and <32) return BindBattleReaction(command);
        if (type is "field.change" or "field.exit") return BindFieldTransition(command);
        if (type == "player.approach") return BindPlayerApproach(command);
        if (type == "worldmap.enter") return BindWorldMapTransition(command);
        if (type == "worldmap.step") return BindWorldMapStep(command);
        if (type == "worldmap.returned") return BindWorldMapReturned(command);
        if (type=="actor.mecha_suppression")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "suppressed")) throw new ArgumentException("Unbound Gear suppression argument: "+property.Name);
            if (command.TryGetProperty("args_from",out var suppressionOperands) && suppressionOperands.EnumerateObject().MoveNext()) throw new ArgumentException("Gear suppression requires an installed actor and mode.");
            string actor=args.GetProperty("actor").GetString()!; bool visible=!args.GetProperty("suppressed").GetBoolean(); var scene=_scene;
            if (!scene.Actors.ContainsKey(actor)) throw new ArgumentException("Gear suppression has no installed actor.");
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>
            {
                if (scene.Rigs.ContainsKey(actor)) { var result=scene.SetRigVisibility(actor,visible); if (result!=Error.Ok) return result; }
                var shadow=scene.SetActorShadowVisible(actor,visible); return shadow==Error.Unconfigured?Error.Ok:shadow;
            }); return _=>prepared;
        }
        if (type=="actor.rotation_lock")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "enabled")) throw new ArgumentException("Unbound facing lock argument: "+property.Name);
            if (command.TryGetProperty("args_from",out var lockOperands) && lockOperands.EnumerateObject().MoveNext()) throw new ArgumentException("A facing lock requires an installed actor and mode.");
            string actor=args.GetProperty("actor").GetString()!; bool locked=args.GetProperty("enabled").GetBoolean();
            if (!_scene.ActorPhysics.ContainsKey(actor)) throw new ArgumentException("The facing lock has no native actor body.");
            var scene=_scene; var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>scene.SetActorFacingLock(actor,locked)); return _=>prepared;
        }
        if (type=="music.ready")
        {
            if (args.EnumerateObject().MoveNext() || command.TryGetProperty("args_from",out var pendingMusic) && pendingMusic.EnumerateObject().MoveNext()) throw new ArgumentException("A music readiness wait has no runtime operands.");
            // All referenced streams are prepared while this catalog binds; execution has no pending disc load.
            var ready=new XenoPresentation(static (XenoWorld _,in PresentationReceipt __)=>Error.Ok); return _=>ready;
        }
        if (type is "camera.depth_limit" or "music.transpose" or "roster.overwrite") return BindAuthoredCommand(command);
        if (type == "gear_shop.open") return BindGearShop(command);
        if (type == "party.organize") return BindPartyOrganization(command);
        if (type == "name.entry") return BindNameEntry(command);
        if (type == "game.menu") return BindFieldMenu(command);
        if (type == "movie.play") return BindMovie(command);
        if (type == "battle.play") return BindBattleHandoff(command);
        if (type == "battling.play") return BindBattlingHandoff(command);
        if(type=="battle.return_destination")
        {
            var cinematic=Field.Cinematic??throw new ArgumentException("A battle destination needs its cinematic owner.");
            foreach(var property in args.EnumerateObject())if(property.Name is not ("field" or "entry" or "mode" or "camera_yaw"))throw new ArgumentException("Unbound battle destination argument: "+property.Name);
            int field=args.GetProperty("field").GetInt32(),entry=args.GetProperty("entry").GetInt32(),mode=args.GetProperty("mode").GetInt32(),yaw=args.GetProperty("camera_yaw").GetInt32();
            if((uint)field>65535 || (uint)entry>65535 || (uint)mode>65535 || (uint)yaw>65535)throw new ArgumentException("Invalid original battle destination.");
            var destination=new FieldDestination(field,entry,mode,WorldMap:(field&0x4000)!=0?new WorldMapArrival(yaw,mode):null);
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>{cinematic.ReturnDestination=destination;return Error.Ok;});return _=>prepared;
        }
        if(type=="battle.field_return_mode")
        {
            var cinematic=Field.Cinematic??throw new ArgumentException("A field return mode needs its battle event owner.");
            foreach(var property in args.EnumerateObject())if(property.Name!="mode")throw new ArgumentException("Unbound field return argument: "+property.Name);
            var mode=args.GetProperty("mode").GetInt32() switch {0=>BattleReturnMode.Reveal,1=>BattleReturnMode.BrightnessRamp,_=>throw new ArgumentException("Unknown field return mode.")};
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>{cinematic.FieldReturn=mode;return Error.Ok;});return _=>prepared;
        }
        if(type=="battle.chain")
        {
            var cinematic=Field.Cinematic??throw new ArgumentException("A chained battle needs its battle event owner.");
            foreach(var property in args.EnumerateObject())if(property.Name is not ("formation" or "entry"))throw new ArgumentException("Unbound chained battle argument: "+property.Name);
            var chain=ChainedBattle.Queue(args.GetProperty("formation").GetInt64(),args.GetProperty("entry").GetInt64());
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>{cinematic.Chain=chain;return Error.Ok;});return _=>prepared;
        }
        if(type=="light.point")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("actor" or "enabled" or "color" or "radius"))throw new ArgumentException("Unbound point-light argument: "+property.Name);
            string actor=args.GetProperty("actor").GetString()!;bool enabled=args.GetProperty("enabled").GetBoolean();var source=args.GetProperty("color");
            var color=new Color(source[0].GetSingle(),source[1].GetSingle(),source[2].GetSingle());float radius=args.GetProperty("radius").GetSingle();
            if(_scene.PreparePointLight(actor)!=Error.Ok)throw new ArgumentException("Missing original point-light actor.");var scene=_scene;
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>scene.SetPointLight(actor,enabled,color,radius));return _=>prepared;
        }
        if (type == "battle.script_return")
        {
            var cinematic=Field.Cinematic??throw new ArgumentException("A scripted battle exit needs its actual scene owner.");
            if (!command.TryGetProperty("await",out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A scripted battle exit requires an owned handoff.");
            foreach (var property in args.EnumerateObject()) if (property.Name!="result") throw new ArgumentException("Unbound battle exit argument: "+property.Name);
            if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("A battle exit needs its installed policy.");
            int result=args.TryGetProperty("result",out var value)?value.GetInt32():1;
            if (result is not (1 or 0x81)) throw new ArgumentException("Unknown battle return policy.");
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt receipt)=>cinematic.RequestReturn(receipt,result==0x81)?Error.Ok:Error.Busy,OwnsCompletion:true);
            return _=>prepared;
        }
        if(type=="battle.mount")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("slot" or "bank"))throw new ArgumentException("Unbound mounted presentation argument.");
            int slot=args.GetProperty("slot").GetInt32();string actor=slot.ToString(CultureInfo.InvariantCulture),bank=args.GetProperty("bank").GetString()!;var scene=_scene;
            if((uint)slot>=3 || !scene.RigBanks.TryGetValue((actor,bank),out var rig) || !scene.SpriteStates.ContainsKey(actor))throw new ArgumentException("The mounted body and on-foot drawing must be installed together.");
            var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _) =>
            {
                var state=world.Battle??throw new InvalidOperationException("A body change needs its current encounter.");
                var changed=state.SetMounted(slot,true);if(!changed.Succeeded)throw new InvalidOperationException(changed.Error);
                var selected=scene.ActivateRig(rig);if(selected!=Error.Ok)return selected;
                return scene.SetCharacterVisibility(actor,false);
            });return _=>prepared;
        }
        if(type=="battle.clear_drawings")
        {
            if(args.EnumerateObject().MoveNext())throw new ArgumentException("Clearing battle drawings has no operands.");
            var scene=_scene;var actors=new string[11];for(int slot=0;slot<actors.Length;slot++)actors[slot]=slot.ToString(CultureInfo.InvariantCulture);
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt _) =>
            {
                foreach(string actor in actors)if(scene.SpriteStates.ContainsKey(actor))scene.SetCharacterVisibility(actor,false);
                return Error.Ok;
            });return _=>prepared;
        }
        if (type is "actor.motion_wait" or "actor.distance_wait" or "actor.turn_wait") return BindActorCondition(command, default);
        if(type=="surface.material")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("index" or "blocked_classes" or "jump_blocked_classes" or "walkable" or "jump_uphill"))throw new ArgumentException("Unbound surface material property: "+property.Name);
            int index=args.GetProperty("index").GetInt32();
            int? blocked=args.TryGetProperty("blocked_classes",out var value)?value.GetInt32():null,jumping=args.TryGetProperty("jump_blocked_classes",out value)?value.GetInt32():null;
            bool? walkable=args.TryGetProperty("walkable",out value)?value.GetBoolean():null,uphill=args.TryGetProperty("jump_uphill",out value)?value.GetBoolean():null;
            var scene=_scene;var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>scene.SetSurfaceMaterial(index,blocked,jumping,walkable,uphill));return _=>prepared;
        }
        if (type is "actor.surface_probe" or "actor.surface_material" or "actor.in_view" or "camera.measure_orbit" or "surface.sample" or "actor.facing" or "rig.bone_point")
        {
            if (!command.TryGetProperty("await", out var awaited) || !awaited.GetBoolean()) throw new ArgumentException("A scene query requires an owned receipt.");
            return BindSceneQuery(command, default);
        }
        if (type == "actor.collision_surface")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "enabled" or "carry")) throw new ArgumentException("Unbound collision surface argument: " + property.Name);
            if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Collision surfaces need a prepared policy.");
            string actor = args.GetProperty("actor").GetString()!; var scene = _scene;
            // Source flags4 0x40 makes the surface turn the body standing on it; a write of either bit leaves the other.
            bool? carry = args.TryGetProperty("carry", out var turning) ? turning.GetBoolean() : null;
            bool? enabled = args.TryGetProperty("enabled", out var value) ? value.GetBoolean() : carry.HasValue ? null : true;
            if (scene.PrepareSurfaceProbe(actor) != Error.Ok) throw new ArgumentException("No installed collision surface actor: " + actor);
            var prepared = new XenoPresentation((XenoWorld _, in PresentationReceipt _) => scene.SetActorCollisionSurface(actor, enabled, carry)); return _ => prepared;
        }
        if (type is "lighting.directional" or "lighting.distance" or "environment.ambient" or "environment.fog" or "camera.shake" or "presentation.pause") return BindEnvironment(command);
        if (type is "camera.orbit_control" or "camera.orbit_stops") return BindCameraOrbitControl(command);
        if (type == "camera.response") return BindCameraResponse(command);
        if (type == "camera.wait") return BindCameraWait(command);
        if (type is "camera.fit" or "camera.frame" or "camera.restore" or "camera.bind" or "camera.channel" or "camera.hold_channels") return BindCameraFraming(command);
        if (type is "camera.scale" or "camera.projection" or "camera.orbit" or "camera.orbit_by" or "camera.pitch" or "camera.interpolate" or "camera.snap" or "camera.motion" or "camera.radial") return BindCameraTrack(command);
        if (type == "actor.shadow")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "visible")) throw new ArgumentException("Unbound shadow argument: "+property.Name);
            string actor=args.GetProperty("actor").GetString()!; var scene=_scene;
            if (scene.PrepareActorShadow(actor)!=Error.Ok) throw new ArgumentException("Cannot prepare the installed actor shadow: "+actor);
            Func<XenoWorld,bool>? visible=null;
            if (args.TryGetProperty("visible",out var literal)) { bool flag=literal.GetBoolean(); visible=_=>flag; }
            if (command.TryGetProperty("args_from",out var operands)) foreach (var property in operands.EnumerateObject())
                if (property.Name=="visible") visible=BooleanPath(property.Value); else throw new ArgumentException("Unbound shadow operand: "+property.Name);
            if (visible==null) throw new ArgumentException("An actor shadow needs a bound visibility flag.");
            var prepared=new XenoPresentation((XenoWorld world,in PresentationReceipt _)=>scene.SetActorShadowVisible(actor,visible(world))); return _=>prepared;
        }
        if (type=="textures.patch")
        {
            var scene=_scene; var palettes=PaletteFades; var regions=TextureRegions; var vram=Vram;
            if (args.TryGetProperty("patches",out var table))
            {
                // e1 with variable operands: the installer proved the values each operand can hold and installed one
                // patch per combination, keyed by the bound values in operand order.
                foreach (var property in args.EnumerateObject()) if (property.Name!="patches") throw new ArgumentException("Unbound texture patch argument: "+property.Name);
                if (!command.TryGetProperty("args_from",out var selectors)) throw new ArgumentException("A texture patch table needs its bound operands.");
                var readers=new List<Func<XenoWorld,long>>();
                foreach (string name in new[] { "sx","sy","dx","dy" }) if (selectors.TryGetProperty(name,out var path)) readers.Add(IntegerPath(path));
                int bound=0; foreach (var property in selectors.EnumerateObject()) bound++;
                if (readers.Count==0 || readers.Count!=bound) throw new ArgumentException("Unbound texture patch operand.");
                var installed=new Dictionary<long,string>();
                foreach (var entry in table.EnumerateObject())
                {
                    string[] parts=entry.Name.Split('.'); if (parts.Length!=readers.Count) throw new ArgumentException("A texture patch key does not match its operands.");
                    long key=0; foreach (string part in parts) { long value=long.Parse(part,CultureInfo.InvariantCulture); if (value is <0 or >=1024) throw new ArgumentException("A texture patch operand lies outside VRAM."); key=key*1024+value; }
                    installed.Add(key,entry.Value.GetString()!);
                }
                if (installed.Count==0) throw new ArgumentException("A texture patch table is empty.");
                var selected=new XenoPresentation((XenoWorld world,in PresentationReceipt __)=>
                {
                    long key=0; foreach (var reader in readers) { long value=reader(world); if (value is <0 or >=1024) return Error.InvalidParameter; key=key*1024+value; }
                    if (!installed.TryGetValue(key,out var name)) return Error.InvalidParameter;
                    var applied=scene.ApplyTexturePatch(name);if(applied!=Error.Ok)return applied;palettes?.Uploaded(name);applied=regions?.Apply(name)??Error.Ok;return applied!=Error.Ok || vram==null || !vram.HasCopy(name)?applied:vram.Copy(name);
                }); return _=>selected;
            }
            foreach (var property in args.EnumerateObject()) if (property.Name!="patch") throw new ArgumentException("Unbound texture patch argument: "+property.Name);
            if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Texture resource patches must bind at import.");
            string patch=args.GetProperty("patch").GetString()!;
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>{var applied=scene.ApplyTexturePatch(patch);if(applied!=Error.Ok)return applied;palettes?.Uploaded(patch);applied=regions?.Apply(patch)??Error.Ok;return applied!=Error.Ok || vram==null || !vram.HasCopy(patch)?applied:vram.Copy(patch);}); return _=>prepared;
        }
        if (type is "textures.movie" or "textures.movie_stop" or "textures.movie_wait") return BindTextureMovie(command);
        if(type is "textures.strips.start" or "textures.strips.velocity")
        {
            foreach(var property in args.EnumerateObject())if(property.Name!="animation" && (type!="textures.strips.velocity" || property.Name is not ("strip" or "velocity")))throw new ArgumentException("Unbound texture strip argument.");
            var scene=_scene;
            if(command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext())
            {
                // fe 40 with a variable bank or strip (80092148): the byte is stored only for a strip the bank has.
                if(type!="textures.strips.velocity")throw new ArgumentException("A texture strip start has no bound operand.");
                static Func<XenoWorld,long> Constant(long value)=>_=>value;
                foreach(var property in operands.EnumerateObject())if(property.Name is not ("animation" or "strip"))throw new ArgumentException("Unbound texture strip operand: "+property.Name);
                Func<XenoWorld,long> bank=operands.TryGetProperty("animation",out var path)?IntegerPath(path):Constant(long.Parse(args.GetProperty("animation").GetString()!,CultureInfo.InvariantCulture));
                Func<XenoWorld,long> index=operands.TryGetProperty("strip",out path)?IntegerPath(path):Constant(args.GetProperty("strip").GetInt32());
                int speed=args.GetProperty("velocity").GetInt32();if(speed is < -128 or >127)throw new ArgumentException("Invalid texture strip velocity.");
                var names=new string[32];for(int number=0;number<names.Length;number++)names[number]=number.ToString(CultureInfo.InvariantCulture);
                var bound=new XenoPresentation((XenoWorld world,in PresentationReceipt __)=>
                {
                    long selected=bank(world),target=index(world);if(selected is <0 or >=32 || target<0)return Error.InvalidParameter;
                    // Retail compares the strip with the bank's count and skips the write; a bank that was never built is unproven.
                    var applied=scene.SetTextureStripVelocity(names[selected],(int)Math.Min(target,int.MaxValue),speed);return applied==Error.InvalidParameter?Error.Ok:applied;
                });return _=>bound;
            }
            string animation=args.GetProperty("animation").GetString()!;
            int strip=type=="textures.strips.velocity"?args.GetProperty("strip").GetInt32():0,velocity=type=="textures.strips.velocity"?args.GetProperty("velocity").GetInt32():0;
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>type=="textures.strips.start"?scene.StartTextureStripAnimation(animation):scene.SetTextureStripVelocity(animation,strip,velocity));return _=>prepared;
        }
        if (type=="actor.model_screen_scale")
        {
            if (command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Model screen scale settings must bind at import.");
            string actor=args.GetProperty("actor").GetString()!; var scene=_scene;
            if (args.TryGetProperty("enabled",out var enabled) && !enabled.GetBoolean())
            {
                var cleared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>scene.ClearModelScreenScale(actor)); return _=>cleared;
            }
            var settings=ModelScreenScale.Load(args);
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>scene.SetModelScreenScale(actor,settings)); return _=>prepared;
        }
        if(type=="environment.tint")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("weight" or "ticks" or "target" or "levels" or "packed_borrow"))throw new ArgumentException("Unbound geometry tint argument.");
            int weight=args.GetProperty("weight").GetInt32(),ticks=args.GetProperty("ticks").GetInt32(),levels=args.TryGetProperty("levels",out var levelValue)?levelValue.GetInt32():256;bool packedBorrow=args.TryGetProperty("packed_borrow",out var borrowValue) && borrowValue.GetBoolean();
            // One tint clock: every command names its target (absent: black), as retail's one task stores its mode.
            var target=(args.TryGetProperty("target",out var targetValue)?targetValue.GetString():"black") switch { "black"=>GeometryTintTarget.Black, "grey"=>GeometryTintTarget.Grey, "own"=>GeometryTintTarget.Own, _=>throw new ArgumentException("Unbound geometry tint target.") };
            var tint=new XenoPresentation((XenoWorld _,in PresentationReceipt _)=>_scene.SetGeometryTint(weight,ticks,target,levels,packedBorrow));return _=>tint;
        }
        if (type=="shop.open") return BindShop(command);
        if (type=="actor.update") return BindActorControl(command);
        if (type.StartsWith("particles.",StringComparison.Ordinal)) return BindParticles(command);
        if(type=="sprite.clip")return BindSpriteClip(command);
        if(type is "sprite.ribbon" or "sprite.ribbon.layer" or "sprite.ribbon.clear")return BindSpriteRibbon(command);
        if(type=="actor.polar")return BindActorPolar(command);
        if(type=="model.uv_shift")return BindModelTextureShift(command);
        if(type=="model.fragments")return BindModelFragments(command);
        if (type is "sprite.style" or "model.style") return BindSpriteStyle(command);
        if (type is "screen.distortion" or "screen.distortion_stop" or "screen.distortion_wait") return BindScreenDistortion(command);
        if (type.StartsWith("background.",StringComparison.Ordinal) || type=="compass.visible") return BindBackground(command);
        if(type=="party.follow_mode")
        {
            foreach(var property in args.EnumerateObject())if(property.Name!="immediate")throw new ArgumentException("Unknown party follow argument: "+property.Name);
            bool immediate=args.GetProperty("immediate").GetBoolean();var scene=_scene;
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt __)=>{scene.SetPartyFollowMode(immediate);return Error.Ok;});return _=>prepared;
        }
        if (type is "screen.fade" or "screen.background" or "screen.color_effect" or "screen.prompt" or "screen.overlay" or "screen.clip") return BindScreen(command);
        if (type is "screen.sprites" or "screen.sprite" or "screen.sprite.color") return BindScreenSprites(command);
        if (type is "screen.picture" or "screen.picture.load") return BindScreenPicture(command);
        if (type is "textures.palette.capture" or "textures.palette.fade" or "textures.palette.release") return BindPaletteFade(command);
        if (type == "actor.rig" || type == "rig.animation" && !args.TryGetProperty("clips",out _))
        {
            if (_bindRig == null) throw new ArgumentException("No installed rig resource importer is bound.");
            var prepared = _bindRig(command); return _ => prepared;
        }
        if (type is "rig.animation" or "rig.stop" or "rig.wait" or "rig.root_stop" or "rig.terrain_follow" or "rig.heading" or "rig.ribbon" or "actor.rig_visible" or "rig.part_visible" or "rig.copy_pose" or "rig.track") return BindRigPresentation(command);
        if (type is "actor.attach" or "actor.detach" or "actor.remove" or "actor.parent" or "actor.camera_space") return BindActorAttachment(command);
        if (type is "actor.offset" or "actor.owner" or "actor.protect" or "actor.clear_owned" or "actor.retire" or "actor.transform_track") return BindActorCue(command);
        if (type == "actor.deformation")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "index" or "value" or "divisor" or "maximum")) throw new ArgumentException("Unbound deformation argument: " + property.Name);
            string actor = args.GetProperty("actor").GetString()!; var scene = _scene;
            if (scene.PrepareActorDeformation(actor, 32) != Error.Ok) throw new ArgumentException("No installed deformation actor: " + actor);
            Func<XenoWorld, long>? index = args.TryGetProperty("index", out var channel) ? IntegerLiteral(channel) : null;
            Func<XenoWorld, double>? value = args.TryGetProperty("value", out var scalar) ? NumberLiteral(scalar) : null;
            double divisor = args.TryGetProperty("divisor", out scalar) ? scalar.GetDouble() : 1, maximum = args.TryGetProperty("maximum", out scalar) ? scalar.GetDouble() : double.PositiveInfinity;
            if (!double.IsFinite(divisor) || divisor <= 0 || double.IsNaN(maximum) || maximum < 0) throw new ArgumentException("Invalid source deformation range.");
            if (command.TryGetProperty("args_from", out var operands)) foreach (var property in operands.EnumerateObject())
                if (property.Name == "index") index = IntegerPath(property.Value); else if (property.Name == "value") value = NumberPath(property.Value); else throw new ArgumentException("Unbound deformation operand: " + property.Name);
            if (index == null || value == null) throw new ArgumentException("A deformation needs a bound channel and strength.");
            var prepared = new XenoPresentation((XenoWorld world, in PresentationReceipt _) => scene.SetActorDeformation(actor, checked((int)index(world)), (float)(Math.Min(maximum, value(world)) / divisor))); return _ => prepared;
        }
        if (type == "actor.door")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "open" or "radians" or "ticks")) throw new ArgumentException("Unbound door argument: " + property.Name);
            string actor = args.GetProperty("actor").GetString()!; bool open = args.GetProperty("open").GetBoolean();
            Func<XenoWorld, double>? radians = args.TryGetProperty("radians", out var angle) ? NumberLiteral(angle) : null;
            Func<XenoWorld, long>? ticks = args.TryGetProperty("ticks", out var duration) ? IntegerLiteral(duration) : null;
            if (command.TryGetProperty("args_from", out var operands)) foreach (var property in operands.EnumerateObject())
                switch (property.Name) { case "radians": radians = NumberPath(property.Value); break; case "ticks": ticks = IntegerPath(property.Value); break; default: throw new ArgumentException("Unbound door operand: " + property.Name); }
            if (radians == null || ticks == null) throw new ArgumentException("A door needs an angle and source duration.");
            var scene = _scene; var field = Field; if (scene.PrepareActorRotation(actor) != Error.Ok) throw new ArgumentException("Missing installed door actor: " + actor);
            bool awaited = command.TryGetProperty("await", out var wait) && wait.GetBoolean();
            ActorRotationCompletion? completed = awaited ? (in PresentationReceipt receipt, ActorRotationEnd _) => field.Events?.Complete(receipt) : null;
            var instruction = new XenoPresentation((XenoWorld world, in PresentationReceipt receipt) => scene.SetActorDoor(actor, open, (float)radians(world), checked((int)ticks(world)), receipt, completed), OwnsCompletion: awaited);
            return _ => instruction;
        }
        if (type == "actor.animation_bank_remove")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "prefix")) throw new ArgumentException("Unbound animation bank argument: " + property.Name);
            if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("An animation bank needs a prepared prefix.");
            string actor = args.GetProperty("actor").GetString()!, prefix = args.GetProperty("prefix").GetString()!; var scene = _scene;
            var instruction = new XenoPresentation((XenoWorld _, in PresentationReceipt _) => scene.RemoveActorAnimationBank(actor, prefix)); return _ => instruction;
        }
        if(type=="party.graphics")
        {
            foreach(var property in args.EnumerateObject())if(property.Name is not ("gears" or "shadow_scale"))throw new ArgumentException("Unbound party graphics argument: "+property.Name);
            if(command.TryGetProperty("args_from",out var operands) && operands.EnumerateObject().MoveNext())throw new ArgumentException("Party graphics require an installed configuration.");
            bool gears=args.GetProperty("gears").GetBoolean();int scale=args.GetProperty("shadow_scale").GetInt32();var state=Field;
            var prepared=new XenoPresentation((XenoWorld _,in PresentationReceipt _) => {state.GearGraphics=gears;state.GearShadowScale=scale;return Error.Ok;});return _=>prepared;
        }
        if (type is "actor.character" or "actor.sprite" or "actor.special_animation" or "actor.gear" or "actor.board" or "actor.gear_signal" or "actor.disembark")
        {
            var prepared = (_bindCharacter ?? throw new ArgumentException("No installed field character loader is bound."))(command);
            return _ => prepared;
        }
        if (type == "actor.animation_wait")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name != "actor") throw new ArgumentException("Unbound animation wait argument: " + property.Name);
            if (!command.TryGetProperty("await", out var waited) || !waited.GetBoolean()) throw new ArgumentException("An animation wait requires an owned receipt.");
            if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("An animation wait has no dynamic arguments.");
            string actor = args.GetProperty("actor").GetString()!; var scene = _scene; var field = Field;
            scene.PrepareActorAnimationWaits(actor, capacity: 32);
            ActorAnimationCompletion completed = (in PresentationReceipt receipt, ActorAnimationEnd _) => field.Events?.Complete(receipt);
            var instruction = new XenoPresentation((XenoWorld _, in PresentationReceipt receipt) => scene.WaitForActorAnimation(actor, receipt, completed), OwnsCompletion: true);
            return _ => instruction;
        }
        if (type is "camera.point" or "camera.capture" or "camera.script" or "camera.frustum_offset" or "camera.view_rotation" or "camera.hold" or "camera.follow" or "camera.geometry") return BindCamera(command);
        if (type is "actor.motion" or "actor.motion_reset" or "actor.motion_step" or "actor.motion_steer") return BindActorMotion(command);
        if (type == "actor.control") return BindControlTransfer(command);
        if (type is "actor.move" or "actor.jump" or "actor.follow" or "actor.walk_heading" or "actor.stop") return BindActorTravel(command);
        if (type is "party.move" or "party.face") return BindPartyTravel(command);
        if (type is "actor.reinitialize" or "party.regroup") return BindPartyReinitialization(command);
        if (type is "actor.physics" or "actor.speed" or "actor.turn_rate" or "actor.interaction_offset" or "actor.steer" or "actor.movement_zone" or "actor.walkmesh") return BindActorMovement(command);
        if (type is "camera.limits" or "camera.bounds_padding" or "camera.height_check")
        {
            foreach (var property in args.EnumerateObject())
                if (!(type switch { "camera.limits" => property.Name is "minimum" or "maximum", "camera.bounds_padding" => property.Name is "x" or "z", _ => property.Name == "enabled" })) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
            var scene = _scene;
            if (type == "camera.height_check")
            {
                if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Unbound camera height-check operand.");
                bool enabled = args.GetProperty("enabled").GetBoolean(); var instruction = new XenoPresentation((XenoWorld _, in PresentationReceipt _) => { scene.SetCameraHeightCheck(enabled); return Error.Ok; }); return _ => instruction;
            }
            Func<XenoWorld, double>? x = null, z = null, highX = null, highZ = null;
            if (type == "camera.limits")
            {
                if (args.TryGetProperty("minimum", out var low)) { x = NumberLiteral(low.GetProperty("x")); z = NumberLiteral(low.GetProperty("z")); }
                if (args.TryGetProperty("maximum", out var high)) { highX = NumberLiteral(high.GetProperty("x")); highZ = NumberLiteral(high.GetProperty("z")); }
            }
            else { if (args.TryGetProperty("x", out var lowX)) x = NumberLiteral(lowX); if (args.TryGetProperty("z", out var lowZ)) z = NumberLiteral(lowZ); }
            if (command.TryGetProperty("args_from", out var bindings))
                foreach (var property in bindings.EnumerateObject())
                    switch (property.Name)
                    {
                        case "minimum" when type == "camera.limits": x = NumberPath(property.Value, component: "x"); z = NumberPath(property.Value, component: "z"); break;
                        case "maximum" when type == "camera.limits": highX = NumberPath(property.Value, component: "x"); highZ = NumberPath(property.Value, component: "z"); break;
                        case "x" when type == "camera.bounds_padding": x = NumberPath(property.Value); break;
                        case "z" when type == "camera.bounds_padding": z = NumberPath(property.Value); break;
                        default: throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
                    }
            if (x == null || z == null || type == "camera.limits" && (highX == null || highZ == null)) throw new ArgumentException("Unbound camera bounds.");
            XenoPresentationAction apply = type == "camera.limits"
                ? (XenoWorld world, in PresentationReceipt _) => scene.SetCameraLimits(new((float)x(world), (float)z(world)), new((float)highX!(world), (float)highZ!(world)),scene.WalkmeshLayers.Length==0?null:scene.WalkmeshLayers[^1],invertWalkable:true)
                : (XenoWorld world, in PresentationReceipt _) => scene.SetCameraBoundsPadding(new((float)x(world), (float)z(world)));
            var prepared = new XenoPresentation(apply); return _ => prepared;
        }
        if (type == "actor.collision_layers")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "disabled_layers" or "unrestricted_layers")) throw new ArgumentException("Unbound collision layer argument: " + property.Name);
            if (command.TryGetProperty("args_from", out var operands) && operands.EnumerateObject().MoveNext()) throw new ArgumentException("Collision layer policy requires a prepared configuration.");
            int[] disabled = [], unrestricted = [];
            if (args.TryGetProperty("disabled_layers", out var disabledSource)) { disabled = new int[disabledSource.GetArrayLength()]; int index = 0; foreach (var layer in disabledSource.EnumerateArray()) disabled[index++] = layer.GetInt32(); }
            if (args.TryGetProperty("unrestricted_layers", out var unrestrictedSource)) { unrestricted = new int[unrestrictedSource.GetArrayLength()]; int index = 0; foreach (var layer in unrestrictedSource.EnumerateArray()) unrestricted[index++] = layer.GetInt32(); }
            var rules = new CollisionLayerRules(disabled, unrestricted); var scene = _scene; string actorId = args.GetProperty("actor").GetString()!;
            var instruction = new XenoPresentation((XenoWorld _, in PresentationReceipt _) => scene.SetActorCollisionLayers(actorId, rules)); return _ => instruction;
        }
        if (type is "actor.rotate_by" or "actor.rotation" or "actor.model_rotation")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name is not ("actor" or "axis" or "radians" or "radians_scale")) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
            string actorId = args.GetProperty("actor").GetString()!;
            Vector3.Axis axis = args.GetProperty("axis").GetString() switch { "x" => Vector3.Axis.X, "y" => Vector3.Axis.Y, "z" => Vector3.Axis.Z, _ => throw new ArgumentException("Invalid actor rotation axis.") };
            Func<XenoWorld, double>? radians = args.TryGetProperty("radians", out var literal) ? NumberLiteral(literal) : null;
            double scale = args.TryGetProperty("radians_scale", out var authoredScale) ? authoredScale.GetDouble() : 1;
            if (!double.IsFinite(scale)) throw new ArgumentException("An actor rotation scale must be finite.");
            if (command.TryGetProperty("args_from", out var boundArguments))
                foreach (var property in boundArguments.EnumerateObject())
                    if (property.Name == "radians") radians = NumberPath(property.Value); else throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
            if (radians == null) throw new ArgumentException("Actor rotation requires an angle.");
            var scene = _scene; XenoPresentationAction apply = type == "actor.model_rotation"
                ? (XenoWorld world, in PresentationReceipt _) => scene.SetActorModelRotation(actorId, axis, (float)(radians(world) * scale))
                : (XenoWorld world, in PresentationReceipt _) => scene.RotateActor(actorId, axis, (float)(radians(world) * scale),relative:type=="actor.rotate_by");
            var instruction = new XenoPresentation(apply); return _ => instruction;
        }
        if (type is "actor.face_actor" or "actor.face_point")
        {
            string actorId = args.GetProperty("actor").GetString()!;
            if (_scene.PrepareActorAim(actorId) != Error.Ok) throw new ArgumentException("No installed aiming actor: " + actorId);
            string target = ""; bool away = false, destination = false, hasPosition = false;
            Func<XenoWorld, double> x = static _ => 0, y = static _ => 0, z = static _ => 0;
            Func<XenoWorld, double>? rate = null;
            Func<XenoWorld, long> ticks = static _ => 0;
            Func<XenoWorld, double> distanceRate = static _ => 0, growth = static _ => 0, bias = static _ => 0;
            foreach (var property in args.EnumerateObject())
                switch (property.Name)
                {
                    case "actor": break;
                    case "target" when type == "actor.face_actor": target = property.Value.GetString()!; break;
                    case "away": away = property.Value.GetBoolean(); break;
                    case "motion_destination" when type == "actor.face_point": destination = property.Value.GetBoolean(); break;
                    case "position" when type == "actor.face_point":
                        x = NumberLiteral(property.Value.GetProperty("x")); y = NumberLiteral(property.Value.GetProperty("y")); z = NumberLiteral(property.Value.GetProperty("z")); hasPosition = true; break;
                    case "rate": rate = NumberLiteral(property.Value); break;
                    case "ticks": ticks = IntegerLiteral(property.Value); break;
                    case "distance_rate": distanceRate = NumberLiteral(property.Value); break;
                    case "distance_growth": growth = NumberLiteral(property.Value); break;
                    case "distance_bias": bias = NumberLiteral(property.Value); break;
                    default: throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
                }
            if (command.TryGetProperty("args_from", out var boundArguments))
                foreach (var property in boundArguments.EnumerateObject())
                    switch (property.Name)
                    {
                        case "position" when type == "actor.face_point": x = NumberPath(property.Value, component: "x"); y = NumberPath(property.Value, component: "y"); z = NumberPath(property.Value, component: "z"); hasPosition = true; break;
                        case "rate": rate = NumberPath(property.Value); break;
                        case "ticks": ticks = IntegerPath(property.Value); break;
                        case "distance_rate": distanceRate = NumberPath(property.Value); break;
                        case "distance_growth": growth = NumberPath(property.Value); break;
                        case "distance_bias": bias = NumberPath(property.Value); break;
                        default: throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
                    }
            if (type == "actor.face_actor" && target.Length == 0 || type == "actor.face_point" && destination == hasPosition) throw new ArgumentException("Actor aim requires exactly one target.");
            var scene = _scene; ActorAimKind kind = type == "actor.face_actor" ? ActorAimKind.Actor : destination ? ActorAimKind.MotionDestination : ActorAimKind.Point;
            var instruction = new XenoPresentation((XenoWorld world, in PresentationReceipt _) => scene.AimActor(actorId,
                new(kind, new((float)x(world), (float)y(world), (float)z(world)), target),
                new(rate == null ? null : rate(world), checked((int)ticks(world)), distanceRate(world), growth(world), bias(world), away)));
            return _ => instruction;
        }
        if (type is "actor.bounds" or "actor.interaction")
        {
            string actorId = args.GetProperty("actor").GetString()!;
            ActorBoundsShape? shape = null; bool? enabled = null;
            Func<XenoWorld, double>? width = null, depth = null, height = null, radius = null;
            foreach (var property in args.EnumerateObject())
                switch (property.Name)
                {
                    case "actor": break;
                    case "shape" when type == "actor.bounds": shape = property.Value.GetString() switch { "box" => ActorBoundsShape.Box, "capsule" => ActorBoundsShape.Capsule, _ => throw new ArgumentException("Unknown actor bounds shape.") }; break;
                    case "width" when type == "actor.bounds": width = NumberLiteral(property.Value); break;
                    case "depth" when type == "actor.bounds": depth = NumberLiteral(property.Value); break;
                    case "height" when type == "actor.bounds": height = NumberLiteral(property.Value); break;
                    case "radius" when type == "actor.bounds": radius = NumberLiteral(property.Value); break;
                    case "enabled" when type == "actor.interaction": enabled = property.Value.GetBoolean(); break;
                    default: throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
                }
            if (command.TryGetProperty("args_from", out var boundArguments))
                foreach (var property in boundArguments.EnumerateObject())
                    switch (property.Name)
                    {
                        case "width" when type == "actor.bounds": width = NumberPath(property.Value); break;
                        case "depth" when type == "actor.bounds": depth = NumberPath(property.Value); break;
                        case "height" when type == "actor.bounds": height = NumberPath(property.Value); break;
                        case "radius" when type == "actor.bounds": radius = NumberPath(property.Value); break;
                        default: throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
                    }
            var scene = _scene;
            XenoPresentationAction apply = type == "actor.bounds"
                ? (XenoWorld world, in PresentationReceipt _) => scene.SetActorBounds(actorId, shape, width == null ? null : (float)width(world), depth == null ? null : (float)depth(world), height == null ? null : (float)height(world), radius == null ? null : (float)radius(world))
                : (XenoWorld world, in PresentationReceipt _) => scene.SetActorInteraction(actorId, enabled);
            var instruction = new XenoPresentation(apply); return _ => instruction;
        }
        if (type is "actor.heading" or "dialogue.wait") return BindPresentation(command, default);
        if (type == "dialogue.transition")
        {
            foreach (var property in args.EnumerateObject()) if (property.Name != "ticks") throw new ArgumentException("Unbound dialogue transition argument: " + property.Name);
            Func<XenoWorld, long> ticks = args.TryGetProperty("ticks", out var duration) ? IntegerLiteral(duration) : static _ => 1;
            if (command.TryGetProperty("args_from", out var operands)) foreach (var property in operands.EnumerateObject())
                if (property.Name == "ticks") ticks = IntegerPath(property.Value); else throw new ArgumentException("Unbound dialogue transition operand: " + property.Name);
            var scene = _scene; var prepared = new XenoPresentation((XenoWorld world, in PresentationReceipt _) => { scene.SetDialogueTransition(checked((int)ticks(world))); return Error.Ok; }); return _ => prepared;
        }
        if (type is "dialogue.open" or "dialogue.portrait" or "dialogue.choices" or "dialogue.close") return BindDialogue(command);
        if (type is "sound.play" or "sound.stop" or "sound.pan" or "sound.volume" or "sound.wait" or "music.play" or "music.stop" or "music.fade" or "music.tempo" or "music.resume")
        {
            foreach (var property in args.EnumerateObject())
            {
                bool accepted = type switch
                {
                    "sound.play" => property.Name is "asset" or "assets" or "channel" or "channels" or "volume" or "pan" or "loop" or "actor",
                    "sound.stop" => property.Name is "channel" or "asset", "sound.pan" => property.Name is "channel" or "pan",
                    "sound.volume" => property.Name is "asset" or "channel" or "volume" or "ticks", "sound.wait" => property.Name == "channels",
                    "music.play" => property.Name is "asset" or "key" or "volume" or "suspend", "music.stop" => false,
                    "music.fade" or "music.resume" => property.Name is "volume" or "ticks", "music.tempo" => property.Name is "scale" or "ticks", _ => false
                };
                if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
            }
            Func<XenoWorld, double> volume = args.TryGetProperty("volume", out var valueVolume) ? NumberLiteral(valueVolume) : static _ => 1;
            Func<XenoWorld, double> pan = args.TryGetProperty("pan", out var valuePan) ? NumberLiteral(valuePan) : static _ => 0;
            Func<XenoWorld, long> ticks = args.TryGetProperty("ticks", out var valueTicks) ? IntegerLiteral(valueTicks) : static _ => 1;
            Func<XenoWorld, long> channel = args.TryGetProperty("channel", out var valueChannel) ? IntegerLiteral(valueChannel) : static _ => 0;
            Func<XenoWorld, double> scale = args.TryGetProperty("scale", out var valueScale) ? NumberLiteral(valueScale) : static _ => 1;
            Func<XenoWorld, long>? selectedSound = null;
            if (command.TryGetProperty("args_from", out var operands))
                foreach (var property in operands.EnumerateObject())
                {
                    // The same argument whitelist applies to literals and bound operands.
                    switch (property.Name)
                    {
                        case "volume" when type is "sound.play" or "sound.volume" or "music.play" or "music.fade": volume = NumberPath(property.Value); break;
                        case "pan" when type is "sound.play" or "sound.pan": pan = NumberPath(property.Value); break;
                        case "ticks" when type is "sound.volume" or "music.fade" or "music.tempo": ticks = IntegerPath(property.Value); break;
                        case "channel" when type is "sound.play" or "sound.stop" or "sound.pan" or "sound.volume": channel = IntegerPath(property.Value); break;
                        case "scale" when type == "music.tempo": scale = NumberPath(property.Value); break;
                        case "asset" when type == "sound.play": selectedSound = IntegerPath(property.Value); break;
                        default: throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
                    }
                }
            var audio = _audio; XenoPresentationAction apply; bool ownsCompletion = false;
            switch (type)
            {
                case "sound.play" when selectedSound != null:
                {
                    // 74 with a variable operand (8008f668 reads it through 800acdec). The converter proves the
                    // values the variable can hold and installs each one; the table is resolved here, once.
                    if (args.TryGetProperty("asset", out _) || args.TryGetProperty("actor", out _) || args.TryGetProperty("channels", out _) || args.TryGetProperty("loop", out _) || !args.TryGetProperty("assets", out var table) || table.ValueKind != JsonValueKind.Object)
                        throw new ArgumentException("A variable sound selects from an installed table on one channel.");
                    int highest = 0;
                    foreach (var entry in table.EnumerateObject())
                    {
                        if (!int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number is < 1 or > 0x7fff) throw new ArgumentException("Invalid variable sound number: " + entry.Name);
                        highest = Math.Max(highest, number);
                    }
                    if (highest == 0) throw new ArgumentException("A variable sound needs at least one installed sound.");
                    var sounds = new AudioStream?[highest + 1];
                    foreach (var entry in table.EnumerateObject())
                    {
                        string soundId = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString()! : entry.Value.GetInt32().ToString(CultureInfo.InvariantCulture);
                        if (!_streams.TryGetValue(("sound", soundId), out var sound))
                        {
                            sound = _loadAudio("sound", soundId) ?? throw new ArgumentException("Missing installed sound " + soundId);
                            double length = sound.GetLength(); if (!double.IsFinite(length) || length < 0) throw new ArgumentException("Invalid installed audio duration: " + soundId);
                            _streams.Add(("sound", soundId), sound);
                        }
                        sounds[int.Parse(entry.Name, CultureInfo.InvariantCulture)] = sound;
                    }
                    var select = selectedSound;
                    apply = (XenoWorld world, in PresentationReceipt _) =>
                    {
                        long number = select(world); int target = checked((int)channel(world));
                        // Sound zero has no voices: retail releases the channel pair instead of playing.
                        if (number == 0) return audio.StopSound(target);
                        if ((ulong)number >= (ulong)sounds.Length || sounds[number] is not { } chosen) return Error.InvalidParameter;
                        return audio.PlaySound(chosen, target, default, (float)volume(world), (float)pan(world));
                    };
                    break;
                }
                case "sound.play":
                case "music.play":
                case "sound.volume" when args.TryGetProperty("asset",out _):
                case "sound.stop" when args.TryGetProperty("asset",out _):
                    var identifier = args.GetProperty("asset"); string id = identifier.ValueKind == JsonValueKind.String ? identifier.GetString()! : identifier.GetInt32().ToString(CultureInfo.InvariantCulture);
                    string family = type == "music.play" ? "music" : "sound";
                    if (!_streams.TryGetValue((family, id), out var stream))
                    {
                        stream = _loadAudio(family, id) ?? throw new ArgumentException("Missing installed " + family + " " + id);
                        double length=stream.GetLength(); if (!double.IsFinite(length) || length<0) throw new ArgumentException("Invalid installed audio duration: "+id);
                        _streams.Add((family, id), stream);
                    }
                    if (type == "music.play")
                    {
                        string key = args.TryGetProperty("key", out var explicitKey) ? explicitKey.GetString()! : id;
                        // 800783d0: a random encounter whose music differs from the piece that plays stops that piece but
                        // keeps its handle (8004f348, 8001b63c) for the field's return; the same piece just carries on.
                        if (args.TryGetProperty("suspend", out var suspending) && suspending.GetBoolean())
                            apply = (XenoWorld world, in PresentationReceipt _) => { if (audio.MusicKey == key) return Error.Ok; audio.SuspendMusic(); return audio.PlayMusic(stream, key, checked((float)volume(world))); };
                        else apply = (XenoWorld world, in PresentationReceipt _) => audio.PlayMusic(stream, key, checked((float)volume(world)));
                    }
                    else if(type=="sound.stop"){if(args.TryGetProperty("channel",out _))throw new ArgumentException("A sound stop selects a channel or an asset.");apply=(XenoWorld _,in PresentationReceipt _)=>audio.StopSound(stream);}
                    else if(type=="sound.volume")apply=(XenoWorld world,in PresentationReceipt _)=>audio.FadeSound(stream,(float)volume(world),checked((int)ticks(world)));
                    else
                    {
                        int[] pool = [];
                        if (args.TryGetProperty("channels", out var channels))
                        {
                            pool = new int[channels.GetArrayLength()]; if (pool.Length == 0) throw new ArgumentException("An authored sound channel pool cannot be empty.");
                            int index = 0; foreach (var item in channels.EnumerateArray()) { int candidate = item.GetInt32(); if ((uint)candidate >= 8) throw new ArgumentException("Invalid sound channel in pool."); pool[index++] = candidate; }
                        }
                        bool loop = args.TryGetProperty("loop", out var looping) && looping.GetBoolean();
                        Node3D? emitter=null;
                        if(args.TryGetProperty("actor",out var soundActor))
                        {
                            string actor=soundActor.GetString()!;
                            if(!_scene.Actors.TryGetValue(actor,out emitter))throw new ArgumentException("Missing positioned sound actor: "+actor);
                        }
                        // The mill uses an invisible actor as its positional emitter.
                        // Keep its source cadence, with a restrained ambience level.
                        bool windmill=Field.FieldId==1 && args.TryGetProperty("actor",out var origin) && origin.GetString()=="19" && id is "14" or "15" or "16" or "17" or "18";
                        var scene=_scene;var fieldState=Field;
                        apply = (XenoWorld world, in PresentationReceipt _) =>
                        {
                            var source=emitter;
                            if(source==null)return audio.PlaySound(stream,checked((int)channel(world)),pool,(float)volume(world),(float)pan(world),loop);
                            var ear=fieldState.SoundListener switch {1=>scene.Camera.GlobalPosition,2=>scene.CameraTarget,_=>scene.Actors.TryGetValue(scene.PlayerId,out var player)?player.GlobalPosition:scene.CameraTarget};
                            float gain=(float)volume(world)*(windmill?.4f:1);
                            // Without an authored fe 98 radius, keep the shared renderer's tuned ambience radius.
                            return fieldState.SoundRadius is int radius
                                ?audio.PlaySound(stream,checked((int)channel(world)),pool,gain,(float)pan(world),loop,source.GlobalPosition,ear,scene.Camera.GlobalBasis.X,radius/64f)
                                :audio.PlaySound(stream,checked((int)channel(world)),pool,gain,(float)pan(world),loop,source.GlobalPosition,ear,scene.Camera.GlobalBasis.X);
                        };
                    }
                    break;
                case "music.stop": apply = (XenoWorld _, in PresentationReceipt _) => { audio.StopMusic(); return Error.Ok; }; break;
                // 800790c4..80079100, 80085e74: the returning field stops the encounter's music and restarts the piece it
                // kept at its position (80039b68), rising from silence. Nothing was kept when the pieces were the same.
                case "music.resume": apply = (XenoWorld world, in PresentationReceipt _) => audio.MusicSuspended ? audio.ResumeMusic((float)volume(world), checked((int)ticks(world))) : Error.Ok; break;
                case "music.fade": apply = (XenoWorld world, in PresentationReceipt _) => audio.FadeMusic((float)volume(world), checked((int)ticks(world))); break;
                case "music.tempo": apply = (XenoWorld world, in PresentationReceipt _) => audio.SetMusicTempo((float)scale(world), checked((int)ticks(world))); break;
                case "sound.stop": apply = (XenoWorld world, in PresentationReceipt _) => audio.StopSound(checked((int)channel(world))); break;
                case "sound.pan": apply = (XenoWorld world, in PresentationReceipt _) => audio.PanSound(checked((int)channel(world)), (float)pan(world)); break;
                case "sound.volume": apply = (XenoWorld world, in PresentationReceipt _) => audio.FadeSound(checked((int)channel(world)), (float)volume(world), checked((int)ticks(world))); break;
                default:
                    byte mask = 0; foreach (var item in args.GetProperty("channels").EnumerateArray()) { int index = item.GetInt32(); if ((uint)index >= 8) throw new ArgumentException("Invalid sound wait channel."); mask |= (byte)(1 << index); }
                    ownsCompletion = true; apply = (XenoWorld _, in PresentationReceipt receipt) => audio.WaitForSounds(receipt, mask); break;
            }
            var instruction = new XenoPresentation(apply, ownsCompletion); return _ => instruction;
        }
        if (type is "control.enabled" or "actor.visible" or "actor.turn" or "actor.face" or "actor.position" or "actor.ground" or "actor.animation" or "actor.animation_release" or "actor.scale" or "actor.sprite_scale" or "actor.time_scale")
        {
            foreach (var property in args.EnumerateObject())
            {
                bool accepted = property.Name == "actor" || type switch
                {
                    "control.enabled" => property.Name == "enabled", "actor.visible" => property.Name == "visible", "actor.turn" => property.Name == "radians",
                    "actor.face" => property.Name is "angle" or "radians" or "relative_camera", "actor.position" => property.Name is "position" or "anchor" or "radius" or "epsilon" or "relative" or "axes",
                    "actor.animation" => property.Name is "name" or "animation" or "special", "actor.animation_release" => property.Name == "animation",
                    "actor.scale" or "actor.sprite_scale" => property.Name == "value" || type == "actor.scale" && property.Name == "axes",
                    "actor.time_scale" => property.Name is "value" or "source_ticks", "actor.ground" => property.Name == "source_search", _ => false
                };
                if (!accepted) throw new ArgumentException("Unbound " + type + " argument: " + property.Name);
            }
            var scene = _scene; string actorId = args.TryGetProperty("actor", out var actor) ? actor.GetString()! : "";
            if (type == "control.enabled")
            {
                if (command.TryGetProperty("args_from", out var controlOperands) && controlOperands.EnumerateObject().MoveNext()) throw new ArgumentException("Unbound control operands.");
                bool enabled = args.GetProperty("enabled").GetBoolean(); var instruction = new XenoPresentation((XenoWorld _, in PresentationReceipt _) => { scene.SetControlEnabled(enabled); return Error.Ok; }); return _ => instruction;
            }
            Func<XenoWorld, double> value = type switch
            {
                "actor.turn" => args.TryGetProperty("radians", out var radians) ? NumberLiteral(radians) : static _ => 0,
                "actor.face" => args.TryGetProperty("radians", out var radians) ? NumberLiteral(radians) : args.TryGetProperty("angle", out var angle) ? NumberLiteral(angle) : static _ => 0,
                "actor.scale" or "actor.sprite_scale" or "actor.time_scale" => args.TryGetProperty("value", out var scalar) ? NumberLiteral(scalar) : static _ => 1,
                _ => static _ => 0
            };
            var boundAxes = new Func<XenoWorld,double>?[3];
            Func<XenoWorld,double>? sourceTicks = type=="actor.time_scale" && args.TryGetProperty("source_ticks",out var sourceDuration)?NumberLiteral(sourceDuration):null;
            bool angleUnits = type == "actor.face" && !args.TryGetProperty("radians", out _);
            Func<XenoWorld, double> x = static _ => 0, y = static _ => 0, z = static _ => 0;
            bool positionBound = false;
            bool anchored = args.TryGetProperty("anchor", out var anchor);
            bool relative=type=="actor.position" && args.TryGetProperty("relative",out var relativeValue) && relativeValue.GetBoolean();
            if(relative && (anchored || args.TryGetProperty("radius",out _)))throw new ArgumentException("Relative actor placement requires a direct position.");
            Func<XenoWorld, double>? radius = args.TryGetProperty("radius", out var authoredRadius) ? NumberLiteral(authoredRadius) : null;
            Func<XenoWorld, double> epsilon = args.TryGetProperty("epsilon", out var authoredEpsilon) ? NumberLiteral(authoredEpsilon) : static _ => 0;
            if (args.TryGetProperty("position", out var position)) { x = NumberLiteral(position.GetProperty("x")); y = NumberLiteral(position.GetProperty("y")); z = NumberLiteral(position.GetProperty("z")); positionBound = true; }
            if (anchored) { x = NumberLiteral(anchor.GetProperty("x")); y = NumberLiteral(anchor.GetProperty("y")); z = NumberLiteral(anchor.GetProperty("z")); }
            if (command.TryGetProperty("args_from", out var operands))
                foreach (var property in operands.EnumerateObject())
                {
                    switch (property.Name)
                    {
                        case "radians" when type is "actor.turn" or "actor.face": value = NumberPath(property.Value); angleUnits = false; break;
                        case "angle" when type == "actor.face": value = NumberPath(property.Value); angleUnits = true; break;
                        case "source_ticks" when type=="actor.time_scale": sourceTicks=NumberPath(property.Value); break;
                        case "value" when type is "actor.scale" or "actor.sprite_scale" or "actor.time_scale": value = NumberPath(property.Value); break;
                        case "scale_x" or "scale_y" or "scale_z" when type == "actor.scale" && args.TryGetProperty("axes", out _): boundAxes[property.Name[^1] - 'x'] = NumberPath(property.Value); break;
                        case "position" when type == "actor.position": x = NumberPath(property.Value, component: "x"); y = NumberPath(property.Value, component: "y"); z = NumberPath(property.Value, component: "z"); positionBound = true; break;
                        case "anchor" when type == "actor.position": x = NumberPath(property.Value, component: "x"); y = NumberPath(property.Value, component: "y"); z = NumberPath(property.Value, component: "z"); anchored = true; break;
                        case "radius" when type == "actor.position": radius = NumberPath(property.Value); break;
                        case "epsilon" when type == "actor.position": epsilon = NumberPath(property.Value); break;
                        default: throw new ArgumentException("Unbound " + type + " operand: " + property.Name);
                    }
                }
            XenoPresentationAction apply;
            switch (type)
            {
                case "actor.visible": var cue = new CharacterCue { Kind = CharacterCueKind.Visible, Actor = actorId, Flag = args.GetProperty("visible").GetBoolean() }; apply = (XenoWorld _, in PresentationReceipt _) => scene.ApplyCharacterCue(cue); break;
                case "actor.turn": apply = (XenoWorld world, in PresentationReceipt _) => scene.SetActorFacing(actorId, scene.ActorHeadings.GetValueOrDefault(actorId) + (float)value(world)); break;
                case "actor.face": bool relativeCamera = args.TryGetProperty("relative_camera", out var camera) && camera.GetBoolean(); apply = (XenoWorld world, in PresentationReceipt _) => scene.SetActorFacing(actorId, (float)value(world) * (angleUnits ? Mathf.Pi / 4 : 1), relativeCamera); break;
                case "actor.position":
                    if (positionBound == anchored || anchored && radius == null || positionBound && (radius != null || args.TryGetProperty("epsilon", out _))) throw new ArgumentException("An actor position requires either coordinates or an anchor and radius.");
                    apply = anchored
                        ? (XenoWorld world, in PresentationReceipt _) => scene.SetActorPosition(actorId, new((float)x(world), (float)y(world), (float)z(world)), (float)radius!(world), (float)epsilon(world))
                        : (XenoWorld world, in PresentationReceipt _) => scene.SetActorPosition(actorId, new((float)x(world), (float)y(world), (float)z(world)),relative);
                    if (args.TryGetProperty("axes", out var placedAxes))
                    {
                        // Only the named axes are placed; the others keep the actor's current coordinates.
                        if (anchored || relative) throw new ArgumentException("Axis placement requires a direct absolute position.");
                        bool[] placed = new bool[3]; foreach (var axis in placedAxes.EnumerateArray()) placed[axis.GetString() switch { "x" => 0, "y" => 1, "z" => 2, _ => throw new ArgumentException("Invalid placement axis.") }] = true;
                        apply = (XenoWorld world, in PresentationReceipt _) =>
                        {
                            if (!scene.Actors.TryGetValue(actorId, out var body)) return Error.DoesNotExist;
                            var point = body.Position;
                            if (placed[0]) point.X = (float)x(world); if (placed[1]) point.Y = (float)y(world); if (placed[2]) point.Z = (float)z(world);
                            return scene.SetActorPosition(actorId, point, false);
                        };
                    }
                    break;
                case "actor.ground":
                    bool sourceSearch = args.TryGetProperty("source_search", out var search) && search.GetBoolean();
                    apply = sourceSearch ? (XenoWorld _, in PresentationReceipt _) => GroundActorOnSource(scene, actorId) : (XenoWorld _, in PresentationReceipt _) => scene.GroundActor(actorId); break;
                case "actor.animation":
                    string animation = args.TryGetProperty("name", out var name) ? name.GetString()! : (args.TryGetProperty("special", out var special) && special.GetBoolean() ? "special." : "") + "animation." + args.GetProperty("animation").GetInt32().ToString(CultureInfo.InvariantCulture);
                    apply = (XenoWorld _, in PresentationReceipt _) => scene.SetActorAnimation(actorId, animation); break;
                case "actor.animation_release": apply = (XenoWorld _, in PresentationReceipt _) => scene.ReleaseActorAnimation(actorId); break;
                case "actor.sprite_scale": apply = (XenoWorld world, in PresentationReceipt _) => scene.SetSpriteVisualScale(actorId,(float)value(world)); break;
                case "actor.scale" when args.TryGetProperty("axes", out var axes):
                    if (axes.GetArrayLength() != 3) throw new ArgumentException("A per-axis actor scale needs three components.");
                    var axisScale = new Vector3(axes[0].GetSingle(), axes[1].GetSingle(), axes[2].GetSingle());
                    if (boundAxes[0] == null && boundAxes[1] == null && boundAxes[2] == null) apply = (XenoWorld _, in PresentationReceipt _) => scene.SetActorScale(actorId, axisScale);
                    else
                    {
                        // Bound axes replace their literal component when the instruction runs.
                        var axisX = boundAxes[0]; var axisY = boundAxes[1]; var axisZ = boundAxes[2];
                        apply = (XenoWorld world, in PresentationReceipt _) => scene.SetActorScale(actorId, new Vector3(axisX == null ? axisScale.X : (float)axisX(world), axisY == null ? axisScale.Y : (float)axisY(world), axisZ == null ? axisScale.Z : (float)axisZ(world)));
                    }
                    break;
                case "actor.scale": apply = (XenoWorld world, in PresentationReceipt _) => scene.SetActorScale(actorId, (float)value(world)); break;
                default: apply = (XenoWorld world, in PresentationReceipt _) => scene.SetActorTimeScale(actorId, (float)(sourceTicks==null?value(world):256/Math.Max(1,sourceTicks(world)))); break;
            }
            var bound = new XenoPresentation(apply); return _ => bound;
        }
        throw new ArgumentException("Unbound typed scene instruction: " + type);
    }
}
