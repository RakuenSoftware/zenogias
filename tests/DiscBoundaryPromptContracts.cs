// SPDX-License-Identifier: AGPL-3.0-only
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
            var original = _loop.CardFile(0)!;
            bool reused = _loop.Occupied(1);
            await Capture("earned-disc1");
            RequestSaveFixture();
            await Until(() => _loop.SavePromptOpen, 120);
            await Capture("save-question");
            var explicitSave = await SaveToBoundary(new DiscSavePlayer(1, 2));
            Require(explicitSave.SavedSlot == 1 && explicitSave.SavedDiscNumber == 2, "explicit slot2 save");
            await Frames(8);
            await Capture("seamless-disc2");
            Require(_loop.DiscNumber == 2 && !_loop.DiscMenuOpen, "the save prompt hands over to Disc2 without an insertion prompt");
            // Return through the normal title and load the unchanged earned Disc1 card; its word requests Disc1.
            _loop.ReturnToTitle();
            await ContinueDisc1();
            Require(_loop.DiscNumber == 1 && _loop.Campaign!.Variables.Read(0, false) == 7, "Disc1 Continue after the switch");
            await Capture("returned-disc1");
            RequestSaveFixture();
            var freeSave = await SaveToBoundary(new DiscSavePlayer(untilDiscChange: 2));
            Require(freeSave.SavedSlot == 2 && freeSave.SavedDiscNumber == 2, "first free slot3 save");
            Require(original.AsSpan().SequenceEqual(_loop.CardFile(0)), "earned first slot preserved");
            await Frames(8);
            await Capture("first-free-seamless-disc2");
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
            GD.Print($"XENO_DISC_BOUNDARY_PROMPT_PASS disc1_new_game=1 earned_disc1_continue=2 original_feda_fixture=2 saved_disc2=2 explicit_reuse={(reused ? 1 : 0)} first_free=1 earned_slot_preserved=1 neutral_boundary_frames=16 seamless_switches={_loop.DiscSwitches} insertion_prompts=0 chronological_endpoint=0");
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("XENO_DISC_BOUNDARY_PROMPT_FAIL " + error); }
        GetTree().Quit(code);
    }
    private void RequestSaveFixture()
    {
        var view = _loop.DiscField!;
        // Original feDA bytes, executed in a separate interpreter sharing only the existing menu host.
        var bytes = new byte[FieldScript.EntryTable + 64 + 4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(FieldScript.ActorCountOffset), 1);
        bytes[^3] = 0xfe; bytes[^2] = 0xda;
        var fixture = new FieldInterpreter(new FieldScript(bytes), view.Interpreter.Variables, view.Host);
        fixture.Select(0); fixture.Entity.Pc = 1; fixture.Step();
        Require(view.State.Menus.Request == FieldMenus.SavePrompt && view.State.Menus.Parameter == 1, "original feDA request");
    }
    private async Task<DiscSavePlayer> SaveToBoundary(DiscSavePlayer player)
    {
        for (int frame = 0; frame < 240 && !player.StopAtBoundary; frame++)
        {
            string? action = player.Step(_loop);
            Require(player.Decision == "", player.Decision);
            if (action != null) Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
            await Frame();
            if (action != null) Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        }
        Require(player.StopAtBoundary && _loop.DiscNumber == 2, "the saved boundary switches to Disc2 without a prompt");
        for (int frame = 0; frame < 8; frame++)
        {
            Require(player.Step(_loop) == null, "boundary remains neutral"); await Frame();
            Require(_loop.DiscNumber == 2, "the switch is not undone");
        }
        GD.Print("DISC_BOUNDARY player=" + player.Description);
        return player;
    }
    private async Task ContinueDisc1()
    {
        if (!_loop.DiscLoadScreenOpen && _loop.FieldId != TitleLoop.TitleField) _loop.ReturnToTitle();
        int screen = 0;
        for (int frame = 0; frame < 2600; frame++)
        {
            if (frame % 300 == 0) GD.Print($"DISC_BOUNDARY continue frame={frame} field={_loop.FieldId} paused={_loop.Paused}/{GetTree().Paused} menu={_loop.DiscMenuOpen} load={_loop.DiscLoadScreenOpen} disc={_loop.DiscNumber} switches={_loop.DiscSwitches} control={_loop.DiscField?.Host?.PlayerControlTicked}");
            if (_loop.DiscLoadScreenOpen)
            {
                screen++;
                if (screen == 20 || screen == 40) await Tap("ui_accept");
            }
            else if (!_loop.Paused && !GetTree().Paused && !_loop.DiscMenuOpen && _loop.FieldId == 5 && _loop.DiscField?.Interpreter != null && _loop.DiscField.Host.PlayerControlTicked)
                return;
            else if (screen == 0 && frame % 16 == 0) await Tap(_loop.Boot != null ? "field_start" : "ui_accept");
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
