// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Menu;

/// <summary>
/// The pilot's Gear beside the Gear merchant's menu (menu mode 5, kernel directory 16 file 8): which rig the program loads
/// for it and how it sets it up (801d5d38 -> 801cf9bc, then 801cdd74 -> 801cfab8), read from the program's tables per Gear
/// id (the first listed pilot's Gear, character record +a0h, kept at 801d9084).
/// <list type="bullet">
/// <item>801cf9bc: directory 4 file n = 801d6d7c[gear] (the rig's animation) and n + 1 (its model), so the rig is
/// (n - 6bah) / 2 (<see cref="Disc.GearRigSource"/>); a Gear whose entry is 0 has none.</item>
/// <item>801cfab8 after 801e742c: the controller's ground +60 = 801d6db4[gear], its drawing scale +1c = 801d6dd8[gear], the
/// root's heading +56 -= 400h and +54 -= 20h, then 801e8330(1, 0, 801d6da0[gear]) starts the Gear's animation.</item>
/// </list>
/// </summary>
public sealed record GearShopGear(int Gear, int Rig, int Animation, int Ground, int Scale)
{
    public const uint Files = 0x801d6d7c, Animations = 0x801d6da0, Grounds = 0x801d6db4, Scales = 0x801d6dd8;
    /// <summary>The root's heading and tilt adjustments of 801cfab8 (record 0 +56 -= 400h, +54 -= 20h).</summary>
    public const int HeadingTurn = -0x400, Tilt = -0x20;

    /// <summary>801d5d38's light (the merchant's opening, after 801e738c): the light matrix work+298h, row 0 = (546h, -e39h,
    /// 546h) (one light, toward the light, retail y down: from above), the colour matrix work+2b8h with column 0 = (600h,
    /// 600h, 600h) (light 0 white at 600h / 1000h), the other rows and columns 0, and SetBackColor (8004a0ec) (3ch, 3ch, 3ch),
    /// i.e. BK 3c0h / 1000h. The mecha module draws each record with the light matrix times its rotation (801dd31c..801dd36c,
    /// SetLightMatrix 80049f2c) and lights the faces by NCS / NCT (8002f464 / 8002f660, command words 0c8041eh / 0d80420h:
    /// sf 12, lm on): IR = max(0, L . n) (4.12), MAC = BK x 1000h + LCM x IR >> 12, colour = MAC >> 4 saturated; RGBC's colour
    /// is not read (only its code byte passes on). The texel is modulated by colour / 80h (the GPU), so the face's factor is
    /// (BK + LCM x max(0, L . n)) / <see cref="ColourUnit"/>: 3ch/80h facing away, 9ch/80h facing the light.</summary>
    public static readonly (int X, int Y, int Z) LightDirection = (0x546, -0xe39, 0x546);
    public const int LightColour = 0x600, BackColour = 0x3c0;
    /// <summary>The GTE value of an unchanged texel: 80h after NCS's >> 4.</summary>
    public const int ColourUnit = 0x800;

    public static GearShopGear? For(MenuProgram program, int gear)
    {
        if ((uint)gear >= 17) return null;
        int file = program.UHalf(Files + (uint)gear * 2);
        if (file == 0) return null;
        if (file < 0x6ba || ((file - 0x6ba) & 1) != 0) throw new InvalidOperationException($"Gear {gear}: 801d6d7c names directory-4 file {file:x}, not a rig's animation file.");
        return new(gear, (file - 0x6ba) / 2, program.Byte(Animations + (uint)gear), program.Half(Grounds + (uint)gear * 2), program.Half(Scales + (uint)gear * 2));
    }
}

/// <summary>
/// The Gear merchant's camera on the pilot's Gear: the view's distance work+228h and height work+224h (RotMatrix of
/// work+218h = (0, 400h, 0), translation work+220h, 801cbda0 each frame) and the Gear's heading (the root record's +56,
/// through [801e8674]+4), moved together toward targets.
/// <list type="bullet">
/// <item>The entry (801ce0d8..801ce130): distance 400h, height 0; the targets 801d9050.. (previous) and 801d905c.. (new)
/// both (400h, 0, -400h), 801d9083 = 10h steps a frame.</item>
/// <item>801cfc60 (a sub-screen opens): the previous targets = the new ones; new distance 801d6dfc[gear], height
/// 801d6e18[(gear*3 + work[336h])*4 + work[338h]], heading 801d6fb0[work[336h]*4 + work[338h]]; 801cb690 plans; all three
/// move (work+329h = 7).</item>
/// <item>801cff18 (the sub-screen closes): the new targets back to (400h, 0, -400h), planned and moved the same way.</item>
/// <item>801cb690: the larger of |d distance|, |d height| steps 1.0 (16.16), the other its ratio; the frames are counted by
/// stepping (10h steps a frame) while still short of the target; the heading steps |d heading| / frames once a frame.</item>
/// <item>801cba2c, once a frame for each moving part: the accumulator steps, the value = previous +/- (accumulator / 10000h,
/// toward zero), stopping at the target (the part's bit cleared, the target stored).</item>
/// </list>
/// </summary>
public sealed class GearShopCamera
{
    public const int Steps = 0x10, StartDistance = 0x400, StartHeight = 0, StartHeading = -0x400;
    public const uint Distances = 0x801d6dfc, Heights = 0x801d6e18, Headings = 0x801d6fb0;

    /// <summary>work+228h, work+224h and the root's heading +56 as last stepped.</summary>
    public int Distance { get; private set; } = StartDistance;
    public int Height { get; private set; } = StartHeight;
    public short Heading { get; private set; } = StartHeading;
    /// <summary>work+329h: bit 1 the distance, 2 the height, 4 the heading still moving.</summary>
    public int Moving { get; private set; }

    private readonly int[] _from = [StartDistance, StartHeight, StartHeading], _to = [StartDistance, StartHeight, StartHeading];
    private readonly int[] _step = new int[3], _acc = new int[3];
    private readonly bool[] _down = new bool[3];

    /// <summary>801cfc60: toward the sub-screen of main option <paramref name="main"/> (work+336h), option
    /// <paramref name="option"/> (work+338h).</summary>
    public void Turn(MenuProgram program, int gear, int main, int option)
    {
        Array.Copy(_to, _from, 3);
        _to[0] = program.Half(Distances + (uint)gear * 2);
        _to[1] = program.Half(Heights + (uint)(((gear * 3 + main) * 4 + option) * 2));
        _to[2] = program.Half(Headings + (uint)((main * 4 + option) * 2));
        Plan(); Moving = 7;
    }

    /// <summary>801cff18: back toward the first screen's view.</summary>
    public void Back()
    {
        Array.Copy(_to, _from, 3);
        _to[0] = StartDistance; _to[1] = StartHeight; _to[2] = StartHeading;
        Plan(); Moving = 7;
    }

    /// <summary>a / 10000h rounded toward zero (bgez, + ffffh, sra 10h).</summary>
    private static int Whole(int value) => (value < 0 ? value + 0xffff : value) >> 16;

    /// <summary>Whether part <paramref name="part"/> at <paramref name="value"/> is still short of its target.</summary>
    private bool Short(int part, int value) => _down[part] ? _to[part] < value : value < _to[part];
    private int At(int part) => _down[part] ? _from[part] - Whole(_acc[part]) : _from[part] + Whole(_acc[part]);

    /// <summary>801cb690.</summary>
    private void Plan()
    {
        _acc[0] = _acc[1] = _acc[2] = 0;
        int dz = _to[0] - _from[0], dy = _to[1] - _from[1];
        _down[0] = _to[0] < _from[0]; _down[1] = _to[1] < _from[1];
        dz = Math.Abs(dz); dy = Math.Abs(dy);
        if (dz >= dy) { _step[1] = dz == 0 ? 0 : (int)((long)(dy << 16) / dz); _step[0] = 0x10000; }
        else { _step[0] = (int)((long)(dz << 16) / dy); _step[1] = 0x10000; }
        int frames = 0;
        for (int part = 0; part < 2; part++)
        {
            int counted = 0;
            while (true)
            {
                for (int i = 0; i < Steps; i++) _acc[part] += _step[part];
                if (!Short(part, At(part))) break;
                counted++;
            }
            frames = Math.Max(frames, counted & 0xff);
        }
        int dh = _to[2] - _from[2];
        _down[2] = _to[2] < _from[2];
        if (frames == 0) throw new InvalidOperationException("801cb690: a camera move of no frames divides by zero.");
        _step[2] = (Math.Abs(dh) << 16) / frames;
        _acc[0] = _acc[1] = _acc[2] = 0;
    }

    /// <summary>801cba2c: one frame of the move.</summary>
    /// <summary>801cbda0's view: RotMatrix(0, 400h, 0) of work+218h with translation (0, height, distance) (work+220h).</summary>
    public Xeno.Field.GteMatrix View() => Xeno.Field.PsxGte.RotMatrix(0, 0x400, 0) with { TX = 0, TY = Height, TZ = Distance };

    public void Step()
    {
        for (int part = 0; part < 3; part++)
        {
            int bit = 1 << part;
            if ((Moving & bit) == 0) continue;
            if (part < 2) for (int i = 0; i < Steps; i++) _acc[part] += _step[part]; else _acc[part] += _step[part];
            int value = At(part);
            if (!Short(part, value)) { value = _to[part]; Moving &= ~bit; }
            switch (part) { case 0: Distance = value; break; case 1: Height = value; break; default: Heading = (short)value; break; }
        }
    }
}
