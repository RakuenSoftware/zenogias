// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battling;

/// <summary>The kernel generator 8003fa38 with its seed word 8005a1fc: seed = seed * 0x41c64e6d + 0x3039 in 32
/// bits, and the value is bits 16..30 of the new seed. Battling never reseeds it.</summary>
public struct BattlingRandom
{
    public uint Seed;

    public BattlingRandom(uint seed)=>Seed=seed;

    /// <summary>8003fa38: advances the seed and returns 0..0x7fff.</summary>
    public int Next()
    {
        Seed=unchecked(Seed*0x41c64e6d+0x3039);
        return (int)(Seed>>16&0x7fff);
    }
}
