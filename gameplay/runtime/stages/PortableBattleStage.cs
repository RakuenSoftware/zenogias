// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Numerics;
using Wol.Engine.Host;
using Wol.Engine.PS1;
using Wol.Engine.World;
using Xeno.Combat;
using Xeno.Disc;
using Xeno.Sound;

namespace Xeno.Stages;

/// <summary>
/// Backend-free 3D battle stage driving <see cref="BattleEncounter"/>, <see cref="BattleArenaSource"/>,
/// <see cref="Ps1GteLight"/>, and <see cref="IPortableFieldPresentation"/> with zero Godot references.
/// </summary>
public sealed class PortableBattleStage : IDisposable
{
    private readonly IGameHost _host;
    private readonly PortableStageMount _mount;
    private readonly BattleArenaData _arena;
    private readonly Action<BattlePhase> _onFinished;
    private double _accum;

    public int Formation { get; }
    public PsxVram Vram { get; } = new();
    public BattleEncounter Encounter { get; }
    public IPortableFieldPresentation Presentation => _mount.Field;
    public bool Finished { get; private set; }

    public PortableBattleStage(
        IGameHost host,
        XenoDisc disc,
        XenoWorld world,
        XenoSound? sound,
        int field,
        byte[] encounters,
        int formation,
        Action<BattlePhase> onFinished)
    {
        _host = host;
        Formation = formation;
        _onFinished = onFinished;
        _mount = host.CreateStageMount($"Battle_{field}_{formation}", inSubViewport: false, replaceExisting: false);

        byte[] row = BattleArenaSource.Formation(encounters, formation);
        _arena = BattleArenaSource.Load(disc, row, Vram);
        var (doc, textures) = PortableFieldDiscDocument.BuildArena(_arena);
        if (!_mount.Field.LoadField(doc, textures))
            throw new InvalidOperationException($"Failed to load portable battle arena for {field}.{formation}.");
        _mount.Field.PresentationHz = 30f;
        _mount.Field.SetColourDepth(5);
        _mount.Field.PrepareEnvironment();

        var light = Ps1GteLight.Convert((0.45, 0.45, 0.45), (0.55, 0.55, 0.55), new Vector3(504, 4033, -504));
        _mount.Field.PrepareDirectionalLight("gte0");
        _mount.Field.SetAmbientLight(Ps1GteLight.ToRgba32(light.LinearAmbient), linearColor: true);
        _mount.Field.SetDirectionalLight("gte0", Ps1GteLight.ToRgba32(light.LinearDirectional), light.DirectionNormalized, linearColor: true);
        _mount.Field.SetVertexLight(new PortableVertexLight(
            light.VertexAmbient,
            [light.VertexDirectionScaled],
            [light.VertexColour],
            Ps1GteColourSteps.Normal,
            Ps1GteColourSteps.Shade,
            Ps1GteColourSteps.Limit));

        Encounter = BattleEncounter.FromDisc(world, disc, field, encounters, formation);
    }

    public void Process(double delta)
    {
        if (Finished) return;
        _accum += delta * 30.0;
        while (_accum >= 1.0 - 1e-6 && !Finished)
        {
            _accum -= 1.0;
            _mount.Field.AdvancePresentation();
            _mount.Field.CommitPresentationFrame();
            if (Encounter.State.Phase is BattlePhase.Victory or BattlePhase.Defeat or BattlePhase.Escaped)
            {
                Finished = true;
                _onFinished(Encounter.State.Phase);
            }
        }
    }

    public void Dispose() => _mount.Dispose();
}
