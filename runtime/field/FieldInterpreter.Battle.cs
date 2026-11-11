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
        Register(0x71, static vm =>                                                                                          // 80093568
        {
            if (vm.Host.BattleLaunchBlocked) { vm.Yielded = true; return; }                                                  // 800935e0: retry next frame
            vm.Host.RequestBattle(vm.ImmediateOrVariable(1) & 0xff, null);                                                 // 80059508 is a byte
            vm.Yielded = true; vm.Advance(3);                                                                                // 80093644..80093650
        });
        Register(0x184, static vm =>                                                                                         // 800933f8
        {
            if (vm.Host.BattleLaunchBlocked) { vm.Yielded = true; return; }                                                  // 8009347c: PC back on fe, retry
            int formation = vm.ImmediateOrVariable(2), destination = vm.ImmediateOrVariable(6);                              // 800934b4, 800934e8
            FieldBattleReturn? leave = null;
            if (destination != 0x7fff)
            {
                // 80093500..80093528: the entry (operand +7), the field-change bookkeeping, variable 2 = entry,
                // 8004f34c = destination and 800adb18 = 1: the battle returns to that field instead of resuming this one.
                int entry = vm.ImmediateOrVariable(8);
                vm.FieldChangeBookkeeping();
                vm.Set(2, entry);
                leave = new(destination, entry);
            }
            vm.Host.RequestBattle(formation & 0xff, leave);
            vm.Yielded = true; vm.Advance(10);                                                                               // 8009353c..80093548
        });
    }

    /// <summary>
    /// 80092f44, run before a field is left: variable 4 = the current field (8004f34c &amp; 0x3fff), variable 6 = the
    /// controlled actor's facing octant (8009744c: ((+0x106 + 0x100) &gt;&gt; 9) + 2 &amp; 7 of actor 800b226c), variable 8 =
    /// the camera octant (8009a514: 7 - ((800af98c - 0x100) &gt;&gt; 9) &amp; 7), variable 0x12 += 1.
    /// </summary>
    public void FieldChangeBookkeeping()
    {
        Set(4, Host.CurrentField & 0x3fff);
        Set(6, ((((short)Host.Actor(Host.ControlledActor).Direction106 + 0x100) >> 9) + 2) & 7);
        Set(8, (7 - (((short)Host.Camera.ViewHeading - 0x100) >> 9)) & 7);
        Set(0x12, (short)(Get(0x12) + 1));
    }
}
