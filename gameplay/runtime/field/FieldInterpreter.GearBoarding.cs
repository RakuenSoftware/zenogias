// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// A party member boards its Gear in the field (fe 1f, 8009fdd4 -> 800ad4d4) or leaves it (fe 20, 8009fe4c -> 800acfd0).
/// Boarding: the member and the Gear actor exchange their drawn objects, so the member's actor walks on as the Gear; the
/// Gear actor keeps the member's object, hidden. Leaving: the objects go back, and the Gear actor stands where the member
/// stood, as it stood.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterGearBoarding()
    {
        // fe 1f (8009fdd4): the party slot whose Gear actor (8006f990, 8009fc10) is the running actor; with one, and its
        // member on foot (campaign +0x22b1 + slot == 0), 800ad4d4(slot); 2 bytes.
        Register(0x11f, static vm =>
        {
            int slot = vm.GearSlotOf(vm.Actor);
            if (slot != 0xff && !vm.Host.PartySlotInGear(slot)) vm.BoardGear(slot);
            vm.Advance(2);
        });
        // fe 20 slot (8009fe4c): with a character in party slot "slot" (80062590, byte +1) riding its Gear (+0x22b1 + slot),
        // 800acfd0(slot): the member leaves it; 3 bytes.
        Register(0x120, static vm =>
        {
            int slot = vm.U8(2);
            if (slot > 2) throw vm.Error($"fe 20 names party slot {slot}: retail reads 80062590 + 4*{slot} and the campaign byte +0x22b1 + {slot}");
            if (vm.Host.PartyCharacter(slot) != 0xff && vm.Host.PartySlotInGear(slot)) vm.LeaveGear(slot);
            vm.Advance(3);
        });
    }

    /// <summary>8009fc10: the first party slot whose Gear actor (8006f990 + 4*slot) is <paramref name="actor"/>, 0xff for none.</summary>
    private int GearSlotOf(int actor)
    {
        for (int slot = 0; slot < 3; slot++) if (GearActors[slot] == actor) return slot;
        return 0xff;
    }

    /// <summary>
    /// 800ad4d4(slot): the member of party slot <paramref name="slot"/> (8005a444) boards. The running actor and the member
    /// exchange their drawn objects (field entity +4, 800ad510..800ad578); the object the member now draws stands at the
    /// member's place (+0x20 / +0x24 / +0x28 into the object's +0..+8, 800ad57c..800ad62c); the running actor's object flags
    /// gain 0x20 (hidden, 800ad640); the member's +0 gains 0x200 and loses 0x500; +0x22b1 + slot = 1; the slot's Gear actor
    /// (8006f990) and the member lose +0 0x1800; both play their +0xe6 animation (+0xe8 = +0xe6, 800821f4); the Gear actor's
    /// particle groups stop emitting (800a98e8(gear, 0)); 8009fee4 records the slot's Gear place.
    /// </summary>
    private void BoardGear(int slot)
    {
        int member = Host.PartyActor(slot), gear = GearActors[slot];
        Target(member, "800ad4d4 (member)"); Target(gear, "800ad4d4 (Gear actor)");
        Host.SwapDrawnObjects(Actor, member);
        Host.Actor(member).ModelPosition = Host.ActorPosition(member);
        Entity.ObjectFlags |= 0x20; Host.ActorVisible(Actor, false);
        var rider = Entities[member];
        rider.Flags0 = (rider.Flags0 | 0x200) & ~0x500u;   // 800ad694: and with -0x501, that is ~0x500
        Host.BoardGear(slot);
        Entities[gear].Flags0 &= ~0x1800u; rider.Flags0 &= ~0x1800u;
        foreach (int index in (int[])[gear, member])
        {
            var words = Host.Actor(index);
            words.Animation = words.IdleAnimation;
            PlayAnimation(index);
        }
        Host.StopParticles(gear, 0);
        RecordGearPlace(slot);
    }

    /// <summary>8009fee4(slot): with an actor in the slot (8005a444) variables 0x2a + 6*slot = (8004f34c &amp; 0xfff) | its
    /// layer (+0x10) &lt;&lt; 14, 0x2c + 6*slot = its x (+0x22), 0x2e + 6*slot = its z (+0x2a): where the slot's Gear stands
    /// (5c reads them).</summary>
    private void RecordGearPlace(int slot)
    {
        int actor = Host.PartyActor(slot);
        if (actor == 0xff) return;
        var at = Host.ActorPosition(actor);
        Set(0x2a + 6 * slot, Host.CurrentField & 0xfff | Host.ActorLayer(actor) << 14);
        Set(0x2c + 6 * slot, (short)(at.X >> 16));
        Set(0x2e + 6 * slot, (short)(at.Z >> 16));
    }

    /// <summary>
    /// 800acfd0(slot): the member of party slot <paramref name="slot"/> (8005a444) leaves its Gear. +0x22b1 + slot = 0; the
    /// slot's Gear actor (8006f990) and the member exchange their drawn objects back (800ad00c..800ad08c); the Gear actor's
    /// object flags = (flags &amp; 0xf07f) | 0x200 without 0x20 (shown) and its +0 loses 1 (it runs again); 800a0524 stands it
    /// where the member stands; the member's object stands at the member's place; the member's +0 gains 0x400 and loses 0x300;
    /// both lose +0 0x1800; the Gear actor takes the member's facing (+0x108, +0x106); both +0xe8 = +0xe6, the Gear actor
    /// plays animation 6 and the member its +0xe6 (800821f4); 8009fee4 records the Gear's place; the Gear actor's particle
    /// groups stop emitting (800a98e8(gear, 0)).
    /// </summary>
    private void LeaveGear(int slot)
    {
        int member = Host.PartyActor(slot), gear = GearActors[slot];
        Target(member, "800acfd0 (member)"); Target(gear, "800acfd0 (Gear actor)");
        Host.LeaveGear(slot);
        Host.SwapDrawnObjects(gear, member);
        var mount = Entities[gear]; var rider = Entities[member];
        mount.ObjectFlags = (ushort)((mount.ObjectFlags & 0xf07f) | 0x200);
        mount.ObjectFlags &= 0xffdf; Host.ActorVisible(gear, true);
        mount.Flags0 &= ~1u;
        StandAt(gear, member);
        Host.Actor(member).ModelPosition = Host.ActorPosition(member);
        rider.Flags0 |= 0x400; rider.Flags0 &= ~0x300u;   // 800ad27c: and with -0x301, that is ~0x300
        mount.Flags0 &= ~0x1800u; rider.Flags0 &= ~0x1800u;
        var gearWords = Host.Actor(gear); var memberWords = Host.Actor(member);
        gearWords.Direction108 = memberWords.Direction108; gearWords.Direction106 = memberWords.Direction106;
        Host.ActorChanged(gear, ActorChange.Direction);
        gearWords.Animation = gearWords.IdleAnimation; memberWords.Animation = memberWords.IdleAnimation;
        // 800821f4(gear object, 6, gear): the Gear plays animation 6 while its +0xe8 holds +0xe6.
        ushort kept = gearWords.Animation; gearWords.Animation = 6; PlayAnimation(gear); gearWords.Animation = kept;
        PlayAnimation(member);
        RecordGearPlace(slot);
        Host.StopParticles(gear, 0);
    }

    /// <summary>800a0524(actor, from): <paramref name="actor"/> takes <paramref name="from"/>'s walk state, its triangle on
    /// each layer (+8..+0xe), layer (+0x10), held height (+0xec), walk height (+0x72), surface normal (+0x50..+0x58) and
    /// position (+0x20..+0x28); its drawing matrix (field entity +0xc..+0x1c, 8007409c / 80074078); and its object stands at
    /// the position (object +0..+8).</summary>
    private void StandAt(int actor, int from)
    {
        var to = Host.Actor(actor); var source = Host.Actor(from);
        source.Triangles.CopyTo(to.Triangles, 0);
        Host.SetActorLayer(actor, Host.ActorLayer(from));
        to.Elevation = source.Elevation; to.WalkHeight = source.WalkHeight;
        Host.SetSurfaceNormal(actor, Host.SurfaceNormal(from));
        var at = Host.ActorPosition(from);
        Host.MoveActorTo(actor, at);
        Host.CopyActorMatrix(actor, from);
        to.ModelPosition = at;
    }
}
