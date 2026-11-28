// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Combat;

namespace Xeno;

public sealed partial class XenoWorld
{
    /// <summary>
    /// Party identity 11, Margie. Field fe 18 (8008bdd8) stores her identity in a free party slot word
    /// (80062590..) and 800a31e8 mirrors it to [8005a39c]+0x1d34; when no slot is free only bit 11 of the
    /// recruited word (+0x1d30) is set. The kernel holds eleven 0xa4-byte character records (+0x26c..+0x977),
    /// so she has no record: battle setup (801e5384) and both party menus (801c6b54, 801c55f0) mask the
    /// recruited and frame words with 0x7ff before they admit a slot. She is membership, not a character.
    /// </summary>
    public const int FieldGuest=11;
    public const int EmptyPartySlot=255;
    /// <summary>Bit 11 of [8005a39c]+0x1d30.</summary>
    public bool GuestRecruited;
    private int _guestAhead=-1;
    /// <summary>The guest's party slot, or -1 while she holds none. Roster members keep their order around her.</summary>
    public int GuestSlot => _guestAhead<0?-1:Math.Min(_guestAhead,Roster.Active.Count);
    /// <summary>Occupied party slots (80062590..80062598): the active roster records and the guest.</summary>
    public int PartyCount => Roster.Active.Count+(_guestAhead<0?0:1);

    /// <summary>The identity in a party slot; 255 for an empty slot.</summary>
    public int PartyIdentity(int slot)
    {
        if ((uint)slot>=3) throw new ArgumentOutOfRangeException(nameof(slot));
        int guest=GuestSlot;
        if (slot==guest) return FieldGuest;
        int index=guest>=0 && slot>guest?slot-1:slot;
        return index<Roster.Active.Count?Roster.Active[index].Id:EmptyPartySlot;
    }

    /// <summary>The roster record in a party slot. The guest's slot and an empty slot have none.</summary>
    public CharacterState? PartyRecord(int slot)
    {
        if ((uint)slot>=3) throw new ArgumentOutOfRangeException(nameof(slot));
        int guest=GuestSlot;
        if (slot==guest) return null;
        int index=guest>=0 && slot>guest?slot-1:slot;
        return index<Roster.Active.Count?Roster.Active[index]:null;
    }

    /// <summary>8009fa00: the slot holding an identity, or -1.</summary>
    public int PartySlot(int identity)
    {
        for (int slot=0;slot<3;slot++) if (PartyIdentity(slot)==identity) return identity==EmptyPartySlot?-1:slot;
        return -1;
    }

    /// <summary>Place an identity in the first free slot. The same roster record moves between the banks; the guest moves nothing.</summary>
    public bool JoinParty(int identity)
    {
        if (Battle!=null) throw new InvalidOperationException("Field party changes require a retired encounter.");
        if (identity==FieldGuest)
        {
            if (_guestAhead>=0) return false;
            if (PartyCount>=Roster.Capacity) throw new InvalidOperationException("The party has no free slot.");
            _guestAhead=Roster.Active.Count; return true;
        }
        for (int member=0;member<Roster.Active.Count;member++) if (Roster.Active[member].Id==identity) return false;
        if (PartyCount>=Roster.Capacity) throw new InvalidOperationException("The party has no free slot.");
        bool changed=Roster.Activate(identity);
        if (changed) Roster.Get(identity).Mounted=false;
        return changed;
    }

    /// <summary>Empty an identity's slot; later slots close up, as the active roster's order already does.</summary>
    public bool LeaveParty(int identity)
    {
        if (Battle!=null) throw new InvalidOperationException("Field party changes require a retired encounter.");
        if (identity==EmptyPartySlot) return false;
        if (identity==FieldGuest) { bool present=_guestAhead>=0; _guestAhead=-1; return present; }
        int index=-1;
        for (int member=0;member<Roster.Active.Count;member++) if (Roster.Active[member].Id==identity) { index=member; break; }
        if (index<0) return false;
        int guest=GuestSlot; Roster.Deactivate(identity);
        if (guest>=0) _guestAhead=index<guest?guest-1:guest;
        return true;
    }

    /// <summary>Restore saved guest membership after the active roster.</summary>
    public void RestoreGuest(bool recruited,int slot)
    {
        if (slot< -1 || slot>Roster.Active.Count || (slot>=0 && Roster.Active.Count>=Roster.Capacity)) throw new ArgumentException("The saved field guest has no party slot.");
        GuestRecruited=recruited; _guestAhead=slot;
    }
}
