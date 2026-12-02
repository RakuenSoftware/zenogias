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
    private int _heldPad;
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
        _mount.Field.SetCameraPerspective(45f, 0.5f, 8192f);
        _vramPictures = new PortableVramPictures(_mount.Field, _scene.Pictures);

        int entry = _world.Variables.Read(2, false);
        bool entryValid = false;
        foreach (var e in _package.Entries) { if (e.Id == entry) { entryValid = true; break; } }
        if (!entryValid && _package.Entries.Length > 0) entry = _package.Entries[0].Id;
        var arrival = WorldMapArrivalRoutine.Resolve(_world.WorldMap, _package, entry, 0, battleReturn: false, travelMode: 1);
        _encounters.BeginFoot(_world, arrival);
        _encounters.StartCamera(_encounters.TravelMode, arrival.Heading);
        BindPlayerSprite(disc);
        SyncCamera();
        _mount.Field.AdvancePresentation();
        _mount.Field.CommitPresentationFrame();
    }

    public void SetVisible(bool visible) => _mount.SetVisible(visible);

    public void Process(double delta, int padWord = 0)
    {
        if (_disposed || Paused) return;
        _accum += delta * 30.0;
        while (!_disposed && !Paused && _accum >= 1.0 - 1e-6)
        {
            _accum -= 1.0;
            StepFrame(padWord);
        }
    }

    public void StepFrame(int padWord = 0)
    {
        if (_disposed || Paused) return;
        int pressed = padWord & ~_heldPad;
        _heldPad = padWord;
        int heading = _encounters.Leader?.Heading ?? 0;
        int camYaw = _encounters.Camera?.Yaw ?? 0;
        _encounters.CameraFrame(padWord, heading);
        if (_encounters.Leader != null)
        {
            int prevX = _encounters.Leader.X, prevZ = _encounters.Leader.Z;
            _encounters.AdvanceFoot(_world, padWord, pressed, (camYaw + 0x800) & 0xfff, busy: false);
            if (_mount.Field.HasActor("player"))
                _mount.Field.SetActorAnimation("player", (_encounters.Leader.X != prevX || _encounters.Leader.Z != prevZ) ? "walk" : "idle");
            if (_encounters.Leader.Confirmed && _encounters.Leader.Record >= 0)
            {
                int idx = 0;
                foreach (var exit in _package.FieldExits())
                {
                    if (idx++ == _encounters.Leader.Record)
                    {
                        _onExitToField(exit.Field, exit.Entry);
                        return;
                    }
                }
            }
        }
        else if (_encounters.Ship != null || _encounters.Gear != null)
            _encounters.AdvanceControl(_world, padWord, pressed, camYaw, busy: false);
        _encounters.Step(_world.NextRandom);
        if (_encounters.Formation >= 0)
        {
            int formation = _encounters.Formation;
            _encounters.Formation = -1;
            _onBattle(formation);
            return;
        }
        SyncCamera();
        _vramPictures.Flush();
        _mount.Field.AdvancePresentation();
        _mount.Field.CommitPresentationFrame();
    }

    private void SyncCamera()
    {
        var cam = _encounters.Camera;
        if (cam == null)
        {
            _mount.Field.SetCameraView(new Vector3(0f, 18f, 28f), Vector3.Zero);
            return;
        }
        int lx = _encounters.Leader != null ? _encounters.Leader.X : cam.Target[0];
        int lz = _encounters.Leader != null ? _encounters.Leader.Z : cam.Target[2];
        float tx = (lx / 4096f) / 64f;
        float ty = -(_package.GroundHeight(lx, lz) / 4096f) / 64f;
        float tz = -(lz / 4096f) / 64f;
        float yaw = cam.Yaw * (MathF.PI * 2f / 4096f);
        float dist = 16f;
        var target = new Vector3(tx, ty, tz);
        if (_mount.Field.HasActor("player"))
            _mount.Field.SetActorPosition("player", target + new Vector3(0f, 0.25f, 0f));
        var rec = _program.MapRecords[Configuration];
        float worldW = Math.Max(1f, rec.ChunksX * 2048f);
        float worldD = Math.Max(1f, rec.ChunksZ * 2048f);
        float mx = ((lx / 4096f) / worldW) * 64f;
        float my = ((lz / 4096f) / worldD) * 64f;
        _minimap.Show(_scene.MinimapPicture, new Vector2(248f, 152f), new Vector2(64f, 64f), new Vector2(Math.Clamp(mx, 0f, 64f), Math.Clamp(my, 0f, 64f)));
        var eye = target + new Vector3(MathF.Sin(yaw) * dist, dist * 0.85f, MathF.Cos(yaw) * dist);
        _mount.Field.SetCameraView(eye, target);
    }

    private void BindPlayerSprite(XenoDisc disc)
    {
        if (!_mount.Field.HasActor("player")) _mount.Field.AddActor("player", -1, Vector3.Zero);
        int leaderId = _world.PartyIdentity(0);
        if (leaderId < 0 || leaderId >= 11) leaderId = 0;
        var bank = new SpriteBank(XenoDisc.Unpack(disc.DirectoryFile(XenoDisc.FileTableDirectory, leaderId + 3)));
        var sprVram = new PsxVram();
        var words = bank.PaletteWords(0);
        if (words.Length > 0) sprVram.Write(0, 0x1e0, words.Length, 1, words);
        var sheet = new SpriteSheet(sprVram, (0x300, 0), null, (0, 0x1e0));
        var built = PortableCharacterBankBuilder.FromSpriteBank(bank, SpriteHost.Field, sheet, 0, $"wm_p{leaderId}", pixelSize: 0.03f);
        if (built.Bank.Frames.Count > 0)
        {
            _mount.Field.SetCharacter("player", built.Bank, built.Images);
            _mount.Field.SetActorVisible("player", true);
            _mount.Field.SetCharacterVisibility("player", true);
            _mount.Field.SetActorAnimation("player", "idle");
        }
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
