// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using Xeno.Battling;

namespace Xeno;

/// <summary>What one object task reads and writes in a frame: the record's landmark instances (80084580), the campaign words,
/// the story progress (8006ef64) and the map's cylinder list (8009be6c).</summary>
public readonly record struct WorldMapSeaObjectFrame(WorldMapLandmarkInstance[] Instances, WorldMapTravelState Travel, int Progress, WorldMapCylinders Cylinders);

/// <summary>
/// One object task of the playable map (a routine pair of the list 8009a034[configuration], registered from task slot 15),
/// reimplemented once and run by <see cref="WorldMapSeaObjectSet"/> the way the task runner 80097800 runs it: state 0 calls
/// the init, state 1 the update, and either's return value becomes the state (3: the task stays registered and idle).
/// </summary>
public abstract class WorldMapSeaObjectTask
{
    public WorldMapTaskSlot Slot { get; } = new();
    public int SlotIndex { get; }
    protected WorldMapPackage Map { get; }
    protected WorldMapProgram Program { get; }

    /// <summary>The init routine the list 8009a034 registers for the task (+0x18 until a resume writes another).</summary>
    public uint ListedInit { get; }

    protected WorldMapSeaObjectTask(WorldMapPackage map, int slot, uint init, uint update)
    {
        Map = map; Program = map.Program; SlotIndex = slot; Slot.Init = init; Slot.Update = update; ListedInit = init;
    }

    public abstract short Init(WorldMapSeaObjectFrame frame);

    /// <summary>The runner's state 0 (80097868): the routine at +0x18, the listed init or the one the battle return's set-up
    /// put there (800976fc, <see cref="WorldMapSeaObjectSet.ResumeInits"/>).</summary>
    public short RunInit(WorldMapSeaObjectFrame frame) => Slot.Init == ListedInit ? Init(frame) : Resume(Slot.Init, frame);

    /// <summary>A resume init the battle return's set-up registers for the slot (80072844..80072908); a task with none
    /// converted refuses it.</summary>
    public virtual short Resume(uint routine, WorldMapSeaObjectFrame frame) =>
        throw new NotSupportedException($"World-map object task slot {SlotIndex} ({ListedInit:x8} / {Slot.Update:x8}): the resume init {routine:x8} registered by 80072844..80072908 is not converted.");
    public abstract short Update(WorldMapSeaObjectFrame frame);
    /// <summary>The three halfwords this pass's update left at the scratch 1f8000a0 (the angles or place it hands RotMatrix /
    /// the emitter), or null when it wrote none there: the turned pairs (80087778..800877ac, 8008786c..800878d0), the spinning
    /// pair (80087b14..80087b3c), the drifting object (8008879c..800887c4) and the Thames's wake (8008848c..800884a8); no other
    /// object routine or callee stores there (80088b40..80088f5c with 800848b4, 8008bfd4).</summary>
    public (short P, short H, short R)? ScratchAngles { get; protected set; }
    internal void ClearScratch() => ScratchAngles = null;
    /// <summary>The landmark instances the task writes (place, rotation, shown flag, parent): the map draws them as it leaves them.</summary>
    public abstract IEnumerable<int> Owned { get; }

    /// <summary>The routines' instruction words, as <see cref="WorldMapProgram.Digest"/> of each range.</summary>
    protected void Expect(string what, params (long Start, long End, string Hash)[] ranges)
    {
        foreach (var (start, end, hash) in ranges)
            if (Program.Digest(start, end) != hash) throw new InvalidDataException($"Unverified {what}: {start:x8}..{end:x8} has digest {Program.Digest(start, end)}, expected {hash}.");
    }

    /// <summary>The instance index a configuration table of halfwords names (sll by 1 or 2 of 8009c610, lhu).</summary>
    protected int Table(long table, int stride, int part = 0) => (ushort)Program.Half(table + Map.Configuration * stride + part * 2);

    /// <summary>The instance's place (+8, +0xc, +0x10) shifted left by 12, plus the lift in y.</summary>
    protected void PlaceAt(WorldMapLandmarkInstance instance, int lift = 0)
    {
        unchecked { Slot.Word(0x28, instance.X << 12); Slot.Word(0x2c, (instance.Y << 12) + lift); Slot.Word(0x30, instance.Z << 12); }
    }
}

/// <summary>
/// The turned pair: the init sets the angle +0x50 to 0 and its step +0x54 to 8; each update adds the step (low 12 bits) and
/// gives two instances the rotation RotMatrix (8003f738) of (0, the instance's placed y angle +0x1a, the angle). Two routine
/// pairs share it: 800877e0 / 80087804 turns the two instances the table 8009b624 names for the configuration (halfwords at
/// +cfg*4, +2); 80087710 / 80087734 (configuration 0's list) turns instances 12 and 14 (+0x40a / +0x410, +0x4b2 / +0x4b8).
/// </summary>
public sealed class WorldMapTurnedPair : WorldMapSeaObjectTask
{
    public readonly record struct Shape(uint Init, uint Update, long Table, int First, int Second, (long Start, long End, string Hash) Words);
    public static readonly Shape Listed = new(0x800877e0, 0x80087804, 0x8009b624, -1, -1, (0x800877e0, 0x80087904, "38f20168d36e4971"));
    public static readonly Shape Fixed = new(0x80087710, 0x80087734, 0, 12, 14, (0x80087710, 0x800877e0, "3177ab20ba27d65e"));
    public static readonly Shape[] Shapes = [Listed, Fixed];
    private readonly int _first, _second;

    public WorldMapTurnedPair(WorldMapPackage map, int slot, Shape shape) : base(map, slot, shape.Init, shape.Update)
    {
        Expect("turned pair task", shape.Words);
        (_first, _second) = shape.First >= 0 ? (shape.First, shape.Second) : (Table(shape.Table, 4), Table(shape.Table, 4, 1));
    }

    public override IEnumerable<int> Owned => [_first, _second];

    public override short Init(WorldMapSeaObjectFrame frame) { Slot.Word(0x50, 0); Slot.Word(0x54, 8); return 1; }

    public override short Update(WorldMapSeaObjectFrame frame)
    {
        int angle = (Slot.Word(0x50) + Slot.Word(0x54)) & 0xfff; Slot.Word(0x50, angle);
        foreach (int index in new[] { _first, _second })
        {
            var instance = frame.Instances[index];
            BattlingMath.RotMatrix(0, instance.RotationY, (short)angle, ref instance.Rotation); instance.Turned = true;
        }
        // 80087778..800877ac / 8008786c..800878d0: (0, the first instance's +0x1a, the angle).
        ScratchAngles = (0, frame.Instances[_first].RotationY, (short)angle);
        return 1;
    }
}

/// <summary>
/// The spinning pair 800879a8 / 80087a8c: the init sets the angle +0x50 to 0 and its step +0x54 to 0x10, then (800879e0 ->
/// 80087904, abr 3) makes every packet of both instances the table 8009b64c names (halfwords at +cfg*4, +2) semi-transparent:
/// for each of the model's packets (its count the halfword at +4 of the model block, 0x28 bytes each in the instance's
/// buffer +0x48) the code byte +7 gets bit 2 and the halfword +0x16 the page GetTPage(0, 3, 0x1a0, 0xa0) (80043a1c), and the
/// buffer is copied to the second one +0x4c (8003f968). Each update adds the step and gives both instances RotMatrix (8003f738)
/// of (0, the angle, 0).
/// </summary>
public sealed class WorldMapSpinningPair : WorldMapSeaObjectTask
{
    public const uint InitRoutine = 0x800879a8, UpdateRoutine = 0x80087a8c;
    private const long Pairs = 0x8009b64c;
    /// <summary>80087938..80087948 with a3 = 3 (800879f8, 80087a70): GetTPage(0, abr, 0x1a0, 0xa0).</summary>
    public static readonly int Page = WorldMapInstancePackets.TexturePage(0, 3, 0x1a0, 0xa0);
    private readonly int _first, _second;

    public WorldMapSpinningPair(WorldMapPackage map, int slot) : base(map, slot, InitRoutine, UpdateRoutine)
    {
        Expect("spinning pair task", (0x80087904, 0x800879a8, "86424c78140bbe4e"), (0x800879a8, 0x80087b84, "e986b1f40d7fe437"));
        _first = Table(Pairs, 4); _second = Table(Pairs, 4, 1);
    }

    public override IEnumerable<int> Owned => [_first, _second];

    public override short Init(WorldMapSeaObjectFrame frame)
    {
        Slot.Word(0x50, 0); Slot.Word(0x54, 0x10);
        return WritePackets(frame);
    }

    /// <summary>800879e0, the second half of the init and the battle return's resume init: both instances' packets.</summary>
    public const uint PacketRoutine = 0x800879e0;

    private short WritePackets(WorldMapSeaObjectFrame frame)
    {
        foreach (int index in new[] { _first, _second }) frame.Instances[index].Packets.SemiTransparentPage(Page);
        return 1;
    }

    public override short Resume(uint routine, WorldMapSeaObjectFrame frame) => routine == PacketRoutine ? WritePackets(frame) : base.Resume(routine, frame);

    public override short Update(WorldMapSeaObjectFrame frame)
    {
        int angle = (Slot.Word(0x50) + Slot.Word(0x54)) & 0xfff; Slot.Word(0x50, angle);
        foreach (int index in new[] { _first, _second })
        {
            var instance = frame.Instances[index];
            BattlingMath.RotMatrix(0, (short)angle, 0, ref instance.Rotation); instance.Turned = true;
        }
        ScratchAngles = (0, (short)angle, 0);   // 80087b14..80087b3c
        return 1;
    }
}

/// <summary>
/// The story object 80088b40 / 80088d00: the init hangs every instance of the list 8009afdc (halfwords, ended by -1) from
/// instance 0x45 (800848b4) and clears the phase. At story progress 0x99 it stands at (0x2000, 0, 0x4120) and runs: every
/// update puts instance 0x45 at its place. At any other progress instance 0x45 and every listed instance are hidden (+0 = 1)
/// and the task stops (state 3) with instance 0x45 at its cleared place.
/// </summary>
public sealed class WorldMapStoryObject : WorldMapSeaObjectTask
{
    public const uint InitRoutine = 0x80088b40, UpdateRoutine = 0x80088d00;
    private const long Hanging = 0x8009afdc;
    /// <summary>80088c44 (+0x16a4 = 0x45 * 0x54) and 80088bb8 / 80088d20.</summary>
    public const int Body = 0x45, Progress = 0x99;
    private readonly List<int> _hanging = new();

    public WorldMapStoryObject(WorldMapPackage map, int slot) : base(map, slot, InitRoutine, UpdateRoutine)
    {
        Expect("story object task", (0x80088b40, 0x80088c90, "42e02827d5043f7a"), (0x80088c90, 0x80088d00, "6368e965a7365f12"), (0x80088d00, 0x80088d64, "79766fc90e81f156"));
        for (long at = Hanging; Program.Half(at) != -1; at += 2) _hanging.Add(Program.Half(at));
    }

    public override IEnumerable<int> Owned { get { yield return Body; foreach (int index in _hanging) yield return index; } }

    private void Stand(WorldMapLandmarkInstance[] instances)
    {
        var body = instances[Body]; body.X = Slot.Word(0x28) >> 12; body.Y = Slot.Word(0x2c) >> 12; body.Z = Slot.Word(0x30) >> 12; body.Moved = true;
    }

    public override short Init(WorldMapSeaObjectFrame frame)
    {
        foreach (int index in _hanging) frame.Instances[index].Parent = Body;
        Slot.Phase = 0;
        short state;
        if ((frame.Progress & 0xffff) == Progress) { Slot.Word(0x28, 0x2000 << 12); Slot.Word(0x30, 0x4120 << 12); Slot.Word(0x2c, 0); state = 1; }
        else
        {
            frame.Instances[Body].Hidden = 1;
            foreach (int index in _hanging) frame.Instances[index].Hidden = 1;
            state = 3;
        }
        Stand(frame.Instances);
        return state;
    }

    public override short Update(WorldMapSeaObjectFrame frame)
    {
        if ((frame.Progress & 0xffff) == Progress) Stand(frame.Instances);
        return 1;
    }

    /// <summary>80088c90, the battle return's resume init: instance 0x45 and every listed instance hidden (+0 = 1), whatever
    /// the progress, and the task stops (returns 3). The place and the hangings are not written again.</summary>
    public const uint HideRoutine = 0x80088c90;

    public override short Resume(uint routine, WorldMapSeaObjectFrame frame)
    {
        if (routine != HideRoutine) return base.Resume(routine, frame);
        frame.Instances[Body].Hidden = 1;
        foreach (int index in _hanging) frame.Instances[index].Hidden = 1;
        return 3;
    }
}

/// <summary>
/// A standing cylinder: the init takes the place of the instance a configuration table names (its map-unit place shifted left
/// by 12, plus a lift in y); every update registers the cylinder there (8008bfd4) with the task's radius and height. Three
/// routine pairs share this shape with their own table, lift and sizes: 80088ea0 / 80088f1c (table 8009b6b0, radius 0xc9,
/// height 0x392), 80088d64 / 80088de4 (table 8009b69c, 0x40000 lower, radius 0x68, height 0x60) and 80088e1c / 80088e68
/// (instance 0x4b fixed: +0x18a4, radius 0x10c, height 0x1a6).
/// </summary>
public sealed class WorldMapStandingCylinder : WorldMapSeaObjectTask
{
    public readonly record struct Shape(uint Init, uint Update, long Table, int Instance, int Lift, int Radius, int Height, (long Start, long End, string Hash) Words);
    public static readonly Shape Tower = new(0x80088ea0, 0x80088f1c, 0x8009b6b0, -1, 0, 0xc9, 0x392, (0x80088ea0, 0x80088f54, "85c124cb3e629823"));
    public static readonly Shape Buoy = new(0x80088d64, 0x80088de4, 0x8009b69c, -1, 0x40000, 0x68, 0x60, (0x80088d64, 0x80088e1c, "335bf076d54d9853"));
    public static readonly Shape Fixed = new(0x80088e1c, 0x80088e68, 0, 0x4b, 0, 0x10c, 0x1a6, (0x80088e1c, 0x80088ea0, "f613d15476bd15b9"));
    public static readonly Shape[] Shapes = [Tower, Buoy, Fixed];
    private readonly Shape _shape;
    private readonly int _instance;

    public WorldMapStandingCylinder(WorldMapPackage map, int slot, Shape shape) : base(map, slot, shape.Init, shape.Update)
    {
        _shape = shape; Expect("standing cylinder task", shape.Words);
        _instance = shape.Instance >= 0 ? shape.Instance : Table(shape.Table, 2);
    }

    /// <summary>The task only reads its instance.</summary>
    public override IEnumerable<int> Owned => [];

    public override short Init(WorldMapSeaObjectFrame frame) { PlaceAt(frame.Instances[_instance], _shape.Lift); return 1; }

    public override short Update(WorldMapSeaObjectFrame frame)
    {
        frame.Cylinders.Register(SlotIndex, Slot.Word(0x28), Slot.Word(0x2c), Slot.Word(0x30), _shape.Radius, _shape.Height);
        return 1;
    }
}

/// <summary>80088f54 / 80088f5c: both return 3, so the slot stays registered and idle.</summary>
public sealed class WorldMapIdleObject : WorldMapSeaObjectTask
{
    public const uint InitRoutine = 0x80088f54, UpdateRoutine = 0x80088f5c;
    public WorldMapIdleObject(WorldMapPackage map, int slot) : base(map, slot, InitRoutine, UpdateRoutine) => Expect("idle object task", (0x80088f54, 0x80088f64, "f32c1e6d52a6ccd0"));
    public override IEnumerable<int> Owned => [];
    public override short Init(WorldMapSeaObjectFrame frame) => 3;
    public override short Update(WorldMapSeaObjectFrame frame) => 3;
}
