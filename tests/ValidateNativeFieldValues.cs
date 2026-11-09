using Godot;
using System;
using System.Text.Json;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Translated numeric field instructions use canonical records and the real native scene owner.</summary>
public partial class ValidateNativeFieldValues:FieldView
{
    public override void _Ready()
    {
        GetNode<TitleLoop>("/root/TitleLoop").Paused=true;
        try
        {
            string path="";foreach(string argument in OS.GetCmdlineUserArgs())if(argument.StartsWith("--cases="))path=argument[8..];
            using var fixture=JsonDocument.Parse(FileAccess.GetFileAsString(path));int cases=0,assertions=0;
            foreach(var test in fixture.RootElement.EnumerateArray())
            {
                using var document=Json.ParseString("""{"schema":1,"presentation_hz":30,"models":[],"objects":[{"id":0,"position":[0,3,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary();
                if(test.TryGetProperty("actors",out var importedActors))document["objects"]=Json.ParseString(importedActors.GetRawText()).AsGodotArray();
                using var textures=new Godot.Collections.Dictionary();Field=new FieldScene();AddChild(Field);Field.SetPhysicsProcess(false);Definition=new(document);
                if(Field.LoadField(document,textures)!=Error.Ok)throw new InvalidOperationException("Cannot load the numeric field fixture.");
                LoadTypedEvents(test);var world=ScriptEvents!.World;
                if(test.TryGetProperty("camera_pose",out var camera))
                {
                    var eye=camera.GetProperty("eye");var target=camera.GetProperty("target");
                    Field.CameraEye=new(eye.GetProperty("x").GetSingle(),eye.GetProperty("y").GetSingle(),eye.GetProperty("z").GetSingle());
                    Field.CameraTarget=new(target.GetProperty("x").GetSingle(),target.GetProperty("y").GetSingle(),target.GetProperty("z").GetSingle());
                }
                if(test.GetProperty("world").TryGetProperty("encounters",out var encounters))
                {
                    Field.PlayerId=encounters.GetProperty("controlled_actor").GetString()!;Field.SetControlEnabled(Field.PlayerId!="");
                    SetSourceInput(encounters.GetProperty("buttons").GetInt32());
                    foreach(var dialogue in encounters.GetProperty("dialogues").EnumerateObject())if(dialogue.Value.GetBoolean())
                        if(Field.OpenDialogue(dialogue.Name,new DialogueMessage("An encounter must wait for this conversation."),new(new(0,0),new(300,80),new(8,8)))!=Error.Ok)throw new InvalidOperationException("Cannot open the native encounter-gating conversation.");
                }
                ScriptEvents.Drain();
                if(test.TryGetProperty("receipts",out var receipts))foreach(var receipt in receipts.EnumerateArray())
                {
                    if(receipt.GetProperty("type").GetString()!="battle.play" || ScriptState!.BattleHandoff.Active is not {Resume:true} battle)throw new InvalidOperationException("The translated source did not retain its real battle invocation.");
                    if(receipt.TryGetProperty("args",out var arguments) && battle.Formation!=arguments.GetProperty("asset").GetInt32())throw new InvalidOperationException("The source requested another battle formation.");
                    var owned=ScriptState.BattleHandoff.Receipt;
                    if(!ScriptState.BattleHandoff.Finish(ScriptEvents,owned) || ScriptState.BattleHandoff.Finish(ScriptEvents,owned))throw new InvalidOperationException("The native battle invocation did not complete exactly once.");
                    ScriptEvents.Drain();
                }
                int ticks=test.TryGetProperty("ticks",out var requestedTicks)?requestedTicks.GetInt32():8;
                for(int tick=0;tick<ticks;tick++)AdvanceSourceTick();
                if(test.TryGetProperty("expected_camera_basis",out var cameraBasis))
                {
                    var actual=Field.Camera.Basis;
                    for(int row=0;row<3;row++)for(int column=0;column<3;column++)
                        if(Math.Abs(actual[column][row]-cameraBasis[row*3+column].GetSingle())>.002f)throw new InvalidOperationException("The camera view rotation changed the source matrix order or coordinate reflection.");
                    assertions+=9;
                }
                if(test.TryGetProperty("expected_command_counts",out var commands))foreach(var command in commands.EnumerateObject())
                {
                    int active=command.Name switch { "battle.play"=>ScriptState!.BattleHandoff.Active.HasValue?1:0,"field.change"=>ScriptState!.Transition.Phase==FieldTransitionPhase.Ready?1:0,_=>throw new InvalidOperationException("Unbound native invocation assertion.") };
                    if(active!=command.Value.GetInt32())throw new InvalidOperationException(test.GetProperty("name").GetString()+": wrong pending native invocation "+command.Name);assertions++;
                }
                if(test.TryGetProperty("expected_command_args",out var expectedArguments) && expectedArguments.TryGetProperty("battle.play",out var battleArguments))
                    if(ScriptState!.BattleHandoff.Active is not {Resume:true} pending || pending.Formation!=battleArguments.GetProperty("asset").GetInt32())throw new InvalidOperationException("The weighted encounter selected another original formation.");
                foreach(var expected in test.GetProperty("expected").EnumerateArray())
                {
                    var address=expected.GetProperty("path");string root=address[0].GetString()!;long actual;
                    if(root=="encounters" && address[1].GetString()=="timers")
                    {
                        int index=0;foreach(var timer in expected.GetProperty("value").EnumerateArray())if(ScriptState!.Encounters.Timers[index++]!=timer.GetInt32())throw new InvalidOperationException(test.GetProperty("name").GetString()+": source encounter timer differs at "+(index-1));
                        assertions++;continue;
                    }
                    switch(root)
                    {
                        case "vars":
                            int word=int.Parse(address[1].GetString()!);actual=(word<1024?world.Variables:ScriptState!.Variables).Read(word,test.GetProperty("source").GetProperty("variable_signed").GetProperty(address[1].GetString()!).GetBoolean());break;
                        case "gold":actual=world.Gold;break;
                        case "initialized_count":actual=ScriptState!.InitializedCount;break;
                        case "battle_transition":actual=ScriptState!.BattlePending?1:0;break;
                        case "random_seed":actual=world.RandomSeed;break;
                        case "encounters_enabled":actual=ScriptState!.EncountersEnabled?1:0;break;
                        case "encounters":actual=address[1].GetString() switch {"period"=>ScriptState!.Encounters.Period,"countdown"=>ScriptState!.Encounters.Countdown,"completed"=>ScriptState!.Encounters.Completed,_=>throw new InvalidOperationException("Unbound native encounter assertion.")};break;
                        case "inventory":actual=world.Inventory.Quantity(int.Parse(address[1].GetString()!));break;
                        case "inventory_slots":actual=world.Inventory.Slot(int.Parse(address[1].GetString()!),int.Parse(address[2].GetString()!));break;
                        case "party_frame_mask":actual=world.PartyFrameMask;break;
                        case "party":int selected=int.Parse(address[1].GetString()!);actual=selected<world.Roster.Active.Count?world.Roster.Active[selected].Id:255;break;
                        case "available_party":
                            int index=int.Parse(address[1].GetString()!),seen=0;actual=-1;
                            foreach(var member in world.Roster.Active)if(member.Available && seen++==index)actual=member.Id;
                            foreach(var member in world.Roster.Inactive)if(member.Available && seen++==index)actual=member.Id;
                            break;
                        case "actor_position":
                            var position=Field.Actors[address[1].GetString()!].Position;int axis=address[2].GetString() switch {"x"=>0,"y"=>1,"z"=>2,_=>throw new InvalidOperationException("Unbound actor coordinate assertion.")};actual=(long)Math.Round(position[axis]*64);break;
                        case "entities":
                            var entity=ScriptState!.Entities[int.Parse(address[1].GetString()!)];actual=address[2].GetString() switch {"flags0"=>entity.Flags0,"flags4"=>entity.Flags4,"script_generation"=>entity.ScriptGeneration,"query_root"=>ScriptState.SquareRoot(entity.QueryValue),"destination_ticks"=>entity.DestinationTicks,_=>throw new InvalidOperationException("Unbound field entity assertion.")};break;
                        case "character_stats":
                            var actor=world.Roster.Get(int.Parse(address[1].GetString()!));actual=address[2].GetString() switch
                            {
                                "hp"=>actor.Hp,"max_hp"=>actor.MaxHp,"ep"=>actor.Ep,"max_ep"=>actor.MaxEp,"weight_base"=>actor.WeightBase,"weight_extra"=>actor.WeightExtra,
                                "gear_hp"=>actor.Gear.Hp,"gear_max_hp"=>actor.Gear.MaxHp,"gear_fuel"=>actor.Gear.Fuel,"gear_max_fuel"=>actor.Gear.MaxFuel,
                                _=>throw new InvalidOperationException("Unbound canonical character assertion.")
                            };break;
                        default:throw new InvalidOperationException("Unbound original numeric field assertion.");
                    }
                    var value=expected.GetProperty("value");long required=value.ValueKind==JsonValueKind.True?1:value.ValueKind==JsonValueKind.False?0:value.GetInt64();
                    if(actual!=required)throw new InvalidOperationException($"{test.GetProperty("name").GetString()} {address}: expected {value}, actual {actual}.");
                    assertions++;
                }
                RetireTypedEvents();Field.Free();cases++;
            }
            GD.Print($"XENO_NATIVE_FIELD_VALUES_PASS cases={cases} assertions={assertions} canonical_roster=1 original_words=1 native_scene_commands=1 no_property_bags=1");GetTree().Quit();
        }
        catch(Exception error){GD.PushError(error.ToString());GetTree().Quit(1);}
    }
}
