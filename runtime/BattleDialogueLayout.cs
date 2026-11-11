using Wol.Engine.World;

namespace Xeno;

/// <summary>The battle event dialogue window (801e6ce8) on the engine's dialogue presenter, shared by the disc battle host
/// and the converted battle presentation.</summary>
public static class BattleDialogueLayout
{
    /// <summary>The battle event window of 801e6ce8 for this style: width 12 per column + 0x18 (+0x40 with a portrait),
    /// 13 per line + 0x14; x 0x7fff centres it (0xa0 - width / 2), y 0x7fff puts it at 0x10, or 0x8c with flag 4; flag 8
    /// draws no window (8008f8f4 skipped); flag 1 puts the portrait on the right.</summary>
    public static DialogueStyle BattleLayout(this FieldDialogueStyle style, int messageColumns, int messageLines, uint flags, bool portrait, bool dismissOnConfirm = true)
    {
        var measure = style.Measure(messageColumns, messageLines, true, portrait);
        float x = style.X == 32767 ? 160 - measure.Width / 2 : (float)style.X, y = style.Y == 32767 ? ((flags & 4) != 0 ? 140 : 16) : (float)style.Y;
        return new(new(x, y), new(measure.Width, measure.Height), new(8, 8), Frameless: (flags & 8) != 0, ShowPortrait: portrait, PortraitRight: (flags & 1) != 0, DismissOnConfirm: dismissOnConfirm);
    }
}
