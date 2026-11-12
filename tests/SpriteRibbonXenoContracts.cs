using Godot;
using System;

namespace Xeno.Tests;

/// <summary>The engine's sprite ribbon contract (<see cref="SpriteRibbonEngineChecks"/>) in the game's process.</summary>
public partial class SpriteRibbonXenoContracts : Node
{
    public override void _Ready()
    {
        try
        {
            SpriteRibbonEngineChecks.Run(this);
            GD.Print("XENO_SPRITE_RIBBON_PASS engine_contract=1");
            GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GD.Print("XENO_SPRITE_RIBBON_FAIL " + error.Message); GetTree().Quit(1); }
    }
}
