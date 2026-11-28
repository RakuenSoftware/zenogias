// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using System.IO;
using Godot;
using Wol.Engine.World;

namespace Xeno;

/// <summary>
/// The map's start-button pause. The map loop (800716a0..80071704) calls 8007634c when the fader is idle (8009c178 = 0),
/// no leave is counting (8009d804 = 0), the loop runs (8009d554), no battle is due (8009d80c = 0) and start (pad bit 0x800)
/// was pressed this frame. 8007634c keeps the play-time word 80059488, shows the frame on both buffers, silences the voices
/// and holds the sound driver (80037ee4), then until start is pressed again: uploads the picture 8001fab4(0x88, 0x64) (the
/// executable's packed upload list at 8004fbd8, 80032e88 / 8002dde4: one 16-bit image placed at (0x88, 0x64) plus its own
/// offset straight onto the frame) and clears the pad words. Start resumes the voices (80037e8c), the display and the
/// play-time word it kept: nothing of the map advances while it waits.
/// </summary>
public sealed partial class WorldMapTasks
{
    /// <summary>Pad bit 0x800: start.</summary>
    public const int StartButton = 0x800;
    private const string PauseKey = "worldmap.pause";
    private bool _paused, _pauseProcessing;
    private uint _pausedPlayTime;
    private FieldScene.ScreenQuad? _pausePicture;

    /// <summary>Whether the map waits in its pause (8007634c): the frame runs nothing but the start test.</summary>
    public bool Paused => _paused;

    /// <summary>800716a0..80071704: the pause's gate at the end of a map frame.</summary>
    private void PauseCheck(XenoWorld world)
    {
        if (_leaving || _battle || _owner.Formation >= 0 || _owner.Due != 0 || _field.Transition.Phase != FieldTransitionPhase.Idle) return;
        if ((_field.Input.Pressed & StartButton) == 0) return;
        _map.Program.ExpectPause();
        _pausePicture ??= PausePicture(_music.Sound.Disc.Executable());
        _paused = true; _pausedPlayTime = world.PlayTime;
        _music.Sound.MuteVoices();
        _pauseProcessing = _scene.IsPhysicsProcessing(); _scene.SetPhysicsProcess(false);
        if (_scene.ShowScreenQuads(PauseKey, [_pausePicture.Value], Vector2.Zero) != Error.Ok) throw new InvalidOperationException("The map's pause picture could not be drawn.");
    }

    /// <summary>One frame of the pause's wait (800763cc..800764e8): a new start press ends it (the press that opened it was
    /// cleared at 800763e8..80076414); the play time is the value it found.</summary>
    public void PauseFrame(XenoWorld world)
    {
        if (!_paused) throw new InvalidOperationException("The map is not paused.");
        world.PlayTime = _pausedPlayTime;
        if ((_field.Input.Pressed & StartButton) == 0) return;
        _music.Sound.UnmuteVoices();
        _scene.HideScreenQuads(PauseKey); _scene.SetPhysicsProcess(_pauseProcessing);
        _paused = false;
    }

    /// <summary>8001fab4's picture: the executable's upload list at the address 8001fac8/8001facc load (80032e88 unpacks it): a
    /// count, its offset words, then per entry type 0x1100 (an image), x, y, the offsets 8002dde4 adds in mode 1 (+4, +6),
    /// width and height in halfwords and the 16-bit pixels. The pause draws it at (0x88, 0x64) plus those offsets; a 15-bit
    /// pixel goes to the frame as it is (opaque, its five-bit channels widened as the display does).</summary>
    public static FieldScene.ScreenQuad PausePicture(byte[] executable)
    {
        uint load = BinaryPrimitives.ReadUInt32LittleEndian(executable.AsSpan(24));
        uint Word(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(executable.AsSpan((int)(2048 + address - load)));
        uint upper = Word(0x8001fac8), lower = Word(0x8001facc);
        if (upper >> 16 != 0x3c04 || lower >> 16 != 0x2484 || Word(0x8001fad8) != 0x0c00cba2 || Word(0x8001fafc) != 0x0c00b779)
            throw new InvalidDataException($"Unverified pause picture routine 8001fab4: {upper:x8} {lower:x8} {Word(0x8001fad8):x8} {Word(0x8001fafc):x8}.");
        uint address = (upper & 0xffff) << 16; address = (uint)(address + (short)(lower & 0xffff));
        var list = Xeno.Disc.XenoDisc.Unpack(executable.AsSpan((int)(2048 + address - load)));
        int count = BinaryPrimitives.ReadInt32LittleEndian(list);
        if (count != 1) throw new InvalidDataException($"The pause picture list at {address:x8} has {count} entries, not one image.");
        int at = 4 + count * 4;
        if (BinaryPrimitives.ReadUInt32LittleEndian(list.AsSpan(at)) != 0x1100) throw new InvalidDataException("The pause picture's entry is not an image (0x1100).");
        short Half(int offset) => BinaryPrimitives.ReadInt16LittleEndian(list.AsSpan(at + 4 + offset));
        int x = 0x88 + Half(4), y = 0x64 + Half(6), width = Half(8), height = Half(10);
        var pixels = new byte[width * height * 4];
        for (int index = 0; index < width * height; index++)
        {
            int value = BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(at + 16 + index * 2));
            static byte Wide(int channel) => (byte)(channel << 3 | channel >> 2);
            pixels[index * 4] = Wide(value & 31); pixels[index * 4 + 1] = Wide(value >> 5 & 31); pixels[index * 4 + 2] = Wide(value >> 10 & 31); pixels[index * 4 + 3] = 255;
        }
        var image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, pixels);
        return new(ImageTexture.CreateFromImage(image), new Vector2(x, y), new Vector2(width, height), Colors.White);
    }
}
