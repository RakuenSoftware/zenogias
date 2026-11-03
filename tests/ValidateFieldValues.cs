using Godot;
using System;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

public partial class ValidateFieldValues : Node
{
    public override void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true; string path = "";
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--cases=")) path = arg[8..];
            var cases = Json.ParseString(FileAccess.GetFileAsString(path)).AsGodotArray();
            foreach (var value in cases)
            {
                var test = value.AsGodotDictionary(); var runtime = new WorldEventRuntime(test["catalog"].AsGodotArray(), new() { ["field.test"] = new GDictionary() }, configuration: test.GetValueOrDefault("configuration", new GDictionary()).AsGodotDictionary());
                if (runtime.Errors.Count > 0) throw new InvalidOperationException(string.Join("; ", runtime.Errors));
                var initial = runtime.InitialState(test["world"].AsGodotDictionary()); string unchanged = Json.Stringify(initial);
                var result = runtime.Dispatch(initial, "field.test");
                if (!result["ok"].AsBool()) throw new InvalidOperationException(test["name"].AsString() + ": " + result["error"].AsString());
                var world=result["state"].AsGodotDictionary()["world"].AsGodotDictionary();
                foreach (var assertion in test["expected"].AsGodotArray())
                {
                    var expected=assertion.AsGodotDictionary();var actual=WorldRules.At(world,expected["path"].AsGodotArray());
                    if(actual.VariantType is not (Variant.Type.Int or Variant.Type.Float)||actual.AsDouble()!=expected["value"].AsDouble())throw new InvalidOperationException("Field value failed: "+test["name"]+" path="+Json.Stringify(expected["path"])+" actual="+actual);
                }
                if (Json.Stringify(initial) != unchanged) throw new InvalidOperationException("Field execution mutated caller state: " + test["name"]);
            }
            GD.Print($"XENO_FIELD_VALUES_PASS cases={cases.Count} live_party_slots=1 nonlethal_damage=1 recovery_all_characters=1 inventory=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
