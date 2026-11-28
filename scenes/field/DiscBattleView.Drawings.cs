// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Field;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// The effect tasks' flat primitives and the arena state the effect interpreter keeps, on screen. The kernel draws each
/// task with its drawing type's routine (table 8004fd40 by +40 bits 13..16, installed by 80025224) or the routine a
/// sub-opcode put in its kernel task (+1c); the flat ones put GPU primitives at screen points RotTransPers (8004a64c) gives
/// through the frame's view 8004fbb8 (the camera's view, the scene shake in its translation), or through the identity
/// 800c3574 for a camera-space task (+3c bit 24). They are filed at their order-table entries with the module drawings
/// (<see cref="PresentFlat"/>), as screen polygons in the 320x224 frame:
/// <list type="bullet">
/// <item>type 8, 8002541c: while +34 is 0 a TILE_1 (code +2b = 68h) at the place, colour +28..+2a, then a DR_TPAGE whose
/// semi-transparency rate is +3c bits 5..6;</item>
/// <item>type 9, 80025544: while +34 is 0 a TILE (code 60h) centred on the place, its side the screen distance of the place
/// and the place moved by +36 along x (at least 1), the same colour and rate;</item>
/// <item>800b5df4 (sub 05): while +34 is 0 a LINE_F2 from the place to the place minus the velocity &gt;&gt; (+36 + 8), and
/// 800b6004 (sub 1e): a LINE_F2 from the place to the parent's (+70); the rate ((+3c &gt;&gt; 5) &amp; 7) - 1 when those
/// bits are set.</item>
/// </list>
/// A primitive is semi-transparent when its code has bit 1 (+2b bit 1): rate 0 averages, 1 adds, 2 subtracts, 3 adds a
/// quarter. The arena: 800c372c (subs 12 / 14) leaves the arena drawing 800a4654 out of the camera's frame (800bba50) and the
/// draw environments clear to the saved/black backdrop; the arena tint task (f9 3a) hands its level to lighting slot 0, which
/// 800a6884 applies to the arena's colours: t + (c - t) * (20h - level) / 20h with t by the slot's mode +3aad (0: c, 1: c/2,
/// 2: c/4, 3: the mean of r, g, b, 4: black) plus the slot's signed offsets &lt;&lt; 3.
/// </summary>
public partial class DiscBattleView
{
    /// <summary>Flat primitives drawn in the last frame (diagnostics, captures).</summary>
    public int PrimitivesDrawn { get; private set; }
    /// <summary>Arena objects (ids) and the backdrop the arena was loaded with.</summary>
    private readonly List<string> _arenaObjects = new();
    private bool _arenaShownHidden;
    private Color _arenaClear = Colors.Black;
    private bool _tintPrepared;
    private (GeometryTintTarget Target, int Weight, GeometryTintOffset? Offset) _shownTint = (GeometryTintTarget.Own, 0, null);
    private readonly HashSet<string> _reportedDrawings = new();

    private void Report(string key, string message) { if (_reportedDrawings.Add(key)) GD.Print($"XENO_BATTLE_FX undrawn {message}"); }

    /// <summary>The arena as loaded: its object actors (hidden while 800c372c is set) and the scene's clear colour.</summary>
    private void PrepareArenaDrawing(BattleArenaData arena)
    {
        foreach (var o in arena.Objects) _arenaObjects.Add(o.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _arenaClear = Field.FieldEnvironment != null ? Field.ScreenBackground : Colors.Black;
    }

    /// <summary>The frame's view matrix 8004fbb8: the camera's view with the scene shake (800c354c) in its translation.</summary>
    private GteMatrix FrameView()
    {
        var v = Camera.View(); var s = Camera.ShakeOffset;
        return v with { TX = v.TX + s.X, TY = v.TY + s.Y, TZ = v.TZ + s.Z };
    }

    private static readonly GteMatrix CameraSpace = new(0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000, 0, 0, 0);

    private (int X, int Y) Screen(in GteMatrix view, int x, int y, int z) => FieldProjection.RotTransPers(view, (x, y, z), BattleCamera.ScreenDistance, Camera.GeomOffsetX, Camera.GeomOffsetY);

    /// <summary>The colour and semi-transparency of a flat primitive: colour +28..+2a, code +2b (bit 1 semi-transparent),
    /// <paramref name="rate"/> the DR_TPAGE's rate (-1: none was set).</summary>
    private static (Color Tint, CanvasItemMaterial.BlendModeEnum Blend) FlatLook(BattleEffectTask task, int rate)
    {
        float r = task.U8(0x28) / 255f, g = task.U8(0x29) / 255f, b = task.U8(0x2a) / 255f;
        if ((task.U8(0x2b) & 2) == 0) return (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Mix);
        return rate switch
        {
            1 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Add),
            2 => (new Color(r, g, b, 1), CanvasItemMaterial.BlendModeEnum.Sub),
            3 => (new Color(r * .25f, g * .25f, b * .25f, 1), CanvasItemMaterial.BlendModeEnum.Add),
            _ => (new Color(r, g, b, .5f), CanvasItemMaterial.BlendModeEnum.Mix),
        };
    }

    /// <summary>Once per battle frame after the playback: the models, the drawings (flat primitives and module drawings, at
    /// their order-table entries), then the arena.</summary>
    private void PresentDrawings()
    {
        PresentModels();
        PresentModuleDrawings();
        PresentArena();
    }

    /// <summary>A task's flat primitive (types 8 / 9, the lines 800b5df4 / 800b6004) at its order-table entry; false when the
    /// task has none. Each files its packet, then its DR_TPAGE, at <see cref="BattleCamera.FlatEntry"/> of the place: no
    /// depth bias and no range gate (8002541c..800254e0, 80025544..800256a8, 800b5ec0..800b5f3c, 800b60ac..800b6128).</summary>
    private bool PresentFlat(BattleEffectTask task, in GteMatrix frame)
    {
        if (task.Frame != 0) return false;
        int type = (int)((task.U32(0x40) >> 13) & 0xf);
        switch (task.DrawRoutine)
        {
            case 0x800b5df4:
            {
                // 800b5e60..800b5e94: the task's matrix (camera space 800c3574 with +3c bit 24, else the frame's view 8004fbb8)
                // projects both points; the entry is the first one's.
                var view = (task.U32(0x3c) & 0x01000000u) != 0 ? CameraSpace : frame;
                int shift = task.U16(0x36) + 8;
                var from = Screen(view, task.S16(2), task.S16(6), task.S16(0xa));
                var to = Screen(view, (short)(task.S16(2) - (task.S32(0xc) >> shift)), (short)(task.S16(6) - (task.S32(0x10) >> shift)), (short)(task.S16(0xa) - (task.S32(0x14) >> shift)));
                int bits = task.U8(0x3c) >> 5;
                AddLine(FlatEntry(task, view), from, to, FlatLook(task, bits == 0 ? -1 : (bits - 1) & 3));
                return true;
            }
            case 0x800b6004:
            {
                var parent = task.Parent ?? throw new InvalidOperationException($"Battle effect task {task.Name} draws a line to its parent (800b6004) and has none.");
                var from = Screen(frame, task.S16(2), task.S16(6), task.S16(0xa));
                var to = Screen(frame, parent.S16(2), parent.S16(6), parent.S16(0xa));
                int bits = task.U8(0x3c) >> 5;
                AddLine(FlatEntry(task, frame), from, to, FlatLook(task, bits == 0 ? -1 : (bits - 1) & 3));
                return true;
            }
            case 0: break;
            default: return false;
        }
        if (type == 8)
        {
            var at = Screen(frame, task.S16(2), task.S16(6), task.S16(0xa));
            AddRectangle(FlatEntry(task, frame), at.X, at.Y, 1, 1, FlatLook(task, (int)(task.U32(0x3c) >> 5) & 3));
            return true;
        }
        if (type == 9)
        {
            // RotTransPers3 (8004a67c) of (place, place + (+36, 0, 0), place): the entry is the third's (the place's).
            var at = Screen(frame, task.S16(2), task.S16(6), task.S16(0xa));
            var edge = Screen(frame, (short)(task.S16(2) + task.U16(0x36)), task.S16(6), task.S16(0xa));
            int side = edge.X - at.X; if (side == 0) side = 1; if (side < 0) side = -side;
            AddRectangle(FlatEntry(task, frame), at.X - side / 2, at.Y - side / 2, side, side, FlatLook(task, (int)(task.U32(0x3c) >> 5) & 3));
            return true;
        }
        return false;
    }

    /// <summary>The entry a flat primitive files at: RotTransPers' otz of the place (SZ3 &gt;&gt; 2) &gt;&gt; [80050100]
    /// (<see cref="BattleCamera.FlatEntry"/>; retail also keeps it in +2e, which no drawing here reads).</summary>
    private static int FlatEntry(BattleEffectTask task, in GteMatrix view) => BattleCamera.FlatEntry(PsxGte.RotTrans(view, task.S16(2), task.S16(6), task.S16(0xa)).Z);

    /// <summary>A TILE / one run of a line: an untextured rectangle of whole pixels at an entry.</summary>
    private void AddRectangle(int entry, int x, int y, int width, int height, (Color Tint, CanvasItemMaterial.BlendModeEnum Blend) look)
        => AddPolygon(entry, null, [new(x, y), new(x + width, y), new(x, y + height), new(x + width, y + height)], WholeUv, Corners(look.Tint), look.Blend);

    /// <summary>A one-pixel LINE_F2 rasterised as runs of pixels along its major axis (both end points drawn), at an entry.</summary>
    private void AddLine(int entry, (int X, int Y) from, (int X, int Y) to, (Color Tint, CanvasItemMaterial.BlendModeEnum Blend) look)
    {
        int dx = to.X - from.X, dy = to.Y - from.Y, steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (steps == 0) { AddRectangle(entry, from.X, from.Y, 1, 1, look); return; }
        bool major = Math.Abs(dx) >= Math.Abs(dy);
        int runStart = 0; int RunKey(int n) => major ? (int)MathF.Round(from.Y + (float)dy * n / steps) : (int)MathF.Round(from.X + (float)dx * n / steps);
        int key = RunKey(0);
        for (int n = 1; n <= steps + 1; n++)
        {
            int next = n <= steps ? RunKey(n) : int.MinValue;
            if (next == key) continue;
            int a = major ? from.X + dx * runStart / steps : from.Y + dy * runStart / steps, b = major ? from.X + dx * (n - 1) / steps : from.Y + dy * (n - 1) / steps;
            int low = Math.Min(a, b), length = Math.Abs(b - a) + 1;
            // Pixels off the 1024-wide drawing range are clipped by the GPU; the runs outside the frame show nothing.
            if (major) AddRectangle(entry, low, key, length, 1, look); else AddRectangle(entry, key, low, 1, length, look);
            runStart = n; key = next;
        }
    }

    /// <summary>800c372c and the backdrop (subs 12 / 14), and the arena tint's lighting slot 0 (800a6884).</summary>
    private void PresentArena()
    {
        var vm = Playback.Vm;
        if (vm.ArenaHidden != _arenaShownHidden)
        {
            _arenaShownHidden = vm.ArenaHidden;
            foreach (string id in _arenaObjects) if (Field.Actors.TryGetValue(id, out var node)) node.Visible = !vm.ArenaHidden;
            foreach (var layer in Field.BackgroundLayers) if (layer.View != null) layer.View.Visible = !vm.ArenaHidden && (layer == Field.ActivePanorama || layer == Field.ActiveGradient || layer.Mode == BackgroundMode.Plane);
        }
        // The tint's slot 0 (800a6ae8): mode A, kept weight B = 20h - level, s8 offsets C..E. Modes 0..3 rewrite the arena's
        // palette words (80025d4c: target own / half / quarter / mean colour plus the offsets in 5-bit levels, read back
        // through the 16-bit word, step floored by GPF, borrows into the next field), mode 4 scales them (80026f44, a word
        // never becomes the transparent 0), and every mode moves the 8-bit background colours (800a6884: the same targets
        // with the offsets << 3, step truncated, clamped to 0..255): the background layers' packets ([800c3ea0] POLY_G4 /
        // POLY_F4, [800c3d50] POLY_F4 / POLY_G4) and the draw environments' clear colours; no light colour. The engine's
        // offset target carries both: texels in 32 packed levels, gradient bands and the clear colour in 8-bit units (unit
        // 255). Textured backdrop layers follow the target.
        var slot = vm.ArenaTint?.Slot ?? default;
        GeometryTintTarget target = GeometryTintTarget.Own; int weight = 0; GeometryTintOffset? offset = null;
        if (vm.ArenaTint != null && slot.Enabled && slot.A <= 4)
        {
            int keep = slot.B;
            if (keep > 32) { Report($"tintkeep{keep}", $"arena_tint mode={slot.A} kept={keep} reason=\"800a6884 extrapolates past the colour (weight above 20h); the engine tint keeps at most 32/32\""); keep = 32; }
            weight = 32 - keep;
            var colourBase = slot.A switch { 0 => GeometryTintBase.Own, 1 => GeometryTintBase.Half, 2 => GeometryTintBase.Quarter, 3 => GeometryTintBase.Mean, _ => GeometryTintBase.Black };
            target = slot.A switch { 4 => GeometryTintTarget.Black, 3 => GeometryTintTarget.Grey, _ => GeometryTintTarget.Own };
            offset = new GeometryTintOffset(colourBase, (sbyte)slot.C << 3, (sbyte)slot.D << 3, (sbyte)slot.E << 3, 255, 255);
        }
        else if (vm.ArenaTint != null && slot.Enabled) Report($"tint{slot.A}", $"arena_tint mode={slot.A} reason=\"800a6ae8 leaves the palette for modes above 4 while 800a6884 moves the colours toward the offsets alone\"");
        // 800a6884 also moves the two draw environments' clear colours (800d2d40 / 800d2d48 = 800c4a39 / 800c8aa9, set by
        // 800b81a0) from the copy the tint saved (BattleClearColour): the scene clears to the colour retail last wrote.
        var clear = ClearColour(vm.Clear);
        if (clear != _shownClear)
        {
            if (Field.SetScreenBackground(clear) != Error.Ok) throw new InvalidOperationException("Cannot set the battle backdrop.");
            _shownClear = clear;
        }
        if ((target, weight, offset) == _shownTint) return;
        // The tint rewrites the arena's texture palettes (80025d4c / 80026f44) and the background layers' and clear colours
        // (800a6884); the arena models' untextured primitives keep their colours.
        if (!_tintPrepared) { if (Field.PrepareGeometryTint(_arenaModelCount, untextured: false) != Error.Ok) throw new InvalidOperationException("Cannot prepare the arena tint."); _tintPrepared = true; }
        if (Field.SetGeometryTintOffset(offset) != Error.Ok) throw new InvalidOperationException($"Cannot set the arena tint target ({offset}).");
        if (Field.SetGeometryTint(weight, 0, target, 32, packedBorrow: true) != Error.Ok) throw new InvalidOperationException($"Cannot tint the arena ({target} {weight}).");
        _shownTint = (target, weight, offset);
    }
    /// <summary>The colour a <see cref="BattleClearColour"/> stands for: the arena's own, an explicit one, or 800a6884's tint of
    /// its source with the slot's mode (0..4: own, half, quarter, mean, black), kept weight and offsets &lt;&lt; 3 (8-bit
    /// units, step truncated, clamped to 0..255).</summary>
    private Color ClearColour(BattleClearColour clear)
    {
        if (clear.Source is not { } source) return clear.IsArena ? _arenaClear : new Color(clear.Red / 255f, clear.Green / 255f, clear.Blue / 255f);
        var colour = ClearColour(source); var slot = clear.Tint;
        if (!slot.Enabled || slot.A > 4) return colour;
        var colourBase = slot.A switch { 0 => GeometryTintBase.Own, 1 => GeometryTintBase.Half, 2 => GeometryTintBase.Quarter, 3 => GeometryTintBase.Mean, _ => GeometryTintBase.Black };
        return GeometryTint.OffsetColor(colour, new GeometryTintOffset(colourBase, (sbyte)slot.C << 3, (sbyte)slot.D << 3, (sbyte)slot.E << 3, 255, 255), Math.Min(32, slot.B));
    }
    private int _arenaModelCount;
    private Color? _shownClear;
}
