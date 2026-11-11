namespace Xeno.Field;

/// <summary>
/// One of the four retail dialogue window records (800c26b0 + 0x498*i) as the script side reads and writes them:
/// +0x3f4 flags, +0x3f6 closing, +0x3f8 age (0xffff = free), +0x3fc state (0 = closing), +0x3fe owner actor,
/// +0x400 window actor (the anchor 8007f8dc stores).
/// </summary>
public sealed class FieldDialogueWindow
{
    public ushort Flags;
    public short Closing;
    public ushort Age = 0xffff;
    public short State;
    public short Owner;
    public short Actor;
    /// <summary>+0x364 (800c2a14 + 0x498*i), the raw retail word: -1 when no choice runs (field entry 8007e014, the
    /// initialiser 8007fc3c, a confirm 80080218, the close 8007f77c), 0 while a9 (8009bd84) waits for a choice. a7
    /// (8009f620..8009f658) holds the player while any window's word is 0.</summary>
    public short Choice = -1;
}

/// <summary>
/// The dialogue window table and its allocation (field overlay 80080720 / 80080760 / 800807b4, lookup 8009cd18, open mask
/// 800b2174 / 8009ccf8). One owner for the window records: the interpreter's handlers allocate and close through it, the
/// runtime host binds each record to the engine's dialogue presenter.
/// </summary>
public sealed class FieldDialogueWindows
{
    public const int Count = 4;
    public readonly FieldDialogueWindow[] Windows = [new(), new(), new(), new()];
    /// <summary>800b2174: bit i set when window i was opened (8009ccf8).</summary>
    public ushort OpenMask;

    public FieldDialogueWindow this[int index] => Windows[index];

    /// <summary>8009f620: some window's +0x364 is 0 (a choice is waiting).</summary>
    public bool AnyChoosing()
    {
        foreach (var window in Windows) if (window.Choice == 0) return true;
        return false;
    }

    /// <summary>8009cd18: the first window whose owner is <paramref name="actor"/> and whose closing word is 0; -1 when none.</summary>
    public int Find(int actor)
    {
        for (int index = 0; index < Count; index++) if (Windows[index].Owner == actor && Windows[index].Closing == 0) return index;
        return -1;
    }

    /// <summary>80080720: a window is free (age 0xffff).</summary>
    public bool AnyFree()
    {
        foreach (var window in Windows) if (window.Age == 0xffff) return true;
        return false;
    }

    /// <summary>80080760: the window with the greatest age (the later one on a tie); 0xffff when every window is free.</summary>
    public int Oldest()
    {
        int age = 0, found = 0xffff;
        for (int index = 0; index < Count; index++)
        {
            int value = Windows[index].Age;
            if (value == 0xffff || value < age) continue;
            age = value; found = index;
        }
        return found;
    }

    /// <summary>800807b4: every used window ages by one; the first free window gets age 0 and is returned (0xffff when none).</summary>
    public int Allocate()
    {
        foreach (var window in Windows) if (window.Age != 0xffff) window.Age++;
        for (int index = 0; index < Count; index++)
            if (Windows[index].Age == 0xffff) { Windows[index].Age = 0; return index; }
        return 0xffff;
    }
}

/// <summary>
/// The arguments of 8007f8dc, the window initialiser 8009c5a8 calls: position (x, y), message, window record, size in
/// font cells (width in 4-pixel units, height in 14-pixel lines), owner and anchor actors, opener mode (0 d2/d4/fc, 3 f5),
/// facing (0 or 0x400: the tail side) and the style flags word.
/// </summary>
public readonly record struct FieldDialogueRequest(int X, int Y, int Message, int Window, int Width, int Height, int Owner, int Anchor, int Mode, int Facing, int Flags);
