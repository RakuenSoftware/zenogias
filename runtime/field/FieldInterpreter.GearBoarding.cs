namespace Xeno.Field;

/// <summary>
/// A party member boards its Gear in the field: fe 1f (8009fdd4) run by the Gear actor, through 800ad4d4. The member and
/// the Gear actor exchange their drawn objects, so the member's actor walks on as the Gear; the Gear actor keeps the
/// member's object, hidden.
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
    /// gain 0x20 (hidden, 800ad640); the member's +0 gains 0x200 and loses 0x501; +0x22b1 + slot = 1; the slot's Gear actor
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
        rider.Flags0 = (rider.Flags0 | 0x200) & ~0x501u;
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
}
