using System;
using Godot;

namespace Xeno.Tests;

/// <summary>Runs the engine's ordering-table contracts (addons/wol_engine/scripts/OrderingTableContracts.cs, compiled into the
/// game project): refusals, the corners requirement and the override headless, then the rendered entry order and refusal.</summary>
public partial class OrderingTableContractsScene : Node
{
    public override async void _Ready()
    {
        int code = 1;
        try
        {
            OrderingTableContracts.Run(this);
            if (DisplayServer.GetName() != "headless") await OrderingTableContracts.RunRendered(this);
            code = 0;
        }
        catch (Exception error) { GD.PrintErr("WOL_ORDERING_TABLE_CONTRACTS_FAIL " + error.Message); }
        GetTree().Quit(code);
    }
}
