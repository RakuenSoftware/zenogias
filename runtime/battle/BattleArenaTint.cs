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

    /// <summary>800b3c74: a level that changed since the last draw is handed to the lighting slot (800a6444).</summary>
    public void Draw()
    {
        if (Shown == Level) return;
        Shown = Level;
        Slot = (true, Word48 & 0xff, (0x20 - Level) & 0xff, Word4a & 0xff, Word4c & 0xff, Word4e & 0xff);
    }
}
