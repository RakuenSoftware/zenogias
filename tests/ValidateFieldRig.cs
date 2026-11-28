// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;

namespace Xeno.Tests;

/// <summary>
/// Field rig sandbox (not a route claim): New Game's campaign, field F loaded at entry 0 on the disc path and run by its own
/// scripts; reports each rig slot (93) and its Gear controller (animation, cursor, a pose checksum of the skeleton) as the
/// one Gear interpreter runs it, and captures the screen. Args: --field=F --ticks=N --capture=PNG.
/// </summary>
public partial class ValidateFieldRig : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1; string capture = "";
        try
        {
            int field = 70, ticks = 300;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
                else if (arg.StartsWith("--ticks=", StringComparison.Ordinal)) ticks = int.Parse(arg[8..]);
                else if (arg.StartsWith("--capture=", StringComparison.Ordinal)) capture = arg[10..];
            }
            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.Paused = true; loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            loop.Campaign = null; loop.ChangeField(field, 0);
            var poses = new System.Collections.Generic.HashSet<long>();
            for (int tick = 0; tick < ticks; tick++)
            {
                if (loop.Failure != "") throw new InvalidOperationException(loop.Failure.Split('\n')[0]);
                loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!IsInstanceValid(loop.DiscField)) continue;
                var host = loop.DiscField!.Host;
                foreach (var (slot, actor, controller) in host.RigSlots)
                {
                    long sum = 0; var s = controller.Skeleton;
                    for (int record = 1; record < s.Count; record++) for (int b = 0x4c; b < 0x68; b++) sum = sum * 31 + s.U8(record, b);
                    poses.Add(sum ^ slot);
                    if (tick % 30 == 0) GD.Print($"FIELD_RIG tick={tick} slot={slot} actor={actor} animation={controller.Animation} cursor=0x{controller.Cursor:x} pose={sum & 0xffffffff:x8}");
                }
            }
            var view = loop.DiscField;
            if (view != null && IsInstanceValid(view))
            {
                var slots = view.Host.RigSlots.ToList();
                GD.Print($"FIELD_RIG_RESULT field={field} slots={slots.Count} instructions={view.Host.GearInstructions} distinct_poses={poses.Count} " + string.Join(' ', slots.Select(r => $"slot{r.Slot}=actor{r.Actor}/anim{r.Controller.Animation}")));
                code = slots.Count > 0 && poses.Count > slots.Count ? 0 : 2;
            }
            if (capture != "") { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(capture); GD.Print("FIELD_RIG capture " + capture); }
        }
        catch (Exception error) { GD.PrintErr("FIELD_RIG error " + error); }
        GetTree().Quit(code);
    }
}
