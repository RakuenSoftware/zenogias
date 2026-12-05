// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Field;

namespace Xeno.Battle;

/// <summary>
/// The battle's ordering table as the camera's projection fills it, and where its entries stand in the view. The battle sets
/// the entry shift [80050100] to 2 (800b8984); RotTransPers (8004a64c) hands back otz = SZ3 / 4 (SZ3: the view z clamped to
/// 0..ffffh), so an entry holds 16 view units: entry e covers SZ 16e .. 16e + 15. The order table is drawn from its far end
/// (fffh) to entry 0 (ClearOTagR), so entry 0 is the frame's front. An entry's primitives stand, for a depth-tested scene, at
/// the middle of its range (<see cref="EntryViewZ"/>).
/// </summary>
public sealed partial class BattleCamera
{
    /// <summary>[80050100] in a battle (800b8984).</summary>
    public const int EntryShift = 2;
    /// <summary>The entries a drawing may use (the gates (entry - 1) &lt; fffh: 800b532c, 801fc0a4.., 801fc424, 801fc638).</summary>
    public const int Entries = 0x1000;

    /// <summary>RTPS's SZ3 for a view z (MAC3 with sf = 1, clamped to 0..ffffh).</summary>
    public static int ScreenZ(int viewZ) => Math.Clamp(viewZ, 0, 0xffff);

    /// <summary>A sprite's entry +2e as its draw stores it (8002526c..8002531c, module 2 801fc09c..801fc0e0, module 4
    /// 801fc57c..801fc5c0): RotTransPers' otz (SZ3 &gt;&gt; 2) &gt;&gt; [80050100] plus the sprite's depth bias +30, kept as an s16.</summary>
    public static short SpriteEntry(int viewZ, short bias) => OtzEntry(ScreenZ(viewZ) >> 2, bias);

    /// <summary><see cref="SpriteEntry(int, short)"/> with the flag test that follows it (800252f0..80025304, module 2
    /// 801fc0b4..801fc0c8, module 4 801fc594..801fc5a8): FLAG bit 15 (MAC0 below -2^31: DQB + DQA * H / SZ3 with the depth
    /// cue of the battle, <see cref="DepthCue"/>) makes the entry 0, which no gate draws.</summary>
    public short CuedSpriteEntry(int viewZ, short bias) => DepthCueOverflow(viewZ) ? (short)0 : SpriteEntry(viewZ, bias);

    /// <summary>The GTE's DQA / DQB in this battle (<see cref="GteDepthCue.Battle"/>: InitGeom's, set by the battle module's
    /// set-up 8001b894 whatever scene launched it); null only for a camera no battle scene set up (bit 15 is then clear).</summary>
    public GteDepthCue? DepthCue { get; set; }

    /// <summary>FLAG bit 15 of an RTPS of a point at <paramref name="viewZ"/> (MAC3) with the battle's H.</summary>
    public bool DepthCueOverflow(int viewZ) => DepthCue is { } cue && cue.NegativeOverflow(ScreenZ(viewZ), ScreenDistance);

    /// <summary>RotTransPers4's FLAG bit 15 (8004a73c / 8004a7bc: the FLAG of RTPT, whose MAC0 is its third vector's, ORed
    /// with the RTPS of the fourth): set when the third or fourth vector's MAC0 overflows below.</summary>
    public bool QuadDepthCueOverflow(int z2, int z3) => DepthCueOverflow(z2) || DepthCueOverflow(z3);

    /// <summary>The entry of an otz RotTransPers handed back: otz &gt;&gt; [80050100] plus the depth bias, kept as an s16.</summary>
    public static short OtzEntry(int otz, short bias) => unchecked((short)((otz >> EntryShift) + bias));

    /// <summary>A flat primitive's entry +2e (types 8 / 9: 8002541c / 80025544, the lines 800b5df4 / 800b6004): RotTransPers'
    /// (or RotTransPers3's third point's) otz SZ3 &gt;&gt; 2, shifted by [80050100], no bias: always 0 .. fffh, and filed
    /// without a range gate.</summary>
    public static short FlatEntry(int viewZ) => OtzEntry(ScreenZ(viewZ) >> 2, 0);

    /// <summary>RotTransPers4's otz (8004a7bc): AVSZ4's OTZ = (SZ0 + SZ1 + SZ2 + SZ3) * ZSF4 &gt;&gt; 12 (ZSF4 = 100h from InitGeom
    /// 80048c00), saturated to 0..ffffh.</summary>
    public static int QuadOtz(int z0, int z1, int z2, int z3) => Math.Min(0xffff, (ScreenZ(z0) + ScreenZ(z1) + ScreenZ(z2) + ScreenZ(z3)) * 0x100 >> 12);

    /// <summary>A quad's entry as module 5's part draw files it (801fc3fc..801fc420): otz &gt;&gt; [80050100] plus the sprite's depth
    /// bias +30, a full word (not kept to 16 bits).</summary>
    public static int QuadEntry(int otz, short bias) => (otz >> EntryShift) + bias;

    /// <summary>Whether a drawing files its primitives at <paramref name="entry"/>: 1 .. fffh ((entry - 1) &lt; fffh unsigned).</summary>
    public static bool EntryDrawn(int entry) => unchecked((uint)(entry - 1)) < Entries - 1;

    /// <summary>The view z (battle units) at which an entry's primitives stand: the middle of the SZ range the entry holds.</summary>
    public static int EntryViewZ(int entry) => (entry << (EntryShift + 2)) + (1 << (EntryShift + 1));
}
