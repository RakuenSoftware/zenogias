using System;
using Godot;

namespace Xeno.Tests;

/// <summary>Runs the engine's screen polygon contracts (addons/wol_engine/scripts/ScreenPolygonContracts.cs, compiled into the
/// game project): placement, rejection and riding on the camera headless, then the rendered depth, blend and colour checks.</summary>
public partial class ScreenPolygonContractsScene : Node
{
    public override async void _Ready()
    {
        int code = 1;
        try
        {
            ScreenPolygonContracts.Run(this);
            if (DisplayServer.GetName() != "headless") await ScreenPolygonContracts.RunRendered(this);
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("WOL_SCREEN_POLYGON_CONTRACTS_FAIL " + error.Message); }
        GetTree().Quit(code);
    }
}
