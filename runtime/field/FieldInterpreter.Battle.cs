namespace Xeno.Field;

/// <summary>
/// Battle requests: 71 (80093568) and fe 84 (800933f8) launch formation n of the field's encounter block with the
/// scripted entry mode. In the fe table the retail handler sees the PC on the second byte, so its operand offsets and
/// advances are one less than written here.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterBattle()
    {
        Register(0x17f, static vm => vm.WaitBattleRequest());                                                  // fe 7f, 8008a244
        // fe b8 (80087de0): byte +2 0 sets the encounter entry mode 800b2355, otherwise the scripted one 800b2356, to the
        // operand (800acdec ex +2).
        Register(0x1b8, static vm => { vm.Host.SetBattleEntryMode(vm.U8(2) != 0, vm.ImmediateOrVariable(3)); vm.Advance(5); });
        // fe b7 (80087e5c): 800b234c (0xff at field start 80070694) = the operand: the battle request (80079938) takes it,
        // unless 0xff, instead of the controlled actor's material bits 0xc0 as the battle's 80059179.
        Register(0x1b7, static vm => { vm.Host.BattleGround = (short)vm.ImmediateOrVariable(2); vm.Advance(4); });
        Register(0x71, static vm =>                                                                                          // 80093568
        {
            if (!vm.BattleLaunchReady()) { vm.Yielded = true; return; }                                                       // 800935e0: retry next frame
            vm.LaunchBattle(vm.ImmediateOrVariable(1), null);
            vm.Yielded = true; vm.Advance(3);                                                                                // 80093644..80093650
        });
        Register(0x184, static vm =>                                                                                         // 800933f8
        {
            if (!vm.BattleLaunchReady()) { vm.Yielded = true; return; }                                                       // 8009347c: PC back on fe, retry
            int formation = vm.ImmediateOrVariable(2), destination = vm.ImmediateOrVariable(6);                              // 800934b4, 800934e8
            FieldBattleReturn? leave = null;
            if (destination != 0x7fff)
            {
                // 80093500..80093528: the entry (operand +7), the field-change bookkeeping, variable 2 = entry,
                // 8004f34c = destination and 800adb18 = 1: the battle returns to that field instead of resuming this one.
                int entry = vm.ImmediateOrVariable(8);
                vm.FieldChangeBookkeeping();
                vm.Set(2, entry);
                vm.Host.Control.Field = destination;
                leave = new(destination, entry);
            }
            vm.LaunchBattle(formation, leave);
            vm.Yielded = true; vm.Advance(10);                                                                               // 8009353c..80093548
        });
    }

    /// <summary>fe 7f (8008a244): waits (PC kept) while 800adb88 says a battle was requested, else 2 bytes; either way
    /// the actor's frame ends.</summary>
    private void WaitBattleRequest()
    {
        Yielded = true;
        if (!Host.Control.BattleRequested) Advance(2);
    }

    /// <summary>The launch guard of 71 / fe 84 (80093574..800935d8): 800adbdc, 800adbe4 and 800adbec set and the field not
    /// busy (800adb2c clear, [8004f308] != -1, 800adb90 clear).</summary>
    private bool BattleLaunchReady() => Host.Control is { Running: not 0, Ready: not 0, Exit: not 0 } && !Host.FieldBusy;

    /// <summary>800935f4..80093640 / 800934a4..800934e4: 800adbdc = 800adbe0 = 0, and the request (8005954c = 800b2356,
    /// 80059508 = the formation byte, 800594f8 = 0, 800adb88 = 1) goes to the host.</summary>
    private void LaunchBattle(int formation, FieldBattleReturn? leave)
    {
        Host.Control.Running = 0; Host.Control.Prepared = 0; Host.Control.BattleRequested = true;
        Host.RequestBattle(formation & 0xff, leave);
    }
}
