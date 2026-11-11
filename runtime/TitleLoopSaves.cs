using Godot;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno;

/// <summary>Campaign save I/O and its original field-menu invocation, owned by the game thread.</summary>
public partial class TitleLoop
{
    public string SaveRoot="user://saves";
    private FieldCheckpointState? _loadedCheckpoint;
    private AcceptDialog? _saveDialog;
    private ItemList? _saveSlots;
    private FieldView? _saveOwner;
    private PresentationReceipt? _saveReceipt;
    private bool _saveTreeWasPaused;

    public void OpenSaveSlots(bool writing)
    {
        if (_saveDialog!=null) return;
        if (writing && DiscFields)
        {
            if (_discMenuOwner==null) throw new InvalidOperationException("Saving on the disc path requires the field's save prompt (menu request 6).");
        }
        else if (writing)
        {
            var owner=FieldView;
            if (!IsInstanceValid(owner) || owner!.ScriptState?.Menu is not { Mode:1,Receipt:{ } receipt }) throw new InvalidOperationException("Saving requires the original field save-point invocation.");
            _saveOwner=owner; _saveReceipt=receipt;
        }
        _saveTreeWasPaused=GetTree().Paused; Paused=true; GetTree().Paused=true;
        _saveDialog=new AcceptDialog { Title=writing?"Save Game":"Continue",ProcessMode=ProcessModeEnum.Always,MinSize=new Vector2I(420,420) };
        AddChild(_saveDialog); _saveDialog.GetOkButton().Text=writing?"Save":"Load";
        _saveSlots=new ItemList { CustomMinimumSize=new Vector2(380,330) }; _saveDialog.AddChild(_saveSlots);
        for (int slot=0;slot<15;slot++)
        {
            string path=SaveRoot.PathJoin($"slot-{slot+1:00}.json");
            _saveSlots.AddItem($"Slot {slot+1:00} — "+(Godot.FileAccess.FileExists(path)?"Saved game":"Empty"));
        }
        _saveSlots.Select(0);
        _saveSlots.ItemActivated+=_=> { if (_saveDialog!=null) _saveDialog.GetOkButton().EmitSignal(Button.SignalName.Pressed); };
        _saveDialog.Canceled+=CloseSaveSlots;
        _saveDialog.Confirmed+=()=>
        {
            if (_saveSlots==null || _saveDialog==null) return;
            int[] selected=_saveSlots.GetSelectedItems(); if (selected.Length!=1) return;
            string error=writing?SaveGame(selected[0]):LoadGame(selected[0]);
            if (error!="") { _saveDialog.Title=error; _saveDialog.PopupCentered(); return; }
            CloseSaveSlots();
        };
        _saveDialog.PopupCentered(); _saveSlots.GrabFocus();
    }
    private AcceptDialog? _savePrompt;
    private FieldView? _savePromptOwner;
    private PresentationReceipt? _savePromptReceipt;
    private SavePromptStep _savePromptStep;

    /// <summary>Menu request 6 (fe da): ask the menu program's two questions, then save or return to the script.</summary>
    public void OpenSavePrompt(SavePromptPlan plan)
    {
        if (_savePrompt!=null || _saveDialog!=null) return;
        var owner=FieldView;
        if (!IsInstanceValid(owner) || owner!.ScriptState?.Menu is not { Mode:1,Receipt:{ } receipt,SavePrompt:{ } } || owner.ScriptEvents==null) throw new InvalidOperationException("A save prompt requires its original field invocation.");
        _savePromptOwner=owner; _savePromptReceipt=receipt;
        AskSavePrompt(plan,step=>
        {
            var events=owner.ScriptEvents; _savePromptOwner=null; _savePromptReceipt=null;
            if (step==SavePromptStep.Save) OpenSaveSlots(true);
            else if (events!=null) owner.ScriptState!.Menu.Finish(events,receipt);
        });
    }
    /// <summary>The disc field's menu request 6: the same two questions; a save opens the slots, whose close (or a
    /// declined save) ends the module (<paramref name="closed"/>).</summary>
    private void OpenDiscSavePrompt(SavePromptPlan plan,Action closed)
    {
        if (_savePrompt!=null || _saveDialog!=null) throw new InvalidOperationException("A save prompt is already open.");
        AskSavePrompt(plan,step=>
        {
            if (step==SavePromptStep.Save) { _discSaveClosed=closed; OpenSaveSlots(true); }
            else closed();
        });
    }
    private Action? _discSaveClosed;
    private void AskSavePrompt(SavePromptPlan plan,Action<SavePromptStep> answered)
    {
        _saveTreeWasPaused=GetTree().Paused; Paused=true; GetTree().Paused=true;
        _savePromptStep=SavePromptStep.Question; Ask(plan,answered);
    }
    private void Ask(SavePromptPlan plan,Action<SavePromptStep> done)
    {
        var question=_savePromptStep==SavePromptStep.Question?plan.Question:plan.Confirmation;
        // OK carries the right answer, where the source's cursor starts; the added button left of it carries the left answer.
        var dialog=new AcceptDialog { Title="",DialogText=string.Join("\n",question.Lines),ProcessMode=ProcessModeEnum.Always,Exclusive=true };
        dialog.GetOkButton().Text=question.Right; dialog.AddButton(question.Left,false,"left");
        bool answered=false;
        void Answer(bool left,bool cancelled)
        {
            if (answered || _savePrompt!=dialog) return; answered=true;
            _savePrompt=null; dialog.QueueFree();
            _savePromptStep=SavePromptPlan.Answer(_savePromptStep,left,cancelled);
            if (_savePromptStep==SavePromptStep.Confirmation) { Ask(plan,done); return; }
            GetTree().Paused=_saveTreeWasPaused; Paused=_discMenuOwner!=null;
            done(_savePromptStep);
        }
        dialog.Confirmed+=()=>Answer(false,false);
        dialog.CustomAction+=action=>{ if (action=="left") Answer(true,false); };
        dialog.Canceled+=()=>Answer(false,true);
        _savePrompt=dialog; AddChild(dialog); dialog.PopupCentered(); dialog.GetOkButton().GrabFocus();
    }
    public string SavePromptText => _savePrompt?.DialogText ?? "";
    public bool SavePromptOpen => _savePrompt!=null;
    private void CloseSavePrompt()
    {
        if (_savePrompt==null) return;
        var dialog=_savePrompt; _savePrompt=null; _savePromptOwner=null; _savePromptReceipt=null; dialog.QueueFree();
        GetTree().Paused=_saveTreeWasPaused; Paused=false;
    }

    public void CloseSaveSlots()
    {
        if (_saveDialog==null) return;
        var owner=_saveOwner; var receipt=_saveReceipt; _saveOwner=null; _saveReceipt=null;
        _saveDialog.QueueFree(); _saveDialog=null; _saveSlots=null;
        // A disc menu (the load screen, the save prompt) keeps the field waiting until it closes itself.
        GetTree().Paused=_saveTreeWasPaused; Paused=_discMenuOwner!=null;
        if (owner?.ScriptEvents is { } events && receipt is { } pending) owner.ScriptState!.Menu.Finish(events,pending);
        else if (_discSaveClosed is { } saved) { _discSaveClosed=null; saved(); }
        else if (_discLoadLayer!=null) { if (_discLoadLayer.GetChildCount()>0 && _discLoadLayer.GetChild(0) is TitleScreen load) load.Menu.GetNode<Button>("Continue").GrabFocus(); }
        else if (FieldId<0) { MenuActivity(); if (GetTree().CurrentScene is TitleScreen title) title.Menu.GetNode<Button>("Continue").GrabFocus(); }
    }
    public void CancelFieldMenu(FieldView owner,in PresentationReceipt receipt)
    {
        if (_saveOwner==owner && _saveReceipt==receipt) CloseSaveSlots();
        if (_savePromptOwner==owner && _savePromptReceipt==receipt) CloseSavePrompt();
    }
    public string SaveGame(int slot)
    {
        if (slot is <0 or >=15) return "Invalid save slot.";
        if (DiscFields) return WriteDiscSave(slot);
        if (_saveReceipt is not { } receipt || _saveOwner!=FieldView || FieldView?.ScriptState?.Menu.Receipt!=receipt || NativeBattle!=null || Campaign==null || Campaign.Battle!=null) return "Save at a save point.";
        return WriteCampaignSave(slot);
    }
    /// <summary>Writes the campaign and the controlled body's place in the current field to a slot.</summary>
    private string WriteCampaignSave(int slot)
    {
        if (DiscFields) return WriteDiscSave(slot);
        if (FieldView==null || Campaign==null || NativeBattle!=null || Campaign.Battle!=null) return "The party cannot save here.";
        var field=FieldView.Field;
        if (field.PlayerId=="" || !field.Actors.TryGetValue(field.PlayerId,out var actor) || field.PlayerJump.Active) return "The party cannot save here yet.";
        _scenes.RestorePresentationPoses();
        return WriteSavePayload(slot,writer=>
        {
            writer.WriteNumber("field",FieldId); writer.WriteNumber("entry",FieldEntry); writer.WriteBoolean("gear_graphics",FieldView!.ScriptState!.GearGraphics);
            writer.WritePropertyName("world"); Campaign.WriteSave(writer);
            writer.WriteStartObject("checkpoint"); writer.WriteStartArray("position"); var point=actor.Position;
            writer.WriteNumberValue(point.X); writer.WriteNumberValue(point.Y); writer.WriteNumberValue(point.Z); writer.WriteEndArray();
            writer.WriteNumber("layer",field.ActorWalkmeshes.GetValueOrDefault(field.PlayerId)); writer.WriteNumber("heading",field.ActorHeadings.GetValueOrDefault(field.PlayerId));
            writer.WriteNumber("camera_sector",field.OrbitHeading*4/Math.PI); writer.WriteEndObject();
        });
    }
    /// <summary>The one save format (xeno-json-v2): a checksummed payload {schema 2, game, field, entry, gear_graphics,
    /// world[, checkpoint]} written atomically to the slot; <paramref name="body"/> writes everything after "game".</summary>
    private string WriteSavePayload(int slot,Action<Utf8JsonWriter> body)
    {
        try
        {
            using var payload=new MemoryStream();
            using (var writer=new Utf8JsonWriter(payload))
            {
                writer.WriteStartObject(); writer.WriteNumber("schema",2); writer.WriteString("game","xeno"); body(writer); writer.WriteEndObject();
            }
            var encoded=payload.GetBuffer().AsSpan(0,checked((int)payload.Length));
            string folder=ProjectSettings.GlobalizePath(SaveRoot),path=Path.Combine(folder,$"slot-{slot+1:00}.json"); Directory.CreateDirectory(folder);
            using (var file=System.IO.File.Create(path+".tmp"))
            using (var writer=new Utf8JsonWriter(file))
            {
                writer.WriteStartObject(); writer.WriteString("encoding","xeno-json-v2"); writer.WriteString("sha256",Convert.ToHexStringLower(SHA256.HashData(encoded)));
                writer.WritePropertyName("payload"); writer.WriteRawValue(encoded); writer.WriteEndObject();
            }
            System.IO.File.Move(path+".tmp",path,true); return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { return "Could not write save: "+error.Message; }
    }
    /// <summary>Reads a slot's xeno-json-v2 payload (checksum, schema and game checked).</summary>
    private string ReadSave(int slot,out JsonDocument? payload)
    {
        payload=null;
        if (slot is <0 or >=SaveSlots) return "Invalid save slot.";
        try
        {
            var info=new FileInfo(SlotPath(slot)); if (!info.Exists) return "This save slot is empty.";
            if (info.Length>1024*1024) return "Save file is too large.";
            using var envelope=JsonDocument.Parse(System.IO.File.ReadAllBytes(info.FullName)); var root=envelope.RootElement;
            if (root.GetProperty("encoding").GetString()!="xeno-json-v2") return "Unsupported save encoding.";
            var encoded=Encoding.UTF8.GetBytes(root.GetProperty("payload").GetRawText());
            if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(encoded)),root.GetProperty("sha256").GetString(),StringComparison.Ordinal)) return "Save checksum does not match.";
            var document=JsonDocument.Parse(encoded); var body=document.RootElement;
            if (body.GetProperty("schema").GetInt32()!=2 || body.GetProperty("game").GetString()!="xeno") { document.Dispose(); return "Unsupported save format."; }
            payload=document; return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        { return "Could not read save: "+error.Message; }
    }
    public string LoadGame(int slot)
    {
        if (DiscFields) return LoadDiscSave(slot);
        if (slot is <0 or >=15) return "Invalid save slot.";
        try
        {
            string path=ProjectSettings.GlobalizePath(SaveRoot.PathJoin($"slot-{slot+1:00}.json"));
            var info=new FileInfo(path); if (!info.Exists) return "This save slot is empty.";
            if (info.Length>1024*1024) return "Save file is too large.";
            using var envelope=JsonDocument.Parse(System.IO.File.ReadAllBytes(path)); var root=envelope.RootElement;
            string? encoding=root.GetProperty("encoding").GetString();
            XenoWorld restored; FieldCheckpointState checkpoint; int field,entry;bool gearGraphics=false;
            if (encoding=="xeno-json-v2")
            {
                var payload=root.GetProperty("payload"); var encoded=Encoding.UTF8.GetBytes(payload.GetRawText());
                if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(encoded)),root.GetProperty("sha256").GetString(),StringComparison.Ordinal)) return "Save checksum does not match.";
                if (payload.GetProperty("schema").GetInt32()!=2 || payload.GetProperty("game").GetString()!="xeno") return "Unsupported save format.";
                field=payload.GetProperty("field").GetInt32(); entry=payload.GetProperty("entry").GetInt32();
                gearGraphics=payload.TryGetProperty("gear_graphics",out var mode) && mode.GetBoolean();
                restored=XenoWorld.ReadSave(payload.GetProperty("world")); checkpoint=FieldCheckpointState.ReadSave(payload.GetProperty("checkpoint"));
            }
            else if (encoding=="godot-variant-v1")
            {
                string encoded=root.GetProperty("payload").GetString()??throw new ArgumentException("The legacy save payload is missing.");
                if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(encoded))),root.GetProperty("sha256").GetString(),StringComparison.Ordinal)) return "Save checksum does not match.";
                using var decoded=Marshalls.Base64ToVariant(encoded,allowObjects:false);
                if (decoded.VariantType!=Variant.Type.Dictionary) return "The legacy save payload is invalid.";
                // Variant containers exist only at this former disk-format boundary and are released before scene entry.
                using var legacy=JsonDocument.Parse(Json.Stringify(decoded)); var payload=legacy.RootElement;
                if (payload.GetProperty("schema").GetInt32()!=1 || payload.GetProperty("game").GetString()!="xeno") return "Unsupported legacy save format.";
                field=payload.GetProperty("field").GetInt32(); entry=payload.GetProperty("entry").GetInt32();
                gearGraphics=payload.TryGetProperty("gear_graphics",out var mode) && mode.GetBoolean();
                int story=(int)payload.GetProperty("world").GetProperty("vars").GetProperty("0").GetDouble();
                string legacyCatalog=$"field.{field}.events"; if (field==1024 && story>=24) legacyCatalog+=".1"; if (_assets.ResolvedAssets.ContainsKey(legacyCatalog+"."+story)) legacyCatalog+="."+story;
                if (!_assets.ResolvedAssets.TryGetValue(legacyCatalog,out var programPath)) return "The legacy saved field is not installed.";
                using var program=JsonDocument.Parse(Godot.FileAccess.GetFileAsBytes(programPath));
                bool equipment=payload.TryGetProperty("equipment_schema",out var version);
                if (equipment && version.GetInt32()!=1) return "Unsupported legacy equipment format.";
                restored=XenoWorld.ReadLegacySave(payload.GetProperty("world"),program.RootElement,equipment);
                var pose=payload.GetProperty("checkpoint"); var point=pose.GetProperty("position");
                checkpoint=new() { Pending=true,Position=new(point.GetProperty("x").GetSingle(),point.GetProperty("y").GetSingle(),point.GetProperty("z").GetSingle()),Layer=pose.GetProperty("layer").GetInt32(),Heading=pose.GetProperty("heading").GetDouble(),CameraSector=pose.GetProperty("camera_sector").GetDouble() };
                if (!float.IsFinite(checkpoint.Position.X) || !float.IsFinite(checkpoint.Position.Y) || !float.IsFinite(checkpoint.Position.Z) || checkpoint.Layer<0 || !double.IsFinite(checkpoint.Heading) || !double.IsFinite(checkpoint.CameraSector)) return "The legacy saved pose is invalid.";
            }
            else return "Unsupported save encoding.";
            if ((uint)field>0x3fff || (uint)entry>ushort.MaxValue) return "Save has an invalid field entry.";
            int progress=restored.Variables.Read(0,false);
            // The world map has no event program: it runs from the disc files (WorldMapTasks).
            if (field!=1024)
            {
            string key=$"field.{field}.events";
            if (_assets.ResolvedAssets.ContainsKey(key+"."+progress)) key+="."+progress;
            if (!_assets.ResolvedAssets.TryGetValue(key,out var catalogPath)) return "The saved field is not installed.";
            using var catalog=JsonDocument.Parse(Godot.FileAccess.GetFileAsBytes(catalogPath)); var catalogProgram=catalog.RootElement;
            if (catalogProgram.GetProperty("schema").GetInt32()!=1 || catalogProgram.GetProperty("catalog").ValueKind!=JsonValueKind.Array || catalogProgram.TryGetProperty("errors",out var catalogErrors) && catalogErrors.GetArrayLength()!=0) return "The saved field catalog is incomplete.";
            if (catalogProgram.GetProperty("source").TryGetProperty("initial_progress",out var expected) && expected.ValueKind==JsonValueKind.Number && expected.GetInt32()!=progress) return "The saved story progress has no matching installed field catalog.";
            }
            using var content=_assets.FieldContent(field==1024 && progress>=24?Variant.From("field.1024.1"):Variant.From(field)); if (content.Count==0) return "Could not load the saved field.";
            using var document=content["document"].AsGodotDictionary(); using var entries=document["entries"].AsGodotArray(); using var layers=document["walkmeshes"].AsGodotArray();
            if (entry>=entries.Count || checkpoint.Layer>=layers.Count) return "Save has an invalid field entry.";
            using var layer=layers[checkpoint.Layer].AsGodotDictionary(); var surface=WalkSurface.Load(layer).Project(new(checkpoint.Position.X,checkpoint.Position.Y,checkpoint.Position.Z));
            if (!surface.Ok || surface.Position.DistanceTo(new(checkpoint.Position.X,checkpoint.Position.Y,checkpoint.Position.Z))>.01f) return "Save location has no walkable surface.";
            // Only validated storage replaces the current campaign. Restored records become the actual roster owners.
            CloseSaveSlots(); Campaign=restored; Campaign.Variables.Write(70,2); _loadedCheckpoint=checkpoint;
            ChangeField(field|(gearGraphics?0x4000:0),entry); return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException or FormatException)
        { return "Could not read save: "+error.Message; }
    }
}
