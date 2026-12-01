// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Godot;
using Wol.Engine.Host;
using Xeno.Battling;

namespace Xeno.Tests;

/// <summary>
/// Headless Godot verification that Xeno runs end-to-end through <see cref="GodotGameHost"/> and
/// <see cref="XenoApp"/> with zero Godot references in <c>Xeno.Gameplay.dll</c>.
/// </summary>
public partial class PortableRuntimeContracts : Node
{
    private GodotGameHost? _host;
    private int _ticks;
    private bool _verifiedField;
    private bool _verifiedBattle;
    private bool _verifiedWorldMap;
    private bool _verifiedBattling;

    public override void _Ready()
    {
        try
        {
            var gameplayAsm = typeof(XenoApp).Assembly;
            var hostAsm = typeof(EngineBootstrap).Assembly;
            if (gameplayAsm == hostAsm)
                throw new InvalidOperationException("Xeno.Gameplay must be a separate assembly from Xeno.");
            foreach (var r in gameplayAsm.GetReferencedAssemblies())
            {
                if (r.Name is not { } name || (!name.StartsWith("System", StringComparison.Ordinal) && name != "WolEngine.Core" && name != "WolEngine.PS1"))
                    throw new InvalidOperationException("Xeno.Gameplay depends on a forbidden assembly: " + r.Name);
            }
            GD.Print("XENO_ISOLATION_OK");

            _host = new GodotGameHost { Name = "Host" };
            AddChild(_host);
            if (_host.App is not XenoApp app)
                throw new InvalidOperationException("GodotGameHost did not instantiate XenoApp.");
            GD.Print($"XENO_HOST_BOOT_OK title={app.Descriptor.Title} discs={app.Descriptor.DiscCount}");
        }
        catch (Exception ex)
        {
            GD.PushError("XENO_PORTABLE_CONTRACTS_FAIL: " + ex);
            GetTree().Quit(1);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_host?.App is not XenoApp app) return;
        try
        {
            _ticks++;
            if (_ticks == 5 && !_verifiedField)
            {
                _verifiedField = true;
                app.EnterField(60, 0);
                if (app.FieldStage == null || app.FieldStage.FieldId != 60)
                    throw new InvalidOperationException("PortableFieldStage did not load field 60.");
                GD.Print($"XENO_PORTABLE_FIELD_OK field={app.FieldStage.FieldId}");

                app.OpenMainMenu(0);
                if (app.MainMenu is not { IsOpen: true })
                    throw new InvalidOperationException("PortableMainMenu did not open.");
                app.MainMenu.Close();
                GD.Print("XENO_PORTABLE_MENU_OK");
            }
            else if (_ticks == 15 && !_verifiedBattle)
            {
                _verifiedBattle = true;
                app.EnterBattle(47, 15);
                if (app.BattleStage == null || app.BattleStage.Formation != 15)
                    throw new InvalidOperationException("PortableBattleStage did not load battle 47.15.");
                GD.Print($"XENO_PORTABLE_BATTLE_OK formation={app.BattleStage.Formation}");
            }
            else if (_ticks == 25 && !_verifiedWorldMap)
            {
                _verifiedWorldMap = true;
                app.EnterWorldMap(0);
                if (app.WorldMapStage == null || app.WorldMapStage.Configuration != 0)
                    throw new InvalidOperationException("PortableWorldMapStage did not load configuration 0.");
                GD.Print($"XENO_PORTABLE_WORLDMAP_OK config={app.WorldMapStage.Configuration}");
            }
            else if (_ticks == 35 && !_verifiedBattling)
            {
                _verifiedBattling = true;
                app.EnterBattling(new BattlingRequest(BattlingLaunch.Bout, BattlingRule.Bout, 0, 1, 1, 0));
                if (app.BattlingStage == null)
                    throw new InvalidOperationException("PortableBattlingStage did not start.");
                GD.Print("XENO_PORTABLE_BATTLING_OK");
            }
            else if (_ticks >= 45)
            {
                GD.Print("XENO_PORTABLE_CONTRACTS_PASS");
                GetTree().Quit(0);
            }
        }
        catch (Exception ex)
        {
            GD.PushError("XENO_PORTABLE_CONTRACTS_FAIL: " + ex);
            GetTree().Quit(1);
        }
    }
}
