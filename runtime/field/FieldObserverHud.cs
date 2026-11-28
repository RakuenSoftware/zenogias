// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;

namespace Xeno.Field;

/// <summary>
/// The observer screen of fe b1 (80087fd4 -> 800a8ba4): 109 semi-transparent POLY_FT4 tiles over the field, laid out by
/// the overlay's tables (800aef10: per tile x, y, table tile, flags; 800aeb68: per table tile u, v, width, height) on the
/// 4-bit page at VRAM (0x380, 0) through CLUT (0, 0xe8), which 800a8314 fills from directory-4 file 0xaa. Each frame
/// 800a84c0 (from the draw, 80075648) moves the texels of tiles 0..41 by the drawn view heading and pitch and a frame
/// counter, and links the tiles into one ordering-table slot (tile 42 only while counter bit 0x10 is clear).
/// The block pair 800afc60 / 800afc64 holds one copy of the tiles per draw buffer; the drawn buffer's copy is the one the
/// frame writes and links, so one copy is modelled.
/// </summary>
public sealed class FieldObserverHud
{
    public const int TileCount = 109, PageX = 0x380, PageY = 0, ClutX = 0, ClutY = 0xe8, File = 0xaa;
    /// <summary>80043a58(0, 0xe8): the CLUT word of every tile.</summary>
    public const ushort Clut = ClutY << 6 | ClutX >> 4;
    private const int Layout = unchecked((int)0x800aef10), Texels = unchecked((int)0x800aeb68);

    public sealed class Tile
    {
        /// <summary>800aef10 + 8n: the screen corner; the tile spans (x, y)..(x + width, y + height).</summary>
        public short X, Y;
        /// <summary>800aeb68 + 8 * table tile: the texel corner and size the frame offsets.</summary>
        public int TableU, TableV, Width, Height;
        /// <summary>The four corners' texels (POLY_FT4 +0xc, +0x14, +0x1c, +0x24), each clamped to 0..255 (8007a44c).</summary>
        public readonly byte[] U = new byte[4], V = new byte[4];
        /// <summary>The texture page's semi-transparency rate (GetTPage abr): 1 adds, 2 subtracts (flags bits 4..7 0 / 1);
        /// other values keep the previous tile's rate (0, the average, before the first).</summary>
        public int Rate;
    }

    public readonly Tile[] Tiles = new Tile[TileCount];
    /// <summary>800aeb64: tile 39's blink row (0..2), cleared by the setup. The frame counter 800aeb60 is overlay data the
    /// setup leaves (<see cref="FieldPictures.ObserverCounter"/>).</summary>
    public int Blink;
    /// <summary>The tiles linked this frame, in link order (each at the head of the slot: drawn last to first).</summary>
    public readonly List<int> Linked = new();

    /// <summary>800a8ba4 after the texture upload: the tiles as the tables give them (800aef16 flags: bits 0 / 1 mirror the
    /// texels across u / v, 8007a44c's corner order), 800aeb64 cleared.</summary>
    public static FieldObserverHud Build(Func<int, int> overlayHalf)
    {
        var hud = new FieldObserverHud();
        int rate = 0;
        for (int n = 0; n < TileCount; n++)
        {
            int at = Layout + 8 * n, table = overlayHalf(at + 4), flags = overlayHalf(at + 6);
            int u = overlayHalf(Texels + 8 * table), v = overlayHalf(Texels + 8 * table + 2), w = overlayHalf(Texels + 8 * table + 4), h = overlayHalf(Texels + 8 * table + 6);
            rate = (flags >> 4 & 0xf) switch { 0 => 1, 1 => 2, _ => rate };
            var tile = new Tile { X = (short)overlayHalf(at), Y = (short)overlayHalf(at + 2), TableU = u, TableV = v, Width = w, Height = h, Rate = rate };
            switch (flags & 0xf)
            {
                case 0: Corners(tile, u, v, u + w, v + h); break;
                case 1: Corners(tile, u + w - 1, v, u - 1, v + h); break;
                case 2: Corners(tile, u, v + h - 1, u + w, v - 1); break;
                case 3: Corners(tile, u + w - 1, v + h - 1, u - 1, v - 1); break;
                default: throw new InvalidOperationException($"Observer tile {n} has flags {flags:x}: 800a8ba4 leaves its texels unset.");
            }
            hud.Tiles[n] = tile;
        }
        return hud;
    }

    /// <summary>8007a44c: corners 0 / 1 at (left, top) / (right, top), 2 / 3 at (left, bottom) / (right, bottom), each clamped.</summary>
    private static void Corners(Tile tile, int left, int top, int right, int bottom)
    {
        static byte Clamp(int value) => (byte)((short)value < 0 ? 0 : (short)value >= 0x100 ? 0xff : value);
        tile.U[0] = tile.U[2] = Clamp(left); tile.U[1] = tile.U[3] = Clamp(right);
        tile.V[0] = tile.V[1] = Clamp(top); tile.V[2] = tile.V[3] = Clamp(bottom);
    }

    /// <summary>800a8408: the tile's table texels moved by (du, dv), mirrored across v.</summary>
    private void Offset(int n, int du, int dv)
    {
        var tile = Tiles[n];
        int u = tile.TableU + du, v = tile.TableV + dv;
        Corners(tile, u, v + tile.Height - 1, u + tile.Width, v - 1);
    }

    /// <summary>
    /// 800a84c0: heading = 800af98e &amp; 0xfff; pitch = ratan2(xz distance (80099a4c), y difference) &amp; 0xfff of the drawn
    /// target minus the drawn eye. Tiles 0..15 move by (heading &gt;&gt; 4 &amp; 15, 0), 16..28 by (0, pitch &gt;&gt; 4 &amp; 15), 29..33
    /// by 8 * successive base-4 digits of the heading, 34..38 of the pitch, 39 by (0, 8 * blink row) (the row steps every
    /// 16 frames, 0..2), 40..41 by (counter &gt;&gt; 2 &amp; 15, 0); then every tile is linked but 42 while counter bit 0x10 is set,
    /// and the counter counts the frame.
    /// </summary>
    public void Frame(ref int counter, int viewHeading, Fixed3 eye, Fixed3 target, Func<int, int, int> ratan2)
    {
        int frames = counter;
        Linked.Clear();
        int distance = Xeno.Battling.BattlingMath.SquareRoot0(unchecked((short)((target.X - eye.X) >> 16) * (short)((target.X - eye.X) >> 16) + (short)((target.Z - eye.Z) >> 16) * (short)((target.Z - eye.Z) >> 16)));
        int pitch = ratan2(distance, (target.Y - eye.Y) >> 16) & 0xfff, heading = viewHeading & 0xfff;
        int n = 0;
        for (; n < 16; n++) { Offset(n, heading >> 4 & 0xf, 0); Linked.Add(n); }
        for (; n < 29; n++) { Offset(n, 0, pitch >> 4 & 0xf); Linked.Add(n); }
        for (; n < 34; n++) { Offset(n, (heading & 0xf) * 8, 0); heading >>= 2; Linked.Add(n); }
        for (; n < 39; n++) { Offset(n, (pitch & 0xf) * 8, 0); pitch >>= 2; Linked.Add(n); }
        if ((frames & 0xf) == 0) Blink++;
        if (Blink >= 3) Blink = 0;
        Offset(n, 0, Blink * 8); Linked.Add(n++);
        for (; n < 42; n++) { Offset(n, frames >> 2 & 0xf, 0); Linked.Add(n); }
        if ((frames & 0x10) == 0) Linked.Add(n);
        for (n++; n < TileCount; n++) Linked.Add(n);
        counter = frames + 1;
    }
}
