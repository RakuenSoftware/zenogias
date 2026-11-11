namespace Xeno.Field;

/// <summary>
/// The exit opcode 47 (80092ea0): an exit actor's script (usually its contact entry) sends the controlled actor out of the
/// field. One handler; the walk goes through the host's one actor mover (the scene's walk surface and collision).
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterExits()
    {
        // 47 field entry (80092ea0): waits (yield, PC kept) while 800adbdc or 800adbe4 is clear or the field is busy
        // (800adb2c, 8004f308 == -1, 800adb90); then 800a0c4c (the controlled actor's +0 |= 0x80) and the exit walk
        // 80092894(0x3e0, 0, 0, 0). The PC stays on the 47 until the walk ends (+6).
        Register(0x47, static vm =>
        {
            var control = vm.Host.Control;
            if (control.Running == 0 || control.Ready == 0 || vm.Host.FieldBusy) { vm.Yielded = true; return; }
            int controlled = vm.Host.ControlledActor;
            if ((uint)controlled >= (uint)vm.Entities.Length) throw vm.Error($"47: the controlled actor {controlled} has no script entity");
            vm.Entities[controlled].Flags0 |= 0x80;   // 800a0c4c
            vm.ExitWalk(0x3e0);
        });
    }

    /// <summary>
    /// 80092894(angle, 0, 0, 0), the exit walk of the controlled actor (800b226c) as 47 runs it:
    /// 800b2176 = -1; the actor's +4 |= 0x38 and its drawn object's speed +0x18 = 0x80000 (8 units a frame). On the first
    /// run (800adbec still set) the change is recorded as 98 records it (80092f44: variables 4/6/8/0x12), with variable 2 =
    /// entry (operand 4) and 8004f34c = field (operand 2), 800adbec = 0. The goal is the running (exit) actor's point plus
    /// its forward vector (+0x60/+0x64) plus 40 units at its facing (field entity +0x52) + angle - 0x400: x + (rcos * 40)
    /// &gt;&gt; 12 (8003f8cc), z - (rsin * 40) &gt;&gt; 12 (8003f8b0). Within 16 units (2 * |8|, 80099a8c / 80099a4c) of
    /// it, or after 0x41 frames without moving (+0x6e counts frames the position equals +0x68..+0x6c), the actor stops
    /// (+0x104 / +0x106 = +0x106 | 0x8000, speed 0, animation 0 through 800821f4), its running slot's state becomes 0xffff
    /// (flags &amp; 0xfe7fffff), +0 loses 0x200000, +0x6e = 0 and the PC moves past the 47 (+6). Otherwise it walks
    /// towards the goal: +0x104 / +0x106 = -ratan2(dz, dx) &amp; 0xfff (8007b694). Either way the frame ends (800b00c0).
    /// </summary>
    private void ExitWalk(int angle)
    {
        var control = Host.Control;
        control.PlayerHold = -1;                                                             // 800928e4
        int controlled = Host.ControlledActor;
        var entity = Entities[controlled]; var walker = Host.Actor(controlled);
        entity.Flags4 |= 0x38;                                                               // 8009291c
        walker.ObjectSpeed = 0x80000;                                                        // 80092924
        var here = Host.ActorPosition(controlled).Integer;
        int x0 = (short)here.X, z0 = (short)here.Z;                                          // +0x22 / +0x2a
        if (control.Running == 0 || control.Ready == 0) Yielded = true;                      // 80092938..80092964
        if (control.Exit != 0)                                                               // 80092968: record once
        {
            int entry = ImmediateOrVariable(4), field = ImmediateOrVariable(2);
            RecordFieldChange();
            control.Exit = 0;
            Set(2, entry);
            control.Field = field;
            Host.FieldChangeRequested();
        }
        var exit = Host.Actor(Actor); var point = Host.ActorPosition(Actor).Integer;
        int facing = (short)exit.RotationY + angle - 0x400;
        int goalX = (short)(exit.ForwardX + (short)point.X) + ((Xeno.Battling.BattlingMath.Cos(facing) * 40) >> 12);
        int goalZ = (short)(exit.ForwardZ + (short)point.Z) + (-(Xeno.Battling.BattlingMath.Sin(facing) * 40) >> 12);
        int dx = goalX - x0, dz = goalZ - z0;
        int distance = Xeno.Battling.BattlingMath.SquareRoot0(unchecked(dx * dx + dz * dz));   // 80099a4c (Square0 + SquareRoot0)
        bool arrived = distance <= 16;                                                       // 80092a60: 2 * 80099a8c(8)
        if (!arrived)
        {
            if (walker.Previous == here) walker.StuckFrames++; else walker.StuckFrames = 0;   // 80092b40..80092b90
            walker.Previous = here;
            arrived = (short)walker.StuckFrames >= 0x41;
        }
        Yielded = true;
        if (arrived)
        {
            ushort stand = (ushort)(walker.Direction106 | 0x8000);
            walker.Direction = stand; walker.Direction106 = stand;                           // 80092a6c..80092a7c
            walker.ObjectSpeed = 0; walker.Animation = 0;                                    // 80092a80, 80092a84
            Host.ActorChanged(controlled, ActorChange.Direction);
            Host.ActorChanged(controlled, ActorChange.Animation);                            // 800821f4
            var slot = entity.Current;
            slot.State = 0xffff; slot.Flags &= 0xfe7fffff;                                   // 80092ad8..80092af8
            entity.Flags0 &= ~0x200000u;                                                     // 80092b04
            walker.StuckFrames = 0;                                                          // 80092b28
            Advance(6);
            return;
        }
        ushort heading = (ushort)(-Host.Ratan2(dz, dx) & 0xfff);                             // 8007b694
        walker.Direction = heading; walker.Direction106 = heading;
        Host.ActorChanged(controlled, ActorChange.Direction);
    }

    /// <summary>80092f44: the record of a field change, shared by 98 and the exit walk: variable 4 the field left, 6 the
    /// controlled actor's direction sector ((((+0x106 + 0x100) &gt;&gt; 9) + 2) &amp; 7), 8 the camera sector
    /// ((7 - ((800af98c - 0x100) &gt;&gt; 9)) &amp; 7), variable 0x12 + 1.</summary>
    private void RecordFieldChange()
    {
        Set(4, Host.Control.Field & 0x3fff);
        Set(6, ((((short)Host.Actor(Host.ControlledActor).Direction106 + 0x100) >> 9) + 2) & 7);   // 8009744c: 800b226c's +0x106
        Set(8, (7 - (((short)Host.Camera.ViewHeading - 0x100) >> 9)) & 7);          // 8009a514
        Set(0x12, (short)(Get(0x12) + 1));
    }
}
