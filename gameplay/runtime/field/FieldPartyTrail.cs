// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The party's trail (800b14f0, 32 records of 0x48 bytes) that the controlled actor writes when its move commits
/// (80081c54) and the party's followers replay (800815f0), with the words around it: the record indexes 800b2360 + 4*slot
/// (slot 0 the head the leader writes, slots 1 and 2 where each follower reads), 800c3910 (-1 at the start of every
/// actor frame 80081130, 0 once the leader wrote a record), 800b234e (fe b6: followers stand while the controlled actor is
/// not party slot 0's) and 800b21cf (fe 43 sets, fe 44 clears: the followers keep up with the head).
/// </summary>
public sealed class FieldPartyTrail
{
    public const int Length = 32;

    /// <summary>One record: the leader's words as its move left them.</summary>
    public sealed class Record
    {
        /// <summary>+0x00 / +0x04: script entity +0 / +4.</summary>
        public uint Flags0, Flags4;
        /// <summary>+0x08 / +0x0a / +0x0c: the whole position (+0x22 / +0x26 / +0x2a).</summary>
        public short X, Y, Z;
        /// <summary>+0x10: model +0x84 (the ground); +0x12: +0xe8 (the animation); +0x14: +0x106 &amp; 0xfff (the direction).</summary>
        public ushort Ground, Animation, Direction;
        /// <summary>+0x16..+0x1c: the triangles of the walk layers (+8..+0xe).</summary>
        public readonly short[] Triangles = new short[4];
        /// <summary>+0x20 / +0x24 / +0x28: model +0x0c / +0x10 / +0x14 (the walk velocity and the lift).</summary>
        public int VelocityX, Lift, VelocityZ;
        /// <summary>+0x30 / +0x34 / +0x38: the triangle normal +0x50..+0x58.</summary>
        public int NormalX, NormalY, NormalZ;
        /// <summary>+0x40: the material +0x14; +0x44: the walk layer +0x10 (byte).</summary>
        public int Material;
        public byte Layer;
    }

    public readonly Record[] Records = new Record[Length];
    /// <summary>800b2360 + 4*slot.</summary>
    public readonly int[] Index = new int[3];
    /// <summary>800c3910: -1 until the leader's move wrote a record this frame.</summary>
    public int Recorded = -1;
    /// <summary>800b234e (fe b6).</summary>
    public short FollowersStand;
    /// <summary>800b21cf (fe 43 / fe 44).</summary>
    public byte KeepUp;

    public FieldPartyTrail()
    {
        for (int index = 0; index < Length; index++) Records[index] = new Record();
    }
}
