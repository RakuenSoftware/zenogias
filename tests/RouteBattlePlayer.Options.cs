// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Globalization;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>The battle player's policy switches for a standalone battle check (validate_disc_battle --route-player), with
    /// the same names and meanings as the route driver's (ValidateDiscOpening). False when <paramref name="arg"/> is not one.</summary>
    public static bool Option(string arg)
    {
        static double Share(string text) => double.Parse(text, CultureInfo.InvariantCulture);
        if (arg.StartsWith("--heal-share=", StringComparison.Ordinal)) HealShare = Share(arg[13..]);
        else if (arg.StartsWith("--heal-below=", StringComparison.Ordinal)) HealBelow = int.Parse(arg[13..]);
        else if (arg.StartsWith("--gear-heal-share=", StringComparison.Ordinal)) GearHealShare = Share(arg[18..]);
        else if (arg.StartsWith("--gear-heal-below=", StringComparison.Ordinal)) GearHealBelow = int.Parse(arg[18..]);
        else if (arg.StartsWith("--gear-repair-fuel-reserve=", StringComparison.Ordinal)) GearRepairFuelReserve = int.Parse(arg[27..]);
        else if (arg.StartsWith("--gear-repair-attacks=", StringComparison.Ordinal)) GearRepairAttacks = int.Parse(arg[22..]);
        else if (arg.StartsWith("--ether-reserve-heals=", StringComparison.Ordinal)) EtherReserveHeals = int.Parse(arg[22..]);
        else if (arg.StartsWith("--escape-share=", StringComparison.Ordinal)) EscapeShare = Share(arg[15..]);
        else if (arg == "--no-offensive-ether") NoOffensiveEther = true;
        else if (arg == "--escape-all") EscapeAll = true;
        else if (arg.StartsWith("--grind-escape=", StringComparison.Ordinal)) { foreach (string f in arg[15..].Split(',', StringSplitOptions.RemoveEmptyEntries)) GrindEscape.Add(int.Parse(f)); }
        else if (arg == "--gear-basic-only") GearPlayer.BasicOnly = true;
        else if (arg.StartsWith("--gear-repair-danger=", StringComparison.Ordinal)) GearRepairDanger = Share(arg[21..]);
        else if (arg == "--gear-tactics") GearPlayer.Tactics = true;
        else if (arg == "--boss-policy") BossPolicy = true;
        else if (arg == "--boss-support") BossSupportMembers = 1;
        else if (arg.StartsWith("--boss-support=", StringComparison.Ordinal)) BossSupportMembers = int.Parse(arg[15..]);
        else if (arg == "--gear-bank") GearPlayer.Bank = true;
        else if (arg.StartsWith("--boss-economy=", StringComparison.Ordinal)) BossEconomy = arg[15..] != "0";
        else if (arg.StartsWith("--boss-danger=", StringComparison.Ordinal)) BossDanger = int.Parse(arg[14..]);
        else if (arg.StartsWith("--boss-revive-finish=", StringComparison.Ordinal)) BossReviveFinish = Share(arg[21..]);
        else if (arg.StartsWith("--boss-revive-gate=", StringComparison.Ordinal)) BossReviveGate = int.Parse(arg[19..]);
        else if (arg == "--boss-heal-first") BossHealFirst = true;
        else if (arg == "--boss-ether-dear") BossEtherDear = true;
        else if (arg.StartsWith("--boss-futile=", StringComparison.Ordinal)) BossFutile = arg[14..] != "0";
        else if (arg == "--boss-old-ether") BossOldEther = true;
        else if (arg.StartsWith("--boss-ether-explore-below=", StringComparison.Ordinal)) BossEtherExploreBelow = Share(arg[27..]);
        else if (arg.StartsWith("--boss-heal-cap=", StringComparison.Ordinal)) BossHealCap = Share(arg[16..]);
        else if (arg.StartsWith("--boss-heal-min=", StringComparison.Ordinal)) BossHealMin = Share(arg[16..]);
        else if (arg.StartsWith("--boss-ether-explore=", StringComparison.Ordinal)) BossEtherExplore = int.Parse(arg[21..]);
        else if (arg.StartsWith("--boss-ep-feed=", StringComparison.Ordinal)) BossEpFeed = arg[15..] != "0";
        else if (arg.StartsWith("--gear-booster-reserve=", StringComparison.Ordinal)) GearPlayer.BoosterReserve = Share(arg[23..]);
        else return false;
        return true;
    }
}
