// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Xeno.Battle;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// Module 3's shatter draw (801fc1a8): the frame's view (8004fbb8) composed with the model's matrix the shatter kept (+38,
/// 8004931c); per fragment the rotation of its angles (+00..+04, 8003f738) with its place's whole part (+12, +16, +1a,
/// 80049d9c) composed after it, and its corner offsets (+34, +3c, +44, and +4c for a quad) projected (8004a67c / 8004a73c)
/// into the fragment's own packet, the TMD primitive it was made from (TMD order); every packet goes to the one OT entry at
/// 8005956c (AddPrim 80043b48), entry 0, the frame's front (<see cref="AddPolygon"/>), the last one added drawn first. Each
/// polygon takes its primitive's texture (page, CLUT and corner coordinates from the battle's VRAM), the colours 800b1720
/// its packet holds (<see cref="BattleShatterDrawing.Colours"/>, <see cref="ShatterLook"/>) and its semi-transparency (the
/// model task's rate, else the page's).
/// </summary>
public partial class DiscBattleView
{
    /// <summary>The shattered TMDs' primitives by bank (by reference) and header offset.</summary>
    private readonly Dictionary<(byte[] Model, int At), TmdPrimitive[]> _shatterPrimitives = new();
    /// <summary>Shatter fragments drawn by the last presentation.</summary>
    public int ShatterFragmentsDrawing { get; private set; }

    /// <summary>One shatter's fragments, filed at entry 0 (the frame's front); the number drawn.</summary>
    private int PresentShatter(BattleShatterDrawing shatter, in GteMatrix frame)
    {
        if (!_shatterPrimitives.TryGetValue((shatter.Model, shatter.ModelAt), out var primitives))
            _shatterPrimitives[(shatter.Model, shatter.ModelAt)] = primitives = PsxTmd.Decode(shatter.Model, shatter.ModelAt)[0].Primitives;
        int bits = (int)((shatter.Source.U32(0x3c) >> 5) & 7), rate = bits == 0 ? -1 : (bits - 1) & 3;
        for (int n = 0; n < shatter.Count; n++)
        {
            var p = primitives[n]; var at = shatter.FragmentMatrix(frame, n); var vectors = shatter.FragmentCorners(n);
            var screen = new Vector2[vectors.Length];
            for (int k = 0; k < vectors.Length; k++) { var c = Screen(at, vectors[k].X, vectors[k].Y, vectors[k].Z); screen[k] = new(c.X, c.Y); }
            // The packet colours of buffer +2c as the model's draws left them (BattleModelPackets: 800b1720, type 15's
            // recolour 800b2aec, type 7's lights 800b1f6c).
            if (shatter.ColoursUnknown) Report("shatter-lights", $"shatter task={shatter.Source.Name} reason=\"a type-7 draw without +40 bit 1 lit the packets with light registers other drawing left; the colours before it are drawn\"");
            if (shatter.BuffersDiffer) Report("shatter-parity", $"shatter task={shatter.Source.Name} reason=\"the two packet buffers hold different colours; buffer +2c is the one the frame parity (800d3b34) left\"");
            var (texture, uv, colours, blend) = ShatterLook(p, shatter.Colours.AsSpan(n * BattleModelPackets.Stride, BattleModelPackets.Stride), screen.Length, rate);
            AddPolygon(0, texture, screen, uv, colours, blend);
        }
        return shatter.Count;
    }

    /// <summary>Checks: each live shatter with the frame's view, the GTE offset and the screen corners its fragments are drawn at.</summary>
    public List<(BattleShatterDrawing Shatter, GteMatrix View, (int X, int Y) Offset, (int X, int Y)[][] Corners)> ShatterProjections()
    {
        var frame = FrameView(); var shown = new List<(BattleShatterDrawing, GteMatrix, (int, int), (int, int)[][])>();
        foreach (var task in Playback.Vm.Tasks)
        {
            if (task.Released || task.ModuleDrawing is not BattleShatterDrawing shatter) continue;
            var corners = new (int X, int Y)[shatter.Count][];
            for (int n = 0; n < shatter.Count; n++) { var at = shatter.FragmentMatrix(frame, n); corners[n] = Array.ConvertAll(shatter.FragmentCorners(n), v => Screen(at, v.X, v.Y, v.Z)); }
            shown.Add((shatter, frame, (Camera.GeomOffsetX, Camera.GeomOffsetY), corners));
        }
        return shown;
    }

    private void ReportShatter(int fragments)
    {
        Rect2? box = null;
        foreach (var (entry, polygon) in _screenPolygons) if (entry == 0) foreach (var c in polygon.Corners) box = box?.Expand(c) ?? new Rect2(c, Vector2.Zero);
        GD.Print($"XENO_BATTLE_SHATTER fragments={fragments} screen={box} frame={Engine.GetProcessFrames()}");
    }

    /// <summary>A shattered TMD primitive's texture, corner u/v, colours and blend.</summary>
    private (Texture2D? Texture, Vector2[] Uv, Color[] Colours, CanvasItemMaterial.BlendModeEnum Blend) ShatterLook(TmdPrimitive p, ReadOnlySpan<byte> packet, int corners, int rate)
    {
        var uv = new Vector2[corners]; var colours = new Color[corners];
        Texture2D? texture = null;
        bool textured = (p.Mode & 4) != 0;
        if (textured)
        {
            int u0 = 0xff, v0 = 0xff, u1 = 0, v1 = 0;
            for (int k = 0; k < corners; k++) { u0 = Math.Min(u0, p.Uv[k * 2]); v0 = Math.Min(v0, p.Uv[k * 2 + 1]); u1 = Math.Max(u1, p.Uv[k * 2]); v1 = Math.Max(v1, p.Uv[k * 2 + 1]); }
            int w = u1 - u0 + 1, h = v1 - v0 + 1;
            texture = PartPicture(u0, v0, w, h, p.TexturePage, p.Clut);
            for (int k = 0; k < corners; k++) uv[k] = new((p.Uv[k * 2] - u0) / (float)w, (p.Uv[k * 2 + 1] - v0) / (float)h);
        }
        // The packet's colours (the shatter draw writes corners only): texel x colour / 128, untextured colour / 255; a raw
        // texture (mode bit 0) ignores them.
        for (int k = 0; k < corners; k++)
        {
            if (textured && (p.Mode & 1) != 0) { colours[k] = Colors.White; continue; }
            int c = k * 3; float scale = textured ? 128f : 255f;
            colours[k] = new(packet[c] / scale, packet[c + 1] / scale, packet[c + 2] / scale, 1);
        }
        var blend = CanvasItemMaterial.BlendModeEnum.Mix;
        if ((p.Mode & 2) != 0)
        {
            int semi = rate >= 0 ? rate : (p.TexturePage >> 5) & 3;
            switch (semi)
            {
                case 1: blend = CanvasItemMaterial.BlendModeEnum.Add; break;
                case 2: blend = CanvasItemMaterial.BlendModeEnum.Sub; break;
                case 3: blend = CanvasItemMaterial.BlendModeEnum.Add; for (int k = 0; k < corners; k++) colours[k] = new(colours[k].R * .25f, colours[k].G * .25f, colours[k].B * .25f, 1); break;
                default: for (int k = 0; k < corners; k++) colours[k].A = .5f; break;
            }
        }
        return (texture, uv, colours, blend);
    }
}
