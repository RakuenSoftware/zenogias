// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>
/// The look a kernel sprite object hands its primitives (8001f6b0, the one sprite primitive builder of battles and
/// fields): colour bytes +0x28..+0x2a (PSX texture modulation: texel x colour / 128), +0x2b bit 0 the raw texels (no
/// modulation), +0x2b bit 1 semi-transparency with the rate in +0x3c bits 5..7 (BattleEffectVm.Blend writes them):
/// rate 0 averages (half opacity), 1 adds, 2 subtracts, 3 adds a quarter. -1 is opaque.
/// </summary>
public readonly record struct SpritePrimitiveLook(int Red, int Green, int Blue, bool Raw, int Rate)
{
    public static SpritePrimitiveLook Of(BattleEffectTask task)
    {
        int bits = (int)((task.U32(0x3c) >> 5) & 7);
        return new(task.U8(0x28), task.U8(0x29), task.U8(0x2a), (task.U8(0x2b) & 1) != 0, (task.U8(0x2b) & 2) == 0 ? -1 : bits == 0 ? 0 : bits - 1);
    }
}
