// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Xeno.Disc;
using Xeno.Field;
using Xeno.Menu;

namespace Xeno.Combat;

/// <summary>One part of a glyph as 80026dcc(table, glyph, parts, x, y) builds it (18h bytes): the place (quad +8 + x, quad
/// +0ah + y), texels (u, v, w, h: bytes of quad +0 / +2 / +4 / +6), the texture page GetTPage(depth, 1, page origin) and the
/// CLUT.</summary>
public readonly record struct HitPart(int X, int Y, int U, int V, int Width, int Height, int Page, int Clut);

/// <summary>The hit display's overlay tables: 800c3752 (a number's first digit's x by digit count) and the matrix 800c3760
/// (its rotation and translation; the draw puts the screen distance in its z).</summary>
public sealed class BattleHitTables
{
    public int[] DigitStart { get; } = new int[7];
    public GteMatrix Screen { get; }
    public BattleHitTables(BattleOverlayTables overlay)
    {
        for (int n = 0; n < DigitStart.Length; n++) DigitStart[n] = overlay.Half(0x800c3752 + (uint)n * 2);
        short H(uint at) => overlay.Half(at);
        Screen = new(H(0x800c3760), H(0x800c3762), H(0x800c3764), H(0x800c3766), H(0x800c3768), H(0x800c376a), H(0x800c376c), H(0x800c376e), H(0x800c3770),
            (int)overlay.Word(0x800c3774), (int)overlay.Word(0x800c3778), (int)overlay.Word(0x800c377c));
    }
}

/// <summary>
/// The hit numbers, the total and its drifting copies drawn as the objects' draw routines draw them into the world's order
/// table entry ([8005956c], the frame's front), newest object first (the draw list 8001c9f8), each packet linked at the
/// entry's head (AddPrim), so the GPU draws the last one linked first:
/// <list type="bullet">
/// <item>800bda1c (a number): the place's integer parts projected through the battle camera 800d30bc (800bd974: RotTransPers,
/// then ((sx - OFX) * 2, (sy - OFY) * 2, H)) as the translation of RotMatrix(+40) composed after 800c3760 (z = H) and scaled
/// by +58 (2000h), so each part lands at the projected point plus its offset; every part (800bd810) a POLY_FT4 of its
/// rectangle's corners (RotTransPers4) with the object's colour word +80.</item>
/// <item>800bdd3c (the total): glyph 81h at (90h, 2ah) on screen (80026ba4: raw, opaque), then the digits through the same
/// matrix with the translation ((a0h - OFX) * 2, (46h - OFY) * 2, H).</item>
/// <item>800be1c4 (a copy): six layers of its digits there, each with the angle z 5 less and the scale 330h less than the
/// one before.</item>
/// </list>
/// The parts are those 800bd3ac / 800bdf1c / 800be330 build with 80026dcc: a Miss glyph 7ch at (-14h, -10h); otherwise for
/// kinds 1 and 3 glyph 80h at (x, -10h) and x + 20h, for kind 10 glyph 7fh and kind 11 glyph 91h at (x, 0), then each digit
/// 72h + d at (x, -10h), 10 apart, x from 800c3752[digits]; the total's and copies' digits at y -8 (a copy's parts a texel
/// narrower and lower).
/// </summary>
public static class BattleHitDrawing
{
    public const int TotalLabel = 0x81, LabelX = 0x90, LabelY = 0x2a, TotalX = 0xa0, TotalY = 0x46;

    /// <summary>80026dcc(table, glyph, parts, x, y): one part per quad of the glyph.</summary>
    public static void Parts(GlyphTable glyphs, int glyph, int x, int y, List<HitPart> parts)
    {
        foreach (var q in glyphs[glyph])
        {
            int pageX = (short)(q.PageX & 0xffc0) + (q.Depth != 0 ? (short)q.U >> 2 : (short)q.U >> 4), pageY = (short)(q.PageY & 0xff00) + (short)q.V;
            parts.Add(new((short)(q.X + x), (short)(q.Y + y), q.U & 0xff, q.V & 0xff, q.Width & 0xff, q.Height & 0xff, MenuPacket.Page(q.Depth, 1, pageX, pageY), MenuPacket.Clut(q.ClutX, q.ClutY)));
        }
    }

    /// <summary>800be6e8(value, out, 5, 0, 0): the value modulo 1000000 (800c37a4[5]), then its decimal digits from the
    /// 100000s (800c37a4[4..0]) without leading zeros, the units always.</summary>
    public static int Digits(int value, Span<int> digits)
    {
        int count = 0; bool started = false; value %= 1000000;
        for (int power = 100000; power >= 10; power /= 10)
        {
            int d = value / power; value %= power;
            if (d != 0) started = true;
            if (started) digits[count++] = d;
        }
        digits[count++] = value; return count;
    }

    /// <summary>A number's parts as 800bd3ac builds them.</summary>
    public static void NumberParts(GlyphTable glyphs, BattleHitTables tables, int kind, int amount, List<HitPart> parts)
    {
        if (kind == 4) { Parts(glyphs, 0x7c, -0x14, -0x10, parts); return; }
        Span<int> digits = stackalloc int[7]; int count = Digits(amount, digits); int x = tables.DigitStart[count];
        switch (kind)
        {
            case 1 or 3: Parts(glyphs, 0x80, x, -0x10, parts); x += 0x20; break;
            case 10: Parts(glyphs, 0x7f, x, 0, parts); break;
            case 11: Parts(glyphs, 0x91, x, 0, parts); break;
        }
        for (int i = 0; i < count; i++, x += 10) Parts(glyphs, 0x72 + digits[i], x, -0x10, parts);
    }

    /// <summary>The total's (800bdf1c) or a copy's (800be330) digits.</summary>
    public static void TotalParts(GlyphTable glyphs, BattleHitTables tables, int value, List<HitPart> parts)
    {
        Span<int> digits = stackalloc int[7]; int count = Digits(value, digits); int x = tables.DigitStart[count];
        for (int i = 0; i < count; i++, x += 10) Parts(glyphs, 0x72 + digits[i], x, -8, parts);
    }

    /// <summary>800bd810: the part's corners (x, y), (x + w, y), (x, y + h), (x + w, y + h) through the matrix (RotTransPers4,
    /// z 0), texels likewise, the object's colour word.</summary>
    private static MenuPacket Part(in HitPart p, GteMatrix m, int h, int ofx, int ofy, int rgb, int code)
    {
        (int, int) C(int x, int y) { var s = FieldProjection.Rtps(m, (x, y, 0), h, ofx, ofy); return (s.X, s.Y); }
        return MenuPacket.TexturedQuad([C(p.X, p.Y), C(p.X + p.Width, p.Y), C(p.X, p.Y + p.Height), C(p.X + p.Width, p.Y + p.Height)],
            [(p.U, p.V), (p.U + p.Width, p.V), (p.U, p.V + p.Height), (p.U + p.Width, p.V + p.Height)], p.Clut, p.Page, rgb, (code & 2) != 0, (code & 1) != 0);
    }

    /// <summary>RotMatrix(angles) with <paramref name="translation"/>, composed after 800c3760 (its z the screen distance),
    /// scaled by <paramref name="scale"/> (800bda74..800bdab4, 800bddbc..800bde08, 800be258..800be29c).</summary>
    private static GteMatrix Matrix(BattleHitTables tables, short ax, short ay, short az, (int X, int Y, int Z) translation, int h, int scale)
    {
        var local = PsxGte.RotMatrix(ax, ay, az) with { TX = translation.X, TY = translation.Y, TZ = translation.Z };
        var composed = PsxGte.CompMatrix(tables.Screen with { TZ = h }, local);
        return PsxGte.ScaleMatrix(composed, scale, scale, scale);
    }

    /// <summary>Every live object's packets in the GPU's order (the order table entry walked from its head).</summary>
    /// <param name="camera">800d30bc, the battle camera's view.</param>
    public static void Draw(BattleDamageDisplays displays, GlyphTable glyphs, BattleHitTables tables, in GteMatrix camera, int ofx, int ofy, int h, List<MenuPacket> drawn)
    {
        // The draw list: newest object first.
        var objects = new List<(long Order, int Kind, int Index)>();
        for (int slot = 0; slot < BattleState.SlotCount; slot++) if ((displays.ActiveMask & (1 << slot)) != 0) objects.Add((displays[slot].Order, 0, slot));
        if (displays.TotalShown) objects.Add((displays.TotalOrder, 1, 0));
        for (int i = 0; i < displays.Copies.Count; i++) objects.Add((displays.Copies[i].Order, 2, i));
        objects.Sort(static (a, b) => b.Order.CompareTo(a.Order));
        var linked = new List<MenuPacket>(); var parts = new List<HitPart>();
        foreach (var (_, kind, index) in objects)
        {
            parts.Clear();
            if (kind == 0)
            {
                ref readonly var popup = ref displays[index];
                NumberParts(glyphs, tables, popup.Kind, popup.Amount, parts);
                // 800bd974: the place's integer parts (+4a / +4e / +52) through the camera.
                var at = FieldProjection.Rtps(camera, ((short)(popup.X >> 16), (short)(popup.Y >> 16), (short)(popup.Z >> 16)), h, ofx, ofy);
                var m = Matrix(tables, 0, 0, 0, ((at.X - ofx) * 2, (at.Y - ofy) * 2, h), h, 0x2000);
                int rgb = popup.Red | popup.Green << 8 | popup.Blue << 16;
                foreach (var p in parts) linked.Add(Part(p, m, h, ofx, ofy, rgb, popup.Code));
            }
            else if (kind == 1)
            {
                // 80026ba4: glyph 81h raw and opaque at (90h, 2ah) (its colour bytes are not written).
                foreach (var q in glyphs[TotalLabel])
                {
                    int pageX = (short)(q.PageX & 0xffc0) + (q.Depth != 0 ? (short)q.U >> 2 : (short)q.U >> 4), pageY = (short)(q.PageY & 0xff00) + (short)q.V;
                    int x0 = q.X + LabelX, y0 = q.Y + LabelY;
                    linked.Add(MenuPacket.TexturedQuad([(x0, y0), (x0 + q.Width, y0), (x0, y0 + q.Height), (x0 + q.Width, y0 + q.Height)],
                        [(q.U, q.V), (q.U + q.Width, q.V), (q.U, q.V + q.Height), (q.U + q.Width, q.V + q.Height)], MenuPacket.Clut(q.ClutX, q.ClutY), MenuPacket.Page(q.Depth, 0, pageX, pageY), 0, semi: false, raw: true));
                }
                if (!displays.TotalBuilt) continue;
                TotalParts(glyphs, tables, displays.TotalBuiltValue, parts);
                var m = Matrix(tables, 0, 0, 0, ((TotalX - ofx) * 2, (TotalY - ofy) * 2, h), h, 0x2000);
                var (r, g, b) = displays.TotalColour;
                foreach (var p in parts) linked.Add(Part(p, m, h, ofx, ofy, r | g << 8 | b << 16, 0x2c));
            }
            else
            {
                var copy = displays.Copies[index];
                TotalParts(glyphs, tables, copy.Value, parts);
                for (int i = 0; i < parts.Count; i++) parts[i] = parts[i] with { Width = (parts[i].Width - 1) & 0xff, Height = (parts[i].Height - 1) & 0xff };
                int rgb = copy.Red | copy.Green << 8 | copy.Blue << 16;
                ushort angle = copy.Angle; int scale = copy.Scale;
                for (int layer = 0; layer < 6; layer++, angle = unchecked((ushort)(angle - 5)), scale -= 0x330)
                {
                    var m = Matrix(tables, 0, 0, (short)angle, ((TotalX - ofx) * 2, (TotalY - ofy) * 2, h), h, scale);
                    foreach (var p in parts) linked.Add(Part(p, m, h, ofx, ofy, rgb, 0x2e));
                }
            }
        }
        for (int i = linked.Count - 1; i >= 0; i--) drawn.Add(linked[i]);
    }
}
