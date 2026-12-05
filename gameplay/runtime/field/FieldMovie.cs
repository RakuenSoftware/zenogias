// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// The field movie words the movie opcodes write and the field movie loop (800a7c58) reads, in retail units:
/// the request block 800c3a20..800c3a3a, the loop's control words 800adb70..800adb84 and the frame counter 800b06a0.
/// Owned by the running field (one instance per field); the movie loop (<see cref="FieldMovieLoop"/>) drives the
/// one movie player from it.
/// </summary>
public sealed class FieldMovie
{
    /// <summary>800c3a20: movie resource; the decoder plays directory 0x19 file <c>File + 2</c> (800a72f0).</summary>
    public short File;
    /// <summary>800c3a2a: first sector to read, read back unsigned (800a7290 lhu).</summary>
    public ushort Sector;
    /// <summary>800c3a22 / 800c3a24 and 800c3a26 / 800c3a28: VRAM x / y of the two decode buffers.</summary>
    public short X0, Y0, X1, Y1;
    /// <summary>800c3a2c / 800c3a2e: first and last frame (the sector filter drops frames before the first; the loop
    /// ends once 800b06a0 reaches the last, 800a8098).</summary>
    public short FirstFrame, LastFrame;
    /// <summary>800c3a30: presentation mode (low nibble kept); 800c3a32 / 800c3a34: width and height.</summary>
    public short Mode, Width, Height;
    /// <summary>800c3a36: 24-bit decode (fe 60 mode 2, fe a0).</summary>
    public short Depth24;
    /// <summary>800c3a38: movie cue list (0xff = none; 80085788 / 80085678 / 80085738).</summary>
    public short CueList = 0xff;
    /// <summary>800c3a3a: the movie loops (fe 67 mode 0xfe).</summary>
    public short Loop;

    /// <summary>800adb70: a movie is requested; the field frame runs the movie loop (800789a8) and clears it.</summary>
    public int Request;
    /// <summary>800adb74: 0 full-screen movie, 1 full-screen with actor 0's scripts (800a2054), 2 into VRAM while the
    /// field runs (fe 67). Cleared when the loop ends (800a82ec).</summary>
    public int State;
    /// <summary>800adb7c: the stream started (800a7e54); fe 61 waits for it and clears it.</summary>
    public int Started;
    /// <summary>800adb80: mode bits 0xc0: 0x40 plays the stream's XA audio (800a7218), 0x80 lets the pad skip (800a7ffc).</summary>
    public int Flags;
    /// <summary>800adb84: stop requests (fe cb adds one; the loop clears it on entry 800a7c70 and, in state 2, ends on it).</summary>
    public int StopRequests;
    /// <summary>800b06a0: number of the frame the decoder showed last (800a7120); fe 85 copies it to a variable.</summary>
    public int Frame;
}
