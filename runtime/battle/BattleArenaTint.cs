// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>
/// The battle's one arena tint task (800c3560; effect f9 3a -> 800b639c -> 800b3cd4). Its level (+46) moves from where it
/// was (+40) to the goal (+42) over <see cref="Total"/> ticks (+38, 800b3b94: level = goal - (goal - start) * (remaining * 32
/// / total) / 32); when the count is spent and the level is 0 the task ends (800b3c2c: 800c3560 = 0, the arena lighting is
/// torn down by 800a6f98). Each drawn frame a changed level is handed to the arena lighting slot 0 (800b3c74 -> 800a6444:
/// 800c3aac + 6 * slot = enabled, <see cref="Word48"/>, 20h - level, <see cref="Word4a"/>, <see cref="Word4c"/>, <see cref="Word4e"/>).
/// Creation (800a5eb4) clears the four lighting slots and prepares the arena models' lighting.
/// </summary>
public sealed class BattleArenaTint
{
    public int Start, Goal, Level, Shown, Total, Remaining;
    /// <summary>+48 (u8 b4), +4a, +4c, +4e (s8 b0, b1, b2): the lighting bytes besides the level.</summary>
    public int Word48, Word4a, Word4c, Word4e;
    /// <summary>800c3aac.. slot 0 as 800a6444 last wrote it: enabled, then the five bytes.</summary>
    public (bool Enabled, int A, int B, int C, int D, int E) Slot;

    /// <summary>800b3b94: one step of the level; returns false when the task ends.</summary>
    public bool Tick()
    {
        if (Remaining != 0)
        {
            Remaining--;
            int ratio = (Remaining << 5) / Total, product = (Goal - Start) * ratio;
            Level = (short)(Goal - ((product < 0 ? product + 0x1f : product) >> 5));
            return true;
        }
        return Level != 0;
    }

    /// <summary>800b3c74: a level that changed since the last draw is handed to the lighting slot (800a6444); true then.</summary>
    public bool Draw()
    {
        if (Shown == Level) return false;
        Shown = Level;
        Slot = (true, Word48 & 0xff, (0x20 - Level) & 0xff, Word4a & 0xff, Word4c & 0xff, Word4e & 0xff);
        return true;
    }

    /// <summary>The clear colour live when the task was made (800a5eb4 saves the draw environments' colours into 800c3ac4,
    /// 800a63a4..800a6430): every apply tints this copy (800a6b78 copies it to 800c3ac8, 800a6f08 tints from there), and
    /// the end writes it back (800a64e4).</summary>
    public BattleClearColour SavedClear = BattleClearColour.Arena;
}

/// <summary>
/// The clear colour of the battle's two draw environments (800c4a39.. / 800c8aa9..): the arena's own as the arena loader set
/// it (<see cref="Arena"/>, 800b81a0 -> 800a5e9c), an explicit colour (sub 12's black), or the arena tint's result: 800a6884
/// with lighting slot <see cref="Tint"/> (mode, kept weight, offsets) applied to <see cref="Source"/>.
/// </summary>
public sealed record BattleClearColour(int Red, int Green, int Blue, bool IsArena = false, BattleClearColour? Source = null, (bool Enabled, int A, int B, int C, int D, int E) Tint = default)
{
    public static readonly BattleClearColour Arena = new(0, 0, 0, IsArena: true);
    public static readonly BattleClearColour Black = new(0, 0, 0);
}
