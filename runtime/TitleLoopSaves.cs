using Godot;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Wol.Engine.Events;
using GDictionary = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

namespace Xeno;

/// <summary>Xeno campaign slots. Scene-local events are rebuilt from the installed field.</summary>
public partial class TitleLoop
{
    public string SaveRoot = "user://saves";
    private GDictionary _loadedCheckpoint = new();
    private AcceptDialog? _saveDialog;
    private ItemList? _saveSlots;
    private string _saveCommandId = "";
    private bool _saveTreeWasPaused;

    public void OpenSaveSlots(bool writing, string commandId = "")
    {
        if (_saveDialog != null) return;
        _saveCommandId = commandId; _saveTreeWasPaused = GetTree().Paused;
        Paused = true; GetTree().Paused = true;
        _saveDialog = new AcceptDialog { Title = writing ? "Save Game" : "Continue", ProcessMode = ProcessModeEnum.Always, MinSize = new Vector2I(420, 420) };
        AddChild(_saveDialog); _saveDialog.GetOkButton().Text = writing ? "Save" : "Load";
        _saveSlots = new ItemList { CustomMinimumSize = new Vector2(380, 330) }; _saveDialog.AddChild(_saveSlots);
        for (int slot = 0; slot < 15; slot++)
        {
            string path = SaveRoot.PathJoin($"slot-{slot + 1:00}.json");
            _saveSlots.AddItem($"Slot {slot + 1:00} — " + (Godot.FileAccess.FileExists(path) ? "Saved game" : "Empty"));
        }
        _saveSlots.Select(0);
        _saveSlots.ItemActivated += _ => { if (_saveDialog != null) _saveDialog.GetOkButton().EmitSignal(Button.SignalName.Pressed); };
        _saveDialog.Canceled += CloseSaveSlots;
        _saveDialog.Confirmed += () =>
        {
            if (_saveSlots == null || _saveDialog == null) return;
            int[] selected = _saveSlots.GetSelectedItems(); if (selected.Length != 1) return;
            string error = writing ? SaveGame(selected[0]) : LoadGame(selected[0]);
            if (error != "") { _saveDialog.Title = error; _saveDialog.PopupCentered(); return; }
            CloseSaveSlots();
        };
        _saveDialog.PopupCentered(); _saveSlots.GrabFocus();
    }

    public void CloseSaveSlots()
    {
        if (_saveDialog == null) return;
        string command = _saveCommandId; _saveCommandId = "";
        _saveDialog.QueueFree(); _saveDialog = null; _saveSlots = null;
        GetTree().Paused = _saveTreeWasPaused; Paused = false;
        if (command != "") FieldCommandCompleted(command, new());
        else if (FieldId < 0) { MenuActivity(); if (GetTree().CurrentScene is TitleScreen title) title.Menu.GetNode<Button>("Continue").GrabFocus(); }
    }

    public string SaveGame(int slot)
    {
        if (slot is < 0 or >= 15) return "Invalid save slot.";
        if (_saveCommandId == "" || BattleRequest.Count != 0 || !IsInstanceValid(FieldView) || Runtime == null) return "Save at a save point.";
        var field = FieldView!.Field;
        if (field.PlayerId != "1" || !field.Actors.ContainsKey("1") || field.PlayerJump.Count != 0) return "The party cannot save here yet.";
        using var world = State["world"].AsGodotDictionary(); using var persistent = new GDictionary();
        foreach (var key in PersistentWorldRoots) if (world.TryGetValue(key, out var value)) persistent[key] = value;
        using var variables = new GDictionary();
        foreach (var pair in world["vars"].AsGodotDictionary()) if (int.TryParse(pair.Key.AsString(), out int offset) && offset is >= 0 and < 0x400) variables[pair.Key] = pair.Value;
        persistent["vars"] = variables;
        var point = field.Actors["1"].Position;
        using var checkpoint = new GDictionary { ["pending"] = true, ["position"] = new GDictionary { ["x"] = point.X, ["y"] = point.Y, ["z"] = point.Z }, ["layer"] = field.ActorWalkmeshes.GetValueOrDefault("1"), ["heading"] = field.ActorHeadings.GetValueOrDefault("1"), ["camera_sector"] = field.OrbitHeading * 4 / Mathf.Pi };
        using var payload = new GDictionary { ["schema"] = 1, ["game"] = "xeno", ["field"] = FieldId, ["entry"] = FieldEntry, ["world"] = persistent, ["checkpoint"] = checkpoint };
        bool equipmentReady = true;
        using (var characters = world["character_stats"].AsGodotDictionary())
        using (var actors = world["actors"].AsGodotDictionary())
        {
            if (characters.Count == 0) equipmentReady = false;
            foreach (var character in characters)
            {
                using var actorValue = WorldRules.At(world, new GArray { "actors", character.Key }); using var actor = actorValue.AsGodotDictionary();
                foreach (string key in ActorEquipmentFields) if (!actor.ContainsKey(key)) equipmentReady = false;
            }
        }
        payload["roster_schema"] = 1;
        if (equipmentReady) payload["equipment_schema"] = 1;
        if (!EventRuntime.JsonValue(payload)) return "Save contains invalid game state.";
        string encoded = Marshalls.VariantToBase64(payload);
        using var envelope = new GDictionary { ["encoding"] = "godot-variant-v1", ["payload"] = encoded, ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(encoded))) };
        try
        {
            string folder = ProjectSettings.GlobalizePath(SaveRoot), path = Path.Combine(folder, $"slot-{slot + 1:00}.json");
            Directory.CreateDirectory(folder); System.IO.File.WriteAllText(path + ".tmp", Json.Stringify(envelope)); System.IO.File.Move(path + ".tmp", path, true);
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return "Could not write save: " + error.Message; }
    }

    public string LoadGame(int slot)
    {
        if (slot is < 0 or >= 15) return "Invalid save slot.";
        string path = ProjectSettings.GlobalizePath(SaveRoot.PathJoin($"slot-{slot + 1:00}.json"));
        try
        {
            if (!System.IO.File.Exists(path)) return "This save slot is empty.";
            if (new FileInfo(path).Length > 1024 * 1024) return "Save file is too large.";
            using var parsed = Json.ParseString(System.IO.File.ReadAllText(path));
            if (parsed.VariantType != Variant.Type.Dictionary) return "Save file is damaged.";
            using var envelope = parsed.AsGodotDictionary();
            if (envelope.GetValueOrDefault("payload").VariantType != Variant.Type.String || envelope.GetValueOrDefault("sha256").VariantType != Variant.Type.String) return "Save file is damaged.";
            if (envelope.GetValueOrDefault("encoding", "").AsString() != "godot-variant-v1") return "Unsupported save encoding.";
            string encoded = envelope["payload"].AsString();
            if (Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(encoded))) != envelope["sha256"].AsString()) return "Save checksum does not match.";
            using var value = Marshalls.Base64ToVariant(encoded, allowObjects: false);
            if (value.VariantType != Variant.Type.Dictionary || !EventRuntime.JsonValue(value)) return "Save file is damaged.";
            using var saved = value.AsGodotDictionary();
            if (saved.GetValueOrDefault("schema").VariantType != Variant.Type.Int || saved["schema"].AsInt32() != 1 || saved.GetValueOrDefault("game", "").AsString() != "xeno") return "Unsupported save format.";
            if (saved.TryGetValue("equipment_schema", out var equipmentVersion) && (equipmentVersion.VariantType != Variant.Type.Int || equipmentVersion.AsInt32() != 1)) return "Unsupported equipment save format.";
            foreach (string key in new[] { "world", "checkpoint" }) if (saved.GetValueOrDefault(key).VariantType != Variant.Type.Dictionary) return "Save file is incomplete.";
            using var world = saved["world"].AsGodotDictionary(); using var checkpoint = saved["checkpoint"].AsGodotDictionary();
            foreach (string key in new[] { "actors", "character_stats", "vars", "inventory", "inventory_slots", "mounted", "assigned_gears" }) if (world.GetValueOrDefault(key).VariantType != Variant.Type.Dictionary) return "Save is missing " + key + ".";
            foreach (string key in new[] { "field", "entry" }) if (saved.GetValueOrDefault(key).VariantType != Variant.Type.Int || saved[key].AsInt32() < 0) return "Save has an invalid field entry.";
            foreach (string key in new[] { "gold", "party_frame_mask", "random_seed" }) if (world.GetValueOrDefault(key).VariantType is not (Variant.Type.Int or Variant.Type.Float) || world[key].AsDouble() != Math.Truncate(world[key].AsDouble()) || world[key].AsDouble() < 0 || world[key].AsDouble() > uint.MaxValue) return "Save has invalid campaign data.";
            if (world.GetValueOrDefault("available_party").VariantType != Variant.Type.Array) return "Save has no available party.";
            foreach (var pair in world["vars"].AsGodotDictionary()) if (!int.TryParse(pair.Key.AsString(), out int offset) || offset is < 0 or >= 0x400 || pair.Value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || pair.Value.AsDouble() != Math.Truncate(pair.Value.AsDouble()) || pair.Value.AsDouble() < short.MinValue || pair.Value.AsDouble() > ushort.MaxValue) return "Save has invalid story variables.";
            if (!world["vars"].AsGodotDictionary().ContainsKey("0")) return "Save has no story progress.";
            var members = new System.Collections.Generic.HashSet<int>();
            if (world.GetValueOrDefault("party").VariantType != Variant.Type.Array || world["party"].AsGodotArray().Count is < 1 or > 3) return "Save has an invalid party.";
            foreach (var member in world["party"].AsGodotArray())
            {
                if (member.VariantType is not (Variant.Type.Int or Variant.Type.Float) || member.AsDouble() != member.AsInt32() || member.AsInt32() is < 0 or > 10 || !members.Add(member.AsInt32()) || world["actors"].AsGodotDictionary().GetValueOrDefault(member.AsInt32().ToString()).VariantType != Variant.Type.Dictionary) return "Save has an invalid party member.";
            }
            if (!saved.ContainsKey("roster_schema"))
            {
                // One-time migration moves legacy records; it does not create
                // a second character database or a combat copy.
                string migration = WorldRules.ReconcileRoster(world, new GArray { "roster" }, new GArray { "party" }, new GArray { "character_stats" }, new GArray { new GArray { "actors" }, new GArray { "character_stats" } }, 3, RosterScalarViews);
                if (migration != "") return migration;
            }
            else if (saved["roster_schema"].VariantType != Variant.Type.Int || saved["roster_schema"].AsInt32() != 1) return "Unsupported roster save format.";
            if (world.GetValueOrDefault("roster").VariantType != Variant.Type.Dictionary) return "Save has no character rosters.";
            using var roster = world["roster"].AsGodotDictionary();
            if (roster.GetValueOrDefault("active").VariantType != Variant.Type.Dictionary || roster.GetValueOrDefault("inactive").VariantType != Variant.Type.Dictionary) return "Save has invalid character rosters.";
            using var active = roster["active"].AsGodotDictionary(); using var inactive = roster["inactive"].AsGodotDictionary();
            if (active.Count != members.Count) return "Save active roster disagrees with party membership.";
            foreach (var owned in active) if (!int.TryParse(owned.Key.AsString(), out int id) || !members.Contains(id) || inactive.ContainsKey(owned.Key) || owned.Value.VariantType != Variant.Type.Dictionary || owned.Value.AsGodotDictionary().ContainsKey("$ref")) return "Save has invalid active ownership.";
            foreach (var owned in inactive) if (owned.Value.VariantType != Variant.Type.Dictionary || owned.Value.AsGodotDictionary().ContainsKey("$ref")) return "Save has invalid inactive ownership.";
            if (checkpoint.GetValueOrDefault("position").VariantType != Variant.Type.Dictionary || checkpoint.GetValueOrDefault("pending").VariantType != Variant.Type.Bool || !checkpoint["pending"].AsBool()) return "Save has no location.";
            foreach (string axis in new[] { "x", "y", "z" }) if (checkpoint["position"].AsGodotDictionary().GetValueOrDefault(axis).VariantType is not (Variant.Type.Int or Variant.Type.Float)) return "Save has an invalid location.";
            foreach (string key in new[] { "layer", "heading", "camera_sector" }) if (checkpoint.GetValueOrDefault(key).VariantType is not (Variant.Type.Int or Variant.Type.Float)) return "Save has an invalid location.";
            int field = saved.GetValueOrDefault("field", -1).AsInt32(), entry = saved.GetValueOrDefault("entry", -1).AsInt32(), progress = world["vars"].AsGodotDictionary().GetValueOrDefault("0", -1).AsInt32();
            string keyName = $"field.{field}.events.{progress}";
            string programPath = _assets.ResolvedAssets.GetValueOrDefault(keyName, _assets.ResolvedAssets.GetValueOrDefault($"field.{field}.events", "")).AsString();
            if (programPath == "" || !_assets.ResolvedAssets.ContainsKey($"field.{field}") || entry < 0) return "Install the field content needed by this save.";
            using var program = Json.ParseString(Godot.FileAccess.GetFileAsString(programPath)).AsGodotDictionary();
            if (!program["world"].AsGodotDictionary().ContainsKey("checkpoint")) return "Reinstall field events to load saves.";
            var content = _assets.FieldContent(field); if (content.Count == 0) return "Could not load the saved field.";
            using var document = content["document"].AsGodotDictionary();
            if (entry >= document["entries"].AsGodotArray().Count || checkpoint["layer"].AsDouble() != checkpoint["layer"].AsInt32() || checkpoint["layer"].AsInt32() < 0 || checkpoint["layer"].AsInt32() >= document["walkmeshes"].AsGodotArray().Count) return "Save has an invalid field entry.";
            using var templates = program["world"].AsGodotDictionary()["character_stats"].AsGodotDictionary();
            foreach (var template in templates)
            {
                string character = template.Key.AsString();
                if (world["actors"].AsGodotDictionary().GetValueOrDefault(character).VariantType != Variant.Type.Dictionary || world["character_stats"].AsGodotDictionary().GetValueOrDefault(character).VariantType != Variant.Type.Dictionary) return "Save has incomplete character records.";
                using var actorValue = WorldRules.At(world, new GArray { "actors", character }); using var actor = actorValue.AsGodotDictionary(); using var reference = world["character_stats"].AsGodotDictionary()[character].AsGodotDictionary();
                using var templateRecord = template.Value.AsGodotDictionary();
                if (reference.GetValueOrDefault("$ref").VariantType != Variant.Type.Array) return "Save has an invalid character reference.";
                using var target = reference["$ref"].AsGodotArray(); if (target.Count != 3 || target[0].AsString() != "roster" || target[1].AsString() != (members.Contains(int.Parse(character)) ? "active" : "inactive") || target[2].AsString() != character) return "Save has an invalid character reference.";
                using var index = world["actors"].AsGodotDictionary()[character].AsGodotDictionary();
                if (index.Count != 1 || reference.Count != 1 || index.GetValueOrDefault("$ref").VariantType != Variant.Type.Array || !index["$ref"].AsGodotArray().RecursiveEqual(target)) return "Save has a duplicate character record.";
                foreach (string equipmentKey in ActorEquipmentFields)
                {
                    // Earlier builds never imported these slots. Upgrade only
                    // missing legacy values; an explicit empty slot stays empty.
                    if (!saved.ContainsKey("equipment_schema") && !actor.ContainsKey(equipmentKey) && templateRecord.TryGetValue(equipmentKey, out var initialEquipment)) actor[equipmentKey] = initialEquipment;
                    if (saved.ContainsKey("equipment_schema"))
                    {
                        var item = actor.GetValueOrDefault(equipmentKey);
                        if (item.VariantType is not (Variant.Type.Int or Variant.Type.Float) || !double.IsFinite(item.AsDouble()) || item.AsDouble() != Math.Truncate(item.AsDouble()) || item.AsDouble() < 0 || item.AsDouble() > 255) return "Save has invalid equipped items.";
                    }
                }
                foreach (var stat in templateRecord) if (actor.GetValueOrDefault(stat.Key).VariantType is not (Variant.Type.Int or Variant.Type.Float) || actor[stat.Key].AsDouble() != Math.Truncate(actor[stat.Key].AsDouble())) return "Save has incomplete character stats.";
                foreach (string resource in new[] { "hp", "ep" }) if (actor[resource].AsDouble() < 0 || actor[resource].AsDouble() > actor["max_" + resource].AsDouble()) return "Save has invalid character resources.";
            }
            var geometry = new Wol.Engine.World.FieldScene();
            try
            {
                using var position = checkpoint["position"].AsGodotDictionary(); var point = new Vector3(position["x"].AsSingle(), position["y"].AsSingle(), position["z"].AsSingle());
                using var surface = geometry.SurfacePosition(point, -1, document["walkmeshes"].AsGodotArray()[checkpoint["layer"].AsInt32()].AsGodotDictionary());
                if (!surface["ok"].AsBool() || surface["position"].AsVector3().DistanceTo(point) > .01f) return "Save location has no walkable surface.";
            }
            finally { geometry.Free(); }
            // Validation above has no campaign side effects. Only accepted saves
            // replace the current scene, and the shared engine restores the pose.
            _saveCommandId = ""; CloseSaveSlots();
            State = new() { ["world"] = world }; State["world"].AsGodotDictionary()["vars"].AsGodotDictionary()["70"] = 2;
            using var checkpointValue = (Variant)checkpoint; _loadedCheckpoint = checkpointValue.AsGodotDictionary(); ChangeField(field, entry); return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return "Could not read save: " + error.Message; }
    }
}
