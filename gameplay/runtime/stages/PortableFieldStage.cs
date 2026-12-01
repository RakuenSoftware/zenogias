// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Numerics;
using Wol.Engine.Host;
using Wol.Engine.World;
using Xeno.Disc;
using Xeno.Field;
using Xeno.Sound;
using Xeno.Ui;

namespace Xeno.Stages;

/// <summary>
/// Backend-free 3D field stage driving <see cref="FieldInterpreter"/>, <see cref="XenoFieldState"/>,
/// <see cref="PsxVram"/>, and <see cref="IPortableFieldPresentation"/> with zero Godot references.
/// </summary>
public sealed class PortableFieldStage : UnboundFieldHost, IDisposable
{
    public const int FieldHz = 30;
    public const int VblankHz = 60;

    private readonly IGameHost _host;
    private readonly PortableStageMount _mount;
    private readonly XenoDisc _disc;
    private readonly XenoWorld _world;
    private readonly XenoSound? _sound;
    private readonly PortableScreenPicture _screenPicture;
    private readonly FieldSceneData _sceneData;
    private readonly FieldInterpreter _interpreter;
    private readonly Action<int, int> _onFieldChange;
    private readonly Action<int, FieldBattleReturn?> _onBattle;
    private readonly Action<int> _onMenu;
    private readonly Action<int> _onWorldMap;
    private readonly Dictionary<int, string> _actorIds = new();
    private double _vblankAccum;
    private int _vblanks;

    public int FieldId => _sceneData.Field;
    public XenoFieldState State { get; }
    public PsxVram Vram => _sceneData.Vram;
    public IPortableFieldPresentation Presentation => _mount.Field;
    public bool Paused { get; set; }

    public PortableFieldStage(
        IGameHost host,
        XenoDisc disc,
        XenoWorld world,
        XenoSound? sound,
        int fieldId,
        int entry,
        Action<int, int> onFieldChange,
        Action<int, FieldBattleReturn?> onBattle,
        Action<int> onMenu,
        Action<int> onWorldMap)
    {
        _host = host;
        _disc = disc;
        _world = world;
        _sound = sound;
        _onFieldChange = onFieldChange;
        _onBattle = onBattle;
        _onMenu = onMenu;
        _onWorldMap = onWorldMap;

        _mount = host.CreateStageMount($"Field_{fieldId}", inSubViewport: false, replaceExisting: false);
        _screenPicture = new PortableScreenPicture(_mount.EffectsOverlay);

        var archive = FieldArchive.Load(disc, fieldId);
        _sceneData = FieldSceneSource.Load(disc, fieldId, FieldSharedResources.For(disc));
        var (doc, textures) = PortableFieldDiscDocument.Build(_sceneData);
        if (!_mount.Field.LoadField(doc, textures))
            throw new InvalidOperationException($"Failed to load portable field {fieldId}.");
        _mount.Field.PresentationHz = FieldHz;
        _mount.Field.SetColourDepth(5);
        _mount.Field.PrepareEnvironment();

        State = new XenoFieldState(fieldId, entry, DiscMenuCatalogs.For(disc));
        State.Control.Field = fieldId;
        foreach (var obj in _sceneData.Objects)
        {
            string id = obj.Id.ToString();
            _actorIds[obj.Id] = id;
            Positions[obj.Id] = new Fixed3(
                (int)Math.Round(obj.Position[0] * 64.0 * 65536.0),
                (int)Math.Round(-obj.Position[1] * 64.0 * 65536.0),
                (int)Math.Round(obj.Position[2] * 64.0 * 65536.0));
        }

        var variables = new FieldVariableBank(world.Variables, State.Variables);
        _interpreter = FieldInterpreter.ForArchive(archive, variables, this);
    }

    public void SetVisible(bool visible) => _mount.SetVisible(visible);

    public void StepVblank(int padWord)
    {
        if (Paused) return;
        _vblanks++;
        if ((_vblanks & 1) != 0) return;
        State.Input.SetButtons(padWord);
        _interpreter.Step();
        SyncActors();
        _mount.Field.AdvancePresentation();
        _mount.Field.CommitPresentationFrame();
    }

    public void Process(double delta, int padWord)
    {
        if (Paused) return;
        _vblankAccum += delta * VblankHz;
        while (_vblankAccum >= 1.0 - 1e-6)
        {
            _vblankAccum -= 1.0;
            StepVblank(padWord);
        }
    }

    private void SyncActors()
    {
        foreach (var (actor, pos) in Positions)
        {
            if (!_actorIds.TryGetValue(actor, out var id)) continue;
            var worldPos = new Vector3(pos.X / (64f * 65536f), -pos.Y / (64f * 65536f), pos.Z / (64f * 65536f));
            _mount.Field.SetActorPosition(id, worldPos);
        }
    }

    public override void FieldChangeRequested()
    {
        base.FieldChangeRequested();
        int nextField = Control.Field & 0x3fff;
        if (nextField == 1024)
            _onWorldMap(Control.Field);
        else
            _onFieldChange(Control.Field, 0);
    }

    public override void RequestBattle(int formation, FieldBattleReturn? destination)
    {
        base.RequestBattle(formation, destination);
        _onBattle(formation, destination);
    }

    public override void MoveImage(int x, int y, int width, int height, int dx, int dy)
    {
        base.MoveImage(x, y, width, height, dx, dy);
        Vram.Move(x, y, width, height, dx, dy);
    }

    public override void ClearImage(int x, int y, int width, int height, int red, int green, int blue)
    {
        base.ClearImage(x, y, width, height, red, green, blue);
        Vram.Fill(x, y, width, height, red, green, blue);
    }

    public override ushort[] StoreImage(int x, int y, int width, int height)
    {
        base.StoreImage(x, y, width, height);
        return Vram.Read(x, y, width, height);
    }

    public override void LoadImage(int x, int y, int width, int height, ushort[] words)
    {
        base.LoadImage(x, y, width, height, words);
        Vram.Write(x, y, width, height, words);
    }

    public void Dispose()
    {
        _screenPicture.Dispose();
        _mount.Dispose();
    }
}
