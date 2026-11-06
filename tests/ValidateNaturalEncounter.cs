using Godot;
using System;
using System.IO;
using Wol.Engine;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;
namespace Xeno.Tests;

/// <summary>Walk with real controls, escape a disc-selected encounter, and resume its native caller.</summary>
public partial class ValidateNaturalEncounter : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            string path = ""; foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--fixture=")) path = arg[10..];
            using var fixture = Json.ParseString(Godot.FileAccess.GetFileAsString(path)).AsGodotDictionary();
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.RootPath = fixture["installation"].AsString(); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            string library = fixture["library"].AsString(); foreach (var record in fixture["assets"].AsGodotDictionary()) assets.ResolvedAssets[record.Key] = Path.Combine(library, record.Value.AsGodotDictionary()["file"].AsString());
            assets.ResolvedAssets["field.15.events.8"] = fixture["program"].AsString();
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.BackgroundEvents = fixture["background"].AsBool(); loop.Paused = true;
            loop.State = new() { ["world"] = new GDictionary { ["vars"] = new GDictionary { ["0"] = 8 }, ["party"] = new GArray { 0 }, ["random_seed"] = 17 } }; loop.ChangeField(15, 2);
            bool ready = false;
            for (int tick = 0; tick < 1500; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) { loop.FieldView!.Field.SetPhysicsProcess(false); loop.FieldView.Field.AdvanceDialogue(); }
                loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!loop.Paused && IsInstanceValid(loop.FieldView) && loop.FieldView!.Field.ControlEnabled) { ready = true; break; }
            }
            if (!ready) throw new InvalidOperationException("Original mountain entry did not become playable.");
            bool profileMemory = fixture.GetValueOrDefault("profile_memory", false).AsBool();
            long allocatedBefore = GC.GetTotalAllocatedBytes(false);
            if (profileMemory) GD.Print($"XENO_ENCOUNTER_MEMORY stage=field managed={GC.GetTotalMemory(false)} resident={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64} native={OS.GetStaticMemoryUsage()} heap_committed={GC.GetGCMemoryInfo().TotalCommittedBytes} heap_fragmented={GC.GetGCMemoryInfo().FragmentedBytes} gen2={GC.CollectionCount(2)}");
            bool collectLive = fixture.GetValueOrDefault("collect_live", false).AsBool();
            if (collectLive)
            {
                for (int pass = 0; pass < 3; pass++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
                GD.Print($"XENO_ENCOUNTER_MEMORY stage=field_collected managed={GC.GetTotalMemory(false)} resident={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64} native={OS.GetStaticMemoryUsage()} heap_committed={GC.GetGCMemoryInfo().TotalCommittedBytes} heap_fragmented={GC.GetGCMemoryInfo().FragmentedBytes}");
            }
            var retained = loop.FieldView!; var owner = loop.Runtime!; var start = retained.Field.Actors[retained.Field.PlayerId].Position;
            int countdown = loop.State["world"].AsGodotDictionary()["encounters"].AsGodotDictionary()["countdown"].AsInt32();
            for (int tick = 0; tick < 60; tick++)
            {
                loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (loop.BattleRequest.Count != 0 || loop.State["world"].AsGodotDictionary()["encounters"].AsGodotDictionary()["countdown"].AsInt32() != countdown) throw new InvalidOperationException("Standing still consumed movement-only encounter time.");
            int gold = loop.State["world"].AsGodotDictionary()["gold"].AsInt32();
            Input.ActionPress("ui_up"); bool triggered = false;
            for (int tick = 0; tick < 600; tick++)
            {
                loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (loop.BattleRequest.Count > 0) { triggered = true; break; }
                if (IsInstanceValid(loop.FieldView) && !loop.Paused) loop.FieldView!.Field._PhysicsProcess(1d / 30);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Input.ActionRelease("ui_up");
            if (!triggered || !loop.BattleRequest.GetValueOrDefault("resume", false).AsBool()) throw new InvalidOperationException("Walking did not create a returning original encounter.");
            int selected = loop.BattleRequest["asset"].AsInt32(); if (selected is < 0 or > 7) throw new InvalidOperationException("Encounter selection escaped the original weighted table.");
            var parked = retained.Field.Actors[retained.Field.PlayerId].Position;
            if (parked.DistanceTo(start) < .05f) throw new InvalidOperationException("Encounter test did not physically walk.");
            using var fieldWorld = owner.CurrentState!["world"].AsGodotDictionary(); int remaining = fieldWorld["encounters"].AsGodotDictionary()["countdown"].AsInt32();
            GD.Print($"XENO_NATURAL_ENCOUNTER_TRIGGER_PASS formation={selected} idle_timer_frozen=1 actual_dpad=1 physical_walking=1 native_player_update=1");
            bool returned = false; int previousMenu = -1, previousHp = -1; long pendingInput = 0;
            WeakReference<WorldEventRuntime>? retiredRuntime = null;
            for (int tick = 0; tick < 12000; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false);
                if (loop.BattleRequest.Count > 0 && !loop.Paused && loop.State.GetValueOrDefault("world").VariantType == Variant.Type.Dictionary)
                {
                    using var world = loop.State["world"].AsGodotDictionary(); using var battle = world.GetValueOrDefault("battle", new GDictionary()).AsGodotDictionary();
                    if (battle.Count > 0)
                    {
                        if (profileMemory && retiredRuntime == null)
                        {
                            retiredRuntime = new(loop.Runtime!);
                            GD.Print($"XENO_ENCOUNTER_MEMORY stage=battle managed={GC.GetTotalMemory(false)} resident={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64} native={OS.GetStaticMemoryUsage()} heap_committed={GC.GetGCMemoryInfo().TotalCommittedBytes} heap_fragmented={GC.GetGCMemoryInfo().FragmentedBytes} gen2={GC.CollectionCount(2)} allocated={GC.GetTotalAllocatedBytes(false) - allocatedBefore}");
                            if (collectLive)
                            {
                                for (int pass = 0; pass < 3; pass++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
                                GD.Print($"XENO_ENCOUNTER_MEMORY stage=battle_collected managed={GC.GetTotalMemory(false)} resident={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64} native={OS.GetStaticMemoryUsage()} heap_committed={GC.GetGCMemoryInfo().TotalCommittedBytes} heap_fragmented={GC.GetGCMemoryInfo().FragmentedBytes}");
                                string release = fixture.GetValueOrDefault("hold_live_until", "").AsString();
                                if (release != "")
                                {
                                    GD.Print($"XENO_ENCOUNTER_HEAP_CAPTURE_READY pid={OS.GetProcessId()}"); ulong captureDeadline = Time.GetTicksUsec() + 60000000;
                                    while (!System.IO.File.Exists(release))
                                    {
                                        if (Time.GetTicksUsec() > captureDeadline) throw new InvalidOperationException("External heap capture did not release the battle within one minute.");
                                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                                    }
                                }
                            }
                        }
                        int menu = battle["controls"].AsGodotDictionary()["menu"].AsInt32(), hp = WorldRules.At(world, new() { "battle_slots", "0", "hp" }).AsInt32();
                        if (menu != previousMenu || hp != previousHp) { GD.Print($"XENO_NATURAL_ENCOUNTER_STATE tick={tick} phase={battle["phase"]} menu={menu} hp={hp} escape={Json.Stringify(battle["escape"])}"); previousMenu = menu; previousHp = hp; }
                    }
                    if (battle.Count > 0 && battle["phase"].AsString() == "player" && battle["controls"].AsGodotDictionary()["ready"].AsBool() && battle["controls"].AsGodotDictionary()["seen"].AsInt64() >= pendingInput && loop.FieldInputEdges.Count == 0)
                    {
                        int menu = battle["controls"].AsGodotDictionary()["menu"].AsInt32();
                        if (menu is 1 or 3 or 9)
                        {
                            pendingInput = world["input"].AsGodotDictionary()["serial"].AsInt64() + 2;
                            Key key = menu == 9 ? Key.Enter : Key.Left; using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true }; loop._Input(input); input.Pressed = false; loop._Input(input); loop.PresentCommands();
                        }
                    }
                }
                loop._PhysicsProcess(1d / 60); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (loop.BattleRequest.Count == 0 && !loop.Paused && ReferenceEquals(loop.FieldView, retained) && retained.Field.ControlEnabled) { returned = true; break; }
            }
            if (!returned || !ReferenceEquals(loop.Runtime, owner)) throw new InvalidOperationException("Natural encounter did not restore its original field runtime.");
            using var restored = loop.State["world"].AsGodotDictionary(); using var encounters = restored["encounters"].AsGodotDictionary();
            if (restored["battle_transition"].AsGodotDictionary()["pending"].AsBool() || encounters["requested"].AsInt32() != encounters["completed"].AsInt32() || encounters["countdown"].AsInt32() != remaining || restored["gold"].AsInt32() != gold || retained.Field.Actors[retained.Field.PlayerId].Position.DistanceTo(parked) > .01f) throw new InvalidOperationException("Encounter return lost its native receipt, timer, position or reward-free escape state.");
            if (WorldRules.At(restored, new() { "actors", "0", "hp" }).AsInt32() != WorldRules.At(restored, new() { "character_stats", "0", "hp" }).AsInt32()) throw new InvalidOperationException("Natural encounter split canonical party health.");
            GD.Print($"XENO_NATURAL_ENCOUNTER_RETURN_PASS formation={selected} native_escape_menu=1 retained_field=1 original_receipt=1 frozen_timer=1 position=1 canonical_party=1 background={loop.BackgroundEvents}");
            if (profileMemory)
            {
                GD.Print($"XENO_ENCOUNTER_MEMORY stage=returned managed={GC.GetTotalMemory(false)} resident={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64} native={OS.GetStaticMemoryUsage()} heap_committed={GC.GetGCMemoryInfo().TotalCommittedBytes} heap_fragmented={GC.GetGCMemoryInfo().FragmentedBytes} gen2={GC.CollectionCount(2)} allocated={GC.GetTotalAllocatedBytes(false) - allocatedBefore}");
                for (int frame = 0; frame < 3; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                // Diagnostic only: production must release resources without
                // hiding allocation pressure behind forced full collections.
                for (int pass = 0; pass < 3; pass++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
                bool stillAlive = retiredRuntime != null && retiredRuntime.TryGetTarget(out _);
                GD.Print($"XENO_ENCOUNTER_MEMORY stage=collected managed={GC.GetTotalMemory(false)} resident={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64} native={OS.GetStaticMemoryUsage()} heap_committed={GC.GetGCMemoryInfo().TotalCommittedBytes} heap_fragmented={GC.GetGCMemoryInfo().FragmentedBytes} gen2={GC.CollectionCount(2)} retired_runtime_alive={stillAlive}");
                if (stillAlive) throw new InvalidOperationException("The returned battle runtime is still strongly retained after collection.");
            }
            loop.Paused = true; await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(GetTree().CurrentScene); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
        finally { Input.ActionRelease("ui_up"); }
    }
}
