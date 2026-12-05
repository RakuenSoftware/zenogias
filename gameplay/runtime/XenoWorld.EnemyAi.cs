// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>8005a3a0: the halfword bank enemy AI commands 07 (8007a9a8), 30 (8007b8d4) and 31 (8007b914) share
    /// between every enemy and every battle. Nothing else in the executable or the battle overlay addresses it, so it
    /// keeps its values from battle to battle for the session; it is not part of a save.</summary>
    public ushort[] EnemySharedWords { get; } = new ushort[256];

    /// <summary>8003fa38 rand()'s seed step (8005a1fc = seed * 0x41c64e6d + 0x3039); returns the new seed word. Every battle and
    /// field rule that draws the kernel random steps it here, so the one generator's draws are counted and ordered in one place.</summary>
    public uint NextSeed() { RandomSeed = unchecked(RandomSeed * 1103515245u + 12345u); RandomDrawn?.Invoke(RandomSeed); return RandomSeed; }

    /// <summary>Called with the new seed after every draw (checks that count and order the draws, --disc-battle-* with
    /// XENO_TRACE_RANDOM).</summary>
    public Action<uint>? RandomDrawn;

    /// <summary>8003fa38 rand(): seed 8005a1fc = seed * 0x41c64e6d + 0x3039; returns (seed &gt;&gt; 16) &amp; 0x7fff.</summary>
    public int NextRandom()
    {
        NextSeed();
        return (int)((RandomSeed >> 16) & 0x7fff);
    }

    /// <summary>8001bd40(low, high): 0xff when low is 0xff; 0 when high is 0; low when equal; otherwise
    /// low + (rand() &amp; 0xff) % (high - low + 1) while the span is below 0xff, else rand() &amp; 0xff. One draw at most.</summary>
    public int RandomRange(int low, int high)
    {
        low &= 0xff; high &= 0xff;
        if (low == 0xff) return 0xff;
        if (high == 0) return 0;
        if (high == low) return low;
        int span = high - low; // subu/slti/div are signed: high below low gives a negative divisor
        if (span < 0xff) { int draw = NextRandom() & 0xff; return (low + (span + 1 == 0 ? draw : draw % (span + 1))) & 0xff; }
        return NextRandom() & 0xff;
    }
}
