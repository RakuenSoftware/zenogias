using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Xeno.Battling;

namespace Xeno;

/// <summary>One slot of the map program's task list ([8009be24]: 64 records of 0x80 bytes, 8009766c). The record is kept
/// in the retail layout: +0 state, +2 wait, +4 message, +0x18 init routine, +0x1c update routine, +0x20 phase, +0x22 frame
/// count; the rest belongs to the task.</summary>
public sealed class WorldMapTaskSlot
{
    public readonly byte[] Record = new byte[0x80];
    public IWorldMapTask? Task;
    public int Word(int offset) => BinaryPrimitives.ReadInt32LittleEndian(Record.AsSpan(offset));
    public void Word(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(Record.AsSpan(offset), value);
    public short Half(int offset) => BinaryPrimitives.ReadInt16LittleEndian(Record.AsSpan(offset));
    public void Half(int offset, int value) => BinaryPrimitives.WriteInt16LittleEndian(Record.AsSpan(offset), unchecked((short)value));
    public short State { get => Half(0); set => Half(0, value); }
    public short Wait { get => Half(2); set => Half(2, value); }
    public short Message { get => Half(4); set => Half(4, value); }
    public uint Init { get => (uint)Word(0x18); set => Word(0x18, unchecked((int)value)); }
    public uint Update { get => (uint)Word(0x1c); set => Word(0x1c, unchecked((int)value)); }
    public short Phase { get => Half(0x20); set => Half(0x20, value); }
    public short Frames { get => Half(0x22); set => Half(0x22, value); }
}

/// <summary>A task routine pair of the map program, reimplemented once: its init and update return the slot's next state.</summary>
public interface IWorldMapTask
{
    short Init(WorldMapCutscene map, WorldMapTaskSlot slot);
    short Update(WorldMapCutscene map, WorldMapTaskSlot slot);
}

/// <summary>Where a cutscene mode returns: its free routine writes the resume words +0x231a field, +0x231c heading,
/// +0x2320 entry and sets 8009bbc4, which makes the exit (80071118..80071124) keep them.</summary>
public readonly record struct WorldMapCutsceneExit(int Field, int Heading, int Entry, bool Keep);

/// <summary>
/// The world map's cutscene modes 8..18 as the program runs them (mode table 0x8009a058 {init, set-up, free}). Every mode
/// shares the init 80071ef0 (the loader of its map record's files, <see cref="WorldMapProgram.MapRecord"/>) and the frame
/// loop 800712d0, which starts with 8009d554 = 1 (800712f0..80071308), runs the task list 80097800 every frame and ends the
/// mode when 8009d554 is 0 (800719bc); the set-up routine places the focus, sets the fader and camera words and registers the
/// mode's tasks; the free routine names the field to return to. Each set-up, free and task routine is implemented once here
/// and serves every mode whose table names it (8 and 11 share 80077214 / 80077480). The program's shared words keep their
/// retail units: angles 4096 to the turn, places in 20.12 map units.
/// </summary>
public sealed class WorldMapCutscene
{
    public const int Slots = 64;
    public WorldMapProgram Program { get; }
    public int Mode { get; }
    public (uint Init, uint Update, uint Free) Routines { get; }
    public readonly WorldMapTaskSlot[] Tasks = new WorldMapTaskSlot[Slots];
    /// <summary>8009bd38: camera pitch, yaw and roll.</summary>
    public short Pitch, Yaw, Roll;
    /// <summary>8009bd40: the camera record 80096f18 fills: eye x,y,z,pad then the point looked at x,y,z,pad (x and z
    /// relative to the focus, y absolute); 8009bd50: the up vector.</summary>
    public readonly short[] Camera = new short[8];
    public readonly int[] Up = new int[3];
    /// <summary>8009c5ac: the focus the set-up places (the party's place on the playable map); 8009be28: the camera target.</summary>
    public readonly int[] Focus = new int[3], Target = new int[3];
    /// <summary>8009d3f0 camera distance (20.12), 8009d3cc fader step, 8009cca4 fader blend (draw mode abr), 8009c178 fading,
    /// 8009cd40 the frame hook, 8009c5bc the draw clock, 8009d554 loop enabled, 8009d7cc exit code, 8009be0c the screen
    /// centre y (SetGeomOffset 0xa0, y), 8009d144 the terrain draw form, 8009d804 the leave countdown.</summary>
    public int Distance, FadeStep, FadeBlend, Fading, Hook, Clock, Enabled, ExitCode, CentreY, DrawForm, Leaving;
    /// <summary>8009cd4c and 8009bd10: the pad's held and pressed words this frame (800712d0 copies them from the kernel).</summary>
    public int Held, Pressed;
    public int Frame { get; private set; }

    private WorldMapCutscene(WorldMapProgram program, int mode)
    {
        Program = program; Mode = mode; Routines = program.Modes[mode];
        for (int slot = 0; slot < Slots; slot++) Tasks[slot] = new();
        ExitCode = program.MapRecords[program.MapRecord(mode, 0)].ExitMode;                     // 80071ccc: the record's exit code
    }

    /// <summary>Runs the mode's set-up routine (the mode table's second word) and starts the frame loop.</summary>
    public static WorldMapCutscene Start(WorldMapProgram program, int mode)
    {
        mode &= 0x7fff;
        if (mode < 8 || mode >= program.Modes.Length) throw new ArgumentOutOfRangeException(nameof(mode), mode, "The cutscene modes are 8..18 (0x8009a058).");
        var map = new WorldMapCutscene(program, mode);
        WorldMapCutsceneRoutines.SetUp(map);
        map.Enabled = 1;                                                                            // 800712f0..80071308
        return map;
    }

    /// <summary>80097718: the first slot without an update routine takes the pair; +0, +2, +4, +0x20 and +0x22 are cleared.</summary>
    public void Register(uint init, uint update)
    {
        foreach (var slot in Tasks)
        {
            if (slot.Update != 0) continue;
            slot.State = 0; slot.Wait = 0; slot.Message = 0; slot.Init = init; slot.Update = update; slot.Phase = 0; slot.Frames = 0;
            slot.Task = WorldMapCutsceneRoutines.Task(init, update);
            return;
        }
    }

    /// <summary>One frame of the loop: the pad words, then the task runner 80097800 over every slot with an update routine
    /// (jump table 80070ce8 on the state: 0 init, 1 update, 2 wait +2 frames then update, 3 done, 4 free +0x4c).</summary>
    public void Advance(int held, int pressed)
    {
        if (Enabled == 0) throw new InvalidOperationException("The cutscene's loop has ended (8009d554 = 0).");
        Held = held & 0xffff; Pressed = pressed & 0xffff;
        foreach (var slot in Tasks)
        {
            if (slot.Update == 0) continue;
            switch (slot.State)
            {
                case 0: slot.State = slot.Task!.Init(this, slot); break;
                case 1: slot.State = slot.Task!.Update(this, slot); break;
                case 2: slot.Wait--; if (slot.Wait <= 0) slot.State = 1; break;
            }
        }
        Frame++;
    }

    /// <summary>The loop has ended (8009d554 = 0, 800719bc); <see cref="ExitCode"/> 0 returns to a field (80071108).</summary>
    public bool Ended => Enabled == 0;

    /// <summary>The mode's free routine (the mode table's third word) after the loop: where the party returns.</summary>
    public WorldMapCutsceneExit Leave() => Ended ? WorldMapCutsceneRoutines.Free(this) : throw new InvalidOperationException("The cutscene's loop is still running.");

    /// <summary>The fader's drawn level this frame (0 clear .. 0xff full) and its blend: the tile 800923a8 draws with draw-mode
    /// abr 8009cca4 (1 adds white, 2 subtracts).</summary>
    public int FadeLevel { get; internal set; }

    /// <summary>80096f18: the camera record for the target and distance at the angles: eye = target + RotMatrixYXZ(pitch, yaw,
    /// 0) applied to (0, 0, -distance) (8004a92c, ApplyMatrixLV 8004947c), x and z kept relative to the target; the point
    /// looked at is (0, target y, 0); up = RotMatrixYXZ(0, yaw, roll) applied to (0, -0x1000, 0) (80049cec).</summary>
    public void Look()
    {
        Camera[4] = 0; Camera[6] = 0; Camera[5] = (short)(Target[1] >> 12);
        var matrix = new BattlingMatrix(); BattlingMath.RotMatrixYXZ(Pitch, Yaw, 0, ref matrix);
        var forward = new BattlingVector { X = 0, Y = 0, Z = -(Distance >> 12) };
        BattlingMath.Apply(matrix, forward, out var eye);
        Camera[0] = (short)eye.X; Camera[1] = (short)(Camera[5] + eye.Y); Camera[2] = (short)eye.Z;
        var turn = new BattlingMatrix(); BattlingMath.RotMatrixYXZ(0, Yaw, Roll, ref turn);
        var up = BattlingMath.ApplyShort(turn, 0, -0x1000, 0, false);
        Up[0] = up.X; Up[1] = up.Y; Up[2] = up.Z;
    }

    /// <summary>The eight-byte swap the view task makes after 80096f18 (8007764c..800776c4): the eye and the point looked at
    /// change places, so the camera stands at the target and looks out.</summary>
    public void SwapEye()
    {
        for (int index = 0; index < 4; index++) (Camera[index], Camera[index + 4]) = (Camera[index + 4], Camera[index]);
    }
}

/// <summary>The cutscene routines of the map program, each reimplemented once. Constants are read from the installed
/// program's own instruction words (each read checks the opcode at its address); a routine not reimplemented is refused with
/// its address.</summary>
public static class WorldMapCutsceneRoutines
{
    public const uint RegisterRoutine = 0x80097718;

    /// <summary>The task routine pairs reimplemented here.</summary>
    public static IWorldMapTask Task(uint init, uint update) => (init, update) switch
    {
        (0x800923a8, 0x800925a0) => Fader.Instance,
        (0x8007756c, 0x800776e0) => View.Instance,
        (0x80087710, 0x80087734) => Turn.Instance,
        (0x80071a50, 0x80071a58) => Draw.Instance,
        _ => throw new NotSupportedException($"World-map task {init:x8}/{update:x8} (registered by a cutscene set-up, 80097718) is not converted."),
    };

    /// <summary>The set-up routine the mode table names for the mode.</summary>
    public static void SetUp(WorldMapCutscene map)
    {
        switch (map.Routines.Update)
        {
            case 0x80077214: Overlook(map); break;
            default: throw new NotSupportedException($"World-map cutscene mode {map.Mode}: set-up routine {map.Routines.Update:x8} (0x8009a058) is not converted.");
        }
    }

    /// <summary>The field and entry the mode's free routine returns to, read before the mode runs (the presentation binds
    /// its field change ahead).</summary>
    public static (int Field, int Entry) Destination(WorldMapCutscene map) => map.Routines.Free switch
    {
        0x80077480 => (Signed(map.Program, 0x80077530, 9), Signed(map.Program, 0x8007753c, 9)),
        var free => throw new NotSupportedException($"World-map cutscene mode {map.Mode}: free routine {free:x8} (0x8009a058) is not converted."),
    };

    /// <summary>The free routine the mode table names for the mode.</summary>
    public static WorldMapCutsceneExit Free(WorldMapCutscene map) => map.Routines.Free switch
    {
        0x80077480 => OverlookFree(map),
        var free => throw new NotSupportedException($"World-map cutscene mode {map.Mode}: free routine {free:x8} (0x8009a058) is not converted."),
    };

    // ---- instruction words ----

    private static int Signed(WorldMapProgram program, long address, uint opcode)
    {
        uint code = program.Code(address);
        if (code >> 26 != opcode) throw new InvalidDataException($"Unverified world-map cutscene constant: {address:x8} holds {code:x8}, not opcode {opcode:x}.");
        return (short)(code & 0xffff);
    }
    private static int Unsigned(WorldMapProgram program, long address, uint opcode) => Signed(program, address, opcode) & 0xffff;
    /// <summary>lui at the first address and ori (0xd) or addiu (9) at the second.</summary>
    private static int Pair(WorldMapProgram program, long upper, long lower, uint opcode = 0xd)
        => (Unsigned(program, upper, 0xf) << 16) + (opcode == 9 ? Signed(program, lower, 9) : Unsigned(program, lower, 0xd));
    private static void Expect(WorldMapProgram program, string what, params (long Address, uint Code)[] words)
    {
        foreach (var (address, code) in words)
            if (program.Code(address) != code) throw new InvalidDataException($"Unverified {what}: {address:x8} holds {program.Code(address):x8}, expected {code:x8}.");
    }

    /// <summary>The task registrations of a set-up routine, in order: each jal 80097718 with the a0/a1 its lui/addiu pairs
    /// load (the routine is read from its first word to its jr $ra).</summary>
    public static List<(uint Init, uint Update)> Registrations(WorldMapProgram program, uint routine)
    {
        var registers = new uint[32]; var found = new List<(uint, uint)>();
        for (long pc = routine; ; pc += 4)
        {
            uint code = program.Code(pc); uint op = code >> 26, rs = code >> 21 & 31, rt = code >> 16 & 31; int immediate = (short)(code & 0xffff);
            if (op == 0xf) registers[rt] = (code & 0xffff) << 16;
            else if (op == 9) registers[rt] = (uint)(registers[rs] + immediate);
            else if (op == 0xd) registers[rt] = registers[rs] | (code & 0xffff);
            else if (op == 3 && ((uint)(pc & 0xf0000000) | (code & 0x3ffffff) << 2) == RegisterRoutine) found.Add((registers[4], registers[5]));
            if (code == 0x03e00008) return found;
            if (pc - routine > 0x2000) throw new InvalidDataException($"World-map set-up {routine:x8} has no jr $ra within 0x2000 bytes.");
        }
    }

    // ---- modes 8 and 11: set-up 80077214, free 80077480 ----

    /// <summary>80077214: the fader draws with abr 2 (subtractive) at step 4, the terrain draw form 0, the frame hook
    /// 80086700, the focus at (0x7702, -0x300, 0x27c0) and the tasks fader, view, sky turn and draw (the rest of the routine
    /// loads the record's files and starts the cloud emitter 0xe, 80089160).</summary>
    private static void Overlook(WorldMapCutscene map)
    {
        var program = map.Program;
        Expect(program, "mode 8 set-up stores", (0x800772e4, 0xac22cca4), (0x800772f0, 0xac22d3cc), (0x80077300, 0xac20d804), (0x80077308, 0xac20d144), (0x80077310, 0xac22cd40),
            (0x80077334, 0xae020000), (0x80077340, 0xac22c5b0), (0x8007734c, 0xac22c5b4));
        map.FadeBlend = Signed(program, 0x800772dc, 9); map.FadeStep = Signed(program, 0x800772e8, 9);
        map.Leaving = 0; map.DrawForm = 0; map.Hook = Pair(program, 0x800772f4, 0x800772f8, 9);
        map.Focus[0] = Pair(program, 0x80077324, 0x80077328); map.Focus[1] = Unsigned(program, 0x80077338, 0xf) << 16; map.Focus[2] = Unsigned(program, 0x80077344, 0xf) << 16;
        foreach (var (init, update) in Registrations(program, map.Routines.Update)) map.Register(init, update);
    }

    /// <summary>80077480: back to field 0x11 entry 7 facing the camera's yaw (+0x231a, +0x2320, +0x231c), with 8009bbc4 = 1.</summary>
    private static WorldMapCutsceneExit OverlookFree(WorldMapCutscene map)
    {
        var program = map.Program;
        Expect(program, "mode 8 free stores", (0x80077528, 0x3c03800a), (0x8007752c, 0x9463bd3a), (0x80077538, 0xa422f94e), (0x80077544, 0xa422f954), (0x80077550, 0xac22bbc4), (0x80077558, 0xa423f950));
        return new(Signed(program, 0x80077530, 9), map.Yaw & 0xffff, Signed(program, 0x8007753c, 9), Signed(program, 0x80077548, 9) != 0);
    }

    // ---- shared tasks ----

    /// <summary>The fader 800923a8 / 800925a0 (also the playable map's task 0). Init: level +0x50 = 0xf8, its tile drawn with
    /// abr 8009cca4. Update: message +4 0xc restarts a fade in, 0xd a fade out (phase +0x20 0 / 1, 8009c178 = 1). Phase 0
    /// draws the level and lowers it by 8009d3cc; below 0 it is 0, 8009c178 is cleared and the task ends (state 3). Phase 1
    /// raises it up to 0xff, where 8009c178 is cleared. Phases 0 and 1 count +0x22.</summary>
    public sealed class Fader : IWorldMapTask
    {
        public static readonly Fader Instance = new();
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            var program = map.Program;
            slot.Word(0x50, Signed(program, 0x800923dc, 9)); map.FadeLevel = slot.Word(0x50);
            return 1;
        }
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            var program = map.Program; short result = 1;
            if (slot.Message == Signed(program, 0x800925c4, 9)) { slot.Message = 0; slot.Phase = 0; map.Fading = 1; }
            else if (slot.Message == Signed(program, 0x800925d0, 9)) { slot.Message = 0; slot.Phase = 1; map.Fading = 1; }
            if (slot.Phase == 0)
            {
                map.FadeLevel = slot.Word(0x50);
                int level = slot.Word(0x50) - map.FadeStep; slot.Word(0x50, level);
                if (level < 0) { result = 3; slot.Word(0x50, 0); map.Fading = 0; }
            }
            else if (slot.Phase == 1)
            {
                map.FadeLevel = slot.Word(0x50);
                int level = slot.Word(0x50) + map.FadeStep, top = Signed(program, 0x80092ba8, 9); slot.Word(0x50, level);
                if (level >= top) { slot.Word(0x50, top); map.Fading = 0; }
            }
            else return result;
            slot.Frames++;
            return result;
        }
    }

    /// <summary>The overlook view 8007756c / 800776e0 (modes 8 and 11). Init: pitch -0x80, yaw 0x200, roll 0, distance
    /// 0x400 (20.12), screen centre y 0x78; the wanted angles +0x28 (pitch) and +0x2c (yaw) in 20.12 and their drawn copies
    /// +0x38/+0x3c; the target is the focus; camera 80096f18, then the eye swap. Update: cross (pressed 0x40) ends the loop
    /// with exit code 0; up (0x1000) / down (0x4000) move the wanted pitch by 8, held inside -0x180..0x18; left or L1
    /// (0x8004) / right or R1 (0x2008) the wanted yaw by 0x10; the drawn angles close an eighth of the gap each frame
    /// (arithmetic shift); camera, eye swap, and the yaw is left turned half round (+0x800, 12 bits) for the draw.</summary>
    public sealed class View : IWorldMapTask
    {
        public static readonly View Instance = new();
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            var program = map.Program;
            Expect(program, "overlook view init stores", (0x80077584, 0xa4e20000), (0x8007758c, 0x3c01800a), (0x80077590, 0xa422bd3a), (0x800775a0, 0xac22d3f0), (0x800775b8, 0xa420bd3c),
                (0x800775c0, 0xaca20028), (0x800775d8, 0xac23be0c), (0x800775e0, 0xaca2002c));
            map.Pitch = (short)Signed(program, 0x80077578, 9); map.Yaw = (short)Signed(program, 0x80077588, 9); map.Roll = 0;
            map.Distance = Unsigned(program, 0x80077594, 0xf) << 16;
            slot.Word(0x28, Unsigned(program, 0x800775a4, 0xf) << 16);
            map.CentreY = Signed(program, 0x800775b0, 9);
            slot.Word(0x2c, map.Yaw << 12);
            for (int offset = 0; offset < 0x10; offset += 4) slot.Word(0x38 + offset, slot.Word(0x28 + offset));
            map.DrawForm = 0;
            Array.Copy(map.Focus, map.Target, 3);
            map.Look(); map.SwapEye();
            return 1;
        }

        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            var program = map.Program;
            Expect(program, "overlook view pad masks", (0x80077708, 0x30420040), (0x80077730, 0x30421000), (0x80077758, 0x30424000), (0x800777ac, 0x30428004), (0x800777d4, 0x30422008),
                (0x8007783c, 0x000210c3), (0x80077850, 0x000210c3), (0x80077920, 0x24420800), (0x80077924, 0x30420fff));
            if ((map.Pressed & 0x40) != 0) { map.Enabled = 0; map.ExitCode = 0; }
            int pitchStep = Unsigned(program, 0x80077738, 0xd), low = Unsigned(program, 0x80077778, 0xf) << 16 | 0, high = Pair(program, 0x80077788, 0x8007778c);
            if ((map.Held & 0x1000) != 0) slot.Word(0x28, slot.Word(0x28) + pitchStep);
            if ((map.Held & 0x4000) != 0) slot.Word(0x28, slot.Word(0x28) + Signed(program, 0x80077760, 9));
            int pitch = slot.Word(0x28);
            if (pitch < low) slot.Word(0x28, low); else if (high < pitch) slot.Word(0x28, high);
            if ((map.Held & 0x8004) != 0) slot.Word(0x2c, slot.Word(0x2c) + (Unsigned(program, 0x800777b4, 0xf) << 16));
            if ((map.Held & 0x2008) != 0) slot.Word(0x2c, slot.Word(0x2c) + (Unsigned(program, 0x800777dc, 0xf) << 16));
            if (slot.Word(0x38) != slot.Word(0x28) || slot.Word(0x3c) != slot.Word(0x2c))
            {
                int pitchGap = slot.Word(0x28) - slot.Word(0x38), yawGap = slot.Word(0x2c) - slot.Word(0x3c);
                slot.Word(0x38, slot.Word(0x38) + (pitchGap >> 3)); slot.Word(0x3c, slot.Word(0x3c) + (yawGap >> 3));
            }
            map.Pitch = (short)(slot.Word(0x38) >> 12); map.Yaw = (short)(slot.Word(0x3c) >> 12);
            map.Look(); map.SwapEye();
            map.Yaw = (short)((map.Yaw + Signed(program, 0x80077920, 9)) & Unsigned(program, 0x80077924, 0xc));
            return 1;
        }
    }

    /// <summary>The sky turn 80087710 / 80087734: +0x50 angle starts at 0 and turns by +0x54 = 8 a frame (12 bits); the
    /// update builds the two sky layers' matrices from it (RotMatrix 8003f738 at the loaded sky +0x410 / +0x4b8).</summary>
    public sealed class Turn : IWorldMapTask
    {
        public static readonly Turn Instance = new();
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Expect(map.Program, "sky turn init", (0x80087724, 0xac400050), (0x80087728, 0xac430054));
            slot.Word(0x50, 0); slot.Word(0x54, Signed(map.Program, 0x8008771c, 9)); return 1;
        }
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Expect(map.Program, "sky turn update", (0x80087760, 0x00431021), (0x80087764, 0x30420fff));
            slot.Word(0x50, (slot.Word(0x50) + slot.Word(0x54)) & 0xfff); return 1;
        }
    }

    /// <summary>The draw task 80071a50 / 80071a58: init does nothing; the update draws terrain, landmarks, sky, sea, shadows
    /// and (while +0x1842 is 0) the minimap, and advances the draw clock 8009c5bc by 0x40.</summary>
    public sealed class Draw : IWorldMapTask
    {
        public static readonly Draw Instance = new();
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot) => 1;
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Expect(map.Program, "draw clock", (0x80071b3c, 0x8c42c5bc), (0x80071b4c, 0xac22c5bc));
            map.Clock += Signed(map.Program, 0x80071b44, 9); return 1;
        }
    }
}
