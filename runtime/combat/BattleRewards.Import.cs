// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Linq;
using System.Text.Json;

namespace Xeno.Combat;

public sealed partial class BattleRewards
{
    /// <summary>Import original immutable progression data. Awards later mutate actual roster records.</summary>
    internal static BattleRewards Import(JsonElement source)
    {
        var growth=new GrowthProfile[11];var thresholds=new int[200];var ap=new int[11][];var unlocks=new UnlockProfile?[11];
        int count=0;
        foreach (var entry in source.GetProperty("growth_profiles").EnumerateObject())
        {
            int id=int.Parse(entry.Name,System.Globalization.CultureInfo.InvariantCulture);if ((uint)id>=11 || growth[id]!=null) throw new ArgumentException("Invalid original growth record.");
            var record=entry.Value;
            growth[id]=new()
            {
                Below=new(record.GetProperty("max_hp_below").GetInt32(),record.GetProperty("attack_below").GetInt32(),record.GetProperty("defence_below").GetInt32(),record.GetProperty("hit_below").GetInt32(),record.GetProperty("evade_below").GetInt32(),record.GetProperty("max_ep_below").GetInt32(),record.GetProperty("ether_below").GetInt32(),record.GetProperty("ether_defence_below").GetInt32()),
                Above=new(record.GetProperty("max_hp_above").GetInt32(),record.GetProperty("attack_above").GetInt32(),record.GetProperty("defence_above").GetInt32(),record.GetProperty("hit_above").GetInt32(),record.GetProperty("evade_above").GetInt32(),record.GetProperty("max_ep_above").GetInt32(),record.GetProperty("ether_above").GetInt32(),record.GetProperty("ether_defence_above").GetInt32())
            };count++;
        }
        if (count!=11) throw new ArgumentException("The growth library requires eleven original records.");
        var levels=source.GetProperty("thresholds");if (levels.EnumerateObject().Count()!=200) throw new ArgumentException("The experience table requires two hundred original entries.");
        for (int level=0;level<200;level++) thresholds[level]=levels.GetProperty(level.ToString(System.Globalization.CultureInfo.InvariantCulture)).GetInt32();
        var apSource=source.GetProperty("ap_thresholds");
        for (int id=0;id<11;id++)
        {
            var table=apSource.GetProperty(id.ToString(System.Globalization.CultureInfo.InvariantCulture));if (table.GetArrayLength()!=4) throw new ArgumentException("Invalid original AP threshold count.");
            ap[id]=new int[4];for (int index=0;index<4;index++) ap[id][index]=table[index].GetByte();
        }
        foreach (var entry in source.GetProperty("unlock_profiles").EnumerateObject())
        {
            int id=int.Parse(entry.Name,System.Globalization.CultureInfo.InvariantCulture);if ((uint)id>=11 || unlocks[id]!=null) throw new ArgumentException("Invalid original unlock identity.");
            var record=entry.Value;var primary=record.GetProperty("primary").Deserialize<int[][]>()!;var required=record.GetProperty("levels").Deserialize<int[]>()!;
            var secondary=record.GetProperty("secondary").Deserialize<int[]>()!;var physical=record.GetProperty("derived_physical").Deserialize<int[]>()!;var ether=record.GetProperty("derived_ether").Deserialize<int[]>()!;
            if (primary.Length!=13 || required.Length!=13 || secondary.Length!=12 || physical.Length!=9 || ether.Length!=13) throw new ArgumentException("Invalid original unlock table lengths.");
            foreach (var row in primary) if (row.Length!=7) throw new ArgumentException("Invalid proficiency requirement count.");
            var paths=record.GetProperty("routines");int scaled=paths.GetProperty("scaled_gear").GetInt32();if (scaled is < -1 or >= 20) throw new ArgumentException("Invalid original scaled Gear record.");
            var routines=new UnlockRoutines { Primary=paths.GetProperty("primary").GetBoolean(),Secondary=paths.GetProperty("secondary").GetBoolean(),DerivedPhysical=paths.GetProperty("derived_physical").GetBoolean(),DerivedEther=paths.GetProperty("derived_ether").GetBoolean(),GearDeathblowLevels=paths.GetProperty("gear_deathblow_levels").GetBoolean(),ScaledGear=scaled };
            unlocks[id]=new() { Primary=primary,Levels=required,Secondary=secondary,DerivedPhysical=physical,DerivedEther=ether,Routines=routines };
        }
        return new() { GrowthProfiles=growth,Thresholds=thresholds,ApThresholds=ap,UnlockProfiles=unlocks,ResultCode=1,StandardProgression=source.GetProperty("standard_progression").GetBoolean(),SilentResult=source.GetProperty("silent_result").GetBoolean() };
    }
}
