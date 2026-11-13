using Godot;
using System;
using System.IO;
using System.Linq;
using System.Buffers.Binary;
using System.Threading.Tasks;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>Earned Disc1 Continue plus an explicitly isolated original feDA dispatch fixture.
/// No late-story reachability claim: the fixture requests only the menu, never alters the live script or campaign.</summary>
public partial class DiscBoundaryPromptContracts : Node
{
    private TitleLoop _loop = null!;
    private string _output = "";
    public override async void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            _loop = GetNode<TitleLoop>("/root/TitleLoop");
            _loop.Paused = true; _loop.SetPhysicsProcess(false);
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--save-root=")) _loop.SaveRoot = arg[12..];
                if (arg.StartsWith("--output=")) _output = arg[9..];
            }
            Require(_output != "" && !_loop.SaveRoot.StartsWith("user:"), "isolated paths required");
            GetNode<XenogearsAssets>("/root/XenogearsAssets").ReloadAssets();
            await ContinueDisc1();
            Require(_loop.DiscNumber == 1 && _loop.Campaign!.Variables.Read(0, false) == 7, "earned Disc1 Continue");
            await Capture("earned-disc1");
            var view = _loop.DiscField!;
            // Original feDA bytes, executed in a separate interpreter sharing only the existing menu host.
            var bytes = new byte[FieldScript.EntryTable + 64 + 4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(FieldScript.ActorCountOffset), 1);
            bytes[^3] = 0xfe; bytes[^2] = 0xda;
            var fixture = new FieldInterpreter(new FieldScript(bytes), view.Interpreter.Variables, view.Host);
            fixture.Select(0); fixture.Entity.Pc = 1; fixture.Step();
            Require(view.State.Menus.Request == FieldMenus.SavePrompt && view.State.Menus.Parameter == 1, "original feDA request");
            await Until(() => _loop.SavePromptOpen, 120);
            await Capture("save-question");
            await Tap("ui_accept"); await Frames(8);
            await Tap("ui_down"); await Tap("ui_accept");
            await Until(() => _loop.DiscChangeOpen, 120);
            Require(_loop.RequiredDisc == 2 && _loop.DiscNumber == 1 && _loop.DiscMenuOpen, "save waits for Disc2");
            string saved = Path.Combine(_loop.SaveRoot, "BASLUS-006641");
            var card = File.ReadAllBytes(saved);
            // Card data+e4c maps record+1648; DiscWord is record+19d4.
            Require(BinaryPrimitives.ReadUInt16LittleEndian(card.AsSpan(0x100 + 0xe4c + 0x19d4 - 0x1648)) == 1, "forced Disc2 card");
            await Capture("insert-disc2"); await Tap("ui_accept"); await Frames(8);
            Require(_loop.DiscNumber == 2 && !_loop.DiscMenuOpen && !_loop.DiscChangeOpen, "insertion resumes field");
            // Return through the normal title and load the unchanged earned Disc1 card; its word requests Disc1.
            _loop.ReturnToTitle();
            await ContinueDisc1();
            Require(_loop.DiscNumber == 1 && _loop.Campaign!.Variables.Read(0, false) == 7, "Disc1 Continue after insertion");
            await Capture("returned-disc1");
            _loop.ReturnToTitle();
            for (int frame = 0; frame < 800 && !_loop.DiscLoadScreenOpen; frame++)
            {
                if (frame % 16 == 0) await Tap("ui_accept");
                await Frame();
            }
            Require(_loop.DiscLoadScreenOpen, "New Game load screen");
            await Tap("ui_up"); await Tap("ui_accept");
            for (int frame = 0; frame < 1600 && !(_loop.FieldId == 4 && _loop.DiscField?.Interpreter != null); frame++)
            {
                if (frame % 16 == 0) await Tap("ui_accept");
                await Frame();
            }
            Require(_loop.DiscNumber == 1 && _loop.FieldId == 4 && _loop.DiscField?.Interpreter != null, "Disc1 New Game startup");
            await Capture("disc1-new-game");
            GD.Print("XENO_DISC_BOUNDARY_PROMPT_PASS disc1_new_game=1 earned_disc1_continue=2 original_feda_fixture=1 saved_disc2=1 insertion2=1 return_insertion1=1 chronological_endpoint=0");
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("XENO_DISC_BOUNDARY_PROMPT_FAIL " + error); }
        GetTree().Quit(code);
    }
    private async Task ContinueDisc1()
    {
        if (!_loop.DiscLoadScreenOpen && _loop.FieldId != TitleLoop.TitleField) _loop.ReturnToTitle();
        int screen = 0;
        for (int frame = 0; frame < 2600; frame++)
        {
            if (_loop.DiscChangeOpen)
            {
                Require(_loop.RequiredDisc == 1, "Continue requests its card's disc");
                await Capture("insert-disc1"); await Tap("ui_accept");
            }
            else if (_loop.DiscLoadScreenOpen)
            {
                screen++;
                if (screen == 20 || screen == 40) await Tap("ui_accept");
            }
            else if (_loop.FieldId == 5 && _loop.DiscField?.Interpreter != null && _loop.DiscField.Host.PlayerControlTicked)
                return;
            else if (frame % 16 == 0) await Tap(_loop.Boot != null ? "field_start" : "ui_accept");
            await Frame();
        }
        throw new Exception("Continue did not reach earned field5.");
    }
    private async Task Until(Func<bool> ready, int limit)
    {
        for (int frame = 0; frame < limit && !ready(); frame++) await Frame();
        Require(ready(), "timed out waiting for UI");
    }
    private async Task Frames(int count) { for (int n = 0; n < count; n++) await Frame(); }
    private async Task Frame()
    {
        if (!GetTree().Paused) _loop._PhysicsProcess(1.0 / 60);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (_loop.Failure != "") throw new Exception(_loop.Failure);
    }
    private async Task Tap(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true }); await Frames(2);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false }); await Frames(3);
    }
    private async Task Capture(string label)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = Path.Combine(_output, label + ".png"); GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print("DISC_BOUNDARY capture=" + path);
    }
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
}
