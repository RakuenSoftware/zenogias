// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using System.Reflection;
using Godot;
using Wol.Engine.Host;
using Wol.Engine.World;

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

    public override void _Ready()
    {
        try
        {
            // 1. Verify assembly isolation: Xeno.Gameplay.dll must have zero Godot references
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

            // 2. Mount GodotGameHost (which discovers XenoApp via [assembly: WolGameApp(typeof(XenoApp))])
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
                // Load Lahan Village (field 60) via PortableFieldStage
                app.EnterField(60, 0);
                if (app.FieldStage == null || app.FieldStage.FieldId != 60)
                    throw new InvalidOperationException("PortableFieldStage did not load field 60.");
                GD.Print($"XENO_PORTABLE_FIELD_OK field={app.FieldStage.FieldId}");

                // Open & close PortableMainMenu
                app.OpenMainMenu(0);
                if (app.MainMenu is not { IsOpen: true })
                    throw new InvalidOperationException("PortableMainMenu did not open.");
                app.MainMenu.Close();
                GD.Print("XENO_PORTABLE_MENU_OK");
            }
            else if (_ticks == 15 && !_verifiedBattle)
            {
                _verifiedBattle = true;
                // Load Duneman Isle battle 47.15 via PortableBattleStage
                app.EnterBattle(47, 15);
                if (app.BattleStage == null || app.BattleStage.Formation != 15)
                    throw new InvalidOperationException("PortableBattleStage did not load battle 47.15.");
                GD.Print($"XENO_PORTABLE_BATTLE_OK formation={app.BattleStage.Formation}");
            }
            else if (_ticks >= 25)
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
