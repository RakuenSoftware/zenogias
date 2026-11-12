using System;
using Godot;
using Wol.Engine.World;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// Particles on the disc path: the templates are <see cref="XenoFieldState.Particles"/> (800b02cc..); fe 96 hands the
/// eight banks to the engine's particle groups (64 groups of eight banks, as 800a99a8 allocates), which emit, move and
/// draw them with the field's particle shapes; fe 97 stops an actor's groups.
/// </summary>
public sealed partial class XenoFieldHost
{
    public FieldParticles Particles => Field.Particles;
    /// <summary>800a98b4 looks for a free group among 64 (800b14b0).</summary>
    public const int ParticleGroups = 64;
    private bool _particlesPrepared;

    public void StartParticles(int actor)
    {
        if (!_particlesPrepared)
        {
            // Retail allocates each started group (count * 0xc0 bytes per bank, 80031bdc); the engine creates the
            // sprites of a group when a start needs them, up to its largest count.
            Span<int> capacities = stackalloc int[FieldParticles.Banks]; capacities.Fill(short.MaxValue);
            var prepared = Scene.PrepareParticles(capacities, ParticleGroups, onDemand: true);
            if (prepared != Error.Ok) throw new InvalidOperationException($"The field's particle groups cannot be prepared: {prepared}.");
            _particlesPrepared = true;
        }
        FieldParticleBank? first = null;
        foreach (var bank in Particles.Bank)
        {
            if (bank.Count == 0) continue;
            if (bank.Count < 0) throw new InvalidOperationException($"Particle bank with count {bank.Count}: 800a99a8 allocates a negative size.");
            first ??= bank;
            if (bank.Actor != first.Actor || bank.Space != first.Space || bank.Rig != first.Rig || bank.Bone != first.Bone)
                throw new InvalidOperationException($"Particle banks of one start emit from different actors or spaces ({first.Actor}/{first.Space} and {bank.Actor}/{bank.Space}); the engine's group has one emitter.");
        }
        if (first == null) return; // 800a99a8 copies the templates; no bank emits
        // Space (fe 8f mode): 0 the actor's heading, 1 a rig bone, 2 the actor's model, 3 its sprite (the converter's
        // mapping onto the engine spaces, heading a quarter turn from the engine's).
        var (space, startOrigin) = first.Space switch
        {
            0 => (ParticleSpace.Heading, false),
            1 => (ParticleSpace.Anchor, false),
            2 => (ParticleSpace.Model, true),
            3 => (ParticleSpace.Sprite, false),
            _ => throw new InvalidOperationException($"Particle emission space {first.Space} (fe 8f mode) is not one of 800aa1c0's four."),
        };
        // Mode 1 (800aa1c0 -> 801e72cc): the frame of rig slot +72's skeleton record +74.
        var (attachment, anchor) = space == ParticleSpace.Anchor ? RigRecordAnchor(first.Rig, first.Bone) : (Id(first.Actor), "");
        float headingOffset = space is ParticleSpace.Heading or ParticleSpace.Sprite ? -Mathf.Pi / 2 : 0;
        var reset = Scene.ResetParticles(attachment, space, anchor, headingOffset, startOrigin);
        if (reset != Error.Ok) throw new InvalidOperationException($"Particles of actor {first.Actor}: the engine refused the emitter ({reset}).");
        for (int index = 0; index < FieldParticles.Banks; index++)
        {
            var bank = Particles.Bank[index];
            if (bank.Count == 0) continue;
            var selected = Scene.SelectParticleBank(index, bank.Count, Math.Max(0, (int)bank.Delay), Math.Max(0, (int)bank.EmissionTicks));
            if (selected != Error.Ok) throw new InvalidOperationException($"Particle bank {index}: {selected}.");
            Describe(bank, Scene.CurrentParticleBank);
        }
        var started = Scene.StartParticles(Id(actor));
        // 800a99a8 returns -1 without starting when all groups run; the engine says OutOfMemory.
        if (started is not (Error.Ok or Error.OutOfMemory)) throw new InvalidOperationException($"Particles of actor {actor}: the engine did not start them ({started}).");
    }

    public void StopParticles(int actor, int mode) => Scene.StopParticles(Id(actor), immediate: mode != 0);

    /// <summary>A retail template as the engine's bank: positions and spreads 1/64 scene unit (y up), speed and gravity
    /// per 4096 of that, sizes 4096 = 1, colours 128 = 1 (deltas signed), angles 4096 per turn.</summary>
    private static void Describe(FieldParticleBank bank, ParticleBank engine)
    {
        const float Unit = 64f, Fine = 64f * 4096f;
        engine.StartDelay = bank.StartDelay; engine.EndDelay = Math.Max(1, (int)bank.EndDelay);
        engine.Shape = bank.Shape.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // 800a9ab8: the packet's rate bits are (blend + 1) & 3: 0 adds (rate 1), 1 subtracts (2), 2 adds a quarter (3, B + F/4,
        // drawn as an add of the quarter colour, as the model and sprite paths do), 3 mixes (0).
        engine.Blend = bank.Blend switch { 1 => "subtract", 3 => "mix", _ => "add" };
        float gain = bank.Blend == 2 ? .25f : 1f;
        engine.RangeMode = (bank.Flags & 0x40) != 0 ? "line" : (bank.Flags & 0x80) != 0 ? "circle" : "random";
        engine.RandomRotation = (bank.Flags & 1) != 0;
        engine.Depth = bank.Order <= 3 ? (ParticleDepth)bank.Order : throw new InvalidOperationException($"Particle depth order {bank.Order} (fe 93) has no drawing order.");
        engine.Start = new(bank.StartX / Unit, -bank.StartY / Unit, bank.StartZ / Unit);
        engine.End = new(bank.EndX / Unit, -bank.EndY / Unit, bank.EndZ / Unit);
        engine.Gravity = new(bank.GravityX / Fine, -bank.GravityY / Fine, bank.GravityZ / Fine);
        engine.Speed = bank.Speed / Fine; engine.SpeedScale = bank.SpeedScale;
        engine.StartRange = bank.StartRange / Unit; engine.EndRange = bank.EndRange / Unit;
        engine.Size = new(bank.Width / 4096f, bank.Height / 4096f); engine.SizeDelta = new(bank.WidthDelta / 4096f, bank.HeightDelta / 4096f);
        engine.Color = new(bank.Red / 128f * gain, bank.Green / 128f * gain, bank.Blue / 128f * gain);
        engine.ColorDelta = new((sbyte)bank.RedDelta / 128f * gain, (sbyte)bank.GreenDelta / 128f * gain, (sbyte)bank.BlueDelta / 128f * gain);
        engine.Angle = bank.Angle * Mathf.Tau / 4096;
        for (int view = 0; view < 8; view++) engine.ViewOffsets[view] = new(bank.Views[2 * view] / Unit, bank.Views[2 * view + 1] / Unit);
    }
}
