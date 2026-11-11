using System;
using System.Collections.Generic;
using Wol.Engine.Combat;
using Xeno.Combat;

namespace Xeno.Tests.BattleVm;

internal static partial class UnitTests
{
    private static int _failures, _checks;
    private static readonly List<Action> Extra = new();

    private static void Check(bool condition, string what)
    {
        _checks++;
        if (condition) return;
        _failures++; Console.WriteLine("UNIT FAIL " + what);
    }

    public static int Run()
    {
        _failures = 0; _checks = 0;
        Table();
        Unimplemented();
        Decision();
        foreach (var test in Extra) test();
        Console.WriteLine($"battlevm unit: {_checks} checks, {_failures} failures");
        return _failures == 0 ? 0 : 1;
    }

    /// <summary>A synthetic AI file: every type's table at 0x10, programs 0/2/3 at 0x20.</summary>
    public static EnemyAiScript Script(byte[] code)
    {
        var file = new byte[0x20 + code.Length + 8];
        for (int type = 0; type < 8; type++) BitConverter.TryWriteBytes(file.AsSpan(type * 2), (ushort)0x10);
        ushort[] programs = [0x10, 0xffff, 0x10, 0x10];
        for (int index = 0; index < 4; index++) BitConverter.TryWriteBytes(file.AsSpan(0x10 + index * 2), programs[index]);
        code.CopyTo(file, 0x20);
        return new EnemyAiScript(file);
    }

    private static (XenoWorld World, BattleState Battle, CommandExecutor<XenoWorld, CombatCommand> Commands) Encounter()
    {
        var world = new XenoWorld();
        world.Roster.AddInactive(new CharacterState(0) { Available = true, Hp = 50, MaxHp = 50 });
        world.Roster.SetActive([0]);
        var battle = world.BeginBattle(); battle.Script = new BattleCinematicState();
        battle[4].SetEnemy(new CharacterState(30) { Hp = 40, MaxHp = 40 }); battle[4].EnemyType = 0;
        return (world, battle, new CommandExecutor<XenoWorld, CombatCommand>(new XenogearsCombatRules()));
    }

    private static void Table()
    {
        int commands = 0, clauses = 0;
        foreach (var info in EnemyAiOpcodes.All) { if (info.Kind == EnemyAiOpcodeKind.Command) commands++; else clauses++; }
        Check(commands == 0x74 && clauses == 0x1c, $"table rows: {commands} commands, {clauses} clauses");
        Check(EnemyAiOpcodes.Find(0x01)!.ReturnsCursor && EnemyAiOpcodes.Find(0x2b)!.ReturnsCursor && !EnemyAiOpcodes.Find(0x02)!.ReturnsCursor, "cursor-returning thunks 01/2b");
        Check(EnemyAiOpcodes.Find(0x62)!.Thunk == 0x8007f89c, "62 is the dispatcher's common exit");
        // Every handler sits on a table row of its kind.
        for (int code = 0; code < 0x100; code++)
            if (EnemyAiInterpreter.IsImplemented(code) && code is not (0xfd or 0xff))
                Check(EnemyAiOpcodes.Find(code) is not null, $"handler {code:x2} has a table row");
    }

    private static void Unimplemented()
    {
        var (world, battle, commands) = Encounter();
        try
        {
            EnemyAiInterpreter.Execute(world, commands, Script([0x04, 0x01, 0x05, 0x00, 0x03, 0x01, 0x02, 0x00, 0xfd, 0, 0, 0]), 4, BattleProgram.Turn, 0x20);
            Check(false, "opcode 03 ran without a handler");
        }
        catch (EnemyAiException error)
        {
            Check(error.Code == 0x03 && error.Pc == 0x24 && error.Operands == "03010200" && error.Message.Contains("8007a8b4"), "unimplemented error names opcode, address, bytes and the retail function: " + error.Message);
        }
        Check(battle.Decisions.Enemies[1].Bytes[1] == 5, "instructions before the unimplemented one ran");
        world.EndBattle();
    }

    private static void Decision()
    {
        var (world, battle, commands) = Encounter();
        // 81 byte0==0 -> skip; 80: attack context row (01 01 07 / 01 00 01), delay row (01 00 0e), fd.
        byte[] code = [0x81, 0x00, 0x09, 0x00, 0x01, 0x00, 0x0c, 0x00, 0xfd, 0, 0, 0,
                       0x80, 0, 0, 0, 0x01, 0x01, 0x07, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x00, 0x0e, 0x00, 0xfd, 0, 0, 0];
        var result = EnemyAiInterpreter.Decide(world, commands, Script(code), 4, BattleProgram.Turn);
        var ai = battle.Decisions;
        Check(result.Succeeded, "decision ran: " + result.Error);
        Check(ai.Plan.Count == 2 && ai.Plan[0].Kind == BattleActionKind.Attack && ai.Plan[0].DamageRecord == 7 && ai.Plan[1].Kind == BattleActionKind.Delay, "plan from the contexts");
        Check(ai.ReadySlot == 4 && ai.ReadyProgram == BattleProgram.Turn && ai.TurnSlot == -1, "decision published as ready");
        // Reaction: 62 ends the turn.
        result = EnemyAiInterpreter.Decide(world, commands, Script([0x62, 0, 0, 0, 0xfd, 0, 0, 0]), 4, BattleProgram.Reaction);
        Check(result.Succeeded && ai.ReactionEndsTurn && ai.ReadyProgram == BattleProgram.Reaction, "reaction opcode 62");
        world.EndBattle();
    }
}
