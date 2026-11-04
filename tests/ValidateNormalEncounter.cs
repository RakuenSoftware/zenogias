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
            foreach (var entry in fixture.GetValueOrDefault("campaign", new GDictionary()).AsGodotDictionary()) loop.State["world"].AsGodotDictionary()[entry.Key] = entry.Value;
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
            foreach (string action in new[] { "battle.prepare_results", "battle.show_result_summary", "battle.apply_result_levels", "battle.apply_result_unlocks", "battle.apply_result_ap_levels", "battle.prepare_result_drops", "battle.deliver_results", "battle.prepare_result_notices" })
            {
                using var result = loop.Runtime!.Dispatch(loop.State, action);
                if (!result["ok"].AsBool()) throw new InvalidOperationException(action + ": " + result["error"].AsString());
                loop.State = result["state"].AsGodotDictionary();
            }
            loop.PresentCommands();
            var progressionBefore = new System.Collections.Generic.Dictionary<string, (long Physical, long Ether, int Level)>();
            foreach (var member in fixture["party"].AsGodotArray())
            {
                string character = member.AsInt32().ToString(); using var entity = Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "actors", character }).AsGodotDictionary();
                progressionBefore[character] = (entity["physical_exp"].AsInt64(), entity["ether_exp"].AsInt64(), entity["level"].AsInt32());
            }
            using (var startCount = loop.Runtime!.Dispatch(loop.State, "battle.start_result_countup"))
            {
                if (!startCount["ok"].AsBool()) throw new InvalidOperationException("Result count-up could not start: " + startCount["error"].AsString());
                loop.State = startCount["state"].AsGodotDictionary();
            }
            bool skippedCount = fixture["party"].AsGodotArray()[0].AsInt32() == 0;
            if (skippedCount)
            {
                using var skip = loop.Runtime!.Dispatch(loop.State, "battle.skip_result_countup");
                if (!skip["ok"].AsBool()) throw new InvalidOperationException("Result count-up could not finish early: " + skip["error"].AsString());
                loop.State = skip["state"].AsGodotDictionary(); loop.PresentCommands();
                if (!Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "results", "countup_complete" }).AsBool()) throw new InvalidOperationException("Early Result completion waited for another clock update.");
            }
            for (int frame = 0; frame < 300 && !Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "results", "countup_complete" }).AsBool(); frame++) loop._PhysicsProcess(1d / 60);
            if (!Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "results", "countup_complete" }).AsBool()) throw new InvalidOperationException("Result count-up did not finish at the source clock.");
            foreach (var prior in progressionBefore)
            {
                using var entity = Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "actors", prior.Key }).AsGodotDictionary();
                if ((entity["physical_exp"].AsInt64(), entity["ether_exp"].AsInt64(), entity["level"].AsInt32()) != prior.Value) throw new InvalidOperationException("Result display mutated canonical progression.");
            }
            GD.Print($"XENO_RESULT_COUNTUP_PASS source_clock=1 early_finish={skippedCount} canonical_exp_unchanged=1");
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
            for (int slot = 0; slot < fixture["party"].AsGodotArray().Count; slot++)
            {
                using var progression = loop.Runtime!.Dispatch(loop.State, "battle.show_result_progression", new() { ["slot"] = slot });
                if (!progression["ok"].AsBool()) throw new InvalidOperationException("Result progression flow failed: " + progression["error"].AsString());
                loop.State = progression["state"].AsGodotDictionary(); loop.PresentCommands();
                if (loop.Failure != "" || !view.Field.ScreenQuads.TryGetValue("battle.result.progression", out var panel)) throw new InvalidOperationException("Result progression did not reach the canvas: " + loop.Failure);
                bool portrait = false, fill = false;
                foreach (var child in ((Control)panel["control"].AsGodotObject()).GetChildren())
                {
                    if (child is TextureRect picture && picture.Position == new Vector2(50, 152) && picture.Size == new Vector2(24, 24)) portrait = true;
                    if (child is ColorRect rectangle && rectangle.Position == new Vector2(40, 120) && rectangle.Size == new Vector2(232, 88)) fill = true;
                }
                if (!portrait || !fill) throw new InvalidOperationException("Result progression lost its original portrait or window bounds.");
                if (fixture.GetValueOrDefault("near_level_up", false).AsBool())
                {
                    using var resultWorld = loop.State["world"].AsGodotDictionary(); using var prior = Wol.Engine.Events.WorldRules.At(resultWorld, new() { "battle", "results", "display", slot.ToString() }).AsGodotDictionary(); using var updated = Wol.Engine.Events.WorldRules.At(resultWorld, new() { "battle_slots", slot.ToString() }).AsGodotDictionary();
                    if (updated["level"].AsInt32() <= prior["level_before"].AsInt32()) throw new InvalidOperationException("Near-level campaign failed to gain a Physical Level.");
                }
            }
            if (capture != "" && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(Path.ChangeExtension(capture, ".progression.png"));
            }
            GD.Print($"XENO_RESULT_PROGRESSION_PRESENTATION_PASS live_portraits=1 original_window=1 source_stats=7 actual_level_up={fixture.GetValueOrDefault("near_level_up", false).AsBool()}");
            int noticesShown = 0;
            while (Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "results", "notice_index" }).AsInt32() < Wol.Engine.Events.WorldRules.At(loop.State["world"].AsGodotDictionary(), new() { "battle", "results", "notice_count" }).AsInt32())
            {
                using var notice = loop.Runtime!.Dispatch(loop.State, "battle.show_result_notice");
                if (!notice["ok"].AsBool()) throw new InvalidOperationException("Result notice flow failed: " + notice["error"].AsString());
                loop.State = notice["state"].AsGodotDictionary(); loop.PresentCommands(); noticesShown++;
                if (loop.Failure != "" || !view.Field.ScreenQuads.ContainsKey("battle.result.notice") || view.Field.ScreenQuads.ContainsKey("battle.result.progression")) throw new InvalidOperationException("Learned ability notice did not replace the progression panel: " + loop.Failure);
                if (capture != "" && DisplayServer.GetName() != "headless")
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(Path.ChangeExtension(capture, ".notice.png"));
                }
            }
            using (var exhausted = loop.Runtime!.Dispatch(loop.State, "battle.show_result_notice")) if (exhausted["ok"].AsBool()) throw new InvalidOperationException("Result notice iterator repeated an exhausted list.");
            GD.Print($"XENO_RESULT_NOTICES_PASS count={noticesShown} native_iteration=1 exhaustion_guard=1");
            using (var rewards = loop.Runtime!.Dispatch(loop.State, "battle.show_result_rewards"))
            {
                if (!rewards["ok"].AsBool()) throw new InvalidOperationException("Result rewards flow failed: " + rewards["error"].AsString());
                loop.State = rewards["state"].AsGodotDictionary(); loop.PresentCommands();
            }
            if (loop.Failure != "" || !view.Field.ScreenQuads.TryGetValue("battle.result.rewards", out var rewardPage)) throw new InvalidOperationException("Result rewards did not reach the shared canvas: " + loop.Failure);
            if (view.Field.ScreenQuads.ContainsKey("battle.result.notice")) throw new InvalidOperationException("Result rewards retained the learned-ability notice.");
            if (view.Field.ScreenQuads.ContainsKey("battle.result.progression")) throw new InvalidOperationException("Result rewards retained the progression page.");
            for (int slot = 0; slot < 3; slot++) if (view.Field.ScreenQuads.ContainsKey("battle.result.summary." + slot)) throw new InvalidOperationException("Result rewards retained the summary page.");
            var rewardControl = (Control)rewardPage["control"].AsGodotObject(); int fills = 0;
            foreach (var child in rewardControl.GetChildren()) if (child is ColorRect fill)
            {
                fills++;
                if (((CanvasItemMaterial)fill.Material).BlendMode != CanvasItemMaterial.BlendModeEnum.Sub || !fill.Color.IsEqualApprox(new Color(136 / 255f, 118 / 255f, 84 / 255f, 1))) throw new InvalidOperationException("Result window lost the original fill style.");
            }
            if (fills != 2) throw new InvalidOperationException("Result reward windows are missing.");
            if (view.PresentCommand(new() { ["type"] = "battle.result_rewards", ["args"] = new GDictionary { ["key"] = "battle.result.rewards", ["gold"] = 1, ["total_gold"] = 1, ["order"] = new GArray { 1 }, ["rows"] = new GDictionary { ["1"] = 9 } } }) != Error.InvalidData || view.Field.ScreenQuads["battle.result.rewards"]["control"].AsGodotObject() != rewardControl) throw new InvalidOperationException("Invalid Result replacement destroyed the live reward page.");
            if (capture != "" && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(Path.ChangeExtension(capture, ".rewards.png"));
            }
            var itemOrder = new GArray { 1, 2, 257, 258, 513, 514, 769, 1025 }; var itemRows = new GDictionary();
            for (int index = 0; index < itemOrder.Count; index++) itemRows[itemOrder[index].AsInt32().ToString()] = index + 1;
            if (view.PresentCommand(new() { ["type"] = "battle.result_rewards", ["args"] = new GDictionary { ["key"] = "test.result.items", ["gold"] = 999, ["total_gold"] = 9999999, ["order"] = itemOrder, ["rows"] = itemRows } }) != Error.Ok) throw new InvalidOperationException("Result item layout rejected valid inventory categories.");
            var itemControl = (Control)view.Field.ScreenQuads["test.result.items"]["control"].AsGodotObject();
            using (var ui = Json.ParseString(Godot.FileAccess.GetFileAsString(assets.ResolvedAssets[view.Document["result_interface"].AsString()].AsString())).AsGodotDictionary())
            for (int index = 0; index < itemOrder.Count; index++)
            {
                foreach (var label in new[] { (itemOrder[index].AsInt32().ToString(), 44), ("quantity." + (index + 1), 148) })
                {
                    TextureRect? found = null; foreach (var child in itemControl.GetChildren()) if (child is TextureRect rectangle && rectangle.Position == new Vector2(label.Item2, 48 + 16 * index)) { if (found != null) throw new InvalidOperationException("Result item labels overlap."); found = rectangle; }
                    if (found == null) throw new InvalidOperationException("Result item or quantity is missing.");
                    using var data = ui["names"].AsGodotDictionary()[label.Item1].AsGodotDictionary(); using var source = Image.LoadFromFile(assets.ResolvedAssets[data["texture"].AsString()].AsString()); using var actual = found.Texture.GetImage(); source.Convert(Image.Format.Rgba8); actual.Convert(Image.Format.Rgba8);
                    if (!System.Linq.Enumerable.SequenceEqual(source.GetData(), actual.GetData())) throw new InvalidOperationException("Result item or quantity ignored the original raster.");
                }
            }
            view.Field.PresentCommand(new() { ["type"] = "screen.quads.close", ["args"] = new GDictionary { ["key"] = "test.result.items" } });
            GD.Print("XENO_RESULT_PRESENTATION_PASS summary=1 live_portraits=1 rewards=1 item_rows=8 inventory_categories=5 original_rasters=1 shared_canvas=1 invalid_preservation=1");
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
            if (!results["ready"].AsBool() || !results["levels_applied"].AsBool() || !results["unlocks_applied"].AsBool() || !results["ap_levels_applied"].AsBool() || !results["drops_ready"].AsBool() || !results["delivered"].AsBool() || !results["finalized"].AsBool() || !results["notices_ready"].AsBool() || results["exp"].AsInt32() <= 0) throw new InvalidOperationException("Installed Result rules did not process the completed encounter.");
            GD.Print($"XENO_NORMAL_ENCOUNTER_PASS ticks={ticks} enemy_turns={enemyTurns} original_stats=1 native_ai=1 native_turns=1 keyboard=1 prepared_enemy_damage=1 hp_changed={damaged} death_barrier=1 victory=1 installed_assets=1 entity_identity=1 live_roster=1 native_results=1");
            GetTree().CurrentScene = null; await scenes.RetireRenderedNode(view); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
