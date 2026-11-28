// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno;

/// <summary>
/// The converter keeps retail's y-down world as (x, -y, z) / 64, a reflection, while every retail 3D view is a proper
/// rotation: the field look-at 80073750 (rows r = up x f, u = f x r, f; up (0, 0x1000, 0) stored at 800af8a4 by
/// 80072658), the battle look-at 800bb844 (up 800c3730 = (0, 0x1000, 0)), the Battling view 80089a98 (up at 800898bc)
/// and the world map view (camera vector 80096f18 from RotMatrixYXZ 8004a92c). Drawing the converted coordinates with
/// an ordinary camera would show retail's picture left-right mirrored, so every Xeno scene draws through the engine's
/// mirrored view. There is one behaviour; the plain view exists only inside checks that prove the difference.
/// </summary>
public static class XenoHandedness
{
    public const bool MirrorView = true;
}
