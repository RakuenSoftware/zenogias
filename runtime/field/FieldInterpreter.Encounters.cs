namespace Xeno.Field;

/// <summary>Random encounters: f7 arms the field's timers, a7 steps them (80079288). The state is the host's one
/// <see cref="FieldEncounters"/> owner; the chosen formation is handed to the host's battle request.</summary>
public sealed partial class FieldInterpreter
{
    private void RegisterEncounters()
    {
        Register(0xf7, static vm =>                                                           // 8008e85c
        {
            var random = new Xeno.Battling.BattlingRandom(vm.Host.RandomSeed);
            vm.Host.Encounters.Arm(vm.ImmediateOrVariable(1), vm.ImmediateOrVariable(3), ref random); // 800acdec(1), (3); 8008e718
            vm.Host.RandomSeed = random.Seed;
            vm.Advance(5);
        });
    }

    /// <summary>
    /// 80079288, called by a7 (8009f68c) only while 800b2176 is 0 and a direction is held. It steps only while the field
    /// runs with nothing leaving it (800adbdc, 800adbe4, 800adbec nonzero), the music step has no work left (8004f308 !=
    /// -1), encounters are armed (800b2298), no music bank streams (800adb2c != 1) and the field loop runs (byte
    /// 800adb04). A chosen formation is stored (80059508) with its music (800b2290) and the battle is requested
    /// (800adbdc = 0, 800adbd0 = 1).
    /// </summary>
    private void RandomEncounter()
    {
        var encounters = Host.Encounters;
        if (!Host.FieldRunning || Host.WorldMapExitPending || Host.FieldExitStarted || Host.Sound.PendingMusic == -1 || encounters.Period == 0
            || Host.MusicStreaming || !Host.FieldLoopRunning) return;
        var random = new Xeno.Battling.BattlingRandom(Host.RandomSeed);
        bool chosen = encounters.Step(ref random);
        Host.RandomSeed = random.Seed;
        if (chosen) Host.StartEncounter(encounters.Formation);
    }
}
