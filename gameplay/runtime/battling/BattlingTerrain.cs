// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Battling;

/// <summary>The one Battling arena: 128 x 128 cells of 0x100 units (buffer at [800928dc], data file id 4), row
/// major, cell = (z >> 8) * 128 + (x >> 8). Bits 0..15 of a cell are the s16 height of its (x, z) corner (Y is
/// down-positive), bits 24..25 its surface class. Queries index the flat buffer exactly as retail does, so a
/// position in the last column takes its far corners from the next row; a position whose four corners are not
/// all inside the 16384 cells has no rule and throws.</summary>
public sealed class BattlingTerrain
{
    public const int Side=128, CellCount=Side*Side;
    /// <summary>Centre of the arena circle on X and Z (800828f8).</summary>
    public const int Centre=0x3f80;
    /// <summary>Radius 80078d84 passes for fighters.</summary>
    public const int FighterRadius=0x3e80;
    // The shrink loop only ends because SquareRoot0 is coarse (steps of about 33 near these radii): with the
    // three radii the program passes it settles within 9 rounds in the oracle's cases, while other radii can
    // leave an overshoot that the step of overshoot - 8 never removes, and retail then never returns.
    const int WallRounds=4096;

    readonly uint[] _cells=new uint[CellCount];

    /// <summary>Takes the first 16384 words of the unpacked terrain file and applies the load transform
    /// 80082138..80082154: the low half of every cell is multiplied by 12 in 16 bits.</summary>
    public BattlingTerrain(ReadOnlySpan<uint> file)
    {
        if (file.Length<CellCount) throw new ArgumentException("The Battling terrain has 128 x 128 cells.",nameof(file));
        for (int cell=0;cell<CellCount;cell++) _cells[cell]=file[cell]&0xffff0000|(ushort)((short)file[cell]*12);
    }

    /// <summary>A loaded cell word.</summary>
    public uint Cell(int index)=>_cells[index];

    /// <summary>800828c4 as 80078d4c uses it: the surface class 0..3 of the cell under a position.</summary>
    public int SurfaceClass(int x, int z)=>(int)(_cells[((z>>8)<<7)+(x>>8)]>>24&3);

    // 8008251c..80082678: class 1 raises a corner by 0x100, class 3 by 0x40, in 16 bits.
    static short Corner(uint cell, bool classAdjusted)
    {
        int height=(short)cell;
        if (classAdjusted) { uint surface=cell&0x03000000; if (surface==0x01000000) height+=0x100; else if (surface==0x03000000) height+=0x40; }
        return (short)height;
    }

    /// <summary>80082488(position, flag): the terrain height under a position. The cell's four corners are (x0,
    /// z0), (x0 + 0x100, z0), (x0, z0 + 0x100), (x0 + 0x100, z0 + 0x100) with the heights of cells +0, +1, +128,
    /// +129. The diagonal runs from the first to the last; a position with (x - x0) > (z - z0) uses the triangle
    /// first, last, second, any other the triangle first, third, last. Kernel 8002db84 builds the plane of a
    /// triangle (p, q, r): the outer product (r - p) x (q - p) on s16-truncated words (8004a4d8), each component
    /// divided by SquareRoot0 of the largest magnitude (8002dc9c), then VectorNormalS. The result is y + (normal . first
    /// corner - normal . position) / normal.y with 32-bit products and a truncating division (a zero normal.y
    /// cannot arise from cells 0x100 apart with heights of the retail range).
    /// <para>planeY is the outer product's Y after the SquareRoot0 division. Retail leaves it in the stack word
    /// that the wall slide 800828f8 called next (80078d84) reads without writing; pass it on as that routine's
    /// staleY.</para></summary>
    public int Height(in BattlingVector position, bool classAdjusted, out int planeY)
    {
        int x=position.X, z=position.Z, index=((z>>8)<<7)+(x>>8);
        short x0=(short)(x&-0x100), z0=(short)(z&-0x100), x1=(short)((x&-0x100)+0x100), z1=(short)((z&-0x100)+0x100);
        short first=Corner(_cells[index],classAdjusted), last=Corner(_cells[index+Side+1],classAdjusted);
        short second=Corner(_cells[index+1],classAdjusted), third=Corner(_cells[index+Side],classAdjusted);
        // Which side of the diagonal: 8008267c..800826d8.
        int side=unchecked((z0-z1)*x+(x1-x0)*z+x0*z1-x1*z0);
        int edgeX, edgeY, edgeZ, otherX, otherY, otherZ;
        if (side<0) { edgeX=x1-x0; edgeY=last-first; edgeZ=z1-z0; otherX=x1-x0; otherY=second-first; otherZ=0; }
        else { edgeX=0; edgeY=third-first; edgeZ=z1-z0; otherX=x1-x0; otherY=last-first; otherZ=z1-z0; }
        // OP: (other) x (edge) on the low 16 bits of each word, 32-bit results.
        short ax=(short)otherX, ay=(short)otherY, az=(short)otherZ, bx=(short)edgeX, by=(short)edgeY, bz=(short)edgeZ;
        int crossX=unchecked(ay*bz-az*by), crossY=unchecked(az*bx-ax*bz), crossZ=unchecked(ax*by-ay*bx);
        int sizeX=unchecked(crossX<0?-crossX:crossX), sizeY=unchecked(crossY<0?-crossY:crossY), sizeZ=unchecked(crossZ<0?-crossZ:crossZ);
        int largest=sizeX>=sizeY && sizeX>=sizeZ?sizeX:sizeY>=sizeZ?sizeY:sizeZ;
        int root=BattlingMath.SquareRoot0(largest);
        crossX/=root; crossY/=root; crossZ/=root;
        planeY=crossY;
        BattlingMath.Normalize(crossX,crossY,crossZ,out BattlingDirection normal);
        int corner=unchecked(x0*normal.X+first*normal.Y+z0*normal.Z), point=unchecked(x*normal.X+position.Y*normal.Y+z*normal.Z);
        return unchecked(position.Y+unchecked(corner-point)/normal.Y);
    }

    /// <summary>800828f8(position, delta, radius): keeps position + delta inside the circle of the radius around
    /// (0x3f80, 0x3f80) on X and Z. The distance is SquareRoot0 of the squared s16-truncated offsets (8004a414).
    /// When it exceeds the radius, the offset is normalized (80048d68) with staleY as its Y — a stack word the
    /// routine never writes; after the height query in 80078d20 it is that query's planeY — and delta is turned
    /// into the frame whose third axis is that direction (8004947c on the matrix {nz, 0, -nx; 0, 0x1000, 0; nx, 0,
    /// nz}). The outward part is set to zero, and while the moved point is still outside, it becomes
    /// itself + 8 - (distance - radius) and delta is rebuilt with the transposed matrix (8004a8ec, 8004998c).
    /// Returns the number of rebuilds (0 when delta was left alone). Y passes through the matrices
    /// unchanged for magnitudes below 2^30.</summary>
    public static int WallSlide(in BattlingVector position, ref BattlingVector delta, int radius, int staleY)
    {
        int x=unchecked(position.X+delta.X-Centre), z=unchecked(position.Z+delta.Z-Centre);
        if (radius>=Reach(x,z)) return 0;
        BattlingMath.Normalize(x,staleY,z,out BattlingDirection outward);
        BattlingMatrix frame=default;
        frame.M00=outward.Z; frame.M02=(short)-outward.X; frame.M11=0x1000; frame.M20=outward.X; frame.M22=outward.Z;
        BattlingMath.Apply(in frame,in delta,out BattlingVector turned);
        BattlingMath.Transpose(in frame,out BattlingMatrix back);
        turned.Z=0;
        for (int round=1;round<=WallRounds;round++)
        {
            BattlingMath.Apply(in back,in turned,out delta);
            int reach=Reach(unchecked(position.X+delta.X-Centre),unchecked(position.Z+delta.Z-Centre));
            if (radius>=reach) return round;
            turned.Z=unchecked(turned.Z+8-(reach-radius));
        }
        throw new InvalidOperationException("The Battling wall slide does not settle for this radius; retail would not return either.");
    }

    // 8004a414 + 80048c4c on X and Z.
    static int Reach(int x, int z)=>BattlingMath.SquareRoot0(unchecked((short)x*(short)x+(short)z*(short)z));
}
