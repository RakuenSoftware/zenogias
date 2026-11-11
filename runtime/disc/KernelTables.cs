using System;
using System.Buffers.Binary;
using System.IO;

namespace Xeno.Disc;

/// <summary>Constant tables of the boot executable that the overlays call into.</summary>
public static class KernelTables
{
    public const int Ratan2OctantEntries = 1025;

    /// <summary>The ratan2 octant 8004b32c reads (80057030, 1025 halfwords).</summary>
    public static short[] Ratan2Octant(byte[] executable)
    {
        if (executable.Length < 2048 + 28) throw new InvalidDataException("The boot executable has no header.");
        long load = BinaryPrimitives.ReadUInt32LittleEndian(executable.AsSpan(24));
        long offset = 2048 + 0x80057030L - load;
        if (offset < 2048 || offset + Ratan2OctantEntries * 2 > executable.Length) throw new InvalidDataException("The ratan2 octant 80057030 lies outside the boot executable.");
        var octant = new short[Ratan2OctantEntries];
        for (int index = 0; index < octant.Length; index++) octant[index] = BinaryPrimitives.ReadInt16LittleEndian(executable.AsSpan((int)offset + index * 2));
        return octant;
    }
}
