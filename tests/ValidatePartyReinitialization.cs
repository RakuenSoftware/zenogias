using Godot;
using System;
using System.Text.Json;
using Wol.Engine.Flow;

namespace Xeno.Tests;

/// <summary>An original script adds party members after its field has loaded (fe 18/fe 1a): their actors are
/// reset, run their own original initializers again against the canonical roster and gather on the leader.</summary>
public partial class ValidatePartyReinitialization:FieldView
{
    public override void _Ready()
    {
        try
        {
            var loop=GetNode<TitleLoop>("/root/TitleLoop");loop.SetPhysicsProcess(false);loop.Paused=true;
            var assets=GetNode<XenogearsAssets>("/root/XenogearsAssets");string? fixture=null;
            foreach(string argument in OS.GetCmdlineUserArgs())
            {
                if(argument.StartsWith("--assets-root=")){assets.RootPath=argument[14..].TrimEnd('/')+"/";assets.ReloadAssets();}
                else if(argument.StartsWith("--fixture="))fixture=argument[10..];
                else if(argument.StartsWith("--assets="))
                {
                    string file=argument[9..],folder=System.IO.Path.GetDirectoryName(file)!;using var manifest=JsonDocument.Parse(System.IO.File.ReadAllText(file));
                    foreach(var asset in manifest.RootElement.EnumerateObject())assets.ResolvedAssets[asset.Name]=System.IO.Path.Combine(folder,asset.Value.GetProperty("file").GetString()!);
                }
            }
            if(fixture==null || assets.Failure!="")throw new InvalidOperationException("Supply an installation and the converted party-join fixture.");
            using var program=JsonDocument.Parse(System.IO.File.ReadAllText(fixture));var check=program.RootElement.GetProperty("party_reinitialization");
            int field=check.GetProperty("field").GetInt32();loop.FieldId=field;loop.FieldEntry=check.GetProperty("entry").GetInt32();
            using var content=assets.FieldContent(field);using var document=content["document"].AsGodotDictionary();using var textures=content["textures"].AsGodotDictionary();
            Definition=new(document);Field=new();AddChild(Field);Field.SetPhysicsProcess(false);
            if(Field.LoadField(document,textures)!=Error.Ok)throw new InvalidOperationException("Cannot load the original field drawing.");
            // The fixture may select the original controllers that take part; the default is the whole field.
            int[] selected=[];
            if(check.TryGetProperty("controllers",out var controllers))
            {
                selected=new int[controllers.GetArrayLength()];int next=0;
                foreach(var controller in controllers.EnumerateArray())selected[next++]=controller.GetInt32();
            }
            LoadTypedEvents(program.RootElement,programSlots:selected);var events=ScriptEvents!;var state=ScriptState!;var world=events.World;
            events.Drain();
            int settled=0;for(;settled<600 && !(state.FirstTick && state.InitializedCount==state.Entities.Length);settled++)AdvanceSourceTick();
            if(state.InitializedCount!=state.Entities.Length)
            {
                string waiting="";for(int index=0;index<ScriptProgramNames.Count;index++)if(ScriptProgramNames[index].EndsWith(".script.0",StringComparison.Ordinal) && events.Status(index) is not (FlowStatus.Complete or FlowStatus.Idle))waiting+=$" {ScriptProgramNames[index]}={events.Status(index)}@{events.Instruction(index)}";
                throw new InvalidOperationException($"The original initializers did not finish: {state.InitializedCount}/{state.Entities.Length}.{waiting}");
            }
            for(int tick=0;tick<check.GetProperty("idle_ticks").GetInt32();tick++)AdvanceSourceTick();
            var joined=check.GetProperty("joined");int members=joined.GetArrayLength();var generations=new int[members];var updates=new long[members];int member=0;
            foreach(var entry in joined.EnumerateArray())
            {
                int character=entry.GetProperty("character").GetInt32(),actor=entry.GetProperty("actor").GetInt32();var entity=state.Entities[actor];
                foreach(var active in world.Roster.Active)if(active.Id==character)throw new InvalidOperationException("The fixture's joining character is already in the party.");
                if(entity.Enabled || entity.Character!=null || !entity.Initialized)throw new InvalidOperationException("An absent party member's actor was not parked by its original initializer.");
                // Registers no initializer writes: only the entity reset can clear them.
                entity.DestinationTicks=77;entity.QueryValue=45;
                generations[member++]=entity.ScriptGeneration;
            }
            // Party actors spawn at the field entry. Stand the leader elsewhere so the gather is observable.
            if(!Field.Actors.TryGetValue(Field.PlayerId,out var standing) || Field.SetActorPosition(Field.PlayerId,standing.Position+new Vector3(.75f,0,-.5f))!=Error.Ok)throw new InvalidOperationException("The field has no leader to gather on.");
            string request=check.GetProperty("request").GetString()!,flow=check.GetProperty("flow").GetString()!;int address=state.RequestAddress(request),slot=-1;
            for(int index=0;index<ScriptProgramNames.Count;index++)if(ScriptProgramNames[index]==flow)slot=index;
            if(slot<0)throw new InvalidOperationException("The original party-change script is not installed.");
            state.Requests[address].Requested++;events.Invalidate(slot);events.Drain();
            int ran=0;for(;ran<check.GetProperty("ticks").GetInt32() && state.Requests[address].Completed!=state.Requests[address].Requested;ran++)AdvanceSourceTick();
            if(state.Requests[address].Completed!=state.Requests[address].Requested)throw new InvalidOperationException($"The original party-change script did not return: status={events.Status(slot)} instruction={events.Instruction(slot)} initialized={state.InitializedCount}/{state.Entities.Length} staged={state.StagedPartyCharacter}.");
            if(state.InitializedCount!=state.Entities.Length || state.StagedPartyCharacter!=0xff)throw new InvalidOperationException("A reinitialized actor left the field's initialization count or staged load behind.");
            var party=check.GetProperty("party");if(party.GetArrayLength()!=world.Roster.Active.Count)throw new InvalidOperationException("The original script produced another party size: "+world.Roster.Active.Count);
            for(int index=0;index<world.Roster.Active.Count;index++)if(world.Roster.Active[index].Id!=party[index].GetInt32())throw new InvalidOperationException("The original script produced another party order.");
            if(!Field.Actors.TryGetValue(Field.PlayerId,out var leader))throw new InvalidOperationException("The field lost its leader.");
            member=0;
            foreach(var entry in joined.EnumerateArray())
            {
                int character=entry.GetProperty("character").GetInt32(),actor=entry.GetProperty("actor").GetInt32();string id=actor.ToString();var entity=state.Entities[actor];
                if(!entity.Initialized || !entity.Enabled || entity.ScriptGeneration!=generations[member]+1)throw new InvalidOperationException($"Actor {id} was not reset and initialized again: initialized={entity.Initialized} enabled={entity.Enabled} generation={entity.ScriptGeneration}.");
                if(entity.DestinationTicks!=0 || entity.QueryValue!=0)throw new InvalidOperationException($"Actor {id} kept script registers from before its reset.");
                if(!ReferenceEquals(entity.Character,world.Roster.Get(character)) || !PartyActors.TryGetValue(character,out string? bound) || bound!=id)throw new InvalidOperationException($"Actor {id} did not bind the canonical record of character {character}.");
                if((entity.Flags0&0x20701)!=0x20400 || (entity.Flags4&0xc00)!=0x400)throw new InvalidOperationException($"Actor {id} kept flags from before its reset: {entity.Flags0:x}/{entity.Flags4:x}.");
                if(!Field.CharacterDefinitions.TryGetValue(id,out var drawing) || !drawing.Animations["idle.4"][0].Drawing.Asset.StartsWith("graphics/character."+Definition.CharacterAssets[character]+".",StringComparison.Ordinal))throw new InvalidOperationException($"Actor {id} did not receive character {character}'s drawing.");
                var offset=Field.Actors[id].Position-leader.Position;offset.Y=0;
                if(id!=Field.PlayerId && (offset.Length()>.01f || Field.ActorWalkmeshes.GetValueOrDefault(id)!=Field.ActorWalkmeshes.GetValueOrDefault(Field.PlayerId)))throw new InvalidOperationException($"Actor {id} did not gather on the leader: offset={offset} layer={Field.ActorWalkmeshes.GetValueOrDefault(id)}.");
                updates[member++]=entity.UpdateTick;
            }
            for(int tick=0;tick<8;tick++)AdvanceSourceTick();
            member=0;int updating=0;
            foreach(var entry in joined.EnumerateArray())
            {
                int actor=entry.GetProperty("actor").GetInt32();var entity=state.Entities[actor];
                if(!entry.GetProperty("updates").GetBoolean()){member++;continue;}
                if(entity.UpdateTick<=updates[member++])throw new InvalidOperationException($"Actor {actor}'s original update script did not resume after its initializer.");
                updating++;
            }
            if(state.InitializedCount!=state.Entities.Length)throw new InvalidOperationException("An initializer ran again without a party load.");
            RetireTypedEvents();
            GD.Print($"XENO_PARTY_REINITIALIZATION_PASS field={field} original_script={request} joined={members} party={world.Roster.Active.Count} initializers_restarted={members} update_scripts_resumed={updating} entity_registers_reset=1 canonical_roster=1 gathered_on_leader=1 load_ticks={settled} script_ticks={ran}");GetTree().Quit();
        }
        catch(Exception error)
        {
            if(ScriptEvents!=null)for(int index=0;index<ScriptProgramNames.Count;index++)if(ScriptEvents.Status(index)==FlowStatus.Faulted)GD.PushError($"Faulted original controller {ScriptProgramNames[index]} at instruction {ScriptEvents.Instruction(index)}.");
            if(Field!=null && Field.Actors.TryGetValue(Field.PlayerId,out var player))GD.PushError($"Leader {Field.PlayerId} at {player.Position}.");
            GD.PushError(error.ToString());GetTree().Quit(1);
        }
    }
}
