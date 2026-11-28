// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>
/// Party staging: a character joins (fe 18 / fe c6 stage the read of its drawing, fe 1a binds it and re-creates its
/// actor, 8008b978) or leaves (fe 19, 8008c334). The staging words 800adbc4 / 800adbc8 / 800adbcc are the
/// interpreter's; the party slots, their in-Gear bytes, drawings and the recruited word are the host's (the one party).
/// </summary>
public sealed partial class FieldInterpreter
{
    /// <summary>800adbc4: a party drawing read is staged (1) until fe 1a binds it (0xff none).</summary>
    public int StagedLoad = 0xff;
    /// <summary>800adbc8 / 800adbcc: the staged character and its party slot (8008a7dc).</summary>
    public int StagedCharacter, StagedSlot;

    private void RegisterParty()
    {
        Register(0x118, static vm => vm.JoinParty(vm.U8(2), 3, 5));                                  // fe 18, 8008bdd8
        Register(0x1c6, static vm =>                                                                 // fe c6, 8008bc80
        {
            if (vm.StagedLoad != 0xff || vm.Host.MusicStreaming || vm.Host.DiscBusy) { vm.Park(); return; }
            int character = vm.ImmediateOrVariable(2);                                               // 800acdec(1)
            if (character == 0xff) { vm.Advance(6); return; }
            vm.JoinParty(character, 4, 6);
        });
        Register(0x11a, static vm => vm.BindStagedMember());                                         // fe 1a, 8008b894
        Register(0x119, static vm => vm.LeaveParty());                                               // fe 19, 8008c334
        Register(0x91, static vm =>                                                                  // 800964b0
        {
            // Byte +1 is one of the party slots' characters (80062590 + 4*slot, u32): next instruction; else jump to u16 +2.
            int character = vm.U8(1);
            for (int slot = 0; slot < 3; slot++)
                if (vm.Host.PartyCharacter(slot) == character) { vm.Advance(4); return; }
            vm.Entity.Pc = (ushort)vm.U16(2);
        });
        Register(0x5c, static vm => vm.BindGearActor());                                             // 800a0228
        Register(0x1b5, static vm => { vm.Host.PartyPlacing = (ushort)(vm.Host.PartyPlacing + 1); vm.Advance(2); });   // fe b5, 80087fa4
        Register(0x143, static vm => { vm.Trail.KeepUp = 1; vm.Advance(2); });                       // fe 43, 8009b15c: 800b21cf = 1
        Register(0x144, static vm =>                                                                 // fe 44, 8009b184
        {
            vm.Trail.KeepUp = 0; vm.Host.PartyActorsSuspended = false;                               // 800b21cf, 800b21cc
            vm.RestartTrail();
            vm.Advance(2);
        });
        Register(0x124, static vm => vm.GatherParty());                                              // fe 24, 8009b210
        Register(0x123, static vm => vm.PlaceParty());                                               // fe 23, 8009b398
    }

    /// <summary>The handler parks on its own instruction for the frame (pc back on it, 800b00c0 = 1).</summary>
    private void Park() => Yielded = true;

    /// <summary>
    /// fe 18 (8008bdd8) / fe c6 (8008bc80): while a load is staged (800adbc4), music streams (800adb2c) or the disc reader
    /// is busy (8008a558) the instruction waits. Otherwise the first party slot that is empty (8008a790; -1 when the
    /// character already holds an earlier one or none is free) takes the character with its in-Gear byte cleared
    /// (80062590 + 4*slot, campaign +0x22b1 + slot) and the read of its drawing is staged (8008a7dc); the script continues
    /// at <paramref name="placed"/> (the fe 1a that binds it). A character not placed only becomes recruited (campaign
    /// +0x1d30 bit) and the script skips that fe 1a (<paramref name="skipped"/>).
    /// </summary>
    private void JoinParty(int character, int placed, int skipped)
    {
        if (StagedLoad != 0xff || Host.MusicStreaming || Host.DiscBusy) { Park(); return; }
        int slot = -1;
        for (int index = 0; index < 3; index++)                                                      // 8008a790
        {
            int member = Host.PartyCharacter(index);
            if (member == character) break;
            if (member == 0xff) { slot = index; break; }
        }
        if (slot < 0) { Recruit(character); Advance(skipped); return; }
        Host.JoinParty(slot, character);
        StageDrawing(character, slot);
        Advance(placed);
    }

    /// <summary>Campaign +0x1d30 (a halfword) |= 1 &lt;&lt; character (sllv: the low five bits of the shift; past bit 15 nothing).</summary>
    private void Recruit(int character)
    {
        Host.RecruitedBits = (Host.RecruitedBits | 1 << (character & 31)) & 0xffff;
    }

    /// <summary>
    /// 8008a7dc: 800adbcc = slot, 800adbc8 = character; the slot's drawing (8006fabc + 4*slot) is the character, or in a
    /// Gear field (8004f34c &amp; 0xc000) its Gear (8001acf0: campaign +0x30c + 0xa4*character; 0xff counts as 0) + 0x10;
    /// directory 4 file drawing + 5 is read (800295d8; 80028a60 waits for it at field start); 800adbc4 = 1.
    /// </summary>
    private void StageDrawing(int character, int slot)
    {
        StagedSlot = slot; StagedCharacter = character;
        int drawing = character;
        if ((Host.CurrentField & 0xc000) != 0)
        {
            int gear = Host.CharacterGear(character);
            drawing = (gear == 0xff ? 0 : gear) + 0x10;
        }
        Host.ReadPartyDrawing(slot, drawing);
        StagedLoad = 1;
    }

    /// <summary>
    /// fe 1a (8008b894): with nothing staged (800adbc4 = 0xff) or the disc reader busy it waits. Otherwise the read
    /// drawing is decoded into the staged slot's bank (80032eb4 into 8005a414 + 4*slot, the buffer freed 800320e8), the
    /// staged character's actor is re-created (8008b978), the stage clears and the frame yields.
    /// </summary>
    private void BindStagedMember()
    {
        if (StagedLoad == 0xff || Host.DiscBusy) { Park(); return; }
        Host.BindPartyDrawing(StagedSlot);
        RecreateMember(StagedCharacter);
        StagedLoad = 0xff;
        Yielded = true;
        Advance(2);
    }

    /// <summary>
    /// 8008b978: the character becomes recruited (campaign +0x1d30 bit). In the frame loop (800adb1c) the first actor
    /// whose entry 0 begins <c>16 character</c> is re-created (80080a74, its kernel random draw included), stands where
    /// the controlled actor stands (8008d380) and runs its entry 0 synchronously (800a1ec8(0xffff), the slot-ended flag
    /// clear); then the party regroups at the controlled actor (80077268). The running actor, its PC, the yield flag and
    /// the budget are put back. In a Gear field (8004f34c &amp; 0xc000) the slot's Gear actor (8006f990) is re-created
    /// and runs its entry 0 too (not placed, no regroup), and the member's PC is its entry 0 again.
    /// </summary>
    private void RecreateMember(int character)
    {
        Recruit(character);
        if (!Started) return;
        int running = Actor; var saved = Entity; ushort pc = saved.Pc; bool yielded = Yielded; int budget = Budget;
        try
        {
            for (int actor = 0; actor < Entities.Length; actor++)
            {
                int entry = Script.Entry(actor, 0);
                if (entry + 1 >= Code.Length || Code[entry] != 0x16 || Code[entry + 1] != character) continue;
                Select(actor);
                InitializeEntity(actor);                                                             // 80080a74
                Entity.Pc = (ushort)entry;
                SlotEnded = false;                                                                   // 800affec
                Host.PlaceAtActor(actor, Host.ControlledActor);                                      // 8008d380
                Run(Unlimited);                                                                      // 800a1ec8(0xffff)
                Regroup();                                                                           // 80077268
                Recruit(character);
                if ((Host.CurrentField & 0xc000) != 0)
                {
                    // 8008bb3c: in a Gear field the staged slot's Gear actor (8006f990 + 4*800adbcc) is re-created too
                    // (80080a74), the member's PC goes back to its entry 0, and the Gear actor's entry 0 runs synchronously
                    // (800a1ec8(0xffff), the slot-ended flag clear); it is not placed and the party does not regroup.
                    int gear = GearActors[StagedSlot];
                    if ((uint)gear >= (uint)Entities.Length) throw Error($"8008b978: party slot {StagedSlot} has no Gear actor (8006f990 = {gear:x}) in a Gear field (8004f34c = {Host.CurrentField:x})");
                    Select(gear);
                    InitializeEntity(gear);
                    Entities[actor].Pc = (ushort)entry;                                              // 8008bbb8
                    Entity.Pc = (ushort)Script.Entry(gear, 0);
                    SlotEnded = false;
                    Run(Unlimited);
                }
                break;
            }
        }
        finally
        {
            Select(running); saved.Pc = pc; Yielded = yielded; Budget = budget;
        }
    }

    /// <summary>
    /// 80077268: the controlled actor's move commits (80084a40 with its own height); every party actor (object flags
    /// &amp; 0xf80 = 0x200) whose character holds slot 1 or 2 commits too and then stands where the controlled actor stands
    /// (its model and field entity position); the trail indexes 800b2360..68 reset and the controlled actor records 32
    /// trail entries (80081c54).
    /// </summary>
    private void Regroup()
    {
        int controlled = Host.ControlledActor;
        Commit(controlled, (short)(Host.ActorPosition(controlled).Y >> 16), 0);
        for (int index = 0; index < Entities.Length; index++)
        {
            if ((Entities[index].ObjectFlags & 0xf80) != 0x200) continue;
            int slot = PartySlotOf((short)Host.Actor(index).Character);
            if (slot <= 0) continue;
            Commit(index, (short)(Host.ActorPosition(index).Y >> 16), 0);
            Host.MoveActorTo(index, Host.ActorPosition(controlled));
        }
        Trail.Index[0] = Trail.Index[1] = Trail.Index[2] = 0;
        for (int record = 0; record < FieldPartyTrail.Length; record++) RecordTrail(controlled);
    }

    /// <summary>80080a74 for a re-created actor: <see cref="CreateEntity"/>, then the host places it at its object (the
    /// per-layer triangles 8007b1c4, material 80080968, normal and position).</summary>
    public void InitializeEntity(int actor)
    {
        CreateEntity(actor);
        Host.RecreateActor(actor);
    }

    /// <summary>
    /// 80080a74's words: +0 = 0xb0, +4 = 0x800, the eight slots reset, the call depth and the other +0x12c bits cleared
    /// (0x0fff1fff), PC / running slot / waited slot 0, no dialogue portrait or window style, no positional sound; the
    /// actor words take their creation values (sizes 0x10 / 0x60 / 0x10 / 0x10, no carrier or linked actor, motion,
    /// velocity, step and forward zero, walk animation 0xff, character 0xff, animation speed 0x100, scales 0x1000,
    /// directions 0x8000, no file) and the frame word the kernel random (8003fa38 at 80080cb8).
    /// </summary>
    public void CreateEntity(int actor)
    {
        var entity = Entities[actor];
        entity.Flags0 = 0xb0; entity.Flags4 = 0x800;
        foreach (var slot in entity.Slots) slot.Reset();
        entity.Flags12C &= 0xf000e000;
        entity.Pc = 0; entity.CurrentSlot = 0; entity.WaitedSlot = 0;
        entity.DialoguePortrait = 0xff; entity.SoundMode = 0xff;
        entity.WindowX = entity.WindowY = 0; entity.WindowWidth = entity.WindowHeight = 0; entity.WindowFlags = 0;
        var words = Host.Actor(actor);
        words.Width = words.Depth = words.Radius = 0x10; words.Height = 0x60;
        words.Carrier = 0xff; words.Linked = 0xff;
        words.Motion40 = default; words.Velocity = default; words.Step = default;
        words.ForwardX = words.ForwardZ = 0;
        words.IdleAnimation = 0; words.WalkAnimation = 0xff; words.Animation = 0;
        words.Counter = 0; words.Counter3 = 0; words.Character = 0xff; words.AnimationSpeed = 0x100;
        words.Elevation = 0; words.ScaleX = words.ScaleY = words.ScaleZ = 0x1000;
        words.Direction = words.Direction106 = words.Direction108 = 0x8000;
        words.File = -1;
        System.Array.Fill(words.Colours, (byte)0x80);                                                  // 80080bb8..80080bcc
        words.RigRecord = 0xffff;                                                                      // 80080bd4
        words.Frames = (short)Host.KernelRandom();
    }

    /// <summary>
    /// fe 19 (8008c334): while a load is staged (800adbc4) it waits. Otherwise (after DrawSync, 800445d0) the character
    /// (operand +1, 8008cf3c) leaves its party slot (8009fa00; nothing when absent): the later slots move down with their
    /// in-Gear bytes and drawings. In the frame loop (800adb1c) the leaving slot's actor is re-created and stopped with the
    /// absent drawing (8008c180), each later slot's actor becomes the slot below's and is drawn from it (8008bf38), and
    /// party slot 0's actor (8005a444) becomes the controlled one (+0 |= 0x4400, 0x80 cleared), or actor 0 when the party
    /// or that actor is empty. At field start only the slots move.
    /// </summary>
    private void LeaveParty()
    {
        if (StagedLoad != 0xff) { Park(); return; }
        int character = CharacterOperand(U8(2));
        int slot = PartySlotOf(character);
        if (slot < 0) { Advance(3); return; }
        Host.LeaveParty(slot);
        if (!Started) { Advance(3); return; }                                                        // 8008c3cc: field start ends here
        RemoveSlotActor(slot);                                                                       // 8008c180
        for (int index = slot; index < 2; index++) ShiftSlotActor(index);                           // 8008bf38
        int leader = Host.PartyActor(0);
        if (Host.PartyCharacter(0) != 0xff && leader != 0xff)
        {
            Host.ControlledActor = leader;                                                           // 800b226c
            Entities[leader].Flags0 = (Entities[leader].Flags0 | 0x4400) & ~0x80u;
        }
        else Host.ControlledActor = 0;
        Advance(3);
    }

    /// <summary>
    /// 8008c180: a slot with an actor (8005a444) re-creates it (80080a74), its object flags take 0x200 (0xf07f kept), it is
    /// drawn absent (80076ac0(actor, 0, [8005a414], 1, 0, 0, 1)), stops (+0 |= 0x20001, +4 |= 0x100400) and keeps the
    /// running actor's PC (+0xcc as the handler sees it, one past the fe; retail restores it through the re-created record); 800b00c0 = 0 and the slot has no
    /// actor.
    /// </summary>
    private void RemoveSlotActor(int slot)
    {
        int actor = Host.PartyActor(slot);
        if (actor == 0xff) return;
        ushort pc = Entity.Pc;
        InitializeEntity(actor);
        var entity = Entities[actor];
        entity.ObjectFlags = (ushort)((entity.ObjectFlags & 0xf07f) | 0x200);
        DrawAbsent(actor);
        Host.Actor(actor).Drawing = new FieldSpriteSetup(0, 0, 1, 0, 0, 1);
        entity.Flags0 |= 0x20001; entity.Flags4 |= 0x100400;
        entity.Pc = (ushort)(actor == Actor ? pc : pc + 1);                                         // the running +0xcc, at the fe's second byte
        Yielded = false;
        Host.SetPartyActor(slot, 0xff);
    }

    /// <summary>
    /// 8008bf38: slot <paramref name="slot"/> + 1's actor becomes slot <paramref name="slot"/>'s; one that exists is drawn
    /// again: a party drawing (+0x126 bit 0x80 clear) from the slot's bank (80076ac0(actor, slot, [8005a414 + 4*slot], 1,
    /// 0, slot, 1)), a field-bank drawing as it was (VRAM slot +0x127, member +0x126 &amp; 0x7f).
    /// </summary>
    private void ShiftSlotActor(int slot)
    {
        int actor = Host.PartyActor(slot + 1);
        Host.SetPartyActor(slot, actor);
        Host.SetPartyActor(slot + 1, 0xff);
        if (actor == 0xff) return;
        var words = Host.Actor(actor); var drawing = words.Drawing;
        if ((drawing.Scale & 0x80) == 0)
        {
            DrawPartySprite(actor, Host.PartyCharacter(slot), slot);
            words.Drawing = new FieldSpriteSetup(slot, slot, 1, 0, slot, 1);
        }
        else
        {
            // 8008c0c4: also a member 16 drew with its Gear graphics (800b2268: +0x126 = 0x80): field-bank member 0.
            DrawSprite(actor, new FieldSpriteSetup(drawing.VramSlot, drawing.Scale & 0x7f, drawing.ClutBank, drawing.ClutX, drawing.Scale, drawing.Mode));
        }
    }

    /// <summary>8006f990 + 4*slot: the actor that shows each party slot's Gear in the field (5c writes it; 16 swaps the drawn
    /// objects of a boarded member with it, 8008b978 re-creates it in a Gear field).</summary>
    public readonly int[] GearActors = [0xff, 0xff, 0xff];

    /// <summary>
    /// 5c (800a0228): this actor shows party slot <c>operand</c>'s Gear (800acdec +1, 3 or more = slot 2; 8006f990 + 4*slot =
    /// the actor). An empty slot or a member without a Gear (8001acf0 = 0xff) gets the default drawing (bc, 800a0d3c) and +4
    /// 0x800. Otherwise the slot's Gear record (variables 0x2a + 6*slot: field | layer &lt;&lt; 14, x, z; 800a0158) places it:
    /// in another field (8004f34c &amp; 0xfff) at (0, 0) on layer 0 and hidden; it is hidden too while the member sits in it
    /// (+0x22b1 + slot) or the member is character 7. The object flags take 0x200 (0xf07f kept), it is drawn from the slot's
    /// bank (80076ac0(actor, slot, [8005a414 + 4*slot], 1, 0, slot, 1)) and shown, stands at (x, z) (8009e574, 800a0c94),
    /// +0 = (+0 | 0x400) &amp; ~0x300 (and with -0x301), hidden ones get object flag 0x20; a layer past the walkmesh's becomes 0; +0 |= 0x20000,
    /// +4 |= 0xc00.
    /// </summary>
    private void BindGearActor()
    {
        int slot = ImmediateOrVariable(1);
        if (slot >= 3) slot = 2;
        if (slot < 0) throw Error($"5c names party slot {slot}: retail writes 8006f990 + 4*{slot}");
        GearActors[slot] = Actor;
        int character = Host.PartyCharacter(slot);
        if (character == 0xff || Host.CharacterGear(character) == 0xff)
        {
            DefaultDrawing();                                                                        // 800a0d3c (bc)
            Entity.Flags4 |= 0x800;
            Advance(3);
            return;
        }
        int record = Get(0x2a + slot * 6); int x = Get(0x2c + slot * 6), z = Get(0x2e + slot * 6);
        bool here = (record & 0x3fff) == (Host.CurrentField & 0xfff);
        bool shown = here;
        int layer = here ? (record >> 14) & 3 : 0;
        if (!here) { x = 0; z = 0; }
        if (Host.PartySlotInGear(slot) || character == 7) shown = false;
        var entity = Entity;
        entity.ObjectFlags = (ushort)((entity.ObjectFlags & 0xf07f) | 0x200);
        DrawPartySprite(Actor, character, slot);
        var words = Host.Actor(Actor); words.Drawing = new FieldSpriteSetup(slot, slot, 1, 0, slot, 1); words.DrawnAsMember = false;
        entity.ObjectFlags &= 0xffdf;
        Host.SetActorLayer(Actor, layer);
        Place(x, z);                                                                                 // 8009e574, 800a0c94
        entity.Flags0 = (entity.Flags0 | 0x400) & ~0x300u;   // 800a0420: -0x301 is ~0x300 (bit 0 kept)
        if (!shown) entity.ObjectFlags |= 0x20;
        Host.ActorVisible(Actor, shown);
        if (layer > Host.WalkLayers - 1) Host.SetActorLayer(Actor, 0);
        entity.Flags0 |= 0x20000;
        entity.Flags4 |= 0xc00;
        Advance(3);
    }

    /// <summary>8009b338: the trail indexes 800b2360..68 reset, 800b21ce = 0, the controlled actor records 32 trail entries
    /// (80081c54).</summary>
    private void RestartTrail()
    {
        Trail.Index[0] = Trail.Index[1] = Trail.Index[2] = 0;
        Host.IdleMarksSuppressed = false;
        for (int record = 0; record < FieldPartyTrail.Length; record++) RecordTrail(Host.ControlledActor);
    }

    /// <summary>
    /// fe 24 (8009b210): every party slot's actor walks to where slot 0's actor stands (8009aee0, stand direction its own);
    /// the frame yields. Once all three arrived the script continues, 800b21cc and 800b2348 clear and the trail restarts
    /// (8009b338); otherwise 800b21cc = 1 and the instruction waits.
    /// </summary>
    private void GatherParty()
    {
        var leader = Host.ActorPosition(Host.PartyActor(0)).Integer;
        int arrived = 0;
        for (int slot = 0; slot < 3; slot++) if (WalkSlotTo(slot, (short)leader.X, (short)leader.Z, 0xff)) arrived |= 1 << slot;
        Yielded = true;
        if (arrived == 7)
        {
            Advance(2);
            Host.PartyActorsSuspended = false; Host.PartyPlacing = 0;
            RestartTrail();
        }
        else Host.PartyActorsSuspended = true;
    }

    /// <summary>
    /// fe 23 (8009b398): each party slot's actor walks to its own point (x / z operands +2.. with flag byte +0xe: masks 0x80 /
    /// 0x40, 0x20 / 0x10, 0x08 / 0x04; stand directions +0xf / +0x11 / +0x13, 800aea34). Slot 0's x 0x7fff instead stands
    /// every party actor (+0x104 = +0x106 |= 0x8000) and continues. Otherwise the frame yields; once all three arrived 800b2348
    /// and 800b21cc clear and the script continues, else 800b21cc = 1 and it waits; 800b21ce = 1 either way.
    /// </summary>
    private void PlaceParty()
    {
        int flags = U8(0xe);
        if (Operand(2, flags, 0x80) == 0x7fff)
        {
            Advance(0x15);
            Host.IdleMarksSuppressed = true;
            for (int slot = 0; slot < 3; slot++)
            {
                int actor = Host.PartyActor(slot); if (actor == 0xff) continue;
                var words = Host.Actor(actor); ushort stand = (ushort)(words.Direction106 | 0x8000);
                words.Direction = stand; words.Direction106 = stand;
                Host.ActorChanged(actor, ActorChange.Direction);
            }
            return;
        }
        int arrived = 0;
        (int X, int XMask, int Z, int ZMask, int Direction)[] points = [(2, 0x80, 4, 0x40, 0xf), (6, 0x20, 8, 0x10, 0x11), (10, 0x08, 12, 0x04, 0x13)];
        for (int slot = 0; slot < 3; slot++)
        {
            var (x, xMask, z, zMask, direction) = points[slot];
            if (WalkSlotTo(slot, Operand(x, flags, xMask), Operand(z, flags, zMask), ImmediateOrVariable(direction))) arrived |= 1 << slot;
        }
        Yielded = true;
        if (arrived == 7) { Host.PartyPlacing = 0; Advance(0x15); Host.PartyActorsSuspended = false; }
        else Host.PartyActorsSuspended = true;
        Host.IdleMarksSuppressed = true;
    }

    /// <summary>
    /// 8009aee0(slot, x, z, direction): party slot <paramref name="slot"/>'s actor (8005a444) walks to (x, z). None, or a
    /// hidden one (object flag 0x20), has arrived. Its model speed (+0x18) is 0x4000000 / +0x76 when 0; +0 |= 0x400000. Farther
    /// than its speed (80099a8c(speed &gt;&gt; 15) + 1 &lt; 80099a4c(dx, dz)) it heads there (8007b694: +0x104 = +0x106) and
    /// counts the frames it stood still (+0x6e against +0x68..+0x6c); after 0x41 of them, or while 800b2348 is set, it is
    /// placed there (8009e574) and arrives. Arriving stands it (+0x11c while +0 has 0x8000, else +0x106 for direction 0xff,
    /// else 800aea34[direction]; bit 15), at (x, z) exactly (+0x20 / +0x28), +0x6e = 0, +0 loses 0x2200800.
    /// </summary>
    private bool WalkSlotTo(int slot, int x, int z, int direction)
    {
        int index = Host.PartyActor(slot);
        if (index == 0xff || (Entities[index].ObjectFlags & 0x20) != 0) return true;
        var entity = Entities[index]; var actor = Host.Actor(index);
        if (actor.ObjectSpeed == 0) actor.ObjectSpeed = 0x4000000 / actor.AnimationSpeed;
        int steps = Root(actor.ObjectSpeed >> 15) + 1;
        var at = Host.ActorPosition(index); var here = at.Integer;
        int dx = x - (short)here.X, dz = z - (short)here.Z;
        int distance = Root(dx, dz);
        entity.Flags0 |= 0x400000;
        if (steps < distance)
        {
            if (actor.Previous == here) actor.StuckFrames++; else actor.StuckFrames = 0;
            ushort heading = (ushort)(-Host.Ratan2(dz, dx) & 0xfff);                                // 8007b694
            actor.Direction = heading; actor.Direction106 = heading;
            Host.ActorChanged(index, ActorChange.Direction);
            if (actor.StuckFrames < 0x41 && Host.PartyPlacing == 0) return false;
            int running = Actor; Select(index);
            try { Place(x, z); } finally { Select(running); }                                     // 8009e574
        }
        ushort stand = (entity.Flags0 & 0x8000) != 0 ? actor.Direction11C : direction == 0xff ? actor.Direction106 : (ushort)Host.OverlayHalf(WalkDirections + 2 * direction);
        stand |= 0x8000;
        actor.Direction = stand; actor.Direction106 = stand;
        var now = Host.ActorPosition(index);
        Host.MoveActorTo(index, new Fixed3(x << 16, now.Y, z << 16));
        actor.StuckFrames = 0;
        entity.Flags0 &= 0xfddff7ff;
        Host.ActorChanged(index, ActorChange.Direction);
        return true;
    }
}
