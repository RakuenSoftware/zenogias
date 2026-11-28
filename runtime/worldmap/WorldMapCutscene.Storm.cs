// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Runtime.CompilerServices;
using Xeno.Battling;

namespace Xeno;

/// <summary>The cutscene task routines of the program's 80081174..80082320 block (registered by the set-up 80080d00), each
/// reimplemented once and verified by digest: the director, the rising camera, the two colour ramps and the rain with its
/// control.</summary>
public static partial class WorldMapCutsceneRoutines
{
    /// <summary>8003a89c: the music sequence's volume moved to a1 over a2 frames (a0 the open sequence [80062528]).</summary>
    public const uint MusicFade = 0x8003a89c;

    /// <summary>
    /// The director 80081174 / 800811c0: the command list 8009a6c0 and wait list 8009a70c (fixed), +0x50 the next entry.
    /// Phase 1 counts +0x22 down and past zero takes the next command and wait; commands (jump table 0x800702e4) message the
    /// rain control (slot 6: 1 / 0 / 2..5), the ramps (slots 3 and 4), start sounds 0x2e..0x30, or fade the music out over
    /// 0xf0 and darken (blend 2, step 4); 64 ends the loop with exit code 0. Every command returns to phase 1.
    /// </summary>
    public sealed class SequenceDirector : IWorldMapTask
    {
        public static readonly SequenceDirector Instance = new();
        private const long Commands = 0x8009a6c0, Waits = 0x8009a70c;
        private static void Verify(WorldMapProgram program) => ExpectDigest(program, "sequence director", (0x80081174, 0x800813e8, "ee425beae1da78b7"), (0x800702e4, 0x800703e8, "1458f214c38f3117"));
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            var program = map.Program; Verify(program);
            slot.Word(0x50, 0); slot.Phase = program.Half(Commands); slot.Frames = program.Half(Waits); slot.Word(0x50, 1);
            return 1;
        }
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            var program = map.Program; Verify(program);
            switch (slot.Phase)
            {
                case 1:                                                                                    // 80081208
                {
                    slot.Frames--;
                    if (slot.Frames >= 0) return 1;
                    int index = slot.Word(0x50);
                    slot.Phase = program.Half(Commands + index * 2); slot.Frames = program.Half(Waits + index * 2); slot.Word(0x50, index + 1);
                    return 1;
                }
                case 2: map.Message(6, 1); break;                                                         // 80081264
                case 3: map.Message(6, 0); break;                                                         // 80081278
                case 4: map.Message(6, 2); break;
                case 5: map.Message(6, 3); break;
                case 6: map.Message(6, 4); break;
                case 7: map.Message(6, 5); break;                                                         // 800812c8
                case 8: foreach (int sound in new[] { 0x2e, 0x2f, 0x30 }) map.Call(SoundStart, sound); break; // 800812dc
                case 16: map.Message(3, 1); map.Message(4, 1); break;                                     // 80081344
                case 17: map.Message(3, 2); break;                                                        // 80081364
                case 63:                                                                                   // 80081378
                    map.Call(MusicFade, 0, 0xf0); map.Message(0, 0xd); map.FadeBlend = 2; map.FadeStep = 4;
                    break;
                case 64: map.Enabled = 0; map.ExitCode = 0; slot.Phase = 0; return 1;                     // 800813bc
                default: return 1;
            }
            slot.Phase = 1;
            return 1;
        }
    }

    /// <summary>
    /// The rising camera 800813e8 / 80081470. Init: draw form 0, +0x7c 0x1000, screen centre y 0x78, the target and the
    /// place 8009d55c at the focus, message 1 to itself, phase 0. Update: message 1 starts the rise (phase 1)
    /// from pitch -0x80, yaw -0x200, distance 0x980000 (+0x50 the wanted distance, +0x54 / +0x58 the wanted and drawn pitch,
    /// +0x5c / +0x60 the yaw, in 20.12); with draw form 0 the camera record follows (80096f18); phase 1 lowers the wanted
    /// distance 0x10000 a frame to 0x630000, raises the wanted pitch 0x1000 to 0x10000 and the yaw 0x10000 to 0x4b0000, and
    /// closes the drawn values by a 32nd (distance, yaw) and a 16th (pitch) of the gap. Every frame shakes the record's y by
    /// rand % (+0x7c &gt;&gt; 12) - (+0x7c &gt;&gt; 13) (kernel 8003fa38).
    /// </summary>
    public sealed class StormCamera : IWorldMapTask
    {
        public static readonly StormCamera Instance = new();
        private static void Verify(WorldMapProgram program) => ExpectDigest(program, "rising camera", (0x800813e8, 0x800816dc, "77763293e4eb6bcd"));
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            map.DrawForm = 0; slot.Word(0x7c, 0x1000); map.CentreY = 0x78;
            for (int word = 0; word < 3; word++) map.Target[word] = map.Position[word] = map.Focus[word];   // 80081430..8008145c
            slot.Message = 1; slot.Phase = 0;
            return 1;
        }
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            if (slot.Message == 1)                                                                         // 800814b4
            {
                slot.Phase = 1; slot.Message = 0; map.Pitch = -0x80; map.Yaw = -0x200; map.Roll = 0;
                slot.Word(0x50, 0x980000); slot.Word(0x58, map.Pitch << 12); slot.Word(0x54, map.Pitch << 12);
                map.Distance = 0x980000; slot.Word(0x60, map.Yaw << 12); slot.Word(0x5c, map.Yaw << 12);
            }
            if (map.DrawForm == 0) map.Look();
            if (slot.Phase == 1)                                                                           // 80081564
            {
                slot.Word(0x50, slot.Word(0x50) - 0x10000);
                if (!(0x62ffff < slot.Word(0x50))) slot.Word(0x50, 0x630000);
                int gap = slot.Word(0x50) - map.Distance; if (gap != 0) map.Distance += gap >> 5;
                slot.Word(0x54, slot.Word(0x54) + 0x1000); if (0x10000 < slot.Word(0x54)) slot.Word(0x54, 0x10000);
                gap = slot.Word(0x54) - slot.Word(0x58); if (gap != 0) { slot.Word(0x58, slot.Word(0x58) + (gap >> 4)); map.Pitch = (short)(slot.Word(0x58) >> 12); }
                slot.Word(0x5c, slot.Word(0x5c) + 0x10000); if (0x4b0000 < slot.Word(0x5c)) slot.Word(0x5c, 0x4b0000);
                gap = slot.Word(0x5c) - slot.Word(0x60); if (gap != 0) { slot.Word(0x60, slot.Word(0x60) + (gap >> 5)); map.Yaw = (short)(slot.Word(0x60) >> 12); }
            }
            int shake = map.NextRandom() % (slot.Word(0x7c) >> 12) - (slot.Word(0x7c) >> 13);            // 80081648
            map.Camera[1] += (short)shake; map.Camera[5] += (short)shake;
            return 1;
        }
    }

    /// <summary>
    /// The colour ramp of instance 2, 800817a0 / 80081868. Init: phase 0, the place 0x100000 above the focus, the colour
    /// +0x50..+0x58 black; 800816dc makes the instance's packets semi-transparent (abr 1); instance 2 stands at the place.
    /// Update: message 1 starts the ramp (phase 1), message 2 makes the draw buffer's packets opaque at colour 0x80 and stops it; phase 1
    /// raises each channel by 1 to 0xff; 800809ec writes the colour into the draw buffer's packets every frame.
    /// </summary>
    public sealed class ColourRamp : IWorldMapTask
    {
        public static readonly ColourRamp Instance = new();
        private static void Verify(WorldMapProgram program) => ExpectDigest(program, "colour ramp", (0x800817a0, 0x800819c8, "bc9f849b2ce8d658"));
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            slot.Phase = 0; slot.Word(0x28, map.Focus[0]); slot.Word(0x2c, map.Focus[1] + unchecked((int)0xfff00000)); slot.Word(0x50, 0); slot.Word(0x54, 0); slot.Word(0x58, 0); slot.Word(0x30, map.Focus[2]);
            var part = map.Instances[2]; part.X = slot.Word(0x28) >> 12; part.Y = slot.Word(0x2c) >> 12; part.Z = slot.Word(0x30) >> 12; part.Moved = true;
            part.Packets.Veil(1);                                                                       // 80081814 (abr 1)
            return 1;
        }
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            if (slot.Message == 1) { slot.Message = 0; slot.Phase = 1; }
            else if (slot.Message == 2) { slot.Message = 0; slot.Phase = 0; map.Instances[2].Packets.Opaque(map.DrawBuffer, 0x28); }   // 800818bc..8008191c
            if (slot.Phase == 1)
            {
                slot.Word(0x50, slot.Word(0x50) + 1); slot.Word(0x54, slot.Word(0x54) + 1); slot.Word(0x58, slot.Word(0x58) + 1);
                if (slot.Word(0x50) >= 0xff) { slot.Word(0x58, 0xff); slot.Word(0x54, 0xff); slot.Word(0x50, 0xff); slot.Phase = 0; }
            }
            map.Instances[2].Packets.Tint(map.DrawBuffer, 0x28, slot.Word(0x50), slot.Word(0x54), slot.Word(0x58));   // 800819b0
            return 1;
        }
    }

    /// <summary>
    /// The colour ramp of instances 0 and 1, 800819c8 / 80081b24. Init: phase 0, the place the focus, the colour black;
    /// instance 0's rotation is the base matrix (8009a180) scaled by (0x1000, 0x7000, 0x1000) (80049dcc) and instance 1 takes
    /// a copy; 800816dc sets both instances' packets (abr 3). Update: message 1 starts the ramp; phase 1 raises the
    /// channels by 4, 2 and 1 until the first reaches 0xfc; 800809ec writes the colour into both instances' packets of the draw buffer every frame.
    /// </summary>
    public sealed class TowerRamp : IWorldMapTask
    {
        public static readonly TowerRamp Instance = new();
        private static void Verify(WorldMapProgram program) => ExpectDigest(program, "tower ramp", (0x800819c8, 0x80081c3c, "c6ba5b2910adea6d"));
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            slot.Phase = 0; slot.Word(0x28, map.Focus[0]); slot.Word(0x2c, map.Focus[1]); slot.Word(0x50, 0); slot.Word(0x54, 0); slot.Word(0x58, 0); slot.Word(0x30, map.Focus[2]);
            var stretched = map.BaseMatrix(); BattlingMath.ScaleMatrix(ref stretched, 0x1000, 0x7000, 0x1000);
            map.Instances[0].Rotation = stretched; map.Instances[0].Turned = true;
            map.Instances[1].Rotation = stretched; map.Instances[1].Turned = true;
            map.Instances[0].Packets.Veil(3); map.Instances[1].Packets.Veil(3);                         // 80081aec, 80081b04 (abr 3)
            return 1;
        }
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            if (slot.Message == 1) { slot.Message = 0; slot.Phase = 1; }
            if (slot.Phase == 1)
            {
                slot.Word(0x50, slot.Word(0x50) + 4); slot.Word(0x54, slot.Word(0x54) + 2); slot.Word(0x58, slot.Word(0x58) + 1);
                if (slot.Word(0x50) >= 0xfc) { slot.Word(0x50, 0xfc); slot.Phase = 0; }
            }
            foreach (int index in new[] { 0, 1 }) map.Instances[index].Packets.Tint(map.DrawBuffer, 0x28, slot.Word(0x50), slot.Word(0x54), slot.Word(0x58));   // 80081be4, 80081c18
            return 1;
        }
    }

    /// <summary>
    /// The rain 80081c3c / 80081d80. Init: two buffers of 0xc0 screen streaks (two draw buffers, 80031bdc) and the streak lengths
    /// [8009d148] (0xc0 halfwords, all 1). Update: each streak takes the kernel draw (8003fa38) modulo its length for its
    /// place (one draw per streak, in order), written into the draw buffer's packets with the draw mode 80043e4c (draw only).
    /// <see cref="Lengths"/> holds the lengths for the presentation.
    /// </summary>
    public sealed class Rain : IWorldMapTask
    {
        public static readonly Rain Instance = new();
        public const int Streaks = 0xc0;
        private static readonly ConditionalWeakTable<WorldMapCutscene, ushort[]> State = new();
        /// <summary>The streak lengths [8009d148] of a cutscene whose rain has started, or null.</summary>
        public static ushort[]? Lengths(WorldMapCutscene map) => State.TryGetValue(map, out var lengths) ? lengths : null;
        internal static ushort[] Require(WorldMapCutscene map) => Lengths(map) ?? throw new InvalidDataException("The rain control runs before the rain's buffers exist (80081c3c).");
        /// <summary>The streak positions of the last frame (the draw's rand % length - length / 2 + 0x40).</summary>
        public static int[]? Places(WorldMapCutscene map) => PlaceState.TryGetValue(map, out var places) ? places : null;
        private static readonly ConditionalWeakTable<WorldMapCutscene, int[]> PlaceState = new();
        private static void Verify(WorldMapProgram program) => ExpectDigest(program, "rain", (0x80081c3c, 0x80081fb4, "157d1127b1e5d3da"));
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            var lengths = new ushort[Streaks]; System.Array.Fill(lengths, (ushort)1);
            State.AddOrUpdate(map, lengths); PlaceState.AddOrUpdate(map, new int[Streaks]);
            return 1;
        }
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            var lengths = Require(map); var places = Places(map)!;
            for (int streak = 0; streak < Streaks; streak++)
            {
                int length = lengths[streak];
                if (length == 0) throw new InvalidDataException("80081dec divides by a zero streak length (the retail division traps).");
                places[streak] = map.NextRandom() % length - (length >> 1) + 0x40;
            }
            return 1;
        }
    }

    /// <summary>
    /// The rain control 80081fb4 / 80081fd8. Init: phase 0, +0x50 (the length) 1. Update: messages 1..5 (jump table 0x800703ec)
    /// select the phase; the phase (jump table 0x80070404) runs every frame: 1 sets every length to +0x50, then three gusts
    /// (starts rand &amp; 0x3f, (rand &amp; 0x3f) + 0x40 and (rand &amp; 0x1f) + 0x80) where, while the index stays below the start
    /// plus a fresh (rand &amp; 0x1f) + 1, a quarter of the streaks (rand &amp; 3 = 0) take (rand &amp; 0x3f) + 1; 2 grows +0x50 to
    /// 0x40 and 3 shrinks it to 2, each setting every length; 4 gives a quarter of all streaks (rand &amp; 0x3f) + 1; 5 sets
    /// every length to 2.
    /// </summary>
    public sealed class RainControl : IWorldMapTask
    {
        public static readonly RainControl Instance = new();
        private static void Verify(WorldMapProgram program) => ExpectDigest(program, "rain control", (0x80081fb4, 0x80082324, "7151eab77895432a"), (0x800703ec, 0x80070400, "341fa7b51bbe7f5a"), (0x80070404, 0x8007041c, "4359d9209e69c046"));
        public short Init(WorldMapCutscene map, WorldMapTaskSlot slot) { Verify(map.Program); slot.Phase = 0; slot.Word(0x50, 1); return 1; }
        public short Update(WorldMapCutscene map, WorldMapTaskSlot slot)
        {
            Verify(map.Program);
            int message = (short)(slot.Message - 1);
            if ((uint)message < 5) { slot.Message = 0; slot.Phase = (short)(message + 1); }
            if ((uint)slot.Phase >= 6 || slot.Phase == 0) return 1;
            var lengths = Rain.Require(map);
            void Fill(int value) { for (int streak = 0; streak < Rain.Streaks; streak++) lengths[streak] = (ushort)value; }
            void Scatter(int index) { if ((map.NextRandom() & 3) == 0) lengths[index] = (ushort)((map.NextRandom() & 0x3f) + 1); }
            void Gust(int start) { for (int index = start; index < start + (map.NextRandom() & 0x1f) + 1; index++) Scatter(index); }
            switch (slot.Phase)
            {
                case 1:                                                                                    // 8008208c
                    Fill(slot.Word(0x50));
                    Gust(map.NextRandom() & 0x3f); Gust((map.NextRandom() & 0x3f) + 0x40); Gust((map.NextRandom() & 0x1f) + 0x80);
                    break;
                case 2:                                                                                    // 80082210
                    slot.Word(0x50, slot.Word(0x50) + 1); if (slot.Word(0x50) >= 0x41) slot.Word(0x50, 0x40);
                    Fill(slot.Word(0x50));
                    break;
                case 3:                                                                                    // 80082254
                    slot.Word(0x50, slot.Word(0x50) - 1); if (slot.Word(0x50) < 2) slot.Word(0x50, 2);
                    Fill(slot.Word(0x50));
                    break;
                case 4: for (int index = 0; index < Rain.Streaks; index++) Scatter(index); break;          // 80082298
                case 5: Fill(2); break;                                                                    // 800822e4
            }
            return 1;
        }
    }
}
