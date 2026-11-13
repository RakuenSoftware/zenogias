using System;
using System.Collections.Generic;
using Godot;
using Wol.Engine.World;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// Particles on the disc path: the templates are <see cref="XenoFieldState.Particles"/> (800b02cc..); fe 96 starts a group
/// from them (800a99a8) and fe 97 stops an actor's groups (800a98e8) in the field's one particle owner
/// (<see cref="FieldParticleGroups"/>), whose pass (800a9688, run from the frame's draw) emits, moves and projects them as
/// retail does. Each packet it links is drawn as a screen polygon at its ordering-table entry's depth.
/// </summary>
public sealed partial class XenoFieldHost
{
    public FieldParticles Particles => Field.Particles;
    private FieldParticleGroups? _particleGroups;
    /// <summary>The field's running particle groups (800c3918, 800b0108).</summary>
    public FieldParticleGroups ParticleGroups => _particleGroups ??= new FieldParticleGroups(Overlay);
    private const string ParticleKey = "field.particles";
    private readonly List<ScreenPolygon> _particlePolygons = new();
    private readonly List<int> _particleOrder = new();
    private bool _particlesShown;
    private bool _particlesHidden;
    /// <summary>Checks may hide the particle polygons for a capture (the pass still runs).</summary>
    public bool ParticlesHidden
    {
        get => _particlesHidden;
        set
        {
            _particlesHidden = value;
            if (value) HideParticles();
            else if (_particlePolygons.Count != 0 && Scene.ShowScreenPolygons(ParticleKey, _particlePolygons) == Error.Ok) _particlesShown = true;
        }
    }

    /// <summary>fe 96: 800a99a8(actor); with every group running it returns -1 and starts nothing.</summary>
    public void StartParticles(int actor) => ParticleGroups.Start(actor, Particles);

    /// <summary>fe 97 / the Gear boarding: 800a98e8(actor, mode).</summary>
    public void StopParticles(int actor, int mode) => ParticleGroups.Stop(actor, mode);

    private sealed class ParticleSource(XenoFieldHost host) : IFieldParticleSource
    {
        public int Random() => host.KernelRandom();
        public Fixed3 EntityPosition(int actor) => host.ActorPosition(actor);
        public int EntityFacing(int actor) => host.Actor(actor).Direction108;
        public int EntityScale(int actor) => (ushort)host.Actor(actor).ScaleX;
        public GteMatrix WholeMatrix(int actor) => (host.Interpreter ?? throw new InvalidOperationException("The particle pass needs the field interpreter's actors.")).ActorWholeMatrix(actor);
        public GteMatrix RigRecordFrame(int slot, int record) => host.RigRecordFrame(slot, record);
    }
    private ParticleSource? _particleSource;

    /// <summary>
    /// The frame's particle pass (800a9688, from the draw at 80075614, after the actors' draw pass): nothing while 800adb34
    /// suspends it (nothing is drawn either); otherwise the groups run with the view matrix 800afa64, the drawn view heading
    /// 800af98e and pitch 800b00b4, the GTE screen and the draw buffer 800adb08, and the packets they link are drawn.
    /// </summary>
    public void ParticleFrame(int buffer)
    {
        if (Control.ParticlesSuspended || _particleGroups == null) { _particlePolygons.Clear(); HideParticles(); return; }
        var view = Camera.ViewTaken ? Camera.ViewMatrix(Camera.ViewEye, Camera.ViewTarget) : Camera.ViewMatrix(Camera.EyeDrawn, Camera.TargetDrawn);
        _particleGroups.Frame(_particleSource ??= new ParticleSource(this), new FieldParticleView(view, Camera.DrawnViewHeading, Camera.DrawnPitch, Math.Max(1, Camera.Projection), FieldProjection.OffsetX, FieldProjection.OffsetY, buffer));
        PresentParticles(_particleGroups.Drawn);
    }

    private void HideParticles()
    {
        if (!_particlesShown) return;
        Scene.HideScreenPolygons(ParticleKey); _particlesShown = false;
    }

    /// <summary>
    /// The linked packets as screen polygons: corners in the 320x224 frame (GTE offset 160, 112), texels on the particle page
    /// (960, 256) through CLUT (256, 247) (<see cref="Xeno.Disc.FieldScenePictures.ParticlePicture"/>), the colour modulating
    /// the texel (0x80 leaves it) and the page's rate blending (0 half, 1 add, 2 subtract, 3 a quarter added). Each stands at
    /// its entry's view depth: entry e holds average SZ 16 e, and SZ is 64 x the world scale / 1000h x the scene depth
    /// (the view matrix carries the world scale). The GPU draws the table far entry first and, within an entry, the packet
    /// linked last first; the list keeps that order. The models' primitives of an entry stand at its front (FieldScene's ordering
    /// table, XenoFieldHost.ObjectPassOrders) and the particles half an entry behind: the object pass links before the particle
    /// pass, so within one entry the GPU draws the particles first and the models over them.
    /// </summary>
    private void PresentParticles(IReadOnlyList<FieldParticleDraw> drawn)
    {
        _particlePolygons.Clear();
        if (drawn.Count == 0) { HideParticles(); return; }
        var texture = Vram?.Texture(Xeno.Disc.FieldScenePictures.ParticlePicture) ?? throw new InvalidOperationException("The field has no particle page picture.");
        _particleOrder.Clear();
        // 800758b4: the drawn list starts at slot 800b21d4; a packet filed past it is never drawn.
        for (int index = 0; index < drawn.Count; index++) if (drawn[index].Entry <= Control.DrawBoundary) _particleOrder.Add(index);
        _particleOrder.Sort((a, b) => drawn[a].Entry != drawn[b].Entry ? drawn[b].Entry.CompareTo(drawn[a].Entry) : b.CompareTo(a));
        float depthPerEntry = 16f * 4096f / (64f * Math.Max(1, Camera.WorldScale));
        foreach (int index in _particleOrder)
        {
            var draw = drawn[index];
            var p = draw.Packet; var texels = draw.Particle.Texels;
            var (blend, gain, alpha) = SemiTransparency(draw.Blend, "800a8eac");
            var colour = new Color(p.R / 128f * gain, p.G / 128f * gain, p.B / 128f * gain, alpha);
            Vector2 Texel(int corner) => new(texels[2 * corner] / 256f, texels[2 * corner + 1] / 256f);
            Vector2 Screen(short x, short y) => new(x, y);
            _particlePolygons.Add(new ScreenPolygon(texture, [Screen(p.X0, p.Y0), Screen(p.X1, p.Y1), Screen(p.X2, p.Y2), Screen(p.X3, p.Y3)],
                [Texel(0), Texel(1), Texel(2), Texel(3)], [colour, colour, colour, colour], (draw.Entry + .5f) * depthPerEntry, blend));
        }
        if (_particlesHidden) return;
        var shown = Scene.ShowScreenPolygons(ParticleKey, _particlePolygons);
        if (shown != Error.Ok) throw new InvalidOperationException($"The field's particles could not be drawn: {shown}.");
        _particlesShown = true;
    }
}
