using Godot;
using System;
using System.Text;
using System.Text.Json;
using Wol.Engine.Audio;
using Wol.Engine.Flow;
using Wol.Engine.World;

namespace Xeno.Tests;

/// <summary>The engine ribbon contract, then the installed sprite.ribbon commands bound against field state:
/// the width byte (0 draws 4 pixels), live front/back bytes, a literal layer change and the release.</summary>
public partial class SpriteRibbonXenoContracts : Node, IFlowPresentation<XenoPresentation>
{
    private FlowRuntime<XenoWorld, XenoPresentation> _events = null!;
    private Error _lastCommand;
    public void Present(in PresentationReceipt receipt, in XenoPresentation command)
    {
        _lastCommand = command.Execute(_events.World, receipt);
        if (receipt.Awaited && !command.OwnsCompletion && !_events.Complete(receipt)) throw new Exception("An immediate scene command lost its owner.");
    }
    public void Cancel(in PresentationReceipt receipt) { }

    public override void _Ready()
    {
        try
        {
            SpriteRibbonEngineChecks.Run(this);
            var field = new FieldScene(); AddChild(field); field.SetPhysicsProcess(false);
            using var document = Json.ParseString("""{"schema":1,"presentation_hz":60,"models":[],"objects":[{"id":0,"position":[0,0,0],"sprite":true}],"walkmeshes":[]}""").AsGodotDictionary();
            using var textures = new Godot.Collections.Dictionary();
            if (field.LoadField(document, textures) != Error.Ok) throw new Exception("The ribbon field failed to load.");
            using var pixels = Image.CreateEmpty(2, 2, false, Image.Format.Rgba8); pixels.Fill(Colors.White); var texture = ImageTexture.CreateFromImage(pixels);
            using var definition = Json.ParseString("""{"schema":1,"frames":{"1":{"size":[2,2],"offset":[0,1],"anchors":[[0,0],[0.25,0],[0.5,0.25],[0.75,0.5],[0,0],[1,0.75],[1.25,1],[0,0]],"anchor_quantum":0.015625}},"animations":{"idle.4":[{"frame":1,"ticks":65535}]}}""").AsGodotDictionary();
            if (field.SetCharacter("0", definition, new() { ["1"] = texture }) != Error.Ok || field.SetActorAnimation("0", "idle") != Error.Ok) throw new Exception("The ribbon owner failed to load.");
            field.SetCameraScriptMode(true);
        if (field.SnapCamera(CameraPart.Eye, new(0, 1, 10)) != Error.Ok || field.SnapCamera(CameraPart.Target, new(0, 1, 0)) != Error.Ok) throw new Exception("The ribbon camera rejected its pose.");
        field.AdvancePresentation();
            var audio = new AudioDirector(); AddChild(audio);
            var samples = new StringBuilder();
            // Seventeen distinct samples: four steps between consecutive control points, then the last point.
            for (int sample = 0; sample < 17; sample++) for (int anchor = 0; anchor < 5; anchor++)
            {
                float fraction = (sample % 4) / 4f, weight = sample == 16 ? (anchor == 4 ? 1 : 0) : anchor == sample / 4 ? 1 - fraction : anchor == sample / 4 + 1 ? fraction : 0;
                samples.Append(samples.Length > 0 ? "," : "").Append(weight.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            string rgba = Convert.ToHexString(new byte[8 * 8 * 4]).Replace("00000000", "FFFFFFFF", StringComparison.Ordinal);
            string ribbon = "{\"type\":\"sprite.ribbon\",\"args\":{\"id\":\"ribbon.0\",\"actor\":\"0\",\"anchors\":[1,2,3,5,6],\"samples\":[" + samples + "],\"reference_height\":224,\"texture\":{\"width\":8,\"height\":8,\"rgba\":\"" + rgba + "\"},\"columns\":8,\"row_span\":0.875,\"color\":[1.875,1.875,1.875,0.5],\"blend\":\"mix\",\"snapped\":1,\"follow\":0.5,\"quantum\":0.015625,\"segments_per_layer\":8,\"layer_depth\":0.03125},\"args_from\":{\"width_byte\":[\"vars\",\"1024\"],\"layer_0\":[\"vars\",\"1026\"],\"layer_1\":[\"vars\",\"1028\"]},\"await\":false}";
            string program = "{\"source\":{\"field\":2,\"variable_signed\":{\"1024\":false,\"1026\":false,\"1028\":false}},\"world\":{\"vars\":{\"1024\":0,\"1026\":0,\"1028\":1},\"entities\":{}},\"catalog\":[" +
                "{\"id\":\"start\",\"repeatable\":true,\"entry\":\"s\",\"nodes\":{\"s\":{\"transitions\":[{\"automatic\":true,\"commands\":[" + ribbon + "],\"end\":\"complete\"}]}}}," +
                "{\"id\":\"layer\",\"repeatable\":true,\"entry\":\"s\",\"nodes\":{\"s\":{\"transitions\":[{\"automatic\":true,\"commands\":[{\"type\":\"sprite.ribbon.layer\",\"args\":{\"id\":\"ribbon.0\",\"layer\":0,\"behind\":true},\"await\":false}],\"end\":\"complete\"}]}}}," +
                "{\"id\":\"bad\",\"repeatable\":true,\"entry\":\"s\",\"nodes\":{\"s\":{\"transitions\":[{\"automatic\":true,\"commands\":[{\"type\":\"sprite.ribbon.layer\",\"args\":{\"id\":\"ribbon.0\",\"layer\":2,\"behind\":true},\"await\":false}],\"end\":\"complete\"}]}}}," +
                "{\"id\":\"clear\",\"repeatable\":true,\"entry\":\"s\",\"nodes\":{\"s\":{\"transitions\":[{\"automatic\":true,\"commands\":[{\"type\":\"sprite.ribbon.clear\",\"args\":{\"id\":\"ribbon.0\"},\"await\":false}],\"end\":\"complete\"}]}}}]}";
            var world = new XenoWorld(); XenoFieldState state; var programs = new FlowProgram<XenoWorld, XenoPresentation>[4];
            using (var source = JsonDocument.Parse(program))
            {
                var bindings = new XenoSceneBindings(source.RootElement, field, audio, static (_, _) => null);
                for (int slot = 0; slot < programs.Length; slot++) programs[slot] = FlowProgram<XenoWorld, XenoPresentation>.Compile(source.RootElement.GetProperty("catalog")[slot], bindings);
                bindings.Seal(); _events = new(world, programs, this, bindings.ClockObservers); state = bindings.Field; state.Events = _events;
            }
            void Run(int slot) { _events.Start(slot); _events.Drain(); }
            Run(0); field.AdvancePresentation();
            if (_lastCommand != Error.Ok || !field.HasSpriteRibbon("ribbon.0")) throw new Exception("The installed ribbon did not start: " + _lastCommand);
            var (front, behind) = field.SpriteRibbonSegments("ribbon.0");
            if (front != 8 || behind != 8) throw new Exception($"Live layer bytes 0/1 must draw 8 segments in front and 8 behind: {front}/{behind}.");
            Run(1); field.AdvancePresentation(); (front, behind) = field.SpriteRibbonSegments("ribbon.0");
            if (front != 0 || behind != 16) throw new Exception("A literal layer change did not move the first eight segments behind.");
            Run(2); if (_lastCommand != Error.InvalidParameter) throw new Exception("A layer beyond the installed bytes was accepted.");
            Run(3); field.AdvancePresentation();
            if (field.HasSpriteRibbon("ribbon.0") || field.SpriteRibbonSegments("ribbon.0") != (0, 0)) throw new Exception("The ribbon release left a drawing.");
            GD.Print("XENO_SPRITE_RIBBON_PASS engine_contract=1 width_byte_bound=1 live_layers=1 literal_layer=1 invalid_layer_rejected=1 release=1");
            GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GD.Print("XENO_SPRITE_RIBBON_FAIL " + error.Message); GetTree().Quit(1); }
    }
}
