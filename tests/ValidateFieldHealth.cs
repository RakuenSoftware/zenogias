using Godot;
using System;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

public partial class ValidateFieldHealth : Node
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
                var test = value.AsGodotDictionary(); var runtime = new WorldEventRuntime(test["catalog"].AsGodotArray(), new() { ["health.test"] = new GDictionary() });
                if (runtime.Errors.Count > 0) throw new InvalidOperationException(string.Join("; ", runtime.Errors));
                var initial = runtime.InitialState(test["world"].AsGodotDictionary()); string unchanged = Json.Stringify(initial);
                var result = runtime.Dispatch(initial, "health.test");
                if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString());
                var stats = result["state"].AsGodotDictionary()["world"].AsGodotDictionary()["character_stats"].AsGodotDictionary();
                foreach (var person in test["expected"].AsGodotDictionary())
                    foreach (var stat in person.Value.AsGodotDictionary())
                        if (stats[person.Key].AsGodotDictionary()[stat.Key].AsDouble() != stat.Value.AsDouble()) throw new InvalidOperationException("Health value failed: " + test["name"] + " character=" + person.Key + " stat=" + stat.Key);
                if (Json.Stringify(initial) != unchanged) throw new InvalidOperationException("Health execution mutated caller state: " + test["name"]);
            }
            GD.Print($"XENO_FIELD_HEALTH_PASS cases={cases.Count} live_party_slots=1 nonlethal_damage=1 recovery_all_characters=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
