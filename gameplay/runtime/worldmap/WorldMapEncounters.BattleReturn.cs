// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno;

/// <summary>
/// The map's return from a battle, one routine for every owner of the map's memory.
/// <para>The map comes back as game module 3 through the module runner 80019acc, which first zeroes the module's bss
/// (80019b4c..80019b64: record 800180bc {80070cfc, 8009bbb0, 8009d80c, 1}; 80019560 clears 8009bbb4..8009d80c inclusive), then
/// runs the entry 80070cfc: 80070f78 sets 8009c894 = 1 (the arrival word's bit 0x8000), and the playable set-up 80072238 takes
/// the battle branch. What the map's owners hold after it, word by word (the audit, with every writer from wm.asm):</para>
/// <list type="bullet">
/// <item>restored by 8007565c (80072424) from the block 80075460 saved at 8005a4e4: the task list (0x2000 bytes: every slot's
/// record, so slots 9 and 10's camera words, the party, Gear and ship tasks and the object tasks), the party's place 8009d55c and
/// the arrival place 8009c5ac (both from +0x2000..+0x200c), the followed heading 8009d52c, the encounter period 8009be40 /
/// timers in use 8009bcc4 / countdown 8009d64c / timers 8009c854, the trail 8009cec4..8009d143 and its cursor 8009d154, the
/// camera angles 8009bd38..8009bd3f, the distance 8009d3f0, the screen offset 8009be0c, the words 8009c838 / 8009c83c, the
/// terrain window 8009bbb4..8009bbc3 and the camera target 8009be28..8009be37. +0x200c (8009c5b8 / 8009d568) and +0x22f8
/// (8009be34) are never written by the save; 8005c4f0 / 8005c7dc lie in the executable's bss and no exe, field, map, battle
/// or mecha code writes them, so they restore 0, which the owners hold already;</item>
/// <item>rewritten by the set-up: encounters on 8009d554 (80071308), the fade 8009cca4 = 2 / 8009d3cc = 4 / 8009c178 = 1
/// (80072320, 8007232c, 8007236c) and slot 0's resume 800923a8 (<see cref="Enter"/>); the draw clock 8009c5bc = 0 and wave
/// phase 8009c618 = 0x400 (80097cb8 at 80072548: <see cref="WorldMapSurfaceClock.Reset"/>); the effect emitters: the record
/// files are read again (80071ef0 at 80072298, [8009bcc0] = metadata + 0x18 at 800735e4), 80088f64 (800724a8) clears them and
/// allocates the particles anew ([8009bdf4]), and 8007290c..8007292c starts group 0xe again on configuration index 0
/// (<see cref="StartEffects"/>); the travel mode 8009be10 (80075d4c at 8007242c); the terrain draw form 8009d144 = 0
/// (8007235c);</item>
/// <item>rewritten by the resume inits the set-up registers (80072784..80072908): slots 0..8 and 12..14 and the configuration's
/// object tasks (<see cref="ResumeTasks"/>, <see cref="ResumeSeaObjects"/>); 80092be4 / 80092df8 write the shown name 8009bd24
/// and message 8009ce68 = -1;</item>
/// <item>zero with no writer before use: the cylinder list 8009be6c, its count 8009bd04, the hit 8009d738 / owner 8009bd60 and
/// the Thames's headings 8009cd68 (<see cref="ResumeSeaObjects"/>); the encounters due 8009d80c (80075280 is the timer reset,
/// which 80072968 skips on this path; 80071868 clears it after each check); the L2+R2 words 8009c7e8 / 8009bd34 / 8009cec0
/// (80072348 / 80072354 / 80072344 store 0, 80090a18 rebuilds them at the movers' pad reads); the camera record 8009bd40 and the
/// up vector 8009bd50 (slot 10's 80096f18 fills them each frame before slot 14 reads them), and the view 8009c808 (only the
/// draw task 80071a58 builds it, 80071a78 / 80071a90).</item>
/// </list>
/// </summary>
public sealed partial class WorldMapEncounters
{
    /// <summary>The arrival mode the set-up ran for (<see cref="StartEffects"/>), which the battle return's set-up runs for
    /// again (80070fe8: 8009c5a8 = the arrival word less bit 0x8000).</summary>
    private int _setUpMode = -1;

    /// <summary>8009c7e8 as the last pad read left it (L2 and R2 held together).</summary>
    public bool ToggleHeld => _toggleHeld;

    /// <summary>The map's state after a battle, as the module's cleared bss, the saved block and the set-up leave it (see the
    /// type's remarks for every word). The next map frame runs the resume inits.</summary>
    public void ReturnFromBattle()
    {
        Enter(); Due = 0; _toggleHeld = false;
        Surface.Reset();
        if (_setUpMode >= 0) StartEffects(_setUpMode);
        Camera?.ReturnFromBattle();
        ResumeTasks(); ResumeSeaObjects();
    }
}
