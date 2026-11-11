namespace Xeno.Field;

/// <summary>
/// Field lifecycle and control words the scene/control opcodes read and write, in retail units:
/// 800b2176 the player-control hold (fe 54 sets -1, fe 53 clears it; the pad controller reads it), and the field
/// lifecycle words 800adbdc (field running) and 800adbe4 that the field main loop sets to -1 when a field starts
/// (80077fc8..80077fe4) and the field-change opcodes and the exit clear (56 800930b8, fe 84 800934d4, 71 80093630,
/// 80079514). The menu and compass switches 800b21d0 / 800b21d1 are <c>XenoFieldState</c>'s and are reached through
/// the host.
/// </summary>
public sealed class FieldControl
{
    /// <summary>800b2176 (s16): nonzero holds the player's control.</summary>
    public int PlayerHold;
    /// <summary>800adbdc: the field runs (cleared when it changes or exits).</summary>
    public int Running = -1;
    /// <summary>800adbe0: cleared, with 800adbdc, by the battle launches 71 (80093638) and fe 84 (800934dc).</summary>
    public int Prepared = -1;
    /// <summary>800adbe4: cleared by 56 (800930b8) while it hands over to the next field.</summary>
    public int Ready = -1;
    /// <summary>800adbec: -1 while the field stays; 98 / 12 clear it to leave for <see cref="Field"/>.</summary>
    public int Exit = -1;
    /// <summary>8004f34c: the field number (with its 0x4000 / 0x8000 graphics flags); 98 writes the destination.</summary>
    public int Field;
    /// <summary>800b0048 / 800afd14: the leaving style 12 selects (800a5c40 serves modes 0..6) and its frames; mode 2
    /// over 0x20 frames at field start (80070868 / 80070874) and again after each change (800a63bc).</summary>
    public int TransitionMode = 2, TransitionTicks = 0x20;
    /// <summary>800adb88: a battle was requested (71 / fe 84 store 1, the only value written besides 0); cleared only by field init (800707e8). fe 7f waits
    /// while it is set.</summary>
    public bool BattleRequested;
    /// <summary>800adc18: 4 at field init (8007088c), lowered once a frame to 0 by the music step 80078b5c (80078b9c..80078bb4);
    /// while it is not 0, fe 02 takes every actor as on screen.</summary>
    public int StartFrames = 4;

    /// <summary>80078b98..80078bb4: the frame's countdown of <see cref="StartFrames"/>.</summary>
    public void CountStartFrame() { if (StartFrames != 0) StartFrames--; }
}
