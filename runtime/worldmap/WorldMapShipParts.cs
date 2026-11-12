using System;

namespace Xeno;

/// <summary>
/// Task slot 8 (init 800906e0, update 800907f4, battle-return resume 800907c4): the spin of the Yggdrasil's landmark instances 2
/// and 3, which hang from instance 0 (800848b4(0, 2), (0, 3)). The Yggdrasil task's message 9 (8008e7d4, the last rider aboard)
/// spins them up, message 0xa (8008f8f8 the disembark's end, 8008f76c the landing's) down. Words: +0x20 state, +4 message,
/// +0x50 / +0x54 the two angles (instance 2 turns by +0x50, instance 3 by +0x54 the other way), +0x58 / +0x5c their speeds.
/// </summary>
public sealed class WorldMapShipParts
{
    public int State { get; private set; }
    public int Message { get; private set; }
    public int AngleTwo { get; private set; }
    public int AngleThree { get; private set; } = 0x40;
    public int SpeedTwo { get; private set; }
    public int SpeedThree { get; private set; }

    private static bool _verified;

    /// <summary>800906e0: travel modes 4..7 start spinning at full speed (state 3, speeds 0x80); 1..3 stand (state 0).</summary>
    public WorldMapShipParts(WorldMapProgram program, int travelMode)
    {
        Expect(program);
        if (travelMode is >= 4 and < 8) { State = 3; SpeedTwo = SpeedThree = 0x80; }
    }

    private static void Expect(WorldMapProgram program)
    {
        if (_verified) return;
        foreach (var (address, code) in new (long, uint)[]
        {
            (0x80090778, 0x2402_0040), (0x80090798, 0x2402_0003), (0x800907a0, 0x2402_0080), (0x80090828, 0x2402_0009), (0x8009083c, 0x2402_000a),
            (0x800908a0, 0x2442_0004), (0x800908a8, 0x2842_0011), (0x800908cc, 0x2842_0080), (0x80090928, 0x2442_fffc), (0x80090930, 0x2842_0070),
            (0x800909a4, 0x0044_1021), (0x800909a8, 0x0065_1823), (0x80072804, 0x3c04_8009), (0x80072808, 0x2484_07c4), (0x80072810, 0x2405_0008),
        })
            if (program.Code(address) != code) throw new System.IO.InvalidDataException($"Unverified Yggdrasil parts task: {address:x8} holds {program.Code(address):x8}, expected {code:x8}.");
        _verified = true;
    }

    /// <summary>80097770 to slot 8: taken only while none is pending.</summary>
    public bool Send(int message) { if (Message != 0) return false; Message = message; return true; }

    /// <summary>800907c4 (registered at 80072804 on the return from a battle): the instances hang from instance 0 again; the
    /// words stay.</summary>
    public void Resume() { }

    /// <summary>800907f4.</summary>
    public void Frame()
    {
        if (Message == 9) { Message = 0; State = 1; }
        else if (Message == 0xa) { Message = 0; State = 2; }
        switch (State)
        {
            case 0: SpeedTwo = SpeedThree = 0; break;
            case 1:
                SpeedTwo += 4;
                if (SpeedTwo >= 0x11) SpeedThree += 4;
                if (SpeedTwo >= 0x80) SpeedTwo = 0x80;
                if (SpeedThree >= 0x80) SpeedThree = 0x80;
                if (SpeedTwo >= 0x80 && SpeedThree >= 0x80) State = 3;
                break;
            case 2:
                SpeedTwo -= 4;
                if (SpeedTwo < 0x70) SpeedThree -= 4;
                if (SpeedTwo < 0) SpeedTwo = 0;
                if (SpeedThree < 0) SpeedThree = 0;
                if (SpeedTwo == 0 && SpeedThree == 0) State = 0;
                break;
        }
        AngleTwo = unchecked(AngleTwo + SpeedTwo); AngleThree = unchecked(AngleThree - SpeedThree);
    }
}
