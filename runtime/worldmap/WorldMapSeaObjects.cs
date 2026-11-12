using System;
using System.Collections.Generic;
using System.IO;
using Xeno.Battling;

namespace Xeno;

/// <summary>
/// The map's registered cylinders (8009be6c: 32 records of 0x18 bytes {+0 the owner's task slot, +4 x, +8 y, +0xc z (20.12),
/// +0x10 height, +0x14 radius (map units)}, count 8009bd04) and the last test's result (8009d738 hit, 8009bd60 owner slot).
/// The object tasks register themselves every frame (8008bfd4: written at the count, which then wraps at 32, so the list is a
/// ring the count indexes); the movers test their next place against it (8008c040). No frame clears it on the map's sea
/// routes: only the descent (8008ec48), a Gear's frame (8008cc94) and the party task's messages (8008a7e0, 8008ab60) do.
/// </summary>
public sealed class WorldMapCylinders
{
    public readonly record struct Cylinder(int Owner, int X, int Y, int Z, int Height, int Radius);
    public readonly Cylinder[] Entries = new Cylinder[32];
    /// <summary>8009bd04 (signed halfword).</summary>
    public int Count;
    /// <summary>8009d738: 0 none, 1 within 0x10 units of a cylinder's rim, 2 inside one; 8009bd60: its owner's task slot (byte).</summary>
    public int Hit, Owner;

    /// <summary>8008bfd4(slot, place, radius, height).</summary>
    public void Register(int owner, int x, int y, int z, int radius, int height)
    {
        Entries[Count] = new(owner & 0xffff, x, y, z, (short)height, (short)radius);
        Count = (Count + 1) & 0x1f;
    }

    /// <summary>8008c040(point, own radius, own height, &amp;hit, &amp;owner): the first cylinder of the first <see cref="Count"/>
    /// whose height range meets the point's (the lower of the two less its own height, against the other's place: the span in
    /// map units below the summed heights) and whose x/z distance (80093534 the short way, SquareRoot0) is below the summed
    /// radii (hit 2) or within 0x10 more (hit 1). Both bytes are cleared first.</summary>
    public void Test(WorldMapPackage map, int x, int y, int z, int radius, int height)
    {
        Hit = 0; Owner = 0;
        for (int index = 0; index < (short)Count; index++)
        {
            var c = Entries[index];
            int span = unchecked(y < c.Y ? c.Y - (y - (height << 12)) : y - (c.Y - (c.Height << 12)));
            if ((span >> 12) >= height + c.Height) continue;
            int dx = unchecked(c.X - x) >> 12, dz = unchecked(c.Z - z) >> 12;
            WorldMapSeaObjects.WrapUnits(map, ref dx, ref dz);
            int distance = BattlingMath.SquareRoot0(unchecked(dx * dx + dz * dz)), reach = c.Radius + radius;
            if (distance < reach) Hit = 2;
            else if (distance < reach + 0x10) Hit = 1;
            else continue;
            Owner = c.Owner & 0xff; return;
        }
    }
}

/// <summary>Helpers of the object tasks, each one retail routine.</summary>
public static class WorldMapSeaObjects
{
    /// <summary>80093534: a difference in map units taken the short way round the map (beyond 0x4000 one map width, the
    /// record's chunks shifted left by 11, is added or taken off; z with the depth).</summary>
    public static void WrapUnits(WorldMapPackage map, ref int x, ref int z)
    {
        var record = map.Program.MapRecords[map.Configuration];
        int width = record.ChunksX << 11, depth = record.ChunksZ << 11;
        if (x < -0x4000) x += width; else if (x > 0x4000) x -= width;
        if (z < -0x4000) z += depth; else if (z > 0x4000) z -= depth;
    }

    /// <summary>80094154: SquareRoot0 of the squared x and z differences, each made positive and shifted down by 12.</summary>
    public static int DistanceXZ(int ax, int az, int bx, int bz)
    {
        int dx = Math.Abs(unchecked(ax - bx)) >> 12, dz = Math.Abs(unchecked(az - bz)) >> 12;
        return BattlingMath.SquareRoot0(unchecked(dx * dx + dz * dz));
    }

    /// <summary>80093354: a place's x and z (20.12) kept inside the map.</summary>
    public static void Wrap(WorldMapPackage map, ref int x, ref int z)
    {
        var record = map.Program.MapRecords[map.Configuration];
        int width = record.ChunksX << 23, depth = record.ChunksZ << 23;
        if (x >= width) x -= width; if (x < 0) x += width;
        if (z >= depth) z -= depth; if (z < 0) z += depth;
    }

    /// <summary>80087b84(direction, work, out): the frame whose third row is the direction: row 0 the normalised
    /// (0, 0x1000, 0) x direction (OuterProduct12 8004a480, VectorNormal 80048d7c), row 1 the normalised direction x row 0,
    /// row 2 the direction's low halfwords; then transposed in place (8004a8ec).</summary>
    public static BattlingMatrix Frame(int x, int y, int z)
    {
        var direction = new BattlingVector(x, y, z);
        var side = BattlingMath.OuterProduct12(new BattlingVector(0, 0x1000, 0), direction);
        BattlingMath.Normalize(side.X, side.Y, side.Z, out var row0);
        var top = BattlingMath.OuterProduct12(direction, new BattlingVector(row0.X, row0.Y, row0.Z));
        BattlingMath.Normalize(top.X, top.Y, top.Z, out var row1);
        var m = new BattlingMatrix
        {
            M00 = row0.X, M01 = row0.Y, M02 = row0.Z, M10 = row1.X, M11 = row1.Y, M12 = row1.Z,
            M20 = unchecked((short)x), M21 = unchecked((short)y), M22 = unchecked((short)z),
        };
        BattlingMath.Transpose(m, out var transposed);
        return transposed;
    }
}

/// <summary>
/// The Thames (object task 80087c6c / 80087fd0, the first object of the configurations whose list 8009a034 names it). It
/// owns the landmark instance the table 8009b674 gives for the configuration (the four before it hang from it, 80087f60)
/// and the 32 smoothed headings at 8009cd68. Before story progress 0xcd it lies at (0xd8, 0x728) on the ground; from 0xcd it
/// sails the eight-point route 8009af80 / 8009af90 (campaign words +0x1844 x, +0x1846 z, +0x1848 route point, +0x184a
/// placed): each frame it turns toward the route point (taking the next within 8 units), smooths its heading 63:1,
/// remembers it and moves by the heading of 31 frames before times its speed's top nibble, slows near the Yggdrasil's saved
/// place (+0x182c..+0x1830) unless the ship flies (y below -0xbf), starts its wake (emitter 0x13) above speed 0x1000, keeps
/// its campaign words and registers its cylinder (radius 0x80, height 0xb0, 0x30000 below its place).
/// </summary>
public sealed class WorldMapThames
{
    public const uint InitRoutine = 0x80087c6c, UpdateRoutine = 0x80087fd0;
    private const long Instances = 0x8009b674, RouteX = 0x8009af80, RouteZ = 0x8009af90;
    private readonly WorldMapPackage _map;
    private readonly WorldMapProgram _program;
    public readonly WorldMapTaskSlot Slot = new();
    public int SlotIndex { get; }
    /// <summary>8009cd68: 32 headings {x, z} (halfwords at +0 and +4 of 8-byte records).</summary>
    public readonly short[] Headings = new short[64];
    public int Instance { get; }
    public readonly List<WorldMapCutsceneCall> Calls = new();

    public WorldMapThames(WorldMapPackage map, int slot)
    {
        _map = map; _program = map.Program; SlotIndex = slot;
        Instance = (ushort)_program.Half(Instances + map.Configuration * 2);
        Slot.Init = InitRoutine; Slot.Update = UpdateRoutine;
    }

    private void Expect()
    {
        foreach (var (address, code) in Words)
            if (_program.Code(address) != code) throw new InvalidDataException($"Unverified Thames task: {address:x8} holds {_program.Code(address):x8}, expected {code:x8}.");
    }

    private int RouteXAt(int index) => (ushort)_program.Half(RouteX + index * 2);
    private int RouteZAt(int index) => (ushort)_program.Half(RouteZ + index * 2);

    /// <summary>The route point's normalised direction from the place (80094154 within 8 units takes the next point; 80093534;
    /// VectorNormal), as the init and the update both compute it.</summary>
    private (int X, int Z) Toward()
    {
        int point = Slot.Word(0x50);
        int distance = WorldMapSeaObjects.DistanceXZ(Slot.Word(0x28), Slot.Word(0x30), RouteXAt(point) << 12, RouteZAt(point) << 12);
        if (Math.Abs(distance) < 8) Slot.Word(0x50, (point + 1) & 7);
        point = Slot.Word(0x50);
        int dx = RouteXAt(point) - (Slot.Word(0x28) >> 12), dz = RouteZAt(point) - (Slot.Word(0x30) >> 12);
        WorldMapSeaObjects.WrapUnits(_map, ref dx, ref dz);
        BattlingMath.Normalize(dx, 0, dz, out var n);
        return (n.X, n.Z);
    }

    /// <summary>80087c6c.</summary>
    public void Init(WorldMapLandmarkInstance[] instances, WorldMapTravelState travel, int progress)
    {
        Expect();
        for (int child = Instance - 4; child < Instance; child++) instances[child].Parent = Instance;
        Slot.Half(0x4a, 0x4000); Slot.Phase = 0;
        var body = instances[Instance];
        if ((progress & 0xffff) < 0xcd)
        {
            Slot.Word(0x28, 0xd8 << 16); Slot.Word(0x30, 0x728 << 16);
            body.Rotation = _program.BaseMatrixValue(); body.Turned = true;
            Slot.Word(0x2c, _map.GroundHeight(Slot.Word(0x28), Slot.Word(0x30)));
        }
        else
        {
            int z;
            if (travel.ThamesPlaced == 0) { travel.ThamesPlaced = 1; Slot.Word(0x50, 0); Slot.Word(0x28, RouteXAt(0) << 12); z = RouteZAt(0); }
            else { Slot.Word(0x50, travel.ThamesRoute); Slot.Word(0x28, travel.ThamesX << 12); z = travel.ThamesZ; }
            Slot.Word(0x30, z << 12);
            Slot.Word(0x2c, _map.GroundHeight(Slot.Word(0x28), Slot.Word(0x30)));
            var (nx, nz) = Toward();
            for (int index = 0; index < 32; index++) { Headings[index * 2] = (short)nx; Headings[index * 2 + 1] = (short)nz; }
            Slot.Word(0x58, 1); Slot.Word(0x54, 0);
            Slot.Word(0x38, Headings[2]); Slot.Word(0x3c, 0); Slot.Word(0x40, Headings[Slot.Word(0x58) * 2 + 1]);
        }
    }

    /// <summary>80087fd0.</summary>
    public void Update(WorldMapLandmarkInstance[] instances, WorldMapTravelState travel, int progress, WorldMapCylinders cylinders)
    {
        Expect(); Calls.Clear();
        var body = instances[Instance];
        void Stand() { body.X = Slot.Word(0x28) >> 12; body.Y = Slot.Word(0x2c) >> 12; body.Z = Slot.Word(0x30) >> 12; body.Moved = true; }
        if ((progress & 0xffff) < 0xcd)
        {
            Slot.Word(0x2c, _map.GroundHeight(Slot.Word(0x28), Slot.Word(0x30))); Stand();
        }
        else
        {
            var (sx, sz) = Toward();
            unchecked
            {
                Slot.Word(0x38, (Slot.Word(0x38) * 63 + sx) * 64 >> 12);
                Slot.Word(0x40, (Slot.Word(0x40) * 63 + sz) * 64 >> 12);
            }
            BattlingMath.Normalize(Slot.Word(0x38), Slot.Word(0x3c), Slot.Word(0x40), out var heading);
            Slot.Word(0x38, heading.X); Slot.Word(0x3c, heading.Y); Slot.Word(0x40, heading.Z);
            int at = Slot.Word(0x54);
            Headings[at * 2] = (short)Slot.Word(0x38); Headings[at * 2 + 1] = (short)Slot.Word(0x40); Slot.Word(0x54, (at + 1) & 0x1f);
            body.Rotation = WorldMapSeaObjects.Frame(Slot.Word(0x38), Slot.Word(0x3c), -Slot.Word(0x40)); body.Turned = true;
            int nibble = Slot.Half(0x4a) >> 12, back = Slot.Word(0x58);
            unchecked
            {
                Slot.Word(0x28, Slot.Word(0x28) + Headings[back * 2] * nibble);
                Slot.Word(0x30, Slot.Word(0x30) + Headings[back * 2 + 1] * nibble);
            }
            Slot.Word(0x58, (back + 1) & 0x1f);
            int x = Slot.Word(0x28), z = Slot.Word(0x30); WorldMapSeaObjects.Wrap(_map, ref x, ref z); Slot.Word(0x28, x); Slot.Word(0x30, z);
            Slot.Word(0x2c, _map.GroundHeight(x, z)); Stand();
            // 80088368..800883dc: the Yggdrasil's saved place against the Thames.
            int dx = travel.YggdrasilX - (x >> 12), dy = (short)travel.YggdrasilY, dz = travel.YggdrasilZ - (z >> 12);
            WorldMapSeaObjects.WrapUnits(_map, ref dx, ref dz);
            int distance = BattlingMath.SquareRoot0(unchecked(dx * dx + dz * dz));
            int speed = Slot.Half(0x4a);
            if (distance < 0x100 && dy >= -0xbf) speed = 0;
            else if (distance < 0x300 && dy >= -0xbf) { speed = (short)(speed - 0x100); if (speed < 0) speed = 0; }
            else { speed = (short)(speed + 0x200); if (speed > 0x4000) speed = 0x4000; }
            Slot.Half(0x4a, speed);
            if ((short)speed > 0x1000)
            {
                // 80088484..800884c8: the wake at the Thames, turned as its frame (8004a8ec, 80097070).
                BattlingMath.Transpose(body.Rotation, out var frame);
                if (!_program.AnglesOf(frame, out short pitch, out short yaw, out short roll)) throw new InvalidOperationException("80097070 over the Thames's frame keeps the scratch angles of an earlier call (row 2 x and z both 0).");
                Calls.Add(new(WorldMapCutsceneRoutines.EmitterStart, [0x13, 1, (short)body.X, (short)body.Y, (short)body.Z, ScratchAngles, pitch, yaw, roll]));
            }
            else Calls.Add(new(WorldMapCutsceneRoutines.EmitterStop, [0x13]));
        }
        // 800884dc..80088538.
        travel.ThamesX = unchecked((ushort)(Slot.Word(0x28) >> 12)); travel.ThamesZ = unchecked((ushort)(Slot.Word(0x30) >> 12)); travel.ThamesRoute = unchecked((ushort)Slot.Word(0x50));
        cylinders.Register(SlotIndex, Slot.Word(0x28), Slot.Word(0x2c) + 0x30000, Slot.Word(0x30), 0x80, 0xb0);
    }

    /// <summary>The scratch address 1f8000a8 the wake's angles are passed at (the emitter keeps the pointer's three halfwords).</summary>
    private const int ScratchAngles = 0x1f8000a8;

    private static readonly (long Address, uint Code)[] Words =
    [
        (0x80087c98, 0x9431b674), (0x80088020, 0x9423b674), (0x80087cec, 0x2c6300cd), (0x8008804c, 0x2c6300cd), (0x80087cc0, 0x24024000), (0x80087cf8, 0x3c0200d8),
        (0x80087d00, 0x3c020728), (0x80087d58, 0x0c024e5e), (0x80087de8, 0x0c024e5e), (0x80088060, 0x0c024e5e), (0x80088330, 0x0c024e5e), (0x80087d6c, 0x9442ee7e),
        (0x80087d80, 0xa422ee7e), (0x80087d8c, 0x9442af80), (0x80087da8, 0x9425af90), (0x800880b0, 0x9422af80), (0x800880d4, 0x9422af90), (0x80087e38, 0x0c025055),
        (0x800880e8, 0x0c025055), (0x80087e5c, 0x28420008), (0x8008810c, 0x28420008), (0x80087e74, 0x30420007), (0x80088124, 0x30420007), (0x80087ec4, 0x0c024d4d),
        (0x8008817c, 0x0c024d4d), (0x800883ac, 0x0c024d4d), (0x80087ed0, 0x0c01235f), (0x80088188, 0x0c01235f), (0x800881d8, 0x0c01235f), (0x800881a0, 0x00061980),
        (0x800881ac, 0x00021180), (0x800881b4, 0x00021303), (0x80088200, 0xa423cd68), (0x80088218, 0xa423cd6c), (0x80088228, 0x3042001f), (0x80088310, 0x3042001f),
        (0x80088258, 0x0c021ee1), (0x800882c4, 0x00021703), (0x800882f8, 0x00021703), (0x80088320, 0x0c024cd5), (0x80088388, 0x8442ee62), (0x80088398, 0x9442ee64),
        (0x800883d8, 0x0c012313), (0x800883e4, 0x28620100), (0x800883ec, 0x28620300), (0x800883fc, 0x2842ff41), (0x80088418, 0x2842ff41), (0x8008842c, 0x2442ff00),
        (0x80088450, 0x24420200), (0x80088460, 0x28424001), (0x80088468, 0x24024000), (0x80088478, 0x28421001), (0x800884bc, 0x24040013), (0x800884c4, 0x0c022458),
        (0x800884d4, 0x0c022532), (0x800884d8, 0x24040013), (0x800884ec, 0xa422ee78), (0x80088500, 0xa422ee7a), (0x80088510, 0xa422ee7c), (0x80088518, 0x3c030003),
        (0x80088524, 0x24060080), (0x80088534, 0x240700b0), (0x80088538, 0x0c022ff5), (0x80087ee8, 0xa422cd68), (0x80087ef8, 0xa422cd6c), (0x80087f00, 0x28620100),
        (0x80087f0c, 0xae020058), (0x80087f8c, 0x0c02122d), (0x80087f98, 0x0c02122d), (0x80087fa4, 0x0c02122d), (0x80087fb0, 0x0c02122d), (0x80087fb4, 0x2485ffff),
        (0x80087c9c, 0x0c021fd8), (0x80087d1c, 0xacc20020), (0x80087d0c, 0x24a5a180),
    ];
}

/// <summary>
/// The drifting object (object task 80088570 / 80088720, the second object of the configurations whose list names it, so
/// task slot 16 and the exit record 8009b6d4). It owns the landmark instances from the one the table 8009b688 gives for the
/// configuration: the pairs at 8009afa0 (offsets {parent, child}, ended by a parent of -1) hang them together (8008868c), the
/// two turns +0x50 (by +0x54 = 4) and +0x58 (by +0x5c = 0xc) give RotMatrixYXZ(0, turn, 0) to the instances 5 and 3, 2, 1, 0
/// above it, and instance 12 above it stands at its place. It hangs 0x280 units up and drifts 0xb50 a frame in x and z
/// (speed +0x4a 1) unless the Yggdrasil's saved place is within 0x300 units and above -0x240 (y), from (0, 0x4800) the first
/// time (+0x1854 placed) and from the campaign words +0x184c..+0x1852 (low 16 bits of the 20.12 place, then map units)
/// after; it keeps them and registers its cylinder (radius 0x180, height 0xc0) every frame.
/// </summary>
public sealed class WorldMapDrift
{
    public const uint InitRoutine = 0x80088570, UpdateRoutine = 0x80088720;
    private const long Instances = 0x8009b688, Hangs = 0x8009afa0;
    private readonly WorldMapPackage _map;
    private readonly WorldMapProgram _program;
    public readonly WorldMapTaskSlot Slot = new();
    public int SlotIndex { get; }
    public int Instance { get; }
    private static readonly (uint Store, int Offset, int Matrix)[] Copies = [(0x80088824, 5, 0), (0x8008887c, 3, 1), (0x800888c0, 2, 1), (0x80088900, 1, 1), (0x80088940, 0, 1)];

    public WorldMapDrift(WorldMapPackage map, int slot)
    {
        _map = map; _program = map.Program; SlotIndex = slot;
        Instance = (ushort)_program.Half(Instances + map.Configuration * 2);
        Slot.Init = InitRoutine; Slot.Update = UpdateRoutine;
    }

    private void Expect()
    {
        foreach (var (address, code) in Words)
            if (_program.Code(address) != code) throw new InvalidDataException($"Unverified drifting object task: {address:x8} holds {_program.Code(address):x8}, expected {code:x8}.");
    }

    private void Keep(WorldMapTravelState travel)
    {
        int x = Slot.Word(0x28), z = Slot.Word(0x30);
        travel.DriftLowX = unchecked((ushort)x); travel.DriftX = unchecked((ushort)(x >> 12)); travel.DriftLowZ = unchecked((ushort)z); travel.DriftZ = unchecked((ushort)(z >> 12));
    }

    /// <summary>80088570 (with 8008868c).</summary>
    public void Init(WorldMapLandmarkInstance[] instances, WorldMapTravelState travel)
    {
        Expect();
        for (long pair = Hangs; _program.Half(pair) != -1; pair += 4) instances[Instance + _program.Half(pair + 2)].Parent = Instance + _program.Half(pair);
        Slot.Word(0x54, 4); Slot.Phase = 0; Slot.Word(0x50, 0); Slot.Word(0x58, 0); Slot.Word(0x5c, 0xc);
        Slot.Word(0x2c, unchecked((int)0xffd80000));
        if (travel.DriftPlaced == 0) { travel.DriftPlaced = 1; Slot.Word(0x28, 0); Slot.Word(0x30, 0x480 << 16); }
        else { Slot.Word(0x28, ((short)travel.DriftX << 12) + travel.DriftLowX); Slot.Word(0x30, ((short)travel.DriftZ << 12) + travel.DriftLowZ); }
        Slot.Word(0x40, 0xb50); Slot.Word(0x38, 0xb50); Slot.Word(0x3c, 0); Slot.Half(0x4a, 1);
        Keep(travel);
    }

    /// <summary>80088720.</summary>
    public void Update(WorldMapLandmarkInstance[] instances, WorldMapTravelState travel, WorldMapCylinders cylinders)
    {
        Expect();
        Slot.Word(0x50, (Slot.Word(0x50) + Slot.Word(0x54)) & 0xfff);
        Slot.Word(0x58, (Slot.Word(0x58) + Slot.Word(0x5c)) & 0xfff);
        var turns = new BattlingMatrix[2];
        BattlingMath.RotMatrixYXZ(0, (short)Slot.Word(0x50), 0, ref turns[0]);
        BattlingMath.RotMatrixYXZ(0, (short)Slot.Word(0x58), 0, ref turns[1]);
        foreach (var (store, offset, matrix) in Copies)
        {
            if ((_program.Code(store) & 0xffff) != 0x20 + offset * 0x54) throw new InvalidDataException($"Unverified drifting object copy: {store:x8} holds {_program.Code(store):x8}.");
            var target = instances[Instance + offset]; target.Rotation = turns[matrix]; target.Turned = true;
        }
        int x = Slot.Word(0x28), z = Slot.Word(0x30);
        int dx = travel.YggdrasilX - (x >> 12), dy = (short)travel.YggdrasilY, dz = travel.YggdrasilZ - (z >> 12);
        WorldMapSeaObjects.WrapUnits(_map, ref dx, ref dz);
        int distance = BattlingMath.SquareRoot0(unchecked(dx * dx + dz * dz));
        Slot.Half(0x4a, distance < 0x300 && dy < -0x240 ? 0 : 1);
        int speed = Slot.Half(0x4a);
        unchecked { x += Slot.Word(0x38) * speed; z += Slot.Word(0x40) * speed; }
        WorldMapSeaObjects.Wrap(_map, ref x, ref z); Slot.Word(0x28, x); Slot.Word(0x30, z);
        var body = instances[Instance + 12]; body.X = x >> 12; body.Y = Slot.Word(0x2c) >> 12; body.Z = z >> 12; body.Moved = true;
        cylinders.Register(SlotIndex, x, Slot.Word(0x2c), z, 0x180, 0xc0);
        Keep(travel);
    }

    private static readonly (long Address, uint Code)[] Words =
    [
        (0x80088594, 0x2463ee88), (0x800885a0, 0xaca20054), (0x800885b4, 0xaca2005c), (0x800885cc, 0x3c02ffd8), (0x800885d4, 0x3c020480), (0x800885e4, 0x8442ee82),
        (0x800885ec, 0x9484ee80), (0x80088608, 0x8442ee86), (0x80088610, 0x9463ee84), (0x80088624, 0x24020b50), (0x80088640, 0xa423ee80), (0x80088654, 0xa422ee82),
        (0x80088660, 0xa422ee84), (0x80088674, 0xa423ee86), (0x8008869c, 0x8c42c610), (0x800886c4, 0x9432b688), (0x800886ec, 0x0c02122d), (0x80088778, 0x9432b688),
        (0x80088784, 0x30630fff), (0x80088790, 0x30420fff), (0x800887d4, 0x0c012a4b), (0x800887e8, 0x0c012a4b), (0x80088978, 0x9463ee60), (0x80088990, 0x8442ee62),
        (0x800889a0, 0x9442ee64), (0x800889b4, 0x0c024d4d), (0x800889e0, 0x0c012313), (0x800889e8, 0x28420300), (0x80088a00, 0x2842fdc0), (0x80088a10, 0xa620004a),
        (0x80088a14, 0xa622004a), (0x80088a5c, 0x0c024cd5), (0x80088ac0, 0xac4303f8), (0x80088ad0, 0x24060180), (0x80088ad4, 0x0c022ff5), (0x80088ad8, 0x240700c0),
        (0x80088ae4, 0xa422ee80), (0x80088af8, 0xa422ee82), (0x80088b04, 0xa422ee84), (0x80088b18, 0xa423ee86),
    ];
}

/// <summary>
/// The playable map's object tasks (the list 8009a034[configuration] the set-up registers at 8007272c..8007277c after the
/// fixed list, so from task slot 15) as far as they are converted: the Thames and the drifting object run every frame after
/// the movers, on the record's landmark instances (80084580) and the campaign words, registering their cylinders into the
/// one list the ship tests. The other routines a list names (800879a8, 800877e0, 80088b40, 80088f54, 80088ea0, 80088d64)
/// are not converted and are listed in <see cref="Unconverted"/>.
/// </summary>
public sealed class WorldMapSeaObjectSet
{
    public const long Lists = 0x8009a034, FirstSlot = 15;
    public WorldMapCylinders Cylinders { get; } = new();
    public WorldMapLandmarkInstance[] Instances { get; }
    public WorldMapThames? Thames { get; }
    public WorldMapDrift? Drift { get; }
    public readonly List<(int Slot, uint Init, uint Update)> Unconverted = new();

    private WorldMapSeaObjectSet(WorldMapPackage map, XenoWorld world)
    {
        var program = map.Program; Instances = WorldMapLandmarkInstance.Place(map);
        long list = (uint)program.Word(Lists + map.Configuration * 4);
        for (int index = 0; ; index++)
        {
            uint init = (uint)program.Word(list + index * 8), update = (uint)program.Word(list + index * 8 + 4);
            if (init == 0) break;
            int slot = (int)FirstSlot + index;
            if ((init, update) == (WorldMapThames.InitRoutine, WorldMapThames.UpdateRoutine)) { Thames = new WorldMapThames(map, slot); Thames.Init(Instances, world.WorldMap, world.Variables.Read(0, false)); }
            else if ((init, update) == (WorldMapDrift.InitRoutine, WorldMapDrift.UpdateRoutine)) { Drift = new WorldMapDrift(map, slot); Drift.Init(Instances, world.WorldMap); }
            else Unconverted.Add((slot, init, update));
        }
    }

    /// <summary>The configuration's objects, or null when its list names none.</summary>
    public static WorldMapSeaObjectSet? Start(WorldMapPackage map, XenoWorld world)
    {
        var set = new WorldMapSeaObjectSet(map, world);
        return set.Thames == null && set.Drift == null && set.Unconverted.Count == 0 ? null : set;
    }

    /// <summary>One frame of the objects, in slot order after the movers.</summary>
    public void Frame(XenoWorld world)
    {
        Thames?.Update(Instances, world.WorldMap, world.Variables.Read(0, false), Cylinders);
        Drift?.Update(Instances, world.WorldMap, Cylinders);
    }

    /// <summary>The object exits 8008e078 can show (8009b6c4 for slot 15, 8009b6d4 for slot 16): their destinations.</summary>
    public static IEnumerable<WorldMapExit> Exits(WorldMapProgram program)
    {
        foreach (long record in new[] { 0x8009b6c4L, 0x8009b6d4L })
        {
            short H(int offset) => program.Half(record + offset);
            yield return new(H(0), H(2), H(4), H(6), H(8) & 0x3fff, H(8) & 0xc000, H(10), H(12), (WorldMapExitKind)H(14));
        }
    }
}
