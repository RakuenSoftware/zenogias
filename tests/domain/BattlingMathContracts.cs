// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Text.Json;
using Xeno.Battling;

namespace Xeno.Tests.Domain;

/// <summary>Replays owned-retail cases of the Battling geometry helpers (tests/validate_battling_math.py) through
/// BattlingMath, BattlingArctangent, BattlingPose, BattlingTerrain and BattlingRandom.</summary>
public static class BattlingMathContracts
{
    static BattlingMatrix Matrix(JsonElement sample, int at, bool translated)
    {
        BattlingMatrix matrix=default;
        matrix.M00=sample[at].GetInt16(); matrix.M01=sample[at+1].GetInt16(); matrix.M02=sample[at+2].GetInt16();
        matrix.M10=sample[at+3].GetInt16(); matrix.M11=sample[at+4].GetInt16(); matrix.M12=sample[at+5].GetInt16();
        matrix.M20=sample[at+6].GetInt16(); matrix.M21=sample[at+7].GetInt16(); matrix.M22=sample[at+8].GetInt16();
        if (translated) { matrix.Tx=sample[at+9].GetInt32(); matrix.Ty=sample[at+10].GetInt32(); matrix.Tz=sample[at+11].GetInt32(); }
        return matrix;
    }

    static bool Same(in BattlingMatrix a, in BattlingMatrix b, bool translated)
        =>a.M00==b.M00 && a.M01==b.M01 && a.M02==b.M02 && a.M10==b.M10 && a.M11==b.M11 && a.M12==b.M12 && a.M20==b.M20 && a.M21==b.M21 && a.M22==b.M22
          && (!translated || a.Tx==b.Tx && a.Ty==b.Ty && a.Tz==b.Tz);

    static BattlingVector Vector(JsonElement sample, int at)=>new(sample[at].GetInt32(),sample[at+1].GetInt32(),sample[at+2].GetInt32());

    static uint[] Words(JsonElement list)
    {
        var words=new uint[list.GetArrayLength()]; int index=0;
        foreach (var word in list.EnumerateArray()) words[index++]=word.GetUInt32();
        return words;
    }

    static short[] Shorts(JsonElement list)
    {
        var words=new short[list.GetArrayLength()]; int index=0;
        foreach (var word in list.EnumerateArray()) words[index++]=word.GetInt16();
        return words;
    }

    public static void Run(string file)
    {
        using var fixture=JsonDocument.Parse(File.ReadAllText(file));
        var root=fixture.RootElement;

        // The generated tables are the kernel's.
        var sine=Shorts(root.GetProperty("sine")); var roots=Shorts(root.GetProperty("root")); var inverse=Shorts(root.GetProperty("inverse_root"));
        if (sine.Length!=8192 || roots.Length!=192 || inverse.Length!=192) throw new Exception("The exported kernel tables changed their size.");
        for (int angle=0;angle<4096;angle++)
            if (BattlingMath.SineTable[angle]!=sine[angle*2] || BattlingMath.CosineTable[angle]!=sine[angle*2+1]) throw new Exception($"The sine table differs from kernel 800523f0 at {angle}.");
        for (int entry=0;entry<192;entry++)
            if (BattlingMath.RootTable[entry]!=roots[entry] || BattlingMath.InverseRootTable[entry]!=inverse[entry]) throw new Exception($"The root tables differ from kernel 80056a00/80056b94 at {entry}.");
        int tables=4096*2+192*2;

        int trig=0, arctangents=0, squareRoots=0, lengths=0, distances=0, rotations=0, compositions=0, scales=0, applications=0, normals=0;
        foreach (var sample in root.GetProperty("trig").EnumerateArray())
        {
            int angle=sample[0].GetInt32();
            if (BattlingMath.Sin(angle)!=sample[1].GetInt32() || BattlingMath.Cos(angle)!=sample[2].GetInt32()) throw new Exception($"Sine or cosine differs from retail 8003f8b0/8003f8cc for {angle}.");
            trig++;
        }
        var arctangent=new BattlingArctangent(Shorts(root.GetProperty("octant")));
        foreach (var sample in root.GetProperty("arctangents").EnumerateArray())
        {
            int a=sample[0].GetInt32(), b=sample[1].GetInt32(), actual=arctangent.Atan2(a,b);
            if (actual!=sample[2].GetInt32()) throw new Exception($"ratan2 differs from retail 8004b32c for ({a}, {b}): {actual} != {sample[2].GetInt32()}.");
            arctangents++;
        }
        foreach (var sample in root.GetProperty("roots").EnumerateArray())
        {
            int value=sample[0].GetInt32(), actual=BattlingMath.SquareRoot0(value);
            if (actual!=sample[1].GetInt32()) throw new Exception($"SquareRoot0 differs from retail 80048c4c for {value}: {actual} != {sample[1].GetInt32()}.");
            squareRoots++;
        }
        foreach (var sample in root.GetProperty("lengths").EnumerateArray())
        {
            var vector=Vector(sample,0);
            if (BattlingMath.LengthXZ(in vector)!=sample[3].GetInt32()) throw new Exception($"The length differs from retail 80088754 for {sample.GetRawText()}.");
            lengths++;
        }
        foreach (var sample in root.GetProperty("distances").EnumerateArray())
        {
            BattlingVector from=Vector(sample,0), to=Vector(sample,3);
            if (BattlingMath.Distance(in from,in to)!=sample[6].GetInt32()) throw new Exception($"The distance differs from retail 800887a4 for {sample.GetRawText()}.");
            if (BattlingMath.DistanceXZ(in from,in to)!=sample[7].GetInt32()) throw new Exception($"The XZ distance differs from retail 80088838 for {sample.GetRawText()}.");
            distances++;
        }
        foreach (var sample in root.GetProperty("rotations").EnumerateArray())
        {
            BattlingMatrix actual=default, expected=Matrix(sample,3,false);
            BattlingMath.RotMatrix(sample[0].GetInt32(),sample[1].GetInt32(),sample[2].GetInt32(),ref actual);
            if (!Same(in actual,in expected,true)) throw new Exception($"RotMatrix differs from retail 8003f738 for {sample.GetRawText()}.");
            rotations++;
        }
        foreach (var sample in root.GetProperty("compositions").EnumerateArray())
        {
            BattlingMatrix parent=Matrix(sample,0,true), local=Matrix(sample,12,true), expected=Matrix(sample,24,true);
            BattlingMath.Compose(in parent,in local,out var actual);
            if (!Same(in actual,in expected,true)) throw new Exception($"CompMatrix differs from retail 8004931c for {sample.GetRawText()}.");
            // In place, as 8008a9e4 calls it.
            BattlingMath.Compose(in parent,in local,out local);
            if (!Same(in local,in expected,true)) throw new Exception("CompMatrix in place differs from retail 8004931c.");
            compositions++;
        }
        foreach (var sample in root.GetProperty("scales").EnumerateArray())
        {
            BattlingMatrix actual=Matrix(sample,0,false), expected=Matrix(sample,12,false);
            BattlingMath.ScaleColumns(ref actual,sample[9].GetInt16(),sample[10].GetInt16(),sample[11].GetInt16());
            if (!Same(in actual,in expected,false)) throw new Exception($"The column scale differs from retail 800731f8 for {sample.GetRawText()}.");
            scales++;
        }
        foreach (var sample in root.GetProperty("applications").EnumerateArray())
        {
            BattlingMatrix matrix=Matrix(sample,0,false); BattlingVector vector=Vector(sample,9), expected=Vector(sample,12);
            BattlingMath.Apply(in matrix,in vector,out var actual);
            if (actual.X!=expected.X || actual.Y!=expected.Y || actual.Z!=expected.Z) throw new Exception($"ApplyMatrixLV differs from retail 8004947c for {sample.GetRawText()}.");
            applications++;
        }
        foreach (var sample in root.GetProperty("normals").EnumerateArray())
        {
            BattlingMath.Normalize(sample[0].GetInt32(),sample[1].GetInt32(),sample[2].GetInt32(),out var actual);
            if (actual.X!=sample[3].GetInt16() || actual.Y!=sample[4].GetInt16() || actual.Z!=sample[5].GetInt16()) throw new Exception($"VectorNormalS differs from retail 80048d68 for {sample.GetRawText()}.");
            normals++;
        }

        // 8008a7e0 on whole skeletons.
        int poses=0, poseBones=0; long poseBytes=0;
        foreach (var sample in root.GetProperty("poses").EnumerateArray())
        {
            var bones=sample.GetProperty("bones"); var rest=new BattlingBone[bones.GetArrayLength()];
            for (int bone=0;bone<rest.Length;bone++)
            {
                var source=bones[bone];
                rest[bone]=new BattlingBone { Parent=source[0].GetInt16(), RotationX=source[1].GetInt16(), RotationY=source[2].GetInt16(), RotationZ=source[3].GetInt16(),
                    TranslationX=source[4].GetInt16(), TranslationY=source[5].GetInt16(), TranslationZ=source[6].GetInt16() };
            }
            var pose=new BattlingPose(rest); var scale=sample.GetProperty("scale"); var rotation=sample.GetProperty("rotation");
            pose.ScaleX=scale[0].GetInt16(); pose.ScaleY=scale[1].GetInt16(); pose.ScaleZ=scale[2].GetInt16();
            pose.RootRotationX=rotation[0].GetInt16(); pose.RootRotationY=rotation[1].GetInt16(); pose.RootRotationZ=rotation[2].GetInt16();
            pose.Update();
            long before=GC.GetAllocatedBytesForCurrentThread();
            pose.Update();
            poseBytes+=GC.GetAllocatedBytesForCurrentThread()-before;
            var expectedRoot=Matrix(sample.GetProperty("root"),0,true);
            if (!Same(in pose.Root,in expectedRoot,true)) throw new Exception($"The root matrix differs from retail 8008a7e0 in pose {poses}.");
            var world=sample.GetProperty("world");
            for (int bone=0;bone<rest.Length;bone++)
            {
                var expected=Matrix(world[bone],0,true);
                if (!Same(in pose.World[bone],in expected,true)) throw new Exception($"Bone {bone} differs from retail 8008a7e0 in pose {poses}.");
                poseBones++;
            }
            poses++;
        }
        if (poseBytes!=0) throw new Exception("The Battling pose update allocates.");

        // Terrain load transform, surface class, height query, and the height query followed by the wall slide.
        int cells=0, heights=0, grounded=0, walls=0, slid=0;
        var loads=root.GetProperty("loads");
        {
            var terrain=new BattlingTerrain(Words(loads.GetProperty("cells"))); var loaded=Words(loads.GetProperty("loaded"));
            for (int cell=0;cell<BattlingTerrain.CellCount;cell++,cells++)
                if (terrain.Cell(cell)!=loaded[cell]) throw new Exception($"The terrain load transform differs from retail 80082138 at cell {cell}.");
        }
        long terrainBytes=0;
        foreach (var arena in root.GetProperty("terrains").EnumerateArray())
        {
            var terrain=new BattlingTerrain(Words(arena.GetProperty("cells"))); var loaded=Words(arena.GetProperty("loaded"));
            for (int cell=0;cell<BattlingTerrain.CellCount;cell++,cells++)
                if (terrain.Cell(cell)!=loaded[cell]) throw new Exception($"The terrain load transform differs from retail 80082138 at cell {cell}.");
            foreach (var sample in arena.GetProperty("heights").EnumerateArray())
            {
                var position=Vector(sample,0);
                long before=GC.GetAllocatedBytesForCurrentThread();
                int actual=terrain.Height(in position,sample[3].GetInt32()!=0,out int planeY), surface=terrain.SurfaceClass(position.X,position.Z);
                terrainBytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if (actual!=sample[4].GetInt32()) throw new Exception($"The terrain height differs from retail 80082488 for {sample.GetRawText()}: {actual}.");
                if (planeY!=sample[5].GetInt32()) throw new Exception($"The plane residue differs from retail 8002db84 for {sample.GetRawText()}: {planeY}.");
                if (surface!=sample[6].GetInt32()) throw new Exception($"The surface class differs from retail 800828c4 for {sample.GetRawText()}.");
                heights++;
            }
            foreach (var sample in arena.GetProperty("grounded").EnumerateArray())
            {
                BattlingVector position=Vector(sample,0), delta=Vector(sample,3), expected=Vector(sample,8);
                long before=GC.GetAllocatedBytesForCurrentThread();
                int ground=terrain.Height(in position,true,out int planeY), rounds=BattlingTerrain.WallSlide(in position,ref delta,BattlingTerrain.FighterRadius,planeY);
                terrainBytes+=GC.GetAllocatedBytesForCurrentThread()-before;
                if (ground!=sample[6].GetInt32() || planeY!=sample[7].GetInt32()) throw new Exception($"The ground under a fighter differs from retail 80082488 for {sample.GetRawText()}.");
                if (delta.X!=expected.X || delta.Y!=expected.Y || delta.Z!=expected.Z || rounds!=sample[11].GetInt32())
                    throw new Exception($"The wall slide after a height query differs from retail 800828f8 for {sample.GetRawText()}: {delta.X} {delta.Y} {delta.Z} in {rounds}.");
                if (rounds!=0) slid++;
                grounded++;
            }
        }
        foreach (var sample in root.GetProperty("walls").EnumerateArray())
        {
            BattlingVector position=Vector(sample,0), delta=Vector(sample,3), expected=Vector(sample,8);
            long before=GC.GetAllocatedBytesForCurrentThread();
            int rounds=BattlingTerrain.WallSlide(in position,ref delta,sample[6].GetInt32(),sample[7].GetInt32());
            terrainBytes+=GC.GetAllocatedBytesForCurrentThread()-before;
            if (delta.X!=expected.X || delta.Y!=expected.Y || delta.Z!=expected.Z || rounds!=sample[11].GetInt32())
                throw new Exception($"The wall slide differs from retail 800828f8 for {sample.GetRawText()}: {delta.X} {delta.Y} {delta.Z} in {rounds}.");
            if (rounds!=0) slid++;
            walls++;
        }
        if (terrainBytes!=0) throw new Exception("A Battling terrain query allocates.");

        int approaches=0, ties=0, randoms=0;
        foreach (var sample in root.GetProperty("approaches").EnumerateArray())
        {
            var random=new BattlingRandom(sample[3].GetUInt32());
            short actual=BattlingMath.Approach(sample[0].GetInt32(),sample[1].GetInt32(),sample[2].GetInt32(),ref random);
            if (actual!=sample[4].GetInt32() || random.Seed!=sample[5].GetUInt32()) throw new Exception($"The angle step differs from retail 8008b650 for {sample.GetRawText()}: {actual} seed {random.Seed}.");
            if (random.Seed!=sample[3].GetUInt32()) ties++;
            approaches++;
        }
        foreach (var sample in root.GetProperty("randoms").EnumerateArray())
        {
            var random=new BattlingRandom(sample[0].GetUInt32());
            if (random.Next()!=sample[1].GetInt32() || random.Seed!=sample[2].GetUInt32()) throw new Exception($"The generator differs from retail 8003fa38 for seed {sample[0].GetUInt32()}.");
            randoms++;
        }
        var stream=new BattlingRandom(1);
        foreach (var value in root.GetProperty("chain").EnumerateArray())
        {
            if (stream.Next()!=value.GetInt32()) throw new Exception("The generator stream differs from retail 8003fa38.");
            randoms++;
        }
        Console.WriteLine($"XENO_TYPED_BATTLING_MATH_PASS table_entries={tables} trig_cases={trig} arctangent_cases={arctangents} square_root_cases={squareRoots} length_cases={lengths} distance_cases={distances} "
            +$"rot_matrix_cases={rotations} comp_matrix_cases={compositions} scale_cases={scales} apply_matrix_cases={applications} normal_cases={normals} "
            +$"poses={poses} pose_bones={poseBones} terrain_cells={cells} height_cases={heights} grounded_slide_cases={grounded} wall_cases={walls} slid={slid} "
            +$"approach_cases={approaches} approach_ties={ties} random_cases={randoms} runtime_bytes={poseBytes+terrainBytes}");
    }
}
