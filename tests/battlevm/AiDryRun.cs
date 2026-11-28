// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Wol.Engine.Combat;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.BattleVm;

/// <summary>
/// Every program of every formation-fielded enemy type on both discs, run through <see cref="EnemyAiInterpreter.Decide"/>
/// from the disc file on generated encounter states (the type's own disc record, a three-member party, other enemies
/// of the set) for several rand seeds and enemy variable fills. Counts runs, plans and every stop by message.
/// </summary>
internal static class AiDryRun
{
    public static int Run(string[] images, int seeds)
    {
        int runs = 0, decided = 0, actions = 0; var stops = new SortedDictionary<string, (int Count, string Where)>(StringComparer.Ordinal);
        foreach (string image in images)
        {
            using var disc = XenoDisc.OpenImage(image); int number = disc.DiscNumber;
            var used = Scanner.FormationTypes(disc);
            foreach (var group in used.GroupBy(pair => pair.Set).OrderBy(g => g.Key))
            {
                byte[] file; try { file = disc.DirectoryFile(13, group.Key * 2); } catch { continue; }
                var script = new EnemyAiScript(file); var records = EnemyRecord.ReadSet(file);
                foreach (var (_, type) in group)
                    foreach (var phase in new[] { BattleProgram.Turn, BattleProgram.Reaction, BattleProgram.EndTurn })
                    {
                        if (script.Start(type, EnemyAiScript.ProgramOf(phase)) < 0) continue;
                        for (int seed = 0; seed < seeds; seed++)
                        {
                            runs++;
                            var random = new Random(seed * 7919 + type);
                            string? error;
                            try { error = Decide(script, records, type, phase, random, out int planned); if (error is null) { decided++; actions += planned; } }
                            catch (Exception failure) { error = failure.GetType().Name + ": " + failure.Message; }
                            if (error is null) continue;
                            string key = System.Text.RegularExpressions.Regex.Replace(error, @"at 0x[0-9a-f]+|slot \d+|bytes [0-9a-f]+|row \d+", "#");
                            var tally = stops.GetValueOrDefault(key, (0, $"{number}:{group.Key}.{type}.{phase}"));
                            stops[key] = (tally.Item1 + 1, tally.Item2);
                        }
                    }
            }
        }
        foreach (var (key, (count, where)) in stops.OrderByDescending(p => p.Value.Count)) Console.WriteLine($"STOP x{count} (first {where}): {key}");
        Console.WriteLine($"BATTLEVM_AI_DRYRUN runs={runs} decided={decided} stopped={runs - decided} actions={actions} distinct_stops={stops.Count}");
        return 0;
    }

    private static string? Decide(EnemyAiScript script, EnemyRecord[] records, int type, BattleProgram phase, Random random, out int planned)
    {
        planned = 0;
        var world = new XenoWorld { RandomSeed = (uint)random.Next() };
        for (int index = 0; index < 3; index++)
            world.Roster.AddInactive(new CharacterState(index) { Available = true, Hp = random.Next(1, 999), MaxHp = 999, Status7c = random.Next(4) == 0 ? 0x8000 : 0 });
        world.Roster.SetActive([0, 1, 2]);
        var battle = world.BeginBattle(); battle.Script = new BattleCinematicState();
        int slot = 3 + random.Next(3);
        for (int index = 3; index < 7; index++)
        {
            int kind = index == slot ? type : records.FirstOrDefault(r => r.Type != type)?.Type ?? type;
            var record = records.FirstOrDefault(r => r.Type == kind);
            var character = record is null ? new CharacterState(kind) { Hp = 100, MaxHp = 100 } : CharacterState.ReadDisc(kind, CharacterRecordLayout.Fields(record.Character, record.Gear).RootElement);
            battle[index].SetEnemy(character); battle[index].EnemyType = kind; battle[index].Row = random.Next(4);
        }
        for (int index = 0; index < 3; index++) battle[index].Row = random.Next(4);
        var memory = battle.Decisions.Enemies[slot - 3];
        for (int index = 0; index < 16; index++) memory.Bytes[index] = (byte)(random.Next(3) == 0 ? random.Next(256) : random.Next(4));
        for (int index = 0; index < 8; index++) memory.Words[index] = (ushort)(random.Next(2) == 0 ? 1 << random.Next(7) : random.Next(4));
        var commands = new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules());
        var result = EnemyAiInterpreter.Decide(world, commands, script, slot, phase);
        planned = battle.Decisions.Plan.Count;
        world.EndBattle();
        return result.Succeeded ? null : result.Error;
    }
}
