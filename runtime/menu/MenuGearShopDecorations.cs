// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Menu;

/// <summary>
/// The Gear merchant's scan decorations while a sub-screen shows ([work+33ch]+65h): the animators run by the element 801cf33c
/// every frame (801cea68 the two blips, 801ceea8 the box, 801cf184 the line triple) and drawn by 801ce82c from the glyph
/// lists they last built. Confirm on an option starts them (801cfc60), leaving a sub-screen retracts them (801cff18). In
/// their steady states the positions jump at random (the executable's 8001bd40(lo, hi): lo + (rand &amp; ffh) % (hi - lo + 1),
/// rand &amp; ffh for 0..ffh); the random source is a parameter, the port's own (a source of its own, as the cockpit's).
/// </summary>
public sealed class MenuGearShopDecorations
{
    /// <summary>[work+454h]+1ed8h (lines), +1ed9h.. (blips), +1edbh (box): 0 off, 1 opening, 2 steady, 3/4 closing.</summary>
    public int Lines, Box;
    public readonly int[] Blips = new int[2];
    /// <summary>The waits (+1edch lines, +1eddh.. blips, +1edfh box), stages (+1ee4h.. blips, +1ee2h box), the line phase
    /// (+1ee0h) and the positions (+1ef0h lines, +1ef4h / +1ef8h blips, +1efch box).</summary>
    public int LinesWait, LinesPhase, LinesX, LinesY, BoxWait, BoxStage, BoxX, BoxY;
    public readonly int[] BlipWait = new int[2], BlipStage = new int[2], BlipX = new int[2], BlipY = new int[2];
    /// <summary>What each list holds: the glyph and place of its last build (-1: never built).</summary>
    public int BuiltLinesGlyph = -1, BuiltLinesX, BuiltLinesY, BuiltBoxGlyph = -1, BuiltBoxX, BuiltBoxY;
    public readonly int[] BuiltBlipStage = [-1, -1], BuiltBlipX = new int[2], BuiltBlipY = new int[2];

    /// <summary>The tables of 801cea68 / 801ceea8 / 801cf184: the entry index (801d7030[cursor*4 + option]), the blips' x
    /// (801d7040) and y rows (801d7044 + 6*blip), their glyph rows (801d6fe0: 20 halfwords per blip, four per stage, ffffh
    /// none), the box's places (801d705c / 801d7068) and the line triple's (801d7074 / 801d7080).</summary>
    public const uint EntryIndex = 0x801d7030, BlipXs = 0x801d7040, BlipYs = 0x801d7044, BlipGlyphs = 0x801d6fe0, BoxXs = 0x801d705c, BoxYs = 0x801d7068, LineXs = 0x801d7074, LineYs = 0x801d7080;

    /// <summary>801cfc60's part of the decorations: all three start (1), waits and stages cleared, the line triple at (18h, 6eh).</summary>
    /// <summary>[work+33ch]+65h: 801ce82c draws the decorations (instead of the panel, +66h). Set by 801cfc60; the options' loop
    /// (801d59ec) clears it, and sets +66h, after a frame that found the first blip off.</summary>
    public bool Linked;

    public void Start()
    {
        Linked = true;
        Lines = Box = 1; Blips[0] = Blips[1] = 1;
        LinesWait = BoxWait = 0; BlipWait[0] = BlipWait[1] = 0; LinesPhase = 0;
        BoxStage = 0; BlipStage[0] = BlipStage[1] = 0; LinesX = 0x18; LinesY = 0x6e;
    }

    /// <summary>801cff18's part: the blips and the box retract (3), their waits cleared.</summary>
    public void Close()
    {
        Blips[0] = Blips[1] = 3; Box = 3; BlipWait[0] = BlipWait[1] = 0; BoxWait = 0; LinesWait = 0;
    }

    /// <summary>
    /// One frame of 801cf33c: 801cea68 for each blip, 801ceea8, 801cf184 (in that order; <paramref name="random"/>(lo, hi) is
    /// 8001bd40). <paramref name="entry"/> is the first screen's cursor * 4 + the option cursor (work+336h, +338h).
    /// </summary>
    public void Tick(MenuProgram program, int entry, Func<int, int, int> random)
    {
        // 801d59ec ran after the last frame: the first blip off unlinks them (the panel shows from this frame).
        if (Linked && Blips[0] == 0) Linked = false;
        int index = program.Byte(EntryIndex + (uint)entry);
        for (int i = 0; i < 2; i++)
        {
            int state = Blips[i]; if (state == 0) continue;
            // 801ceaf0: opening, the blip at its x and the entry's y row; 801ceb44: steady, at a random row one frame in 16.
            if (state == 1) { BlipX[i] = program.UHalf(BlipXs + (uint)i * 2); BlipY[i] = program.UHalf(BlipYs + (uint)(i * 6 + index) * 2); }
            else if (state == 2 && random(0, 0xff) < 0x10) { BlipX[i] = program.UHalf(BlipXs + (uint)i * 2); BlipY[i] = program.UHalf(BlipYs + (uint)(i * 6 + random(0, 5)) * 2); }
            if (BlipWait[i] != 0) { BlipWait[i]--; continue; }
            BuiltBlipStage[i] = BlipStage[i]; BuiltBlipX[i] = BlipX[i]; BuiltBlipY[i] = BlipY[i];
            // 801ced0c: the stage steps; opening reaches 4 (steady), steady loops 3..4 with a wait of 8, closing ends below 0.
            if (state == 1) { if (++BlipStage[i] == 4) Blips[i] = 2; BlipWait[i] = 2; }
            else if (state == 2) { if (++BlipStage[i] >= 5) BlipStage[i] = 3; BlipWait[i] = 8; }
            else if (state == 3) { if (--BlipStage[i] < 0) { Blips[i] = 0; Lines = 0; } BlipWait[i] = 2; }
        }
        if (Box != 0)
        {
            if (BoxWait != 0) BoxWait--;
            else
            {
                if (Box == 1) { BoxX = program.UHalf(BoxXs + (uint)index * 2); BoxY = program.UHalf(BoxYs + (uint)index * 2); }
                else if (Box == 2 && random(0, 0xff) < 4) { BoxX = program.UHalf(BoxXs + (uint)random(0, 5) * 2); BoxY = program.UHalf(BoxYs + (uint)random(0, 5) * 2); }
                BuiltBoxGlyph = 0x172 + BoxStage; BuiltBoxX = BoxX; BuiltBoxY = BoxY; BoxWait = 1;
                // 801cf070: opening to stage 3, steady 3..10 looping, closing from 2 down below 0.
                if (Box == 1) { if (++BoxStage >= 3) Box = 2; }
                else if (Box == 2) { if (++BoxStage >= 0xb) BoxStage = 3; }
                else if (Box == 3) { BoxStage = 2; Box = 4; }
                else if (Box == 4) { if (--BoxStage < 0) Box = 0; }
            }
        }
        if (Lines != 0)
        {
            if (LinesWait != 0) LinesWait--;
            else
            {
                if (random(0, 0xff) < 8) { LinesX = program.UHalf(LineXs + (uint)random(0, 5) * 2); LinesY = program.UHalf(LineYs + (uint)random(0, 5) * 2); }
                BuiltLinesGlyph = 0x167 + LinesPhase; BuiltLinesX = LinesX; BuiltLinesY = LinesY;
                LinesPhase ^= 1; LinesWait = 4;
            }
        }
    }

    /// <summary>801ce82c's decoration lists (while +65h): the line triple (+d0h, +170h, +210h: glyph at (x + 8i, y + 10i)) while
    /// lines run, each running blip's glyphs (+2b0h + 370h*i: its stage's row at its place), the box (+d00h) while it runs.</summary>
    public void Draw(MenuProgram program, Action<MenuPacket> add)
    {
        if (Lines != 0 && BuiltLinesGlyph >= 0)
            for (int i = 0; i < 3; i++) program.Glyphs.Emit(add, BuiltLinesGlyph, BuiltLinesX + 8 * i, BuiltLinesY + 10 * i);
        for (int i = 0; i < 2; i++)
        {
            if (Blips[i] == 0 || BuiltBlipStage[i] < 0) continue;
            for (int j = 0; j < 4; j++)
            {
                int glyph = program.UHalf(BlipGlyphs + (uint)(i * 20 + BuiltBlipStage[i] * 4 + j) * 2);
                if (glyph != 0xffff) program.Glyphs.Emit(add, glyph, BuiltBlipX[i], BuiltBlipY[i]);
            }
        }
        if (Box != 0 && BuiltBoxGlyph >= 0) program.Glyphs.Emit(add, BuiltBoxGlyph, BuiltBoxX, BuiltBoxY);
    }
}
