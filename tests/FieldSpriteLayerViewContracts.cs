// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Xeno.Tests;

/// <summary>
/// Isolated view contract for the original two-pass swimming draw (80076118). The native allowed-defeat return context
/// is constructed before loading the field; this is not a played defeat or a chronological campaign qualification.
/// </summary>
public partial class FieldSpriteLayerViewContracts : Node
{
    private TitleLoop _loop = null!;
    private DiscFieldView _view = null!;
    private string? _held;
    private int _tick;

    private async Task Step(string? action = null)
    {
        if (_held != action)
        {
            if (_held != null) RouteBattlePlayer.PressInput(_held, false);
            if (action != null) RouteBattlePlayer.PressInput(action, true);
            _held = action;
        }
        _loop._PhysicsProcess(1.0 / 60);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _tick++;
        if (_loop.Failure != "") throw new InvalidOperationException(_loop.Failure);
        // The original return scene may open its ordinary menu; decline through its normal pad input.
        if (_loop.MainMenu.IsOpen && action == null) RouteBattlePlayer.PressInput("ui_cancel", _tick % 12 < 4);
        if (_loop.DiscBattleRequest != null || GodotObject.IsInstanceValid(_loop.DiscBattle))
            throw new InvalidOperationException("Unexpected battle in the bounded drawing contract.");
    }

    private bool HasBothLayers()
    {
        if (_view.Host.Actor(4).Animation is not (0xffde or 0xffdf)) return false;
        var packets = _view.Host.SpritePacketsDrawn.Where(p => p.Actor == 4).ToArray();
        return packets.Any(p => p.Packet.Subgroup == 3) && packets.Any(p => p.Packet.Subgroup == 4);
    }

    private void CheckLayers()
    {
        var actor = _view.Host.Actor(4);
        var packets = _view.Host.SpritePacketsDrawn.Where(p => p.Actor == 4).ToArray();
        foreach (var draw in packets)
        {
            if (draw.Packet.Subgroup is not (3 or 4)) throw new InvalidOperationException("A hidden subgroup was drawn.");
            int colour = draw.Packet.Subgroup == 4 ? 0 : 3;
            uint expected = (uint)(actor.Colours[colour] | actor.Colours[colour + 1] << 8 | actor.Colours[colour + 2] << 16);
            if ((draw.Packet.Colour & 0xffffff) != expected) throw new InvalidOperationException("A native layer tint differs.");
            GD.Print($"FIELD_SPRITE_LAYER_PACKET entry={draw.Entry} group={draw.Packet.Subgroup} colour={draw.Packet.Colour:x8}");
        }
        int upper = packets.Where(p => p.Packet.Subgroup == 4).Select(p => p.Entry).Distinct().Single();
        int lower = packets.Where(p => p.Packet.Subgroup == 3).Select(p => p.Entry).Distinct().Single();
        if (upper == lower) throw new InvalidOperationException("The two layer depths collapsed.");
        GD.Print($"FIELD_SPRITE_LAYER_OBSERVED tick={_tick} animation={actor.Animation:x4} upper={upper} lower={lower}");
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int status = 1;
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            string card = args.Single(a => a.StartsWith("--world-card="))[13..];
            string output = args.Single(a => a.StartsWith("--output="))[9..];
            byte[] before = File.ReadAllBytes(card);
            _loop = GetNode<TitleLoop>("/root/TitleLoop");
            _loop.SetPhysicsProcess(false);
            _loop.Campaign = TitleLoop.ReadCard(before, DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1));
            // Source130 entry0's allowed-defeat branch. These are explicit fixture inputs, never a live route mutation.
            _loop.Campaign.LeaveParty(0);
            _loop.Campaign.LeaveParty(2);
            _loop.Campaign.JoinParty(3);
            _loop.Campaign.Variables.Write(0, 70);
            _loop.Campaign.Variables.Write(0xae, 1);
            _loop.Campaign.ResultByte = 3;
            _loop.Campaign.Variables.Write(0x84, _loop.Campaign.Variables.Read(0x84, false) | 0x2000);
            _loop.Campaign.Variables.Write(0x88, _loop.Campaign.Variables.Read(0x88, false) & ~2);
            _loop.ChangeField(130, 0);
            for (int frame = 0; frame < 1200 && (!GodotObject.IsInstanceValid(_loop.DiscField) || _loop.DiscField!.Host.SceneData == null); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _view = _loop.DiscField ?? throw new InvalidOperationException("Field130 did not load.");
            for (int frame = 0; frame < 600; frame++) await Step();

            // Only the initial ordinary walk is needed to enter the original swimming animation; no full connector tour.
            var ways = new Dictionary<string, (double X, double Z)>();
            for (int frame = 0; frame < 240 && !HasBothLayers(); frame++)
            {
                var host = _view.Host;
                var position = host.ActorPosition(host.ControlledActor);
                var aim = ValidateDiscOpening.NavigateAim(host.Walkmesh, host, _view.Interpreter, position, 53, 7279, -1, out _);
                double dx = (aim?.X ?? 53) - position.X / 65536.0;
                double dz = (aim?.Z ?? 7279) - position.Z / 65536.0;
                ValidateDiscOpening.CameraWays(_view, ways);
                string action = ways.OrderByDescending(w => (w.Value.X * dx + w.Value.Z * dz) /
                    Math.Sqrt(w.Value.X * w.Value.X + w.Value.Z * w.Value.Z)).First().Key;
                await Step(action);
            }
            if (!HasBothLayers()) throw new InvalidOperationException("No two-layer swimming frame within the initial walk.");
            CheckLayers();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using (var image = GetViewport().GetTexture().GetImage())
                if (image.SavePng(output + "-swim.png") != Error.Ok) throw new InvalidOperationException("Cannot save the layer capture.");
            if (!before.SequenceEqual(File.ReadAllBytes(card))) throw new InvalidOperationException("The source card changed.");
            GD.Print("FIELD_SPRITE_LAYER_CONTRACTS_PASS groups=2 tints=2 depths=2 source_card_unchanged=1 constructed_analysis_only=1");
            status = 0;
        }
        catch (Exception error) { GD.PrintErr("FIELD_SPRITE_LAYER_ERROR " + error); }
        finally
        {
            if (_held != null) RouteBattlePlayer.PressInput(_held, false);
            RouteBattlePlayer.PressInput("ui_cancel", false);
        }
        GetTree().Quit(status);
    }
}
