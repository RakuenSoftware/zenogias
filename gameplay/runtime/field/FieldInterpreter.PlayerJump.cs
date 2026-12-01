// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The player's jump on the walk surface (not 57's scripted arc). a7 launches it (<see cref="JumpControl"/>: +0 bit 0x800,
/// 8009f6a8..8009f90c); the walk (80082bb8, <see cref="Walk"/>) then poses the actor with the jump animation 800b2346 and,
/// while the drawn object's y (model +6) is off its ground (+0x84), gives it the airborne speed +0x82 * 48 (* 96 running)
/// (80082fc0..8008303c); the arc is the sprite program's: its animation start (80023538) clears the velocity words and
/// sets the gravity +0x1c from the header, a1 sets the vertical speed +0x10, 86 waits while it rises and 87 until the
/// object's y reaches the ground the move left in +0x84; c6 01 then raises the travel record's signal (+0x7c +0x0c).
/// The move (80084a40, <see cref="Commit"/>) adds the vertical speed to y and the gravity to the speed while the feet are
/// above the ground (+0 0x1000), and stands the actor on it; the landing test (<see cref="JumpLanded"/>) ends the jump.
/// </summary>
public sealed partial class FieldInterpreter
{
    /// <summary>
    /// 800814b4 (each other actor after its move) / 800848b8 (the controlled actor at the end of its step 80084158): the
    /// drawn object's travel record word +0x0c (field entity +4, +0x7c) reads 1, the signal the jump animation raises once
    /// the object is down (c6 01): the jump ends (+0 &amp;= ~0x800); for the controlled actor the pad driver starts over
    /// first (80035db0). A model object carries no travel record: retail reads its own +0x7c there, which nothing here
    /// models, so a jumping one stops with the actor.
    /// </summary>
    private void JumpLanded(int index, bool controlled)
    {
        var entity = Entities[index];
        if (Host.TravelSignal(index) is not int signal)
        {
            if ((entity.Flags0 & 0x800) != 0) throw Error($"actor {index} jumps (+0 0x800) and its drawn object carries no travel record (+0x7c) for the landing test 800814b4 / 800848b8 to read");
            return;
        }
        if (signal != 1) return;
        if (controlled) Host.ResetPad();                                                           // 800848d8: 80035db0
        entity.Flags0 &= ~0x800u;
    }

    /// <summary>
    /// 800821f4(model, animation, field entity), its script-entity part: for a sprite object (+0x58 bit 0x40) an animation
    /// other than 3 while the launch is off (800b2344 = 0) ends a jump (+0 &amp;= ~0x800, 80082224..80082258); 0xff plays 0;
    /// an animation other than the jump animation 800b2346 ends it as well (8008226c..80082298). The host then starts the
    /// animation (800822a4..8008235c: a Gear actor's mecha slot, a model-like sprite keeps its program, else 800245d8).
    /// </summary>
    private void PlayAnimation(int index)
    {
        var entity = Entities[index];
        if ((entity.ObjectFlags & 0x40) != 0)
        {
            int animation = (short)Host.Actor(index).Animation;
            if (animation != 3 && (short)Host.LaunchEnabled == 0) entity.Flags0 &= ~0x800u;
            if (animation == 0xff) animation = 0;
            if (animation != (short)Host.LaunchAnimation) entity.Flags0 &= ~0x800u;
        }
        Host.ActorChanged(index, ActorChange.Animation);
    }
}
