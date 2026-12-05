// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// Particle opcodes: fe 8f / fe c2 reset the eight emitter templates, fe 90 selects and sizes a bank, fe 91..fe 95,
/// fe a5, fe bd, fe c8 / fe c9 fill it (<see cref="IFieldHost.Particles"/>, 800b02cc..), fe 96 starts a group of the
/// running actor from the templates and fe 97 stops the actor's groups (both drawn by the host's engine). Every one
/// adds 4 to the run budget 800afc7c. In the fe table the retail handler sees the PC on the second byte, so its operand
/// offsets and advances are one less than here.
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterParticles()
    {
        Register(0x18f, static vm =>                                                                               // 80088790
        {
            int actor = vm.ActorOperand(2);
            vm.ResetParticles(actor == 0xff ? 0 : actor, actor == 0xff ? 0 : actor, 3);
            vm.Advance(9);
        });
        // fe c2 (80088674): as fe 8f with an immediate-or-variable actor; 800b2374 keeps the operand as read (0xff is
        // not replaced there), the banks get the replaced actor.
        Register(0x1c2, static vm =>
        {
            int read = vm.ImmediateOrVariable(2);
            vm.ResetParticles(read == 0xff ? 0 : read, read, 4);
            vm.Advance(10);
        });
        Register(0x190, static vm =>                                                                               // 80089004
        {
            var particles = vm.Host.Particles;
            particles.Selected = vm.ImmediateOrVariable(2);
            var bank = vm.BeginParticleBank();
            bank.SpeedScale = 1;
            bank.Actor = (short)particles.ResetActor;
            bank.Word00 = 0;
            particles.BankActor = bank.Actor;
            bank.Angle = 0;
            bank.Count = (short)vm.ImmediateOrVariable(4);
            bank.Delay = (short)vm.ImmediateOrVariable(6);
            bank.EmissionTicks = (short)vm.ImmediateOrVariable(8);
            System.Array.Clear(bank.Views);                                                                        // 8008861c
            vm.EndParticleBank();
            vm.Budget += 4; vm.Advance(10);
        });
        Register(0x191, static vm =>                                                                               // 80089174
        {
            var bank = vm.BeginParticleBank(); int flags = vm.U8(14);
            bank.StartX = (short)vm.Operand(2, flags, 0x80); bank.StartY = (short)vm.Operand(4, flags, 0x40); bank.StartZ = (short)vm.Operand(6, flags, 0x20);
            bank.EndX = (short)vm.Operand(8, flags, 0x10); bank.EndY = (short)vm.Operand(10, flags, 0x08); bank.EndZ = (short)vm.Operand(12, flags, 0x04);
            vm.EndParticleBank();
            vm.Budget += 4; vm.Advance(15);
        });
        Register(0x192, static vm =>                                                                               // 80089374
        {
            var bank = vm.BeginParticleBank(); int flags = vm.U8(14);
            bank.Speed = vm.Operand(2, flags, 0x80);
            bank.GravityX = (short)vm.Operand(4, flags, 0x40); bank.GravityY = (short)vm.Operand(6, flags, 0x20); bank.GravityZ = (short)vm.Operand(8, flags, 0x10);
            bank.StartRange = (short)vm.Operand(10, flags, 0x08); bank.EndRange = (short)vm.Operand(12, flags, 0x04);
            vm.EndParticleBank();
            vm.Budget += 4; vm.Advance(15);
        });
        Register(0x193, static vm =>                                                                               // 80089574
        {
            var particles = vm.Host.Particles; var bank = vm.BeginParticleBank();
            bank.StartDelay = (short)vm.ImmediateOrVariable(2);
            bank.EndDelay = (short)vm.ImmediateOrVariable(4);
            bank.Shape = (short)vm.ImmediateOrVariable(6);
            int rotation = vm.ImmediateOrVariable(8), order = vm.ImmediateOrVariable(10);
            bank.Flags = (ushort)(rotation | order << 1 | particles.Mode);
            bank.Rig = (short)particles.Rig; bank.Bone = (short)particles.Bone;
            vm.EndParticleBank();
            vm.Budget += 4; vm.Advance(12);
        });
        Register(0x194, static vm =>                                                                               // 800896d4
        {
            var bank = vm.BeginParticleBank(); int flags = vm.U8(10);
            bank.Width = (short)vm.Operand(2, flags, 0x80); bank.Height = (short)vm.Operand(4, flags, 0x40); bank.Depth = 0;
            bank.WidthDelta = (short)vm.Operand(6, flags, 0x20); bank.HeightDelta = (short)vm.Operand(8, flags, 0x10); bank.DepthDelta = 0;
            vm.EndParticleBank();
            vm.Budget += 4; vm.Advance(11);
        });
        Register(0x195, static vm =>                                                                               // 80089880
        {
            var bank = vm.BeginParticleBank(); int flags = vm.U8(14);
            bank.Red = (byte)vm.Operand(2, flags, 0x80); bank.Green = (byte)vm.Operand(4, flags, 0x40); bank.Blue = (byte)vm.Operand(6, flags, 0x20);
            bank.RedDelta = (byte)vm.Operand(8, flags, 0x10); bank.GreenDelta = (byte)vm.Operand(10, flags, 0x08); bank.BlueDelta = (byte)vm.Operand(12, flags, 0x04);
            vm.EndParticleBank();
            vm.Budget += 4; vm.Advance(15);
        });
        Register(0x1a5, static vm =>                                                                               // 80088c1c
        {
            var bank = vm.BeginParticleBank();
            bank.SpeedScale = (short)vm.ImmediateOrVariable(2);
            bank.Flags |= (ushort)(vm.ImmediateOrVariable(4) << 8);
            bank.Angle = (short)vm.ImmediateOrVariable(6);
            vm.EndParticleBank();
            vm.Budget += 4; vm.Advance(8);
        });
        // fe bd (80088b68): 1 ORs the circle spread (0x80), 2 the line spread (0x40) into the flags; any other value ORs 0.
        Register(0x1bd, static vm =>
        {
            int spread = vm.ImmediateOrVariable(2) switch { 1 => 0x80, 2 => 0x40, _ => 0 };
            vm.BeginParticleBank().Flags |= (ushort)spread;
            vm.EndParticleBank();
            vm.Budget += 4; vm.Advance(8);
        });
        Register(0x1c8, static vm => vm.ParticleViews(0));                                                          // 80088cf8
        Register(0x1c9, static vm => vm.ParticleViews(4));                                                          // 80088d18
        // fe 96 (80089a80): unless the field's scripts are being run again (800adb8c), 800a99a8 starts a group of the
        // running actor from the eight templates.
        Register(0x196, static vm =>
        {
            vm.Budget += 4;
            if (!vm.Host.Pictures.ScriptRerun) vm.Host.StartParticles(vm.Actor);
            vm.Advance(2);
        });
        // fe 97 (80089ae4): 800a98e8(running actor, mode): mode 0 ends emission (800a9374), any other also ends every
        // live particle on its next frame (800a93cc).
        Register(0x197, static vm =>
        {
            vm.Budget += 4;
            vm.Host.StopParticles(vm.Actor, vm.U8(2));
            vm.Advance(3);
        });
    }

    /// <summary>The bank 800b2384 selects, for a handler to write (<see cref="FieldParticles.Current"/>). Bank 8 lies over
    /// runtime words (the movie frame and the portrait cache, <see cref="FieldParticles.LoadOverlap"/>): they are read into it
    /// here and written back by <see cref="EndParticleBank"/>, so the handler writes them as retail's stores do.</summary>
    private FieldParticleBank BeginParticleBank()
    {
        var particles = Host.Particles; var bank = particles.Current;
        if (particles.OverlapSelected) particles.LoadOverlap(Host.Movie, Host.DialogueWindows.Portraits);
        return bank;
    }

    private void EndParticleBank()
    {
        var particles = Host.Particles;
        if (particles.OverlapSelected) particles.StoreOverlap(Host.Movie, Host.DialogueWindows.Portraits);
    }

    /// <summary>fe 8f / fe c2 after their operands: 800b2374 = <paramref name="recorded"/>, mode, rig and bone from the
    /// three operands after the actor, 800a94a4(<paramref name="actor"/>), the mode mapped to its flag bits.</summary>
    private void ResetParticles(int actor, int recorded, int first)
    {
        var particles = Host.Particles;
        particles.ResetActor = recorded;
        particles.Mode = ImmediateOrVariable(first);
        particles.Rig = ImmediateOrVariable(first + 2);
        particles.Bone = ImmediateOrVariable(first + 4);
        particles.Reset(actor);
        particles.MapMode();
        Budget += 4;
    }

    /// <summary>fe c8 / fe c9 (80088d38): four view offsets (x, z) from <paramref name="first"/>, the flags byte at +0x12.</summary>
    private void ParticleViews(int first)
    {
        var views = BeginParticleBank().Views; int flags = U8(18);
        for (int index = 0; index < 8; index++) views[first * 2 + index] = (short)Operand(2 + 2 * index, flags, 0x80 >> index);
        EndParticleBank();
        Budget += 4; Advance(19);
    }
}
