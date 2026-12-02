// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.Numerics;
using Wol.Engine.World;
using Xeno.Battling;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Stages;

public sealed partial class PortableFieldStage
{
    private const float ParticleDepth = 0.5f;
    private FieldParticleGroups? _particleGroups;
    private ParticleSource? _particleSource;
    private readonly List<PortableScreenPolygon> _particlePolygons = new();

    public new FieldParticles Particles => State.Particles;
    private FieldParticleGroups ParticleGroups => _particleGroups ??= new FieldParticleGroups(_overlay);

    public new void StartParticles(int actor) => ParticleGroups.Start(actor, Particles);
    public new void StopParticles(int actor, int mode) => ParticleGroups.Stop(actor, mode);

    private sealed class ParticleSource(PortableFieldStage host) : IFieldParticleSource
    {
        public int Random() => host._world.NextRandom();
        public Fixed3 EntityPosition(int actor) => host.ActorPosition(actor);
        public int EntityFacing(int actor) => host.Actor(actor).Direction108;
        public int EntityScale(int actor) => (ushort)host.Actor(actor).ScaleX;
        public GteMatrix WholeMatrix(int actor) => host._interpreter.ActorWholeMatrix(actor);
        public GteMatrix RigRecordFrame(int slot, int record) => host.RigRecordFrame(slot, record);
        public GteMatrix? RigRecordFrameIfWritten(int slot, int record) => host.RigRecordFrameIfWritten(slot, record);
    }

    private void DrawnViewHeading()
    {
        var cam = State.Camera;
        cam.DrawnViewHeading = (short)(_arctangent.Atan2(cam.TargetDrawn.Z - cam.EyeDrawn.Z, cam.TargetDrawn.X - cam.EyeDrawn.X) - 0x400);
        int dx = (cam.TargetDrawn.X - cam.EyeDrawn.X) >> 16;
        int dz = (cam.TargetDrawn.Z - cam.EyeDrawn.Z) >> 16;
        int distance = BattlingMath.SquareRoot0(unchecked((short)dx * (short)dx + (short)dz * (short)dz));
        cam.DrawnPitch = _arctangent.Atan2(distance, (cam.TargetDrawn.Y - cam.EyeDrawn.Y) >> 16);
    }

    private void ParticleFrame(int buffer)
    {
        if (State.Control.ParticlesSuspended || _particleGroups == null)
        {
            if (_particlePolygons.Count > 0)
            {
                _particlePolygons.Clear();
                _mount.Field.HideScreenPolygons("particles");
            }
            return;
        }
        var cam = State.Camera;
        var view = cam.ViewTaken ? cam.ViewMatrix(cam.ViewEye, cam.ViewTarget) : cam.ViewMatrix(cam.EyeDrawn, cam.TargetDrawn);
        _particleGroups.Frame(
            _particleSource ??= new ParticleSource(this),
            new FieldParticleView(view, cam.DrawnViewHeading, cam.DrawnPitch, Math.Max(1, cam.Projection), FieldProjection.OffsetX, FieldProjection.OffsetY, buffer));
        PresentParticles(_particleGroups.Drawn);
    }

    private void PresentParticles(IReadOnlyList<FieldParticleDraw> drawn)
    {
        _particlePolygons.Clear();
        if (drawn.Count == 0)
        {
            _mount.Field.HideScreenPolygons("particles");
            return;
        }
        float depthPerEntry = 16f * 4096f / (64f * Math.Max(1, State.Camera.WorldScale));
        for (int i = 0; i < drawn.Count; i++)
        {
            var draw = drawn[i];
            if (draw.Entry > State.Control.DrawBoundary) continue;
            var p = draw.Packet;
            var texels = draw.Particle.Texels;
            var (blend, gain, alpha) = draw.Blend switch
            {
                0 => ("mix", 1f, 0.5f),
                1 => ("add", 1f, 1f),
                2 => ("subtract", 1f, 1f),
                3 => ("add", 0.25f, 1f),
                _ => ("mix", 1f, 1f),
            };
            var colour = new Vector4(p.R / 128f * gain, p.G / 128f * gain, p.B / 128f * gain, alpha);
            Vector2 Texel(int c) => new(texels[2 * c] / 256f, texels[2 * c + 1] / 256f);
            _particlePolygons.Add(new PortableScreenPolygon(
                Points: [new(p.X0, p.Y0), new(p.X1, p.Y1), new(p.X2, p.Y2), new(p.X3, p.Y3)],
                Colours: [colour, colour, colour, colour],
                Uvs: [Texel(0), Texel(1), Texel(2), Texel(3)],
                TextureName: FieldScenePictures.ParticlePicture,
                Blend: blend,
                Order: draw.Entry,
                Depth: (draw.Entry + ParticleDepth) * depthPerEntry));
        }
        if (_particlePolygons.Count == 0)
            _mount.Field.HideScreenPolygons("particles");
        else
            _mount.Field.ShowScreenPolygons("particles", _particlePolygons);
    }
}
