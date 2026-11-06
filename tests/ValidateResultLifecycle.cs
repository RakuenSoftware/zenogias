using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.Events;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno.Tests;

/// <summary>Bounded outcomes; gameplay victory is verified by ValidateNormalEncounter.</summary>
public partial class ValidateResultLifecycle : Node
{
    public override void _Ready()
    {
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true;
            string path = ""; foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--fixture=")) path = arg[10..];
            using var fixture = Json.ParseString(FileAccess.GetFileAsString(path)).AsGodotDictionary();
            foreach (bool silent in new[] { false, true })
            foreach (bool skip in new[] { false, true })
            {
                var runtime = new WorldEventRuntime(fixture["catalog"].AsGodotArray(), fixture["actions"].AsGodotDictionary(), configuration: fixture["configuration"].AsGodotDictionary(), combat: new Wol.Engine.Combat.CommandExecutor(new Xeno.Combat.XenogearsCombatRules()));
                if (runtime.Errors.Count != 0) throw new InvalidOperationException(string.Join("; ", runtime.Errors));
                using var initial = fixture["world"].AsGodotDictionary().Duplicate(true);
                initial["battle"].AsGodotDictionary()["results"].AsGodotDictionary()["silent_result"] = silent;
                var state = runtime.InitialState(initial); int clock = 0, summaryPages = 0, growthPages = 0, notices = 0, returns = 0, previousSlot = -1; bool heldChecked = false;
                GDictionary World() => state["world"].AsGodotDictionary();
                Variant At(params string[] segments) => WorldRules.At(World(), new GArray(System.Array.ConvertAll(segments, value => (Variant)value)));
                string Stage() => At("battle", "results", "lifecycle", "stage").AsString();
                void Accept(GDictionary result) { if (!result["ok"].AsBool()) throw new InvalidOperationException(result["error"].AsString() + " at " + Stage()); state = result["state"].AsGodotDictionary(); }
                void Buttons(int buttons) => Accept(runtime.Dispatch(state, "input.buttons", new() { ["buttons"] = buttons }));
                void Tick() { Accept(runtime.AdvanceTicks(state, before: new GArray { new GDictionary { ["action"] = "test.tick", ["facts"] = new GDictionary { ["tick"] = ++clock } } })); }
                void Confirm() { Buttons(0); Buttons(0x20); }
                Accept(runtime.Dispatch(state, "test.begin"));
                var pages = new HashSet<string>();
                for (int frame = 0; frame < 800; frame++)
                {
                    string stage = Stage();
                    if (silent)
                    {
                        foreach (var value in state["outbox"].AsGodotArray()) if (value.AsGodotDictionary()["type"].AsString() != "battle.script_return") throw new InvalidOperationException("Silent Result emitted presentation commands.");
                    }
                    if (stage == "returning")
                    {
                        foreach (var value in state["outbox"].AsGodotArray())
                        {
                            using var command = value.AsGodotDictionary(); if (command["type"].AsString() != "battle.script_return") continue;
                            if (!command["await"].AsBool() || command["args"].AsGodotDictionary()["result"].AsInt32() != 1) throw new InvalidOperationException("Invalid field return."); returns++;
                        }
                        if (returns != 1 || !At("battle", "results", "finalized").AsBool()) throw new InvalidOperationException("Missing, duplicate or premature field return.");
                        long gold = At("gold").AsInt64(); string inventory = Json.Stringify(At("inventory_slots"));
                        for (int extra = 0; extra < 3; extra++) { Confirm(); Tick(); }
                        if (At("gold").AsInt64() != gold || Json.Stringify(At("inventory_slots")) != inventory) throw new InvalidOperationException("Pending return duplicated rewards.");
                        break;
                    }
                    if (stage.EndsWith("_wait", StringComparison.Ordinal))
                    {
                        int slot = At("battle", "results", "lifecycle", "slot").AsInt32();
                        string page = stage + "." + slot + "." + At("battle", "results", "notice_index").AsInt32();
                        if (pages.Add(page))
                        {
                            if (!At("battle", "results", "gold_committed").AsBool() || At("gold").AsInt64() != At("battle", "results", "gold_after").AsInt64()) throw new InvalidOperationException("UI preceded gold commit.");
                            if (stage.StartsWith("summary")) summaryPages++;
                            if (stage == "progression_wait") { if (slot < previousSlot) throw new InvalidOperationException("Growth pages out of member order."); previousSlot = slot; growthPages++; }
                            if (stage == "notice_wait") { if (slot < previousSlot || At("battle", "results", "notice_current", "slot").AsInt32() != slot) throw new InvalidOperationException("Notice belongs to another member."); previousSlot = slot; notices++; }
                        }
                        if (stage == "summary_final_wait" && !heldChecked)
                        {
                            Buttons(0x20); Tick();
                            if (Stage() != stage) throw new InvalidOperationException("Held confirm dismissed another page."); heldChecked = true;
                        }
                        Confirm();
                    }
                    else if (stage == "countup" && skip) Confirm();
                    Tick();
                }
                if (returns != 1 || (!silent && (summaryPages != 2 || growthPages != 2 || notices == 0 || !heldChecked))) throw new InvalidOperationException($"Incomplete lifecycle: stage={Stage()} silent={silent} summary={summaryPages} growth={growthPages} notices={notices}.");
                if (At("gold").AsInt64() != initial["gold"].AsInt64() + 23) throw new InvalidOperationException("Gold was not awarded exactly once.");
                GD.Print($"XENO_RESULT_LIFECYCLE_CONTRACT_PASS silent={silent} skip={skip} growth={growthPages} notices={notices} held_confirm=1 exactly_once=1 native_return=1");
            }
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
