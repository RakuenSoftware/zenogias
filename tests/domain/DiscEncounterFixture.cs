// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.Domain;

/// <summary>
/// An encounter of the --encounters fixture, built from the disc as the game loads it: the formation row of the field's
/// encounter block, its document from <see cref="BattleEncounterSource"/> with the world's live party
/// (<see cref="BattleEncounter.LiveFighters"/>), and the enemy set's AI programs (directory 13 file 2s). The formation's
/// battle event is not installed: these contracts drive the battle loop without an event host.
/// </summary>
internal static class DiscEncounterFixture
{
    public static XenoDisc Disc(JsonElement fixture) => XenoDisc.OpenImage(fixture.GetProperty("disc").GetString()!);

    public static BattleEncounter Load(XenoWorld world, XenoDisc disc, JsonElement reference, CommandExecutor<XenoWorld, CombatCommand> executor, out JsonDocument document)
    {
        int field = reference.GetProperty("field").GetInt32(), formation = reference.GetProperty("formation").GetInt32();
        var encounters = FieldArchive.Load(disc, field).Encounters;
        var row = new BattleFormation(BattleArenaSource.Formation(encounters, formation));
        document = BattleEncounterSource.Build(disc, field, encounters, formation, BattleEncounter.LiveFighters(world, (row.Flags & BattleEncounterSource.EscortFlag) != 0));
        var script = new EnemyAiScript(disc.DirectoryFile(BattleSource.EnemyDirectory, row.EnemySet * 2));
        return new BattleEncounter(world, document.RootElement, executor, script);
    }
}
