// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// Game mode 6, the first mode the executable runs: main (80019924..80019934) selects it through 8001996c(6) and
/// 80019acc starts it from the mode table (8001808c entry 6: routine 800737ec in overlay file 0x12, base 8006faf0).
/// Main has set the boot bytes first (800198a0..800198d4): 8004fe44 = 1 (movie mode 1, bit 0x80 clear), 8004fe46 = 1 (the
/// next game mode), 8004fe47 = 0 (the pad may skip) and 8004fe45 = 0x10 on disc 1, 7 otherwise (80028530, the disc number).
/// With 8004fe44 != 0xff and select (0x100) not held (80073af8..80073b20) 800737ec skips its CD test screen: 800763bc runs
/// the boot movie and 80073b9c..80073bac enter game mode 8004fe46 (the field mode, whose start reads the field from the
/// save record: the kernel's initial record names field 490, the title).
/// The movie (800763bc / 80076488): the movie directory (80028470(0x18, 1)) must hold more files than 8004fe45
/// (80028928(1), the directory record's negative size); file 8004fe45 + 2 from sector 0, frames 1..0xe9 (739c; the
/// executable's last frame only when 8004fe44 has bit 0x80), XA channel 1 (7398); the decoder's frame callback (800768d8)
/// ends the loop at the last frame (7014 = 1), and the pad step (800769a4) on a new press of cross (0x40) or start (0x800)
/// while 8004fe47 is 0 asks the sound fade 80038d18(0, 10) and ends the loop four passes later (7014 = 5, counted down per
/// pass at 80076800..8007682c). A button held as before counts as new again after 0x5a passes, then every pass.
/// </summary>
public sealed class XenoBootProgram
{
    /// <summary>The game mode main starts (8001992c).</summary>
    public const int Mode = 6;
    /// <summary>8004fe44: movie mode 1, last frame from 739c's literal.</summary>
    public const int MovieMode = 1;
    /// <summary>8004fe46: the game mode after the boot movie (the field overlay, mode table entry 1).</summary>
    public const int NextMode = 1;
    /// <summary>800768d8 / 80073b6c: the last frame when 8004fe44 has no bit 0x80.</summary>
    public const int LastFrame = 0xe9;
    /// <summary>The last frame this run of the loop ends at: 739c's literal, or 80062514 when 8004fe44 has bit 0x80.</summary>
    public int FinalFrame { get; } = LastFrame;
    /// <summary>8004fe47: nonzero keeps the pad from skipping (800769a4 tests it).</summary>
    public bool SkipLocked { get; }
    /// <summary>8004fe46: the game mode entered when the loop leaves (80073b9c..80073bac).</summary>
    public int Next { get; } = NextMode;
    public const int FirstFrame = 1, Sector = 0, AudioChannel = 1;
    /// <summary>800769a4: pad bits that skip (cross, start), and the held-button repeat delay.</summary>
    public const int SkipButtons = 0x40 | 0x800, RepeatDelay = 0x5a;

    /// <summary>8004fe45 + 2: the movie file (directory 0x18 + 1 numbering, as the field movie loop's file + 2).</summary>
    public int MovieFile { get; }
    /// <summary>800763bc: the directory holds the file (8004fe45 below its count), so the movie plays.</summary>
    public bool Plays { get; }
    /// <summary>7014: 0 while playing, 5..2 counting down after a skip, 1 when the loop leaves.</summary>
    public int Ending { get; private set; }
    public bool Ended => Ending == 1;
    public bool Skipped { get; private set; }
    /// <summary>80038d18 (volume, ticks): the sound driver's CD-input volume, which the skip fades to 0 over 10 ticks.</summary>
    public System.Action<int, int>? CdVolume { get; set; }
    private int _previous, _held, _delay = RepeatDelay;

    public XenoBootProgram(XenoDisc disc)
    {
        int selector = disc.DiscNumber == 1 ? 0x10 : 7;                                                          // 800198b8..800198d4
        MovieFile = selector + 2;                                                                                  // 80076510..8007651c
        int marker = disc.Directories[XenoDisc.MovieDirectory] - 1;                                               // 80028928(1)
        int count = marker >= 0 && marker < disc.Entries.Count && disc.Entries[marker].Size < 0 ? -disc.Entries[marker].Size : 0;
        Plays = selector < count;                                                                                  // 80076430
    }

    /// <summary>
    /// Game mode 6 entered from a battle (8001b77c..8001b808: end byte 1, 0x40 or 0x21 with 800d3338 set) after battle event
    /// op 27 (801e77e4) set its request: 8004fe44 = <paramref name="mode"/> | 0x80, 8004fe45 = <paramref name="selector"/>,
    /// 8004fe46 = 1 (the field mode next), 8004fe47 = <paramref name="skipLock"/>, 80062514 = <paramref name="lastFrame"/>.
    /// </summary>
    public XenoBootProgram(XenoDisc disc, int mode, int selector, int skipLock, int lastFrame) : this(disc, selector)
    {
        if ((mode & 0x80) != 0) FinalFrame = lastFrame;
        SkipLocked = skipLock != 0; Next = 1;
    }

    private XenoBootProgram(XenoDisc disc, int selector)
    {
        MovieFile = selector + 2;
        int marker = disc.Directories[XenoDisc.MovieDirectory] - 1;
        int count = marker >= 0 && marker < disc.Entries.Count && disc.Entries[marker].Size < 0 ? -disc.Entries[marker].Size : 0;
        Plays = selector < count;
    }

    /// <summary>800768d8: the decoder reports frame <paramref name="frame"/>; at the last frame the loop ends.</summary>
    public void Frame(int frame)
    {
        if (Ending == 0 && frame >= FinalFrame) Ending = 1;
    }

    /// <summary>80076a74 / 80076acc: the CD-input volume fades to 0 over 10 driver ticks (80038d18(0, 10)); the loop leaves
    /// four passes later (7014 = 5).</summary>
    private void Skip() { CdVolume?.Invoke(0, 10); Ending = 5; Skipped = true; }

    /// <summary>One pass of the movie loop (8007670c..8007682c): the pad step 800769a4 on the pad word, then the count-down.
    /// Returns true when the loop leaves this pass.</summary>
    public bool Pass(int pad)
    {
        int previous = _previous; _previous = pad;                                                                 // 800769a8..800769d0
        if (previous != pad || previous == 0) { _delay = RepeatDelay; _held = 0; }                                 // 80076a1c..80076a2c
        else if (++_held > _delay) { previous = 0; _delay = 1; _held = 0; }                                        // 800769e4..80076a28
        if (!SkipLocked && (previous & 0x40) == 0 && (pad & 0x40) != 0) Skip();                                    // 80076a30..80076a84
        if (!SkipLocked && (previous & 0x800) == 0 && (pad & 0x800) != 0) Skip();                                  // 80076a88..80076adc
        if (Ending == 1) return true;                                                                              // 80076814
        if (Ending > 1) Ending--;                                                                                  // 80076818..8007682c
        return false;
    }
}
