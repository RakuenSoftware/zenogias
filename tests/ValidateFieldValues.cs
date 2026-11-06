using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

public partial class ValidateFieldValues : Node
{
    public override void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true; string path = ""; bool profile = false; long elapsedTicks = 0, maximumTicks = 0;
            foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--cases=")) path = arg[8..]; else if (arg == "--profile") profile = true;
            var parsed = Json.ParseString(FileAccess.GetFileAsString(path));
            var fixture = parsed.VariantType == Variant.Type.Dictionary ? parsed.AsGodotDictionary() : new GDictionary();
            var cases = fixture.Count == 0 ? parsed.AsGodotArray() : fixture["cases"].AsGodotArray();
            var catalogs = fixture.GetValueOrDefault("catalogs", new GDictionary()).AsGodotDictionary();
            var runtimes = new Dictionary<string, WorldEventRuntime>();
            foreach (var value in cases)
            {
                var test = value.AsGodotDictionary();
                var catalog = test.ContainsKey("catalog_id") ? catalogs[test["catalog_id"]].AsGodotArray() : test["catalog"].AsGodotArray();
                var configuration = test.GetValueOrDefault("configuration", new GDictionary()).AsGodotDictionary();
                var actions = test.GetValueOrDefault("actions", new GDictionary { ["field.test"] = new GDictionary() }).AsGodotDictionary();
                string identity = test.ContainsKey("catalog_id") ? test["catalog_id"].AsString() + "|" + Json.Stringify(configuration) + "|" + Json.Stringify(actions) : "";
                if (!runtimes.TryGetValue(identity, out var runtime))
                {
                    runtime = new WorldEventRuntime(catalog, actions, configuration: configuration, combat: new Wol.Engine.Combat.CommandExecutor(new Xeno.Combat.XenogearsCombatRules()));
                    if (identity != "") runtimes[identity] = runtime;
                }
                if (runtime.Errors.Count > 0) throw new InvalidOperationException(string.Join("; ", runtime.Errors));
                var initial = runtime.InitialState(test["world"].AsGodotDictionary()); string unchanged = Json.Stringify(initial);
                long started = Stopwatch.GetTimestamp();
                var result = runtime.Dispatch(initial, test.GetValueOrDefault("action", "field.test").AsString(), test.GetValueOrDefault("facts", new GDictionary()).AsGodotDictionary());
                if (test.GetValueOrDefault("rejected", false).AsBool())
                {
                    if (result["ok"].AsBool() || Json.Stringify(initial) != unchanged) throw new InvalidOperationException("Invalid action was accepted or mutated caller state: " + test["name"]);
                    continue;
                }
                foreach (var receiptValue in test.GetValueOrDefault("receipts", new Godot.Collections.Array()).AsGodotArray())
                {
                    var receipt = receiptValue.AsGodotDictionary(); GDictionary command = new();
                    foreach (var pending in result["state"].AsGodotDictionary()["outbox"].AsGodotArray()) if (pending.AsGodotDictionary()["type"].AsString() == receipt["type"].AsString()) { command = pending.AsGodotDictionary(); break; }
                    if (command.Count == 0) throw new InvalidOperationException("Expected handoff command was not emitted: " + receipt["type"]);
                    foreach (var argument in receipt.GetValueOrDefault("args", new GDictionary()).AsGodotDictionary()) if (!command["args"].AsGodotDictionary().ContainsKey(argument.Key) || !command["args"].AsGodotDictionary()[argument.Key].Equals(argument.Value)) throw new InvalidOperationException("Handoff argument changed: " + argument.Key);
                    result = runtime.CompleteCommand(result["state"].AsGodotDictionary(), command["id"].AsString(), receipt.GetValueOrDefault("facts", new GDictionary()).AsGodotDictionary());
                    if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString());
                }
                foreach (var stepValue in test.GetValueOrDefault("dispatches", new Godot.Collections.Array()).AsGodotArray())
                {
                    using var step = stepValue.AsGodotDictionary();
                    if (!result["ok"].AsBool()) throw new InvalidOperationException(test["name"].AsString() + ": " + result["error"].AsString());
                    result = runtime.Dispatch(result["state"].AsGodotDictionary(), step["action"].AsString(), step.GetValueOrDefault("facts", new GDictionary()).AsGodotDictionary());
                }
                for (int tick = 0; result["ok"].AsBool() && tick < test.GetValueOrDefault("ticks", 0).AsInt32(); tick++) result = runtime.AdvanceTicks(result["state"].AsGodotDictionary(), 1);
                long ticks = Stopwatch.GetTimestamp() - started; elapsedTicks += ticks; maximumTicks = Math.Max(maximumTicks, ticks);
                if (!result["ok"].AsBool()) throw new InvalidOperationException(test["name"].AsString() + ": " + result["error"].AsString());
                foreach (var expected in test.GetValueOrDefault("expected_command_counts", new GDictionary()).AsGodotDictionary())
                {
                    int count = 0;
                    foreach (var item in result["state"].AsGodotDictionary()["outbox"].AsGodotArray())
                    {
                        using var command = item.AsGodotDictionary(); if (command["type"].AsString() != expected.Key.AsString()) continue; count++;
                        using var arguments = command["args"].AsGodotDictionary();
                        foreach (var argument in test.GetValueOrDefault("expected_command_args", new GDictionary()).AsGodotDictionary().GetValueOrDefault(expected.Key, new GDictionary()).AsGodotDictionary())
                            if (!arguments.ContainsKey(argument.Key) || !new Godot.Collections.Array { arguments[argument.Key] }.RecursiveEqual(new Godot.Collections.Array { argument.Value })) throw new InvalidOperationException($"Command argument differs for {test["name"]}: {argument.Key}, expected {argument.Value}, actual {Json.Stringify(arguments)}.");
                    }
                    if (count != expected.Value.AsInt32()) throw new InvalidOperationException($"Command count differs for {test["name"]}: {expected.Key} was {count}, expected {expected.Value}.");
                }
                var world=result["state"].AsGodotDictionary()["world"].AsGodotDictionary();
                foreach (var assertion in test["expected"].AsGodotArray())
                {
                    var expected=assertion.AsGodotDictionary();var actual=WorldRules.At(world,expected["path"].AsGodotArray());
                    bool equal = true; var pending = new Stack<(Variant Actual, Variant Expected)>(); pending.Push((actual, expected["value"]));
                    while (equal && pending.Count > 0)
                    {
                        var pair = pending.Pop(); var wanted = pair.Expected; var found = pair.Actual;
                        if (wanted.VariantType is Variant.Type.Array or Variant.Type.Dictionary)
                        {
                            if (found.VariantType != wanted.VariantType) { equal = false; continue; }
                            if (wanted.VariantType == Variant.Type.Array)
                            {
                                using var left = found.AsGodotArray(); using var right = wanted.AsGodotArray(); equal = left.Count == right.Count;
                                if (equal) for (int index = 0; index < right.Count; index++) pending.Push((left[index], right[index]));
                            }
                            else
                            {
                                using var left = found.AsGodotDictionary(); using var right = wanted.AsGodotDictionary(); equal = left.Count == right.Count;
                                if (equal) foreach (var entry in right) { if (!left.ContainsKey(entry.Key)) { equal = false; break; } pending.Push((left[entry.Key], entry.Value)); }
                            }
                        }
                        else equal = wanted.VariantType == Variant.Type.Bool ? found.VariantType == Variant.Type.Bool && found.AsBool() == wanted.AsBool() : wanted.VariantType == Variant.Type.String ? found.VariantType == Variant.Type.String && found.AsString() == wanted.AsString() : wanted.VariantType == Variant.Type.Nil ? found.VariantType == Variant.Type.Nil : found.VariantType is Variant.Type.Int or Variant.Type.Float && Math.Abs(found.AsDouble() - wanted.AsDouble()) <= expected.GetValueOrDefault("tolerance", 0).AsDouble();
                    }
                    if(!equal)throw new InvalidOperationException("Field value failed: "+test["name"]+" path="+Json.Stringify(expected["path"])+" expected="+Json.Stringify(expected["value"])+" actual="+actual);
                }
                if (!initial.RecursiveEqual(result["state"].AsGodotDictionary())) throw new InvalidOperationException("Field execution detached the authoritative state: " + test["name"]);
            }
            if (profile) GD.Print($"XENO_RULES_TIMING cases={cases.Count} average_ms={elapsedTicks * 1000.0 / Stopwatch.Frequency / cases.Count:F3} max_ms={maximumTicks * 1000.0 / Stopwatch.Frequency:F3}");
            GD.Print($"XENO_FIELD_VALUES_PASS cases={cases.Count} live_party_slots=1 nonlethal_damage=1 recovery_all_characters=1 inventory=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
