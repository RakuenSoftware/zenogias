// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

/// <summary>
/// 80059196 / 80059194 (gp+26h / gp+24h with gp 80059170; only 8001f530 writes them; 0 in the executable's image): the next
/// column and row of the rotating picture slots that drawing type 0eh's frames take. Kernel state the game keeps between
/// fields and battles; <see cref="XenoWorld.PictureSlots"/> owns it.
/// </summary>
public sealed class RotatingPictureSlots
{
    public int Column, Row;
    /// <summary>8001f530(width): a frame <paramref name="width"/> words wide takes the next column of the strip (300h + column,
    /// 140h + 40h * row); a strip past 40h words moves to the next row (after the third, the first).</summary>
    public (int X, int Y) Take(int width)
    {
        if ((short)(Column + width) > 0x40) { Column = 0; Row = (short)(Row + 1); if (Row >= 3) Row = 0; }
        var place = ((short)(Column + 0x300), (short)((Row << 6) + 0x140));
        Column = (short)(Column + width);
        return place;
    }
}
