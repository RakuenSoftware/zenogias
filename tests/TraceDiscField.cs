// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.IO;

namespace Xeno.Tests;

/// <summary>
/// Diagnostic (not a validator): a disc field from New Game's campaign, stepped one field frame (DiscFieldView.Tick)
/// at a time with a scripted pad, logging each actor's running slot and PC whenever they change, in the format of the retail
/// trace (field-frame oracle with a hook at 800a2258): "f&lt;frame&gt; a&lt;actor&gt; s&lt;slot&gt; &lt;pc&gt;".
/// Args: --field=N [--entry=E] [--frames=K] [--confirm=P] (circle held for P frames, released for P) --out=&lt;file&gt;
/// [--pad=HEX@K,...] (a held word from frame K on). Every 30 frames (and each frame of --detail=A-B) a "p" line gives each
/// actor's position, +0 / +4 flags and radius; a "w" line each change of the four dialogue window records (owner / anchor /
/// closing / state / age / text stopped / text flags / choice). Diagnostic state, never used by a validator: --set=VAR:VALUE
/// (hex, before the startup scripts) and --place=ACTOR,X,Z@K (8009e574 placement at frame K).
/// </summary>
public partial class TraceDiscField : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int field = 221, entry = 0, frames = 600, period = 0, code = 1; string output = "";
        var pads = new System.Collections.Generic.List<(int Word, int From)>();
        // Diagnostic state (never a validator's): --set=VAR:VALUE before the startup scripts, --place=ACTOR,X,Z@FRAME.
        var sets = new System.Collections.Generic.List<(int Variable, int Value)>(); var places = new System.Collections.Generic.List<(int Actor, int X, int Z, int Frame)>();
        int detailFrom = -1, detailTo = -1;
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--field=", StringComparison.Ordinal)) field = int.Parse(arg[8..]);
            else if (arg.StartsWith("--entry=", StringComparison.Ordinal)) entry = int.Parse(arg[8..]);
            else if (arg.StartsWith("--frames=", StringComparison.Ordinal)) frames = int.Parse(arg[9..]);
            else if (arg.StartsWith("--confirm=", StringComparison.Ordinal)) period = int.Parse(arg[10..]);
            else if (arg.StartsWith("--out=", StringComparison.Ordinal)) output = arg[6..];
            else if (arg.StartsWith("--set=", StringComparison.Ordinal)) { var parts = arg[6..].Split(':'); sets.Add((Convert.ToInt32(parts[0], 16), Convert.ToInt32(parts[1], 16))); }
            else if (arg.StartsWith("--place=", StringComparison.Ordinal)) { var at = arg[8..].Split('@'); var parts = at[0].Split(','); places.Add((int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(at[1]))); }
            else if (arg.StartsWith("--detail=", StringComparison.Ordinal)) { var parts = arg[9..].Split('-'); detailFrom = int.Parse(parts[0]); detailTo = int.Parse(parts[1]); }
            else if (arg.StartsWith("--pad=", StringComparison.Ordinal))
                foreach (string item in arg[6..].Split(',')) { var parts = item.Split('@'); pads.Add((Convert.ToInt32(parts[0], 16), int.Parse(parts[1]))); }
        }
        Xeno.Field.FieldInterpreter? traced = null; int tracedFrame = 0;
        try
        {

            var loop = GetNode<TitleLoop>("/root/TitleLoop"); loop.SetPhysicsProcess(false);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); assets.ReloadAssets(); if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            bool prepared = false;
            if (sets.Count > 0) DiscFieldView.InterpreterCreated = vm => { if (prepared) return; prepared = true; foreach (var (variable, value) in sets) vm.Set(variable, value); };
            loop.Campaign = null; loop.ChangeField(field, entry);
            for (int wait = 0; wait < 2000 && !IsInstanceValid(loop.DiscField) && loop.Failure == ""; wait++) { loop._PhysicsProcess(1.0 / 60); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            if (!IsInstanceValid(loop.DiscField)) throw new InvalidOperationException("The field did not start: " + loop.Failure);
            loop.Paused = true;
            var view = loop.DiscField!; var vm = view.Interpreter; traced = vm;
            using var log = new StreamWriter(output);
            var last = new (int Slot, int Pc)[vm.Entities.Length];
            for (int actor = 0; actor < last.Length; actor++) last[actor] = (-1, -1);
            string lastWindows = "", lastPortraits = "", left = "";
            for (int frame = 1; frame <= frames && loop.Failure == ""; frame++)
            {
                int pad = period > 0 && (frame / period) % 2 == 0 ? 0x20 : 0;
                foreach (var (word, from) in pads) if (frame >= from) pad = word;
                foreach (var (actor, x, z, at) in places)
                    if (at == frame) view.Host.PlaceActor(actor, x, z);
                tracedFrame = frame; view.Tick(pad);
                // The field left (a field change, the world map, a battle): the rest of the trace would tick a retired view.
                if (loop.DiscMenuOpen) { left = $"frame {frame} to menu request {view.State.Menus.Request:x2}"; log.WriteLine($"f{frame} left {left}"); break; }
                if (loop.FieldChange != null || !IsInstanceValid(loop.DiscField) || loop.DiscField != view)
                {
                    var d = view.State.Transition.Destination; left = $"frame {frame} to {(loop.FieldChange != null ? $"{d.Field & 0x3fff}.{d.Entry}" : "a battle or the world map")}";
                    log.WriteLine($"f{frame} left {left}"); break;
                }
                for (int actor = 0; actor < last.Length; actor++)
                {
                    var entity = vm.Entities[actor]; var now = (entity.CurrentSlot, (int)entity.Pc);
                    if (last[actor] != now) { last[actor] = now; log.WriteLine($"f{frame} a{actor} s{entity.CurrentSlot} {entity.Pc:x4}"); }
                }
                if (frame % 30 == 0 || frame >= detailFrom && frame <= detailTo)
                    log.WriteLine($"f{frame} c eye={view.Host.Camera.EyeDrawn.Integer} target={view.Host.Camera.TargetDrawn.Integer} distance={view.Host.Camera.Projection} heading={view.Host.Camera.Heading:x} goal={view.Host.Camera.HeadingGoal:x} pitch={view.Host.Camera.Pitch} view={view.Host.Camera.ViewHeading & 0xffff:x} drawnview={view.Host.Camera.DrawnViewHeading & 0xffff:x} mode={view.Host.Camera.Mode}");
                if (frame % 30 == 0 || frame >= detailFrom && frame <= detailTo)
                    log.WriteLine($"f{frame} p " + string.Join(' ', System.Linq.Enumerable.Select(System.Linq.Enumerable.Range(0, last.Length), a => { var at = view.Host.ActorPosition(a); return $"{a}:{at.X >> 16},{at.Y >> 16},{at.Z >> 16}:{vm.Entities[a].Flags0:x}:{vm.Entities[a].Flags4:x}:{view.Host.Actor(a).Radius}"; })));
                string windows = string.Join(' ', System.Linq.Enumerable.Select(view.Host.DialogueWindows.Windows, w => $"{w.Owner}/{w.Actor}/{w.Closing}/{w.State}/{w.Age}/{w.Text.Stopped}/{w.Text.Flags:x}/{w.Choice}"));
                if (windows != lastWindows) { lastWindows = windows; log.WriteLine($"f{frame} w {windows} dialogues={view.Field.Dialogues.Count}"); }
                if (frame >= detailFrom && frame <= detailTo && view.Host.Drawings is { } drawings)
                {
                    int lift = -2 * ((short)view.Host.Camera.Pitch / 3);
                    for (int actor = 0; actor < last.Length; actor++)
                        if (drawings.IsSprite(actor) && (vm.Entities[actor].Flags4 & 0x2000) == 0)
                        {
                            var (sx, sy) = view.Host.ActorScreenPoint(actor, lift);
                            var at = view.Host.ActorPosition(actor);
                            log.WriteLine($"f{frame} s a{actor} x={sx} y={sy} t={at.X >> 16},{at.Y >> 16},{at.Z >> 16} lift={lift}");
                        }
                }
                if (frame >= detailFrom && frame <= detailTo)
                    log.WriteLine($"f{frame} t pressed={view.Host.PressedButtons:x} held={view.Host.PlayerControlHeld} suspended={view.Host.PartyActorsSuspended} controlled={view.Host.ControlledActor} slots7={string.Join(',', System.Linq.Enumerable.Select(vm.Entities[7].Slots, x => $"{(x.IsFree ? "f" : "u")}{(x.Reserved ? "r" : "")}"))}");
                var por = view.Host.DialogueWindows.Portraits;
                string portraits = $"{string.Join(',', por.Ids)} {string.Join(',', por.States)} {string.Join(',', por.Seconds)} cursor {por.Cursor}";
                if (portraits != lastPortraits) { lastPortraits = portraits; log.WriteLine($"f{frame} portraits {portraits}"); }
                if (frame % 60 == 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            GD.Print($"TRACE_DISC_FIELD field={field} frames={frames} control={view.Host.PlayerControlTicked} left={left} failure={loop.Failure.Split('\n')[0]}");
            code = 0;
        }
        catch (Exception error)
        {
            string at = traced is { } t ? $" (frame {tracedFrame}, actor {t.Actor}, pc {t.Entity.Pc:x4})" : "";
            GD.PrintErr("TRACE_DISC_FIELD error" + at + " " + error);
        }
        GetTree().Quit(code);
    }
}
