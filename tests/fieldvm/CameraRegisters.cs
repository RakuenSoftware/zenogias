// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Xeno.Field;

namespace Xeno.Tests.FieldVm;

/// <summary>
/// The retail field camera block 800af880..800afa10 against <see cref="FieldCamera"/> and the test host's engine-side
/// points: every register the runtime models, at its retail address. <see cref="Diff"/> also fails when the retail
/// handler changed a byte that no modelled register covers.
/// </summary>
internal static class CameraRegisters
{
    private sealed record Register(string Name, int Offset, int Size, Func<UnboundFieldHost, int> Get, Action<UnboundFieldHost, int> Set);

    private static readonly List<Register> Registers = Build();

    private static List<Register> Build()
    {
        var list = new List<Register>();
        void Word(string name, int offset, int size, Func<FieldCamera, int> get, Action<FieldCamera, int> set) => list.Add(new(name, offset, size, h => get(h.Camera), (h, v) => set(h.Camera, v)));
        void Point(string name, int offset, Func<UnboundFieldHost, Fixed3> get, Action<UnboundFieldHost, Fixed3> set)
        {
            list.Add(new(name + ".x", offset, 4, h => get(h).X, (h, v) => set(h, get(h) with { X = v })));
            list.Add(new(name + ".y", offset + 4, 4, h => get(h).Y, (h, v) => set(h, get(h) with { Y = v })));
            list.Add(new(name + ".z", offset + 8, 4, h => get(h).Z, (h, v) => set(h, get(h) with { Z = v })));
        }
        Point("eye drawn 800af880", 0x00, h => h.Camera.EyeDrawn, (h, v) => h.Camera.EyeDrawn = v);
        Point("target drawn 800af890", 0x10, h => h.Camera.TargetDrawn, (h, v) => h.Camera.TargetDrawn = v);
        Point("eye goal 800af8b0", 0x30, h => h.Camera.EyeGoal, (h, v) => h.Camera.EyeGoal = v);
        Point("target goal 800af8c0", 0x40, h => h.Camera.TargetGoal, (h, v) => h.Camera.TargetGoal = v);
        Point("target start 800af8f0", 0x70, h => h.Camera.TargetStart, (h, v) => h.Camera.TargetStart = v);
        Point("target end 800af900", 0x80, h => h.Camera.TargetEnd, (h, v) => h.Camera.TargetEnd = v);
        Point("eye start 800af910", 0x90, h => h.Camera.EyeStart, (h, v) => h.Camera.EyeStart = v);
        Point("eye end 800af920", 0xa0, h => h.Camera.EyeEnd, (h, v) => h.Camera.EyeEnd = v);
        Word("snapshot distance 800af930", 0xb0, 4, c => c.SnapshotDistance, (c, v) => c.SnapshotDistance = v);
        Word("mode 800af934", 0xb4, 2, c => c.Mode, (c, v) => c.Mode = v);
        Word("snapshot pitch 800af936", 0xb6, 2, c => c.SnapshotPitch, (c, v) => c.SnapshotPitch = v);
        Word("snapshot heading 800af938", 0xb8, 2, c => c.SnapshotHeading, (c, v) => c.SnapshotHeading = v);
        Word("snapshot scale 800af93a", 0xba, 2, c => c.SnapshotScale, (c, v) => c.SnapshotScale = v);
        Word("moving 800af93c", 0xbc, 2, c => c.Moving, (c, v) => c.Moving = v);
        Word("target ticks 800af93e", 0xbe, 2, c => c.TargetTicks, (c, v) => c.TargetTicks = v);
        Point("target track 800af940", 0xc0, h => h.Camera.TargetTrack, (h, v) => h.Camera.TargetTrack = v);
        Point("target step 800af950", 0xd0, h => h.Camera.TargetStep, (h, v) => h.Camera.TargetStep = v);
        Word("eye ticks 800af960", 0xe0, 2, c => c.EyeTicks, (c, v) => c.EyeTicks = v);
        Point("eye track 800af964", 0xe4, h => h.Camera.EyeTrack, (h, v) => h.Camera.EyeTrack = v);
        Point("eye step 800af974", 0xf4, h => h.Camera.EyeStep, (h, v) => h.Camera.EyeStep = v);
        Word("target rate 800af984", 0x104, 4, c => c.TargetRate, (c, v) => c.TargetRate = v);
        Word("eye rate 800af988", 0x108, 4, c => c.EyeRate, (c, v) => c.EyeRate = v);
        Word("view heading 800af98c", 0x10c, 2, c => c.ViewHeading, (c, v) => c.ViewHeading = v);
        Word("follow flags 800af9d8", 0x158, 4, c => c.FollowFlags, (c, v) => c.FollowFlags = v);
        Word("heading 800af9e6", 0x166, 2, c => c.Heading, (c, v) => c.Heading = v);
        Word("heading fixed 800af9f0", 0x170, 4, c => c.HeadingFixed, (c, v) => c.HeadingFixed = v);
        Word("rotation stops 800af9f5", 0x175, 1, c => c.RotationStops, (c, v) => c.RotationStops = v);
        Word("rotation avoid 800af9f4", 0x174, 1, c => c.RotationAvoid, (c, v) => c.RotationAvoid = v);
        Word("rotation step 800af9ec", 0x16c, 4, c => c.RotationStep, (c, v) => c.RotationStep = v);
        Word("rotation frames 800af9f6", 0x176, 2, c => c.RotationFrames, (c, v) => c.RotationFrames = v);
        Word("distance 800af9f8", 0x178, 4, c => c.Distance, (c, v) => c.Distance = v);
        Word("pitch 800af9fc", 0x17c, 2, c => c.Pitch, (c, v) => c.Pitch = v);
        Word("zoom 800af9fe", 0x17e, 2, c => c.Zoom, (c, v) => c.Zoom = v);
        Word("roll x 800af9d0", 0x150, 2, c => c.RollX, (c, v) => c.RollX = (short)v);
        Word("roll y 800af9d2", 0x152, 2, c => c.RollY, (c, v) => c.RollY = (short)v);
        Word("roll z 800af9d4", 0x154, 2, c => c.RollZ, (c, v) => c.RollZ = (short)v);
        Word("area x 800af9dc", 0x15c, 2, c => c.AreaX, (c, v) => c.AreaX = (short)v);
        Word("area z 800af9de", 0x15e, 2, c => c.AreaZ, (c, v) => c.AreaZ = (short)v);
        Word("area width 800af9e0", 0x160, 2, c => c.AreaWidth, (c, v) => c.AreaWidth = (short)v);
        Word("area depth 800af9e2", 0x162, 2, c => c.AreaDepth, (c, v) => c.AreaDepth = (short)v);
        Word("angle x 800af9e4", 0x164, 2, c => c.AngleX, (c, v) => c.AngleX = (short)v);
        Word("angle z 800af9e8", 0x168, 2, c => c.AngleZ, (c, v) => c.AngleZ = (short)v);
        Word("pitch ticks 800afa00", 0x180, 2, c => (short)c.PitchTicks, (c, v) => c.PitchTicks = v & 0xffff);
        Word("pitch 800afa04", 0x184, 4, c => c.PitchFixed, (c, v) => c.PitchFixed = v);
        Word("pitch step 800afa08", 0x188, 4, c => c.PitchStep, (c, v) => c.PitchStep = v);
        Word("heading goal 800afa0c", 0x18c, 4, c => c.HeadingGoal, (c, v) => c.HeadingGoal = v);
        Word("distance ticks 800afa10", 0x190, 2, c => c.DistanceTicks, (c, v) => c.DistanceTicks = v);
        Word("distance 800afa14", 0x194, 4, c => c.DistanceFixed, (c, v) => c.DistanceFixed = v);
        Word("distance step 800afa18", 0x198, 4, c => c.DistanceStep, (c, v) => c.DistanceStep = v);
        Word("zoom ticks 800afa1c", 0x19c, 2, c => c.ZoomTicks, (c, v) => c.ZoomTicks = v);
        Word("zoom 800afa20", 0x1a0, 4, c => c.ZoomFixed, (c, v) => c.ZoomFixed = v);
        Word("zoom step 800afa24", 0x1a4, 4, c => c.ZoomStep, (c, v) => c.ZoomStep = v);
        Word("shake active 800afa28", 0x1a8, 2, c => c.ShakeActive, (c, v) => c.ShakeActive = v);
        Word("shake ticks 800afa2a", 0x1aa, 2, c => c.ShakeTicks, (c, v) => c.ShakeTicks = v);
        Word("shake ends 800afa2c", 0x1ac, 2, c => c.ShakeEnds, (c, v) => c.ShakeEnds = v);
        Point("shake 800afa30", 0x1b0, h => h.Camera.Shake, (h, v) => h.Camera.Shake = v);
        Point("shake step 800afa3c", 0x1bc, h => h.Camera.ShakeStep, (h, v) => h.Camera.ShakeStep = v);
        return list;
    }

    private static int Read(byte[] block, Register register) => register.Size switch
    {
        4 => BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(register.Offset)),
        2 => BinaryPrimitives.ReadInt16LittleEndian(block.AsSpan(register.Offset)),
        _ => block[register.Offset],
    };

    private static int Mask(Register register, int value) => register.Size switch { 4 => value, 2 => (short)value, _ => value & 0xff };

    public static void Load(UnboundFieldHost host, byte[] block, int release)
    {
        foreach (var register in Registers) register.Set(host, Read(block, register));
        host.Camera.Release = release;
    }

    public static string? Diff(UnboundFieldHost host, byte[] before, byte[] after, int release, Func<int, bool>? engine = null)
    {
        foreach (var register in Registers)
        {
            if (engine != null && engine(register.Offset)) continue;
            int expected = Read(after, register), actual = Mask(register, register.Get(host));
            if (expected != actual) return $"{register.Name}: retail {expected:x}, runtime {actual:x}";
        }
        var covered = new bool[before.Length];
        foreach (var register in Registers) for (int i = 0; i < register.Size; i++) covered[register.Offset + i] = true;
        for (int i = 0; i < before.Length; i++)
            if (!covered[i] && before[i] != after[i] && (engine == null || !engine(i))) return $"retail changed unmodelled byte 800af{0x880 + i:x3}";
        if (release != host.Camera.Release) return $"800b21d8 retail {release}, runtime {host.Camera.Release}";
        return null;
    }

    // Screen colour layers 800b20fc + 0x58 * layer: (offset, size, field).
    private static readonly (int Offset, int Size, string Name)[] ScreenFields =
        [(0, 4, "Red"), (4, 4, "Green"), (8, 4, "Blue"), (0xc, 4, "RedStep"), (0x10, 4, "GreenStep"), (0x14, 4, "BlueStep"), (0x18, 2, "Mode"), (0x1a, 2, "Active"), (0x1c, 2, "Ticks")];

    private static ref int Field(ScreenEffect effect, string name)
    {
        switch (name)
        {
            case "Red": return ref effect.Red; case "Green": return ref effect.Green; case "Blue": return ref effect.Blue;
            case "RedStep": return ref effect.RedStep; case "GreenStep": return ref effect.GreenStep; case "BlueStep": return ref effect.BlueStep;
            case "Mode": return ref effect.Mode; case "Active": return ref effect.Active; default: return ref effect.Ticks;
        }
    }

    private static int ReadScreen(byte[] block, int offset, int size) => size == 4 ? BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(offset)) : BinaryPrimitives.ReadInt16LittleEndian(block.AsSpan(offset));

    /// <summary>The depth cue words of <see cref="FieldLighting"/> inside the screen block (offset from 800b20fc, size).</summary>
    private static readonly (int Offset, int Size, Func<FieldLighting, int> Get, Action<FieldLighting, int> Set)[] CueWords =
    [
        (0x92, 2, l => l.Fog, (l, v) => l.Fog = v), (0x94, 1, l => l.CueRed, (l, v) => l.CueRed = (byte)v), (0x95, 1, l => l.CueGreen, (l, v) => l.CueGreen = (byte)v),
        (0x96, 1, l => l.CueBlue, (l, v) => l.CueBlue = (byte)v), (0x98, 1, l => l.FogRed, (l, v) => l.FogRed = (byte)v), (0x99, 1, l => l.FogGreen, (l, v) => l.FogGreen = (byte)v),
        (0x9a, 1, l => l.FogBlue, (l, v) => l.FogBlue = (byte)v), (0x9c, 2, l => l.FogNear, (l, v) => l.FogNear = v), (0x9e, 2, l => l.FogFar, (l, v) => l.FogFar = v),
    ];
    private static int ReadCue(byte[] block, int offset, int size) => size == 2 ? BinaryPrimitives.ReadInt16LittleEndian(block.AsSpan(offset)) : block[offset];

    public static void LoadScreen(FieldScreen screen, FieldLighting lighting, byte[] block)
    {
        for (int layer = 0; layer < FieldScreen.Layers; layer++)
            foreach (var (offset, size, name) in ScreenFields) Field(screen.Effects[layer], name) = ReadScreen(block, layer * 0x58 + offset, size);
        foreach (var (offset, size, _, set) in CueWords) set(lighting, ReadCue(block, offset, size));
        screen.BackgroundRed = block[0xa0]; screen.BackgroundGreen = block[0xa1]; screen.BackgroundBlue = block[0xa2];
    }

    public static string? DiffScreen(FieldScreen screen, FieldLighting lighting, byte[] before, byte[] after)
    {
        var covered = new bool[before.Length];
        foreach (var (offset, size, get, _) in CueWords)
        {
            int expected = ReadCue(after, offset, size), actual = size == 2 ? (short)get(lighting) : get(lighting);
            if (expected != actual) return $"depth cue {0x800b20fc + offset:x8}: retail {expected:x}, runtime {actual:x}";
            for (int i = 0; i < size; i++) covered[offset + i] = true;
        }
        for (int layer = 0; layer < FieldScreen.Layers; layer++)
            foreach (var (offset, size, name) in ScreenFields)
            {
                int expected = ReadScreen(after, layer * 0x58 + offset, size), actual = Field(screen.Effects[layer], name);
                if (size == 2) actual = (short)actual;
                if (expected != actual) return $"layer {layer} {name}: retail {expected:x}, runtime {actual:x}";
                for (int i = 0; i < size; i++) covered[layer * 0x58 + offset + i] = true;
            }
        covered[0x800b2176 - 0x800b20fc] = covered[0x800b2177 - 0x800b20fc] = true;   // the player hold, compared on its own
        byte[] background = [screen.BackgroundRed, screen.BackgroundGreen, screen.BackgroundBlue];
        for (int i = 0; i < 3; i++)
        {
            if (after[0xa0 + i] != background[i]) return $"clear colour {i}: retail {after[0xa0 + i]:x}, runtime {background[i]:x}";
            covered[0xa0 + i] = true;
        }
        // Words inside the block owned by the dialogue windows and compared there: open mask 800b2174, transition mode 800b217c.
        for (int i = 0x78; i < 0x7a; i++) covered[i] = true;
        for (int i = 0x80; i < 0x84; i++) covered[i] = true;
        // The model turn 800b2184..800b2189 (FieldInterpreter.ObjectTurn*, fe 6f), compared with the draw words.
        for (int i = 0x88; i < 0x8e; i++) covered[i] = true;
        // The pad mask 800b217a (d5), compared on its own.
        covered[0x7e] = covered[0x7f] = true;
        for (int i = 0; i < before.Length; i++) if (!covered[i] && before[i] != after[i]) return $"retail changed unmodelled byte {0x800b20fc + i:x8}";
        return null;
    }

    /// <summary>camera-frame cases (retail_camera_frame_cases.py): FieldCamera.Frame against the frame update 80073230 (and
    /// the rotation 800726e8 alone), every register compared; only the shake offset 800af8e0 is the engine's. Follow
    /// frames carry a walkmesh key, the camera actor's position and walk height, 800b21cd and 800adba8; a stale one
    /// (retail reads a wall edge nothing wrote) must be rejected.</summary>
    public static int RunFrames(string path)
    {
        using var document = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        var meshes = new Dictionary<string, Xeno.Disc.FieldWalkmesh>();
        foreach (var mesh in document.RootElement.GetProperty("walkmeshes").EnumerateObject()) meshes[mesh.Name] = new Xeno.Disc.FieldWalkmesh(Convert.FromHexString(mesh.Value.GetString()!));
        int passed = 0, failed = 0, follow = 0, stale = 0;
        static bool Engine(int offset) => offset is >= 0x60 and < 0x6c;
        foreach (var item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            var host = new UnboundFieldHost();
            host.Random = new Xeno.Battling.BattlingRandom(item.GetProperty("seed").GetUInt32());
            var before = Convert.FromHexString(item.GetProperty("camera").GetString()!);
            Load(host, before, item.GetProperty("release").GetInt32());
            host.Camera.FollowFrames = item.GetProperty("counters")[0].GetInt32(); host.Camera.ReturnFrames = item.GetProperty("counters")[1].GetInt32();
            bool expectStale = false;
            if (item.TryGetProperty("walkmesh", out var key))
            {
                follow++;
                int actor = item.GetProperty("actor").GetInt32(); var p = item.GetProperty("position");
                host.Walkmesh = meshes[key.GetString()!];
                host.Positions[actor] = new Fixed3(p[0].GetInt32(), p[1].GetInt32(), p[2].GetInt32());
                host.WalkHeights[actor] = item.GetProperty("height").GetInt32();
                host.Camera.Actor = actor; host.Camera.TrackHeight = item.GetProperty("track_height").GetInt32(); host.Camera.HeightHeld = item.GetProperty("held").GetInt32();
                host.Buttons = item.GetProperty("pad").GetInt32();
                expectStale = item.GetProperty("stale").GetBoolean();
            }
            string? mismatch = null;
            try
            {
                if (item.TryGetProperty("rotate", out var pad)) host.Camera.Rotate(pad.GetInt32()); else host.Camera.Frame(host);
                if (expectStale) mismatch = "retail reads a stale wall edge (8007cd80 wrote none), the runtime went on";
            }
            catch (InvalidOperationException error) when (expectStale && error.Message.Contains("8007cd80")) { stale++; passed++; continue; }
            catch (Exception error) { mismatch = $"threw {error.Message}"; }
            var after = item.GetProperty("after");
            mismatch ??= Diff(host, before, Convert.FromHexString(after.GetProperty("camera").GetString()!), after.GetProperty("release").GetInt32(), Engine);
            if (mismatch is null && (after.GetProperty("counters")[0].GetInt32() != host.Camera.FollowFrames || after.GetProperty("counters")[1].GetInt32() != host.Camera.ReturnFrames)) mismatch = "mode counters 800adbac / 800adbb0";
            if (mismatch is null && after.TryGetProperty("held", out var held) && held.GetInt32() != host.Camera.HeightHeld) mismatch = $"800adba8 retail {held.GetInt32()}, runtime {host.Camera.HeightHeld}";
            if (mismatch is null) passed++;
            else if (++failed <= 8) Console.WriteLine($"MISMATCH frame{(item.TryGetProperty("walkmesh", out var k) ? " follow " + k.GetString() : "")}: " + mismatch);
        }
        Console.WriteLine($"retail camera frame cases: {passed} match, {failed} differ ({follow} follow frames, {stale} stale walls rejected)");
        return failed == 0 ? 0 : 1;
    }
}
