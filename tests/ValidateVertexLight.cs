using Godot;
using System;

namespace Xeno.Tests;

/// <summary>
/// Rendered run of the engine's vertex light contract (addons/wol_engine/scripts/VertexLightContracts.cs: the per-vertex
/// display-space light the GTE light conversion, scenes/field/GteLight.cs, sets for lit models) in this project, as the
/// engine checkout's own contract scenes do. Prints WOL_VERTEX_LIGHT_CONTRACTS_PASS or VERTEX_LIGHT_FAIL, then quits.
/// </summary>
public partial class ValidateVertexLight : Node
{
    public override async void _Ready()
    {
        try { await VertexLightContracts.Run(this); GetTree().Quit(0); }
        catch (Exception error) { GD.PrintErr("VERTEX_LIGHT_FAIL " + error); GetTree().Quit(1); }
    }
}
