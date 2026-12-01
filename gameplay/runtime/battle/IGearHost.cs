// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Battle;

/// <summary>What the Gear interpreter asks of the scene it runs in (battle: the battle's Gear presentation and action
/// state; field: the field's rig actor). Retail's two copies of the interpreter (battle overlay 800aad54, field mecha
/// module 801e39f0) differ only in these calls; the handlers are written once.</summary>
public partial interface IGearHost
{
    /// <summary>The ground height under (x, z) from the hint triangle (battle 800a5914/800a579c/800a5870; the triangle
    /// is kept at controller +1e); returns (triangle or -1, height or <paramref name="y"/> when none).</summary>
    (int Triangle, int Height) Ground(int x, int y, int z, int hint);
    /// <summary>The landing's ground (+54 resume): battle 800aafe0 walks the arena terrain from the hint triangle +1e
    /// (800a5914 / 800a579c / 800a5870, the triangle kept at +1e; 0 without one); the field copy 801e3c6c reads the
    /// controller's own s16 +60.</summary>
    int LandingGround(GearController controller, int x, int z);
    /// <summary>The ground the root follows each frame (800aff9c): battle walks the terrain from +1e (kept there; the
    /// root's own y without a triangle); the field copy 801e7298 takes the controller's s16 +60 as it is.</summary>
    int FollowGround(GearController controller, int x, int y, int z);
    /// <summary>Kernel random 8003fa38 (0..7fff).</summary>
    int Random();
}
