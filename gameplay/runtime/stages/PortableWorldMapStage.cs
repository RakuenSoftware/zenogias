// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Wol.Engine.Host;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Sound;
using Xeno.Ui;

namespace Xeno.Stages;

/// <summary>
/// Backend-free 3D world map stage driving <see cref="WorldMapProgram"/>,
/// <see cref="PortableWorldMapMinimap"/>, and <see cref="IPortableFieldPresentation"/> with zero Godot references.
/// </summary>
public sealed class PortableWorldMapStage : IDisposable
{
    private readonly IGameHost _host;
    private readonly PortableStageMount _mount;
    private readonly PortableWorldMapMinimap _minimap;
    private readonly WorldMapProgram _program;
    private readonly XenoWorld _world;
    private readonly Action<int, int> _onExitToField;
    private readonly Action<int> _onBattle;
    private double _accum;

    public int Configuration { get; }
    public IPortableFieldPresentation Presentation => _mount.Field;
    public bool Paused { get; set; }

    public PortableWorldMapStage(
        IGameHost host,
        XenoDisc disc,
        XenoWorld world,
        XenoSound? sound,
        int configuration,
        Action<int, int> onExitToField,
        Action<int> onBattle)
    {
        _host = host;
        _world = world;
        Configuration = configuration;
        _onExitToField = onExitToField;
        _onBattle = onBattle;
        _program = WorldMapProgram.Load(disc);
        _mount = host.CreateStageMount($"WorldMap_{configuration}", inSubViewport: false, replaceExisting: false);
        _minimap = new PortableWorldMapMinimap(_mount.EffectsOverlay);
        _mount.Field.PresentationHz = 30f;
        _mount.Field.SetColourDepth(5);
        _mount.Field.PrepareEnvironment();
    }

    public void SetVisible(bool visible) => _mount.SetVisible(visible);

    public void Process(double delta)
    {
        if (Paused) return;
        _accum += delta * 30.0;
        while (_accum >= 1.0 - 1e-6)
        {
            _accum -= 1.0;
            _mount.Field.AdvancePresentation();
            _mount.Field.CommitPresentationFrame();
        }
    }

    public void Dispose()
    {
        _minimap.Dispose();
        _mount.Dispose();
    }
}
