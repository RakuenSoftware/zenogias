using Godot;
using System;
using System.IO;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.Ui;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>Qualifies an original installed Lahan sign controller against the real field and font assets.</summary>
public partial class OwnedTypedFieldContracts : Node, IFlowPresentation<XenoPresentation>
{
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private AudioDirector _audio = null!;
    private FieldScene _field = null!;
    public override async void _Ready()
    {
        try
        {
            string manifestPath = "", programPath = "", capturePath = "";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--manifest=", StringComparison.Ordinal)) manifestPath = argument[11..];
                if (argument.StartsWith("--program=", StringComparison.Ordinal)) programPath = argument[10..];
                if (argument.StartsWith("--capture=", StringComparison.Ordinal)) capturePath = argument[10..];
            }
            if (manifestPath == "" || programPath == "") throw new ArgumentException("Provide the owned manifest and freshly converted field-1 program.");
            using var manifest = JsonDocument.Parse(System.IO.File.ReadAllText(manifestPath));
            var assets = manifest.RootElement.GetProperty("assets"); string root = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(manifestPath))!, manifest.RootElement.GetProperty("content_dir").GetString()!);
            string documentPath = Path.Combine(root, assets.GetProperty("field.1").GetProperty("file").GetString()!);
            using var documentSource = JsonDocument.Parse(System.IO.File.ReadAllText(documentPath));
            using var textures = new Godot.Collections.Dictionary();
            foreach (var texture in documentSource.RootElement.GetProperty("textures").EnumerateObject())
            {
                string imagePath = Path.Combine(root, assets.GetProperty(texture.Value.GetString()!).GetProperty("file").GetString()!);
                using var image = Image.LoadFromFile(imagePath); if (image == null || image.GenerateMipmaps() != Error.Ok) throw new Exception("Cannot load an owned field texture.");
                textures[texture.Name] = ImageTexture.CreateFromImage(image);
            }
            using var nativeDocument = Json.ParseString(System.IO.File.ReadAllText(documentPath)).AsGodotDictionary();
            _field = new(); AddChild(_field); _field.SetPhysicsProcess(false);
            if (_field.LoadField(nativeDocument, textures) != Error.Ok) throw new Exception("The actual Lahan field did not load.");
            string fontPath = Path.Combine(root, assets.GetProperty("font.dialogue").GetProperty("file").GetString()!);
            using var fontSource = JsonDocument.Parse(System.IO.File.ReadAllText(fontPath));
            string atlasPath = Path.Combine(root, assets.GetProperty(fontSource.RootElement.GetProperty("texture").GetString()!).GetProperty("file").GetString()!);
            using var atlas = Image.LoadFromFile(atlasPath); if (atlas == null) throw new Exception("The original dialogue atlas did not load.");
            var font = BitmapFontAsset.Load(fontSource.RootElement, atlas); _field.DialogueFont = font;
            _audio = new(); AddChild(_audio); _audio.PresentationHz = 30;
            using var source = JsonDocument.Parse(System.IO.File.ReadAllText(programPath));
            var bindings = new XenoSceneBindings(source.RootElement, _field, _audio, static (_, _) => null);
            var world = bindings.CreateCampaign(source.RootElement); JsonElement controller = default;
            foreach (var item in source.RootElement.GetProperty("catalog").EnumerateArray()) if (item.GetProperty("id").GetString() == "field.1.actor.10.script.2") controller = item;
            if (controller.ValueKind == JsonValueKind.Undefined) throw new Exception("The original Lahan sign controller is absent.");
            var program = FlowProgram<XenoWorld, XenoPresentation>.Compile(controller, bindings, waitSignal: 0, observerSlot: 0); bindings.Seal();
            bindings.Field.FirstTick = true; bindings.Field.InitializedCount = bindings.Field.Entities.Length;
            bindings.Field.Requests[10 * 32 + 2].Requested = 1;
            _events = new(world, new[] { program }, this, bindings.ClockObservers); bindings.Field.Events = _events;
            foreach (var material in _field.Materials) material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            _field.CameraScriptMode = true; _field.CameraTarget = _field.Actors["10"].Position; _field.CameraEye = _field.CameraTarget + new Vector3(10, 12, 14);
            _field.AdvancePresentation(); _events.Drain();
            if (_field.Dialogues.Count == 0) throw new Exception("The original sign did not open its text.");
            _field.AdvanceDialogue(); // Reveal before inspecting the native box and original bitmap font.
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (capturePath != "") { using var capture = GetViewport().GetTexture().GetImage(); if (capture.SavePng(capturePath) != Error.Ok) throw new Exception("Could not save the isolated qualification capture."); }
            int messages = 0;
            for (int tick = 0; tick < 256 && _events.Status(0) != FlowStatus.Complete; tick++)
            {
                if (_field.Dialogues.Count != 0) { messages++; _field.AdvanceDialogue(); }
                _field.AdvancePresentation(); _events.AdvanceTick();
            }
            if (_events.Status(0) != FlowStatus.Complete || messages == 0 || bindings.Field.Requests[10 * 32 + 2].Completed != 1) throw new Exception("The original sign script did not complete its actual request.");
            bindings.Field.Events = null; _field.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _audio.Free(); font.Dispose();
            GD.Print("XENO_OWNED_TYPED_SIGN_PASS original_controller=1 original_field=1 original_font=1 actual_request=1 typed_dialogue=1 no_event_graph=1"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
    public void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        if (command.Execute(_events.World, receipt) != Error.Ok) throw new Exception("An original sign presentation failed.");
        if (receipt.Awaited && !command.OwnsCompletion) _events.Complete(receipt);
    }
    public void Cancel(in PresentationReceipt receipt) { _audio.Cancel(receipt); _field.CancelDialogueWait(receipt); }
}
