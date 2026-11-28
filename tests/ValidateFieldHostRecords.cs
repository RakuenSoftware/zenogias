// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using Xeno.Field;

namespace Xeno.Tests;

/// <summary>
/// The disc field host's presentations of the record and value opcodes (XenoFieldHost.Records.cs), on a running disc
/// field: fe 9e's clip (FieldScreen.Clip* into XenoFieldState.Clip* and the scene's ScreenClipMask, clamped to the
/// 320x224 frame, hidden at the full frame), 800a0524's matrix copy (the actor's scene node takes the other's basis;
/// an actor without a scene node is left alone) and fe bf's Battling request (the six bytes into
/// XenoFieldState.Battling; launches / rules the program does not serve and a second bout are refused).
/// Prints FIELD_HOST_RECORDS PASS checks=N or FAIL with the first difference.
/// Args: --disc-root=PATH [--field=N] (default 70).
/// </summary>
public partial class ValidateFieldHostRecords : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1, checks = 0;
        void Check(bool condition, string what) { if (!condition) throw new InvalidOperationException(what); checks++; }
        try
        {
            int field = 70;
            foreach (string arg in OS.GetCmdlineUserArgs())
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
            var loop = GetNode<TitleLoop>("/root/TitleLoop");
            loop.ChangeField(field);
            DiscFieldView? view = null;
            for (int frame = 0; frame < 600 && view == null; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (loop.Failure != "") throw new InvalidOperationException("the field stopped: " + loop.Failure.Split('\n')[0]);
                if (IsInstanceValid(loop.DiscField) && loop.DiscField!.Interpreter is { Started: true }) view = loop.DiscField;
            }
            if (view == null) throw new InvalidOperationException($"field {field} did not start");
            var host = view.Host; var state = view.State; var scene = view.Field;

            // fe 9e: the clip rectangle reaches the field state and the mask.
            ScreenClipMask Mask() => scene.ScreenLayer!.GetChildren().OfType<ScreenClipMask>().Single();
            void Clip(int x, int y, int width, int height) { host.Screen.ClipX = (short)x; host.Screen.ClipY = (short)y; host.Screen.ClipWidth = (short)width; host.Screen.ClipHeight = (short)height; host.ScreenClipChanged(); }
            Clip(16, 24, 288, 176);
            Check(state.ClipX == 16 && state.ClipY == 24 && state.ClipWidth == 288 && state.ClipHeight == 176, $"clip words {state.ClipX},{state.ClipY},{state.ClipWidth},{state.ClipHeight}");
            Check(Mask().Visible && Mask().Source == new Rect2(16, 24, 288, 176), $"clip mask {Mask().Source} visible={Mask().Visible}");
            Clip(-10, 200, 400, 100);
            Check(Mask().Source == new Rect2(0, 200, 320, 24), $"clip mask clamps to the frame: {Mask().Source}");
            Clip(0, 0, 320, 224);
            Check(!Mask().Visible && scene.ScreenLayer!.GetChildren().OfType<ScreenClipMask>().Count() == 1, "the full frame hides the one clip mask");

            // 800a0524: the drawing matrix copy.
            var ids = scene.Actors.Keys.Where(id => int.TryParse(id, out _)).Select(int.Parse).OrderBy(id => id).ToArray();
            Check(ids.Length >= 2, $"field {field} has {ids.Length} scene actors");
            var to = scene.Actors[ids[0].ToString()]; var from = scene.Actors[ids[1].ToString()];
            var basis = new Basis(new Vector3(0.3f, 1, 0.2f).Normalized(), 1.1f).Scaled(new Vector3(1.5f, 0.75f, 2));
            from.Basis = basis; to.Basis = Basis.Identity;
            host.CopyActorMatrix(ids[0], ids[1]);
            Check(to.Basis.IsEqualApprox(basis) && from.Basis.IsEqualApprox(basis), $"matrix copy: actor {ids[0]} basis {to.Basis}, wanted {basis}");
            int absent = ids.Max() + 1; var kept = to.Basis;
            host.CopyActorMatrix(ids[0], absent); host.CopyActorMatrix(absent, ids[0]);
            Check(to.Basis.IsEqualApprox(kept), "a copy from or to an actor without a scene node changes nothing");

            // fe bf: the Battling request bytes (masked to bytes as 8005061c.. are).
            bool Refused(Action action) { try { action(); return false; } catch (InvalidOperationException) { return true; } }
            Check(Refused(() => host.RequestBattling(3, 0, 1, 2, 3, 4)) && state.Battling.Active == null, "launch 3 is refused");
            Check(Refused(() => host.RequestBattling(0, 3, 1, 2, 3, 4)) && state.Battling.Active == null, "rule 3 is refused");
            host.RequestBattling(0x101, 0x202, 0x1ff, 7, 0x103, 9);
            Check(state.Battling.Active == new BattlingRequest((BattlingLaunch)1, (BattlingRule)2, 0xff, 7, 3, 9), $"Battling request {state.Battling.Active}");
            Check(Refused(() => host.RequestBattling(0, 0, 0, 0, 0, 0)), "a second bout is refused");
            GD.Print($"FIELD_HOST_RECORDS PASS field={field} checks={checks}");
            code = 0;
        }
        catch (Exception error) { GD.Print($"FIELD_HOST_RECORDS FAIL checks={checks} {error.Message}"); }
        GetTree().Quit(code);
    }
}
