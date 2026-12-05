// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// Opcodes that compute a value into a variable or set one actor or screen word: 2f (+0xe4), fe 49 (+0x75), fe d9
/// (800b2354), fe 16 (the movement zone released), e0 (another actor's sprite form and lift), fe 9e (the draw clip),
/// fe d3 (two scaled ratios), fe 72 (an angle step), fe 73 (a distance).
/// </summary>
public sealed partial class FieldInterpreter
{
    private void RegisterValues()
    {
        // 2f var (80099ef8): the variable at +1 (800acdb8, 800a3074) takes the running actor's +0xe4 (s16), the party
        // character bound to it; 3 bytes.
        Register(0x2f, static vm => { vm.Set(vm.U16(1), (short)vm.Host.Actor(vm.Actor).Character); vm.Advance(3); });
        // fe 49 (8008dafc): the running actor's +0x75 = 0xff (no linked actor, as f9 sets it); 2 bytes.
        Register(0x149, static vm => { vm.Host.Actor(vm.Actor).Linked = 0xff; vm.Advance(2); });
        // fe d9 n (80087a7c): 800b2354 = byte +1 (the pad's second direction table while set); 3 bytes.
        Register(0x1d9, static vm => { vm.Host.ControlsReversed = vm.U8(2); vm.Advance(3); });
        // fe 16 (8008c7d8): with +0x12c bit 0x1000 (17 gave the actor a movement zone) the zone's memory (+0x114) is freed
        // (800320e8) and the bit cleared: the walk no longer keeps the actor inside it (80082494); 2 bytes.
        Register(0x116, static vm => { vm.Entity.Flags12C &= ~0x1000u; vm.Advance(2); });
        // e0 actor form lift flags (80091e98): dd for the actor of operand +1 (8009cdb4; 0xff does nothing): its +0x134 bits
        // 5..6 = form & 3 (8009cf78 +2, flags +6 bit 0x80), +0xee = lift (8009cfbc +4, 0x40); 7 bytes.
        Register(0xe0, static vm =>
        {
            int target = vm.ActorOperand(1);
            if (target != 0xff)
            {
                vm.Target(target, "e0");
                int flags = vm.U8(6); var words = vm.Host.Actor(target);
                words.SpriteDrawMode = vm.Operand(2, flags, 0x80) & 3;
                words.SpriteLift = (short)vm.Operand(4, flags, 0x40);
                vm.Host.ActorChanged(target, ActorChange.SpriteLook);
            }
            vm.Advance(7);
        });
        // fe 9e x y width height (8008efe4): 80071f64 with the four operands (800acdec +1, +3, +5, +7): the clip rectangle of
        // both draw environments (800b249c.., and 800ba590.. with y + 0x100); 10 bytes.
        Register(0x19e, static vm =>
        {
            var screen = vm.Host.Screen;
            screen.ClipX = (short)vm.ImmediateOrVariable(2); screen.ClipY = (short)vm.ImmediateOrVariable(4);
            screen.ClipWidth = (short)vm.ImmediateOrVariable(6); screen.ClipHeight = (short)vm.ImmediateOrVariable(8);
            vm.Host.ScreenClipChanged();
            vm.Advance(10);
        });
        // fe d3 a b c d e f va vb (80087420): the variable at +0xd takes ((e << 16) / c * a) >> 16 and the variable at +0xf
        // ((f << 16) / d * b) >> 16 (operands 800acdec +1..+0xb; signed divisions, products kept to 32 bits); 18 bytes.
        Register(0x1d3, static vm =>
        {
            int a = vm.ImmediateOrVariable(2), b = vm.ImmediateOrVariable(4), c = vm.ImmediateOrVariable(6), d = vm.ImmediateOrVariable(8);
            int e = vm.ImmediateOrVariable(10), f = vm.ImmediateOrVariable(12);
            vm.Set(vm.U16(14), unchecked(FieldScreen.Divide(e << 16, c) * a) >> 16);
            vm.Set(vm.U16(16), unchecked(FieldScreen.Divide(f << 16, d) * b) >> 16);
            vm.Advance(18);
        });
        // fe 72 var x y z flags (800988b8): the variable at +1 takes 80073930(x, y, z): angle x stepped by z toward angle y
        // the short way round, not past it, 12 bits (x 8009cfbc +3 flags +9 bit 0x40, y 8009d000 +5 0x20, z 8009d044 +7
        // 0x10); 11 bytes.
        Register(0x172, static vm =>
        {
            int flags = vm.U8(10);
            vm.Set(vm.U16(2), Ease(vm.Operand(4, flags, 0x40), vm.Operand(6, flags, 0x20), vm.Operand(8, flags, 0x10), 0));
            vm.Advance(11);
        });
        // fe 73 var x0 z0 x1 z1 flags (8009861c): the variable at +1 takes the x/z distance 80099a4c(x1 - x0, z1 - z0) (x0
        // 8009cfbc +3 flags +0xb bit 0x40, z0 8009d000 +5 0x20, x1 8009d044 +7 0x10, z1 8009d088 +9 0x08); 13 bytes.
        Register(0x173, static vm =>
        {
            int flags = vm.U8(12);
            int x0 = vm.Operand(4, flags, 0x40), z0 = vm.Operand(6, flags, 0x20), x1 = vm.Operand(8, flags, 0x10), z1 = vm.Operand(10, flags, 0x08);
            vm.Set(vm.U16(2), Root(x1 - x0, z1 - z0));
            vm.Advance(13);
        });
    }
}
