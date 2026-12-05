// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Field;

/// <summary>
/// One particle emitter template of the field (800b02cc + 0x78*bank, eight banks). The field opcodes fe 8f..fe 95,
/// fe a5, fe bd, fe c2, fe c8 / fe c9 write it; fe 96 (800a99a8) copies all eight banks into a started group. Field
/// names follow the bank offsets; units are retail's (positions 1/64 of a scene unit, sizes 4096 = 1, colours 128 = 1).
/// </summary>
public sealed class FieldParticleBank
{
    /// <summary>+0x00, cleared by the reset and by fe 90 (no reader in the field overlay's script handlers).</summary>
    public short Word00;
    /// <summary>+0x02 frames before the group emits, +0x04 emission frames (0x7fff: for ever), +0x06 particles.</summary>
    public short Delay, EmissionTicks, Count;
    /// <summary>+0x08 particle speed (a word: fe 92 stores the sign-extended operand).</summary>
    public int Speed;
    /// <summary>+0x0c.. start point, +0x14.. end point, +0x1c.. gravity (x, y, z halfwords).</summary>
    public short StartX, StartY, StartZ, EndX, EndY, EndZ, GravityX, GravityY, GravityZ;
    /// <summary>+0x24 speed multiplier, +0x26 / +0x28 start and end spread.</summary>
    public short SpeedScale, StartRange, EndRange;
    /// <summary>+0x2a: bit 0 random rotation, bits 1.. depth order (fe 93), bits 4..5 emission space (fe 8f mode),
    /// 0x40 line / 0x80 circle spread (fe bd), bits 8.. blend (fe a5).</summary>
    public ushort Flags;
    /// <summary>+0x30..+0x4e: eight view offsets (x, z), chosen by the view direction (fe c8 / fe c9).</summary>
    public readonly short[] Views = new short[16];
    /// <summary>+0x50 (0x800 after the reset), +0x52 the emitting actor, +0x54 the shape, +0x56 / +0x58 the birth spacing
    /// and lifetime of a particle.</summary>
    public short Word50, Actor, Shape, StartDelay, EndDelay;
    /// <summary>+0x5a.. size (width, height, third) and +0x62.. its change per frame.</summary>
    public short Width, Height, Depth, WidthDelta, HeightDelta, DepthDelta;
    /// <summary>+0x6a.. colour bytes and +0x6e.. their change per frame.</summary>
    public byte Red, Green, Blue, RedDelta, GreenDelta, BlueDelta;
    /// <summary>+0x72 / +0x74 the rig and bone of an anchored emitter (fe 93 from 800b237c / 800b2380), +0x76 the angle.</summary>
    public short Rig, Bone, Angle;

    /// <summary>The emission space (fe 8f mode 0..3 as 0x00/0x10/0x20/0x30 in <see cref="Flags"/>).</summary>
    public int Space => Flags >> 4 & 3;
    /// <summary>The blend selector fe a5 ORs into bits 8.. (low two bits: add, subtract, quarter add, mix; 800a9ab8 draws
    /// rate (b + 1) &amp; 3).</summary>
    public int Blend => Flags >> 8 & 3;
    /// <summary>The depth order fe 93 writes at bit 1.</summary>
    public int Order => Flags >> 1 & 7;

    /// <summary>The bank as 800a99a8 copies it into a started group.</summary>
    public FieldParticleBank Copy()
    {
        var copy = new FieldParticleBank
        {
            Word00 = Word00, Delay = Delay, EmissionTicks = EmissionTicks, Count = Count, Speed = Speed,
            StartX = StartX, StartY = StartY, StartZ = StartZ, EndX = EndX, EndY = EndY, EndZ = EndZ, GravityX = GravityX, GravityY = GravityY, GravityZ = GravityZ,
            SpeedScale = SpeedScale, StartRange = StartRange, EndRange = EndRange, Flags = Flags,
            Word50 = Word50, Actor = Actor, Shape = Shape, StartDelay = StartDelay, EndDelay = EndDelay,
            Width = Width, Height = Height, Depth = Depth, WidthDelta = WidthDelta, HeightDelta = HeightDelta, DepthDelta = DepthDelta,
            Red = Red, Green = Green, Blue = Blue, RedDelta = RedDelta, GreenDelta = GreenDelta, BlueDelta = BlueDelta, Rig = Rig, Bone = Bone, Angle = Angle,
        };
        Views.CopyTo(copy.Views, 0);
        return copy;
    }

    /// <summary>800a94a4's values for one bank.</summary>
    public void Reset(int actor)
    {
        Actor = (short)actor; Word00 = 0; Delay = 0; EmissionTicks = 0x80; Count = 0;
        StartX = StartY = StartZ = 0; EndX = 0; EndY = -1000; EndZ = 0; Speed = 0x8000;
        Word50 = 0x800; SpeedScale = 1; GravityX = GravityY = GravityZ = 0; EndRange = 0x100; EndDelay = 0x1c;
        StartRange = 0; Flags = 0; Angle = 0; StartDelay = 1; Shape = 0;
        Width = Height = Depth = 0x1c8; WidthDelta = HeightDelta = DepthDelta = 0x20;
        Red = 0x80; Green = 0x20; Blue = 0; RedDelta = 0xfc; GreenDelta = 0xff; BlueDelta = 0;
        Array.Clear(Views);
    }
}

/// <summary>
/// The field's particle words: the eight emitter templates (800b02cc..800b068c), the memory after them that a bank of 8 or
/// more writes (<see cref="Spill"/>), and the selection words the
/// script handlers keep between instructions (800b2374..800b2384, 800adb40, 800b0044). Running groups are the
/// engine's (fe 96 hands it the templates, fe 97 stops an actor's groups).
/// </summary>
public sealed class FieldParticles
{
    public const int Banks = 8;
    public readonly FieldParticleBank[] Bank = new FieldParticleBank[Banks];

    /// <summary>800b2374: the actor of the last reset (fe 90 gives it to the bank).</summary>
    public int ResetActor;
    /// <summary>800b2378: the emission space as flag bits (0, 0x10, 0x20, 0x30; other modes stay as given).</summary>
    public int Mode;
    /// <summary>800b237c / 800b2380: rig and bone of an anchored emitter (fe 93 copies them into the bank).</summary>
    public int Rig, Bone;
    /// <summary>800b2384: the bank the other opcodes write.</summary>
    public int Selected;
    /// <summary>800adb40: the selected bank's actor (fe 90, sign-extended).</summary>
    public int BankActor;
    /// <summary>800b0044: cleared by the reset (800a94a4); no reader found in the field overlay.</summary>
    public int Word44;

    /// <summary>
    /// Banks past the eighth. The handlers index 800b02cc + 0x78 * 800b2384 without a bound (fe 90 at 80089004 stores the
    /// operand and writes through it at once), but the group start 800a99a8 copies only 0x3c0 bytes (800a9a24, eight banks)
    /// and walks eight (800a9aec), and the reset 800a94a4 resets eight: a bank of 8 or more never emits, its writes land in
    /// the words after the templates. Field 442's actor 13 fills banks 8, 9 and 10 (script 0x74e, 0x7ac, 0x80a) before its
    /// fe 96. Banks 8..22 lie in 800b068c..800b0d74, words the runtime models only in part: bank 8 covers the movie frame
    /// 800b06a0 (+0x14 / +0x16) and the portrait cache 800b06a4..800b06b5 (+0x18..+0x28, see <see cref="LoadOverlap"/>);
    /// the rest (800b068c.., 800b069c, 800b06b6, and the compass quads 800b06bc + 0x70 * n set by 8007a7f4) have no
    /// runtime reader and stay in these banks. 800b06b8 (bank 8 +0x2c) is written by no particle opcode.
    /// </summary>
    public const int SpillBanks = 15;
    public readonly FieldParticleBank[] Spill = new FieldParticleBank[SpillBanks];

    public FieldParticles()
    {
        for (int bank = 0; bank < Banks; bank++) Bank[bank] = new FieldParticleBank();
        for (int bank = 0; bank < SpillBanks; bank++) Spill[bank] = new FieldParticleBank();
    }

    /// <summary>The bank 800b2384 selects: one of the eight templates or, past them, the memory that follows (<see cref="Spill"/>).</summary>
    public FieldParticleBank Current => (uint)Selected < Banks ? Bank[Selected]
        : (uint)(Selected - Banks) < SpillBanks ? Spill[Selected - Banks]
        : throw new InvalidOperationException($"Particle bank {Selected} (800b2384) addresses {0x800b02ccu + 0x78u * (uint)Selected:x8}, past the words modelled after the eight banks at 800b02cc.");

    /// <summary>800b2384 selects bank 8, the one past the templates whose words alias runtime state.</summary>
    public bool OverlapSelected => Selected == Banks;

    /// <summary>Bank 8's aliased words read from their owners before a particle opcode writes it: +0x14 / +0x16 the low and
    /// high halves of the movie frame 800b06a0, +0x18.. the portrait slots 800b06a4 + 6 * slot (id, state, second picture;
    /// 8009c154, 80070c84): +0x18 id 0, +0x1c second 0, +0x1e id 1, +0x20 state 1, +0x24 id 2, +0x26 state 2, +0x28 second 2
    /// (state 0 at +0x1a and second 1 at +0x22 are fields no particle opcode writes).</summary>
    public void LoadOverlap(FieldMovie movie, FieldPortraits portraits)
    {
        var bank = Spill[0];
        bank.EndX = (short)movie.Frame; bank.EndY = (short)(movie.Frame >> 16);
        bank.EndZ = portraits.Ids[0]; bank.GravityX = portraits.Seconds[0];
        bank.GravityY = portraits.Ids[1]; bank.GravityZ = portraits.States[1];
        bank.SpeedScale = portraits.Ids[2]; bank.StartRange = portraits.States[2]; bank.EndRange = portraits.Seconds[2];
    }

    /// <summary>Bank 8's aliased words written back after the opcode (<see cref="LoadOverlap"/>).</summary>
    public void StoreOverlap(FieldMovie movie, FieldPortraits portraits)
    {
        var bank = Spill[0];
        movie.Frame = (ushort)bank.EndX | bank.EndY << 16;
        portraits.Ids[0] = bank.EndZ; portraits.Seconds[0] = bank.GravityX;
        portraits.Ids[1] = bank.GravityY; portraits.States[1] = bank.GravityZ;
        portraits.Ids[2] = bank.SpeedScale; portraits.States[2] = bank.StartRange; portraits.Seconds[2] = bank.EndRange;
    }

    /// <summary>800a94a4(actor): 800b0044 = 0, every bank reset for the actor.</summary>
    public void Reset(int actor)
    {
        Word44 = 0;
        foreach (var bank in Bank) bank.Reset(actor);
    }

    /// <summary>fe 8f / fe c2 after the reset: modes 0..3 become the flag bits 0x00..0x30; other values stay.</summary>
    public void MapMode()
    {
        Mode = Mode switch { 0 => 0, 1 => 0x10, 2 => 0x20, 3 => 0x30, _ => Mode };
    }
}
