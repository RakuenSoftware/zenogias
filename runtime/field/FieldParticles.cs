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
/// The field's particle words: the eight emitter templates (800b02cc..800b068c) and the selection words the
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

    public FieldParticles() { for (int bank = 0; bank < Banks; bank++) Bank[bank] = new FieldParticleBank(); }

    /// <summary>The bank 800b2384 selects; retail indexes memory with any value, the runtime only the eight banks.</summary>
    public FieldParticleBank Current => (uint)Selected < Banks ? Bank[Selected]
        : throw new InvalidOperationException($"Particle bank {Selected} (800b2384) is outside the eight banks at 800b02cc.");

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
