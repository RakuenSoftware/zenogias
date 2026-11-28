// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battling;

/// <summary>
/// The program start's effect pools as far as the kernel generator goes: their records are drawn by the effect renderers,
/// which the port shows on its own presentation, but their set-up draws from the one generator 8003fa38 (8005a1fc), so
/// the fire, the round start and every rule after them see retail's generator only when these draws are made. Retail
/// makes 1176 of them before anything else draws (the menu's first fire step, 80085948).
/// <list type="bullet">
/// <item>800732cc: pool type 3 (record table 80091c74 + 3 * 16: 0x38-byte records, init 8008cd5c) of 0x60 records; each
/// record's size is rand % 2 + 2 (8008cd80..8008cda0).</item>
/// <item>8007db28 (from 8007b388 via 8007ba98): 0x21c particle records; each draws two sizes rand % 3 + 2 (8007dbb0,
/// 8007dbd8).</item>
/// </list>
/// </summary>
public sealed class BattlingEffectPools
{
    public const int SparkCount=0x60, ParticleCount=0x21c;
    /// <summary>800732cc's records: +0x1e the size (+0x1c twice it).</summary>
    public readonly short[] SparkSizes=new short[SparkCount];
    /// <summary>8007db28's records: the two sizes at record +0xc and +0xe.</summary>
    public readonly short[] ParticleWidths=new short[ParticleCount], ParticleHeights=new short[ParticleCount];

    /// <summary>The set-up of both pools in the program start's order.</summary>
    public void Start(ref BattlingRandom random)
    {
        for (int index=0;index<SparkCount;index++) SparkSizes[index]=(short)(random.Next()%2+2);
        for (int index=0;index<ParticleCount;index++) { ParticleWidths[index]=(short)(random.Next()%3+2); ParticleHeights[index]=(short)(random.Next()%3+2); }
    }
}
