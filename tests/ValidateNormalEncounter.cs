using Godot;
using System;
using System.IO;
using Wol.Engine;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;
namespace Xeno.Tests;

/// <summary>Run an installed original encounter through native turns without playback receipts or stat changes.</summary>
public partial class ValidateNormalEncounter : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            string fixturePath = "", capture = "";
            foreach (string arg in OS.GetCmdlineUserArgs()) { if (arg.StartsWith("--fixture=")) fixturePath = arg[10..]; if (arg.StartsWith("--capture=")) capture = arg[10..]; }
            using var fixture = Json.ParseString(Godot.FileAccess.GetFileAsString(fixturePath)).AsGodotDictionary();
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string folder = Path.GetDirectoryName(fixturePath)!;
            foreach (var record in fixture["assets"].AsGodotDictionary()) assets.ResolvedAssets[record.Key] = Path.Combine(folder, record.Value.AsGodotDictionary()["file"].AsString());
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.BackgroundEvents = false; loop.Paused = true;
            loop.FieldId = 15; loop.FieldEntry = 0; loop.State = new() { ["world"] = new GDictionary { ["party"] = fixture["party"].AsGodotArray().Duplicate(true), ["vars"] = new GDictionary { ["0"] = 0 } } };
            loop.StartBattle(new() { ["asset"] = fixture["battle"], ["return_field"] = 15, ["entry"] = 0 });
            var scenes = GetNode<SceneManager>("/root/SceneManager");
            for (int frame = 0; frame < 1000 && (loop.FieldView == null || loop.Paused || scenes.IsTransitioning || GetTree().Paused); frame++) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure); }
            var view = loop.FieldView ?? throw new InvalidOperationException("Installed encounter did not load."); view.Field.SetPhysicsProcess(false);
            using var entered = loop.State["world"].AsGodotDictionary();
            for (int slot = 0; slot < 3; slot++)
            {
                using var entity = Wol.Engine.Events.WorldRules.At(entered, new() { "battle_slots", slot.ToString() }).AsGodotDictionary();
                if (slot >= fixture["party"].AsGodotArray().Count) { if (entity["filled"].AsBool()) throw new InvalidOperationException("Absent party member occupied an encounter slot."); continue; }
                int member = fixture["party"].AsGodotArray()[slot].AsInt32();
                if (entity["character"].AsInt32() != member) throw new InvalidOperationException("Slot retained an installed character instead of the live roster member.");
                using var reference = entered["battle_slots"].AsGodotDictionary()[slot.ToString()].AsGodotDictionary();
                if (!reference.ContainsKey("$ref") || reference["$ref"].AsGodotArray()[1].AsString() != member.ToString()) throw new InvalidOperationException("Battle slot owns a stat copy instead of an entity reference.");
                var definition = view.Field.CharacterDefinitions[slot.ToString()]; using var frames = definition["frames"].AsGodotDictionary();
                string artwork = ""; foreach (var frame in frames.Values) { artwork = frame.AsGodotDictionary()["asset"].AsString(); break; }
                if (!artwork.Contains(member == 0 ? "battle-fei" : "battle-citan", StringComparison.Ordinal)) throw new InvalidOperationException("Presentation ignored the live character definition.");
            }
            var initialHp = new System.Collections.Generic.Dictionary<int, int>();
            for (int slot = 0; slot < fixture["party"].AsGodotArray().Count; slot++) initialHp[slot] = Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle_slots", slot.ToString(), "hp" }).AsInt32();
            var enemyAttacks = new System.Collections.Generic.HashSet<int>();
            int enemyTurns = 0, previousEnemyTurn = -1, ticks = 0; bool fought = false; bool damaged = false, captured = false, won = false;
            for (; ticks < 12000; ticks++)
            {
                using var world = loop.State["world"].AsGodotDictionary(); using var battle = world["battle"].AsGodotDictionary(); using var cycle = battle["cycle"].AsGodotDictionary();
                using var queue = battle["action_queue"].AsGodotDictionary(); using var controls = battle["controls"].AsGodotDictionary();
                string phase = battle["phase"].AsString();
                foreach (var memberHp in initialHp) damaged |= Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", memberHp.Key.ToString(), "hp" }).AsInt32() < memberHp.Value;
                if (phase == "enemy" && queue["action"].AsGodotDictionary().GetValueOrDefault("kind", "").AsString() == "attack")
                {
                    using var attack = queue["action"].AsGodotDictionary();
                    if (attack.GetValueOrDefault("damage").VariantType != Variant.Type.Dictionary) throw new InvalidOperationException("Enemy attack has no prepared damage results.");
                    enemyAttacks.Add(queue["requested"].AsInt32());
                }
                fought |= phase == "player" && enemyAttacks.Count > 0 && damaged;

                if (phase == "enemy" && cycle["turn_requested"].AsInt32() != previousEnemyTurn) { previousEnemyTurn = cycle["turn_requested"].AsInt32(); enemyTurns++; }
                if (phase == "defeat") throw new InvalidOperationException("Party lost the encounter.");
                if (phase == "victory")
                {
                    if (!damaged || enemyAttacks.Count == 0 || enemyTurns == 0) throw new InvalidOperationException("Encounter never completed an original enemy attack.");
                    using var deaths = battle["deaths"].AsGodotDictionary();
                    if (queue["sequence_completed"].AsInt32() != queue["sequence_requested"].AsInt32() || deaths["requested"].AsInt32() != deaths["completed"].AsInt32() || world["presentation"].AsGodotDictionary()["effects_active"].AsInt32() != 0) throw new InvalidOperationException("Victory preceded playback/death completion.");
                    foreach (var slot in world["battle_slots"].AsGodotDictionary()) { using var entity = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", slot.Key.AsString() }).AsGodotDictionary(); if (int.Parse(slot.Key.AsString()) >= 3 && entity["filled"].AsBool() && entity["hp"].AsInt32() != 0) throw new InvalidOperationException("Victory retained a living enemy."); }
                    foreach (var member in fixture["party"].AsGodotArray())
                    {
                        string character = member.AsInt32().ToString(); int slot = fixture["party"].AsGodotArray().IndexOf(member); using var stats = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", slot.ToString() }).AsGodotDictionary(); using var campaign = Wol.Engine.Events.WorldRules.At(world, new() { "character_stats", character }).AsGodotDictionary();
                        if (stats["hp"].AsInt32() != campaign["hp"].AsInt32() || stats["ep"].AsInt32() != campaign["ep"].AsInt32()) throw new InvalidOperationException("Campaign HP/EP differ from native damage results.");
                    }
                    won = true; break;
                }
                if (phase == "player" && controls["ready"].AsBool() && queue["sequence_completed"].AsInt32() == queue["sequence_requested"].AsInt32())
                {
                    int menu = controls["menu"].AsInt32(); Key key = !fought && menu == 1 ? Key.Left : fought && menu == 5 && battle["remaining_ap"].AsInt32() < 3 ? battle["remaining_ap"].AsInt32() == 2 ? Key.Y : Key.X : Key.Enter;
                    if ((!fought && menu is 1 or 3) || (fought && menu is 1 or 5))
                    {
                        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true }; loop._Input(input); input.Pressed = false; loop._Input(input); loop.PresentCommands();
                    }
                }
                loop._PhysicsProcess(1d / 60); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (!captured && capture != "" && damaged && phase == "resolving" && DisplayServer.GetName() != "headless")
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(capture); captured = true;
                }
                if (ticks % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (!won) throw new InvalidOperationException("Installed encounter did not reach victory in " + ticks + " source ticks: " + Json.Stringify(loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary()["action_queue"]));
            foreach (string action in new[] { "battle.prepare_results", "battle.apply_result_levels", "battle.apply_result_unlocks", "battle.apply_result_ap_levels", "battle.prepare_result_drops", "battle.deliver_results" })
            {
                using var result = loop.Runtime!.Dispatch(loop.State, action);
                if (!result["ok"].AsBool()) throw new InvalidOperationException(action + ": " + result["error"].AsString());
                loop.State = result["state"].AsGodotDictionary();
            }
            using (var summary = loop.Runtime!.Dispatch(loop.State, "battle.show_result_summary"))
            {
                if (!summary["ok"].AsBool()) throw new InvalidOperationException("Result summary flow failed: " + summary["error"].AsString());
                loop.State = summary["state"].AsGodotDictionary(); loop.PresentCommands();
            }
            if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
            for (int slot = 0; slot < 3; slot++)
            {
                bool present = view.Field.ScreenQuads.TryGetValue("battle.result.summary." + slot, out var row);
                if (present != (slot < fixture["party"].AsGodotArray().Count)) throw new InvalidOperationException("Result summary ignored live party size.");
                if (present)
                {
                    var control = (Control)row!["control"].AsGodotObject();
                    if (control.Position != Vector2.Zero || control.GetChildCount() < 19) throw new InvalidOperationException("Result summary lost original glyphs or screen coordinates.");
                    var portrait = control.GetChild<TextureRect>(0);
                    if (portrait.Position != new Vector2(20, 24 + 32 * slot) || portrait.Size != new Vector2(24, 24)) throw new InvalidOperationException("Result portrait lost its original position or size.");
                    using var ui = Json.ParseString(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets[view.Document["result_interface"].AsString()].AsString())).AsGodotDictionary();
                    using var source = Image.LoadFromFile(assets.ResolvedAssets[ui["portraits"].AsGodotDictionary()[fixture["party"].AsGodotArray()[slot].AsInt32().ToString()].AsGodotDictionary()["texture"].AsString()].AsString());
                    using var actual = portrait.Texture.GetImage(); source.Convert(Image.Format.Rgba8); actual.Convert(Image.Format.Rgba8);
                    if (!System.Linq.Enumerable.SequenceEqual(source.GetData(), actual.GetData())) throw new InvalidOperationException("Result portrait ignored live party identity.");
                }
            }
            if (capture != "" && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(Path.ChangeExtension(capture, ".result.png"));
            }
            using (var finalization = loop.Runtime!.Dispatch(loop.State, "battle.finalize_results"))
            {
                if (!finalization["ok"].AsBool()) throw new InvalidOperationException("Result resource finalization failed: " + finalization["error"].AsString());
                loop.State = finalization["state"].AsGodotDictionary();
            }
            for (int slot = 0; slot < fixture["party"].AsGodotArray().Count; slot++)
            {
                using var world = loop.State["world"].AsGodotDictionary();
                using var entity = Wol.Engine.Events.WorldRules.At(world, new() { "battle_slots", slot.ToString() }).AsGodotDictionary();
                using var conditions = world["battle"].AsGodotDictionary()["entry_conditions"].AsGodotDictionary()[slot.ToString()].AsGodotDictionary();
                foreach (var condition in conditions) if (entity[condition.Key].AsInt32() != condition.Value.AsInt32()) throw new InvalidOperationException("Result retained battle-only condition " + condition.Key);
                if (entity["hp"].AsInt32() > entity["max_hp"].AsInt32() || entity["ep"].AsInt32() > entity["max_ep"].AsInt32()) throw new InvalidOperationException("Result resources exceeded persistent maxima.");
            }
            using var results = loop.State["world"].AsGodotDictionary()["battle"].AsGodotDictionary()["results"].AsGodotDictionary();
            if (!results["ready"].AsBool() || !results["levels_applied"].AsBool() || !results["unlocks_applied"].AsBool() || !results["ap_levels_applied"].AsBool() || !results["drops_ready"].AsBool() || !results["delivered"].AsBool() || !results["finalized"].AsBool() || results["exp"].AsInt32() <= 0) throw new InvalidOperationException("Installed Result rules did not process the completed encounter.");
            GD.Print($"XENO_NORMAL_ENCOUNTER_PASS ticks={ticks} enemy_turns={enemyTurns} original_stats=1 native_ai=1 native_turns=1 keyboard=1 prepared_enemy_damage=1 hp_changed={damaged} death_barrier=1 victory=1 installed_assets=1 entity_identity=1 live_roster=1 native_results=1");
            GetTree().CurrentScene = null; await scenes.RetireRenderedNode(view); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
