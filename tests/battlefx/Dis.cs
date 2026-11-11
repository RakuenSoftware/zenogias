using System;
using System.Globalization;
using System.Linq;
using Xeno.Battle;
using Xeno.Disc;

namespace Xeno.Tests.BattleFx;

/// <summary>`dis party|attacks|enemy|common N[.T] ANIMATION`: reachable instructions of one animation (and its children).</summary>
internal static class Dis
{
    public static int Run(string image, string kind, string which, int animation)
    {
        using var disc = XenoDisc.OpenImage(image);
        var bank = kind switch
        {
            "party" => BattleSprites.Party(disc, int.Parse(which, CultureInfo.InvariantCulture)),
            "attacks" => BattleEffectBanks.PartyAttacks(disc, int.Parse(which, CultureInfo.InvariantCulture)),
            "enemy" => EnemySpriteRoster.Load(disc, int.Parse(which.Split('.')[0], CultureInfo.InvariantCulture)).Drawing(int.Parse(which.Split('.')[1], CultureInfo.InvariantCulture)).Bank,
            "common" => BattleEffectBanks.Common(disc),
            "choreography" => BattleEffectBanks.Choreography(disc, int.Parse(which, CultureInfo.InvariantCulture)),
            _ => throw new ArgumentException(kind),
        };
        int header = bank.AnimationHeader(animation);
        Console.WriteLine($"bank {kind} {which}: {bank.AnimationCount} animations; animation {animation} header 0x{header:x} flags 0x{bank.U16(header):x4} program 0x{BattleEffectDecoder.ProgramOf(bank.Data, header):x}");
        foreach (var i in BattleEffectDecoder.Reachable(bank.Data, [header]).Values)
            Console.WriteLine($"  {i.Offset:x5}: {Convert.ToHexString(bank.Data, i.Offset, i.Length).ToLowerInvariant(),-10} {i.Flow}{(i.Target >= 0 ? $" -> {i.Target:x}" : "")}{(i.Child >= 0 ? $" child {i.Child:x}" : "")}");
        return 0;
    }
}
