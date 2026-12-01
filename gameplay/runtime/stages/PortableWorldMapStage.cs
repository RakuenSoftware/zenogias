// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Numerics;
using Wol.Engine.Host;
using Wol.Engine.Imaging;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Sound;
using Xeno.Ui;

namespace Xeno.Stages;

/// <summary>
/// Backend-free 3D world map stage driving <see cref="WorldMapProgram"/>, <see cref="WorldMapPackage"/>,
/// <see cref="WorldMapScene"/>, <see cref="WorldMapEncounters"/>, <see cref="PortableWorldMapMinimap"/>,
/// <see cref="PortableVramPictures"/>, and <see cref="IPortableFieldPresentation"/> with zero Godot references.
/// </summary>
public sealed class PortableWorldMapStage : IDisposable
{
    private readonly IGameHost _host;
    private readonly PortableStageMount _mount;
    private readonly PortableWorldMapMinimap _minimap;
    private readonly PortableVramPictures _vramPictures;
    private readonly WorldMapProgram _program;
    private readonly WorldMapPackage _package;
    private readonly WorldMapScene _scene;
    private readonly WorldMapEncounters _encounters;
    private readonly XenoWorld _world;
    private readonly XenoSound? _sound;
    private readonly Action<int, int> _onExitToField;
    private readonly Action<int> _onBattle;
    private double _accum;
    private bool _disposed;

    public int Configuration { get; }
    public WorldMapPackage Package => _package;
    public WorldMapScene Scene => _scene;
    public WorldMapEncounters Encounters => _encounters;
    public PsxVram Vram => _scene.Vram;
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
        _sound = sound;
        Configuration = configuration;
        _onExitToField = onExitToField;
        _onBattle = onBattle;

        _program = WorldMapProgram.Load(disc);
        _package = WorldMapPackage.Load(disc, configuration, _program);
        _scene = WorldMapScene.Load(disc, _package);
        _encounters = new WorldMapEncounters(_package, armed: true);
        _encounters.Enter();

        _mount = host.CreateStageMount($"WorldMap_{configuration}", inSubViewport: false, replaceExisting: false);
        _minimap = new PortableWorldMapMinimap(_mount.EffectsOverlay);
        _mount.Field.SetAffineTextures(320, 224);
        var (wmDoc, wmTextures) = PortableFieldDiscDocument.BuildWorldMap(_scene);
        _mount.Field.LoadField(wmDoc, wmTextures);
        _mount.Field.PresentationHz = 30f;
        _mount.Field.SetColourDepth(5);
        _mount.Field.PrepareEnvironment();
        _mount.Field.SetAmbientLight(new Rgba32(255, 255, 255, 255), linearColor: false);
        _mount.Field.CameraScriptMode = true;
        _vramPictures = new PortableVramPictures(_mount.Field, _scene.Pictures);

        var eye = new Vector3(0f, 18f, 28f);
        var target = Vector3.Zero;
        _mount.Field.SetCameraView(eye, target);
        _mount.Field.AdvancePresentation();
        _mount.Field.CommitPresentationFrame();
    }

    public void SetVisible(bool visible) => _mount.SetVisible(visible);

    public void Process(double delta)
    {
        if (Paused) return;
        _accum += delta * 30.0;
        while (_accum >= 1.0 - 1e-6)
        {
            _accum -= 1.0;
            StepFrame();
        }
    }

    public void StepFrame()
    {
        if (Paused) return;
        _encounters.Step(_world.NextRandom);
        if (_encounters.Formation >= 0)
        {
            int formation = _encounters.Formation;
            _encounters.Formation = -1;
            _onBattle(formation);
            return;
        }
        _vramPictures.Flush();
        _mount.Field.AdvancePresentation();
        _mount.Field.CommitPresentationFrame();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _vramPictures.Dispose();
        _minimap.Dispose();
        _mount.Dispose();
    }
}
