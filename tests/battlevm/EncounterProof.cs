using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Wol.Engine.Combat;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno.Tests.BattleVm;

/// <summary>
/// An installed encounter (the old pipeline's `.combat.json`) played twice from the same states: once with its
/// converted decisions, once with the enemy set's AI file read from the disc (<see cref="EnemyAiInterpreter"/>). Every
/// enemy's turn is decided, then acted (BeginSequence, Calculate, playback to FinishSequence) on the live party; the
/// plans, enemy variables, rand seed and the party's HP must agree turn by turn.
/// </summary>
internal static class EncounterProof
{
    public static int Run(string combat, string image, int turns)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(combat));
        var source = document.RootElement;
        int set = source.GetProperty("source").GetProperty("enemy_set").GetInt32();
        byte[] file;
        using (var disc = XenoDisc.OpenImage(image)) file = disc.DirectoryFile(13, set * 2);
        string hash = Convert.ToHexStringLower(SHA256.HashData(file));
        if (hash != source.GetProperty("source").GetProperty("sha256").GetString()) { Console.WriteLine($"enemy set {set}: disc file differs from the installed source"); return 1; }
        var script = new EnemyAiScript(file);
        var converted = Build(source, null); var disc_ = Build(source, script);
        int decisions = 0, actions = 0, hits = 0;
        for (int turn = 0; turn < turns; turn++)
            foreach (var enemy in source.GetProperty("enemies").EnumerateArray())
            {
                int slot = enemy.GetProperty("slot").GetInt32();
                uint seed = (uint)(turn * 7919 + slot);
                string a = Act(converted, slot, seed), b = Act(disc_, slot, seed);
                if (a != b) { Console.WriteLine($"MISMATCH turn {turn} slot {slot}:\n converted {a}\n disc      {b}"); return 1; }
                decisions++; actions += disc_.Encounter.State.Decisions.Plan.Count;
                if (turn == 0) Console.WriteLine($"slot {slot}: {b}");
                if (a.Contains("hit")) hits++;
            }
        Console.WriteLine($"BATTLEVM_ENCOUNTER combat={Path.GetFileName(combat)} enemy_set={set} disc_file_sha256_matches=1 turns={turns} decisions={decisions} identical=1 party_damaged_turns={hits}");
        return 0;
    }

    private sealed record Side(XenoWorld World, BattleEncounter Encounter, CommandExecutor<XenoWorld, CombatCommand> Executor);

    private static Side Build(JsonElement source, EnemyAiScript? script)
    {
        var world = new XenoWorld();
        var characters = source.GetProperty("party_attacks").EnumerateArray().Select(p => p.GetProperty("character").GetInt32()).Distinct().ToArray();
        foreach (int id in characters)
        {
            int gear = source.GetProperty("party_attacks").EnumerateArray().Where(p => p.GetProperty("character").GetInt32() == id && p.TryGetProperty("gear", out var g) && g.GetInt32() >= 0).Select(p => p.GetProperty("gear").GetInt32()).DefaultIfEmpty(-1).First();
            var record = new CharacterState(id) { Available = true, Hp = 900, MaxHp = 900, Agility = 10, Defence = 10, Evade = 5 };
            if (gear >= 0) { record.Gear.Id = gear; record.Gear.Hp = record.Gear.MaxHp = 1800; record.Mounted = true; }
            world.Roster.AddInactive(record);
        }
        world.Roster.SetActive(characters);
        var executor = new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules());
        var encounter = new BattleEncounter(world, source, executor, script);
        encounter.State.Script ??= new BattleCinematicState();
        return new(world, encounter, executor);
    }

    private static string Act(Side side, int slot, uint seed)
    {
        var (world, encounter, executor) = side; var state = encounter.State;
        world.RandomSeed = seed;
        for (int member = 0; member < 3; member++) if (state[member].Filled) { state[member].Character.Hp = 900; state[member].Character.Gear.Hp = 1800; state[member].Character.Status7c = state[member].Character.Gear.Status7c = 0; }
        var decided = encounter.Decide(slot, BattleProgram.Turn);
        if (!decided.Succeeded) return "decide failed: " + decided.Error;
        var ai = state.Decisions; var memory = ai.Enemies[slot - 3];
        string plan = string.Join(",", ai.Plan.Select(p => $"{p.Kind}:{p.DamageRecord}:{p.Animation}:{p.Name}:{p.Argument}:{p.TargetMask}"));
        string text = $"plan[{plan}] bytes[{string.Join(",", memory.Bytes)}] words[{string.Join(",", memory.Words)}] seed={world.RandomSeed:x8} ready={ai.ReadySlot}/{ai.ReadyProgram}";
        // Act: the enemy's turn plays out on the live party.
        var queue = state.Queue; queue.ExpectedActor = state[slot]; queue.ExpectedProgram = BattleProgram.Turn; queue.Requested++;
        var begun = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.BeginSequence, state[slot]));
        if (!begun.Succeeded) return text + " begin failed: " + begun.Error;
        var calculated = encounter.Calculate(slot);
        if (!calculated.Succeeded) return text + " calculate failed: " + calculated.Error;
        var advanced = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.AdvanceSequence));
        for (int guard = 0; advanced.Succeeded && queue.Playback.Phase == SequencePhase.Playing && guard < 256; guard++)
        {
            queue.Playback.Acknowledge(queue.Playback.Requested);
            advanced = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.AdvanceSequence));
        }
        if (!advanced.Succeeded) return text + " advance failed: " + advanced.Error;
        var finished = executor.ExecuteImmediate(world, new CombatCommand(CombatOperation.FinishSequence));
        if (!finished.Succeeded) return text + " finish failed: " + finished.Error;
        string hp = string.Join(",", Enumerable.Range(0, 3).Where(m => state[m].Filled).Select(m => $"{state[m].Character.Hp}/{state[m].Character.Gear.Hp}"));
        bool hit = Enumerable.Range(0, 3).Any(m => state[m].Filled && (state[m].Character.Hp < 900 || state[m].Character.Gear.Hp < 1800));
        return text + $" party[{hp}] seed_after={world.RandomSeed:x8}{(hit ? " hit" : "")}";
    }
}
