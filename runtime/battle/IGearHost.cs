namespace Xeno.Battle;

/// <summary>What the Gear interpreter asks of the scene it runs in (battle: the battle's Gear presentation and action
/// state; field: the field's rig actor). Retail's two copies of the interpreter (battle overlay 800aad54, field mecha
/// module 801e39f0) differ only in these calls; the handlers are written once.</summary>
public partial interface IGearHost
{
    /// <summary>The ground height under (x, z) from the hint triangle (battle 800a5914/800a579c/800a5870; the triangle
    /// is kept at controller +1e); returns (triangle or -1, height or <paramref name="y"/> when none).</summary>
    (int Triangle, int Height) Ground(int x, int y, int z, int hint);
    /// <summary>Kernel random 8003fa38 (0..7fff).</summary>
    int Random();
}
