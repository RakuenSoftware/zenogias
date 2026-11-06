using Godot;
using System;
using Wol.Engine;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno.Tests;

public partial class ValidateCampaignSaves : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            string fixturePath = ""; foreach (string arg in OS.GetCmdlineUserArgs()) if (arg.StartsWith("--fixture=")) fixturePath = arg[10..];
            using var fixture = Json.ParseString(FileAccess.GetFileAsString(fixturePath)).AsGodotDictionary();
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false); loop.SaveRoot = fixture["save_root"].AsString();
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.RootPath = fixture["assets_root"].AsString().TrimEnd('/') + "/"; assets.ReloadAssets();
            if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            int fieldId = fixture["field"].AsInt32(), progress = fixture["progress"].AsInt32();
            assets.ResolvedAssets[$"field.{fieldId}.events.{progress}"] = fixture["field_program"]; assets.EventProgram = Json.ParseString(FileAccess.GetFileAsString(fixture["title_program"].AsString())).AsGodotDictionary();
            loop.State = new() { ["world"] = new GDictionary { ["vars"] = new GDictionary { ["0"] = progress }, ["party"] = new GArray { 0 } } };
            foreach (var pair in fixture["campaign"].AsGodotDictionary()) loop.State["world"].AsGodotDictionary()[pair.Key] = pair.Value;
            loop.State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["448"] = 4;
            loop.ChangeField(fieldId == 5 ? 1 : fieldId);
            var scenes = GetNode<SceneManager>("/root/SceneManager");
            for (int tick = 0; tick < 1200; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false);
                loop._PhysicsProcess(1d / 30); if (IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused) loop.FieldView!.Field._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (tick > 120 && IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused && !scenes.IsTransitioning && loop.FieldView!.Field.ControlEnabled) break;
            }
            if (fieldId == 5)
            {
                bool entered = false;
                for (int tick = 0; tick < 1200; tick++)
                {
                    if (IsInstanceValid(loop.FieldView))
                    {
                        var approach = loop.FieldView!.Field; approach.SetPhysicsProcess(false);
                        if (loop.FieldId == 1 && approach.ControlEnabled)
                        {
                            var direction = approach.Actors["53"].Position + approach.ActorInteractionOffsets.GetValueOrDefault("53") - approach.Actors[approach.PlayerId].Position; direction.Y = 0;
                            approach.MoveActor(direction.Normalized(), 1d / 30); approach.RequestInteraction();
                        }
                        if (!loop.Paused && !GetTree().Paused) approach._PhysicsProcess(1d / 30);
                    }
                    loop._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                    if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (loop.FieldId == 5 && IsInstanceValid(loop.FieldView) && !loop.Paused && !scenes.IsTransitioning && loop.FieldView!.Field.ControlEnabled) { entered = true; break; }
                }
                if (!entered) throw new InvalidOperationException("Walking to Lahan's tutorial-room door did not enter the original room.");
                GD.Print("XENO_LAHAN_SAVE_ROOM_ENTRY_PASS walking=1 interaction_selection=1 original_door_event=1");
            }
            var originalView = loop.FieldView ?? throw new InvalidOperationException("Save-point field did not initialize."); var field = originalView.Field;
            if (field.PlayerId != "1") throw new InvalidOperationException("Save-point field has no player.");
            var entryPoint = field.Actors["1"].Position;
            for (int tick = 0; tick < 24; tick++) { field.MoveActor(Vector3.Right, 1d / 30); loop._PhysicsProcess(1d / 30); field._PhysicsProcess(1d / 30); }
            if (field.Actors["1"].Position.DistanceTo(entryPoint) < .1f) throw new InvalidOperationException("Save fixture never walked away from the field entry.");
            field.PresentCommand(new() { ["type"] = "camera.orbit", ["args"] = new GDictionary { ["sector"] = 5, ["ticks"] = 1 } });
            for (int tick = 0; tick < 30; tick++) { loop._PhysicsProcess(1d / 30); field._PhysicsProcess(1d / 30); }
            // This requests the installed save-point script, never a synthetic
            // game.menu command or completion receipt.
            loop.FieldInteractionRequested(fixture["save_actor"].AsString(), false);
            for (int tick = 0; tick < 120 && !loop.Paused; tick++) loop._PhysicsProcess(1d / 30);
            if (!loop.Paused || !GetTree().Paused || !loop.State["world"].AsGodotDictionary()["menu_open"].AsBool()) throw new InvalidOperationException("Original save point did not open its menu.");
            string capture = fixture.GetValueOrDefault("capture", "").AsString();
            if (capture != "" && DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage(); image.Convert(Image.Format.Rgba8); if (GetViewport().UseHdr2D) image.LinearToSrgb(); image.SavePng(capture);
            }
            var point = field.Actors["1"].Position; float heading = field.ActorHeadings.GetValueOrDefault("1"), camera = field.OrbitHeading;
            using var before = loop.State["world"].AsGodotDictionary().Duplicate(true);
            AcceptDialog? saveMenu = null; foreach (var child in loop.GetChildren()) if (child is AcceptDialog dialog && dialog.Title == "Save Game") saveMenu = dialog;
            if (saveMenu == null) throw new InvalidOperationException("Save point has no save-slot UI.");
            saveMenu.GetOkButton().EmitSignal(Button.SignalName.Pressed);
            string savePath = loop.SaveRoot.PathJoin("slot-01.json"); if (!FileAccess.FileExists(savePath)) throw new InvalidOperationException("Save button did not write its selected slot.");
            string stored = FileAccess.GetFileAsString(savePath);
            bool legacyEquipment = fixture.GetValueOrDefault("legacy_equipment", false).AsBool();
            using (var envelope = Json.ParseString(stored).AsGodotDictionary())
            {
                using var saved = Marshalls.Base64ToVariant(envelope["payload"].AsString()).AsGodotDictionary();
                if (saved.GetValueOrDefault("equipment_schema", 0).AsInt32() != 1) throw new InvalidOperationException("New save omitted its equipped-slot version.");
                if (legacyEquipment)
                {
                    saved.Remove("equipment_schema");
                    using var savedWorld = saved["world"].AsGodotDictionary();
                    using var actors = savedWorld["actors"].AsGodotDictionary();
                    foreach (var entry in actors) foreach (string key in new[] { "weapon_id", "accessory_0", "accessory_1", "accessory_2" }) if (entry.Key.AsString() != "0" || key != "accessory_0") WorldRules.At(savedWorld, new() { "actors", entry.Key }).AsGodotDictionary().Remove(key);
                    // Exercise an actual pre-roster save as well as missing
                    // equipment: one legacy registry plus its import views.
                    using var legacyRecords = new GDictionary(); using var legacyViews = new GDictionary();
                    using var mounted = new GDictionary(); using var gears = new GDictionary();
                    foreach (var entry in actors)
                    {
                        using var record = WorldRules.At(savedWorld, new() { "actors", entry.Key }).AsGodotDictionary();
                        legacyRecords[entry.Key] = record; legacyViews[entry.Key] = new GDictionary { ["$ref"] = new GArray { "actors", entry.Key } };
                        mounted[entry.Key] = record["mounted"]; gears[entry.Key] = record["assigned_gear"];
                    }
                    savedWorld["actors"] = legacyRecords; savedWorld["character_stats"] = legacyViews; savedWorld["mounted"] = mounted; savedWorld["assigned_gears"] = gears;
                    savedWorld.Remove("roster"); saved.Remove("roster_schema");
                    string encoded = Marshalls.VariantToBase64(saved); envelope["payload"] = encoded;
                    envelope["sha256"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(encoded)));
                    stored = Json.Stringify(envelope); using var output = FileAccess.Open(savePath, FileAccess.ModeFlags.Write); output.StoreString(stored);
                }
            }
            if (FileAccess.FileExists(savePath + ".tmp")) throw new InvalidOperationException("Atomic save left its temporary file behind.");
            loop.CloseSaveSlots();
            for (int tick = 0; tick < 8; tick++) loop._PhysicsProcess(1d / 30);
            if (loop.Paused || GetTree().Paused || loop.State["world"].AsGodotDictionary()["menu_open"].AsBool()) throw new InvalidOperationException("Save menu did not resume its original field invocation.");
            if (loop.SaveGame(1) == "" || loop.SaveGame(-1) == "" || loop.LoadGame(15) == "") throw new InvalidOperationException("Save permissions or slot bounds were ignored.");
            using (var output = FileAccess.Open(savePath, FileAccess.ModeFlags.Write)) output.StoreString(stored.Replace("sha256", "broken"));
            var unchanged = loop.State; if (loop.LoadGame(0) == "" || !ReferenceEquals(loop.State, unchanged) || loop.FieldView != originalView) throw new InvalidOperationException("Damaged save changed the live campaign.");
            using (var output = FileAccess.Open(savePath, FileAccess.ModeFlags.Write)) output.StoreString(stored);
            using (var envelope = Json.ParseString(stored).AsGodotDictionary())
            {
                using var invalid = Marshalls.Base64ToVariant(envelope["payload"].AsString()).AsGodotDictionary();
                invalid["checkpoint"].AsGodotDictionary()["position"].AsGodotDictionary()["x"] = 1000000;
                string encoded = Marshalls.VariantToBase64(invalid); envelope["payload"] = encoded;
                envelope["sha256"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(encoded)));
                using var output = FileAccess.Open(savePath, FileAccess.ModeFlags.Write); output.StoreString(Json.Stringify(envelope));
            }
            if (loop.LoadGame(0) == "" || !ReferenceEquals(loop.State, unchanged) || loop.FieldView != originalView) throw new InvalidOperationException("Invalid save location changed the live campaign.");
            using (var output = FileAccess.Open(savePath, FileAccess.ModeFlags.Write)) output.StoreString(stored);
            if (!legacyEquipment)
            {
                using var envelope = Json.ParseString(stored).AsGodotDictionary(); using var invalid = Marshalls.Base64ToVariant(envelope["payload"].AsString()).AsGodotDictionary();
                WorldRules.At(invalid["world"].AsGodotDictionary(), new() { "actors", "0" }).AsGodotDictionary().Remove("accessory_0");
                string encoded = Marshalls.VariantToBase64(invalid); envelope["payload"] = encoded;
                envelope["sha256"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(encoded)));
                using (var output = FileAccess.Open(savePath, FileAccess.ModeFlags.Write)) output.StoreString(Json.Stringify(envelope));
                if (loop.LoadGame(0) == "" || !ReferenceEquals(loop.State, unchanged) || loop.FieldView != originalView) throw new InvalidOperationException("Versioned save with missing equipment changed the live campaign.");
                using (var output = FileAccess.Open(savePath, FileAccess.ModeFlags.Write)) output.StoreString(stored);
            }
            loop.ReturnToTitle(); bool titleReady = false;
            for (int tick = 0; tick < 3000; tick++)
            {
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (!scenes.IsTransitioning && GetTree().CurrentScene is MovieView movie && !movie.Leaving && loop.ActiveMovie.Count > 0)
                {
                    using var confirm = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true }; movie._UnhandledInput(confirm);
                }
                if (!scenes.IsTransitioning && GetTree().CurrentScene is TitleScreen && loop.ActiveMovie.Count == 0 && loop.MenuCommand().Count == 0)
                {
                    using var confirm = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true }; Input.ActionPress("ui_accept"); loop._Input(confirm); loop._PhysicsProcess(1d / 30); Input.ActionRelease("ui_accept"); confirm.Pressed = false; loop._Input(confirm); loop.PresentCommands();
                }
                if (!scenes.IsTransitioning && GetTree().CurrentScene is TitleScreen && loop.ActiveMovie.Count == 0 && loop.MenuCommand().Count > 0) { titleReady = true; break; }
                loop._PhysicsProcess(1d / 30); if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (!titleReady || IsInstanceValid(originalView)) throw new InvalidOperationException("Could not reach a clean title Continue.");
            ((TitleScreen)GetTree().CurrentScene).Menu.GetNode<Button>("Continue").EmitSignal(Button.SignalName.Pressed);
            AcceptDialog? slots = null; foreach (var child in loop.GetChildren()) if (child is AcceptDialog dialog && dialog.Title == "Continue") slots = dialog;
            if (slots == null || !loop.Paused || !GetTree().Paused) throw new InvalidOperationException("Continue did not open save slots.");
            slots.GetChild<ItemList>(slots.GetChildCount() - 1).EmitSignal(ItemList.SignalName.ItemActivated, 0);
            foreach (string key in new[] { "roster", "actors", "character_stats", "party", "party_frame_mask", "available_party", "gold", "inventory", "inventory_slots", "mounted", "assigned_gears", "random_seed" })
                if (!WorldRules.Matches(new() { ["path"] = new GArray { key }, ["value"] = before[key] }, loop.FieldWorld)) throw new InvalidOperationException("Continue changed a saved record before field initialization: " + key);
            for (int tick = 0; tick < 1400; tick++)
            {
                if (IsInstanceValid(loop.FieldView)) loop.FieldView!.Field.SetPhysicsProcess(false);
                loop._PhysicsProcess(1d / 30); if (IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused) loop.FieldView!.Field._PhysicsProcess(1d / 30); if (loop.Failure != "") throw new InvalidOperationException(loop.Failure);
                if (tick % 8 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (tick > 120 && IsInstanceValid(loop.FieldView) && !loop.Paused && !GetTree().Paused && !scenes.IsTransitioning && loop.FieldView!.Field.ControlEnabled) break;
            }
            if (loop.FieldId != fieldId || !IsInstanceValid(loop.FieldView) || loop.Paused || GetTree().Paused) throw new InvalidOperationException("Continue did not restore the save-point field.");
            var loaded = loop.FieldView!.Field; using var after = loop.State["world"].AsGodotDictionary();
            foreach (string key in new[] { "roster", "actors", "character_stats", "party", "party_frame_mask", "available_party", "gold", "inventory", "inventory_slots", "mounted", "assigned_gears" }) if (!WorldRules.Matches(new() { ["path"] = new GArray { key }, ["value"] = before[key] }, after)) throw new InvalidOperationException("Save/load changed persistent state: " + key + " before=" + Json.Stringify(before[key]) + " after=" + Json.Stringify(after[key]));
            if (after["vars"].AsGodotDictionary()["0"].AsInt32() != progress || after["vars"].AsGodotDictionary()["448"].AsInt32() != 4 || after["checkpoint"].AsGodotDictionary()["pending"].AsBool() || loaded.Actors["1"].Position.DistanceTo(point) > .001f || Math.Abs(Mathf.Wrap(loaded.ActorHeadings.GetValueOrDefault("1") - heading, -Mathf.Pi, Mathf.Pi)) > .001f || Math.Abs(Mathf.Wrap(loaded.OrbitHeading - camera, -Mathf.Pi, Mathf.Pi)) > .001f) throw new InvalidOperationException("Save/load changed story progress, position, heading or camera.");
            using var character = WorldRules.At(after, new() { "character_stats", "0" }).AsGodotDictionary(); using var actor = WorldRules.At(after, new() { "roster", "active", "0" }).AsGodotDictionary();
            if (character["hp"].AsInt32() != actor["hp"].AsInt32()) throw new InvalidOperationException("Loaded party detached from its canonical actor.");
            GD.Print($"XENO_CAMPAIGN_SAVE_PASS field={fieldId} source_save_point=1 menu_resume=1 atomic_slot=1 damaged_rejected=1 title_continue=1 persistent_records=1 pose_camera=1 canonical_party=1 equipped_slots=1 legacy_equipment={(legacyEquipment ? 1 : 0)}");
            loop.Paused = true; GetTree().CurrentScene = null; await scenes.RetireRenderedNode(loop.FieldView); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
