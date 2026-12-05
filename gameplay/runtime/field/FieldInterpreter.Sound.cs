// SPDX-License-Identifier: AGPL-3.0-only
namespace Xeno.Field;

/// <summary>
/// Sound opcodes: each calls the one sound service through <see cref="IFieldHost.Sound"/>, following the retail
/// handler named in its comment. In the fe table the retail handler sees the PC on the second byte, so its operand
/// offsets and advances are one less than written here.
/// </summary>
public sealed partial class FieldInterpreter
{
    /// <summary>The field's positional sounds (three voices, listener, range); its frame runs after the scripts' frame.</summary>
    public readonly FieldSoundSources SoundSources = new();

    private void RegisterSound()
    {
        Register(0x113, static vm => vm.ActorSound(0));                                                                     // 8008cd48
        Register(0x114, static vm => vm.ActorSound(0x80));                                                                  // 8008cdd4
        Register(0x18a, static vm => { vm.SoundSources.ListenerMode = (short)vm.ImmediateOrVariable(2); vm.Advance(4); });   // 80089f18 (800b22e0)
        Register(0x198, static vm => { vm.SoundSources.Range = (short)vm.ImmediateOrVariable(2); vm.Advance(4); });          // 800884cc (800b21ac)
        Register(0x72, static vm => vm.FieldMusic(0));                                                                       // 8008f724
        Register(0x75, static vm => vm.FieldMusic(-1));                                                                      // 8008f76c
        Register(0x74, static vm => { vm.Host.Sound.PlayOrStopSound(vm.ImmediateOrVariable(1), 3); vm.Advance(3); });  // 8008f668
        Register(0x15d, static vm =>                                                                                         // 8008f6ac
        {
            int sound = vm.ImmediateOrVariable(2), volume = vm.ImmediateOrVariable(6), pan = vm.ImmediateOrVariable(4);
            vm.Host.Sound.PlaySound(sound, volume, pan, 3); vm.Advance(8);
        });
        Register(0x166, static vm =>                                                                                         // 8008f558
        {
            int sound = vm.ImmediateOrVariable(2), volume = vm.ImmediateOrVariable(6), pan = vm.ImmediateOrVariable(4), channel = vm.ImmediateOrVariable(8);
            vm.Host.Sound.PlaySound(sound, volume, pan, channel); vm.Advance(10);
        });
        Register(0x165, static vm =>                                                                                         // 8008f4fc
        {
            int sound = vm.ImmediateOrVariable(2), channel = vm.ImmediateOrVariable(4);
            vm.Host.Sound.PlayOrStopSound(sound, channel); vm.Advance(6);
        });
        Register(0x162, static vm =>                                                                                         // 8008f444 -> 8003a344
        {
            int channel = vm.ImmediateOrVariable(4) << 1, volume = vm.ImmediateOrVariable(2);
            vm.Host.Sound.SetChannelVolume(channel, volume); vm.Advance(6);
        });
        Register(0x163, static vm =>                                                                                         // 8008f4a0 -> 8003a55c
        {
            int channel = vm.ImmediateOrVariable(4) << 1, pan = vm.ImmediateOrVariable(2);
            vm.Host.Sound.PanChannel(channel, pan); vm.Advance(6);
        });
        Register(0x18c, static vm =>                                                                                         // 8008f3d0 -> 8003a450
        {
            int channel = vm.ImmediateOrVariable(4) << 1, volume = vm.ImmediateOrVariable(2), ticks = vm.ImmediateOrVariable(6);
            vm.Host.Sound.FadeChannel(channel, volume, ticks); vm.Advance(8);
        });
        Register(0x164, static vm =>                                                                                         // 8008f5e4: wait while the channels play
        {
            int playing = vm.Host.Sound.PlayingTracks();
            if ((playing & vm.ImmediateOrVariable(2) << 8) == 0) vm.Advance(4);
            vm.Yielded = true;
        });
        Register(0x10e, static vm => vm.MusicRamp(static (sound, a, b) => sound.FadeMusic(a, b),                            // 8008c84c -> 8003a89c
            vm.ImmediateOrVariable(2), vm.ImmediateOrVariable(4), 6));
        Register(0x10f, static vm => vm.MusicRamp(static (sound, a, b) => sound.ShiftMusic(a, b),                           // 8008c938 -> 8003a948
            vm.Operand(2, vm.U8(6), 0x80), vm.Operand(4, vm.U8(6), 0x40), 7));
        Register(0x110, static vm => vm.MusicRamp(static (sound, a, b) => sound.ScaleMusicTempo(a, b),                      // 8008ca60 -> 8003a838
            vm.ImmediateOrVariable(2), vm.ImmediateOrVariable(4), 6));
        Register(0x1b0, static vm =>                                                                                         // 8008aacc
        {
            if (vm.Host.DiscBusy) { vm.Yielded = true; return; }                                                            // 8008acb4: retry
            if (vm.U8(2) == 1) { vm.Host.Sound.FinishBankChange(); vm.Yielded = true; vm.Advance(3); }                       // 8008ab10
            else { vm.Host.Sound.BeginBankChange(vm.ImmediateOrVariable(3), vm.ImmediateOrVariable(5)); vm.Advance(7); }   // 8008ab9c
        });
    }

    /// <summary>
    /// fe 13 / fe 14 (8008cd48 / 8008cdd4): the running actor's positional sound (+0x10a) and volume byte (+0x10c), mode
    /// +0x10d 0 / 0x80; its voice is released (800863e8); sound 0 turns the source off (+0x10d = 0xff).
    /// </summary>
    private void ActorSound(int mode)
    {
        var entity = Entity;
        entity.SoundId = (ushort)ImmediateOrVariable(2);
        entity.SoundMode = (byte)mode;
        entity.SoundVolume = (byte)ImmediateOrVariable(4);
        Advance(6);
        SoundSources.Release(Host.Sound, Actor);
        if (entity.SoundId == 0) entity.SoundMode = 0xff;
    }

    /// <summary>
    /// 72 / 75 (8008f724 / 8008f76c -> 8008f7b8): wait for the running field (800adbdc); set the start volume (8004f340);
    /// without a field change the piece only becomes the requested music (8004f324), releasing a different one and
    /// closing a held one; during a field change it waits for the disc, a streaming bank and the music step, then
    /// requests the piece (80085b20) when it differs.
    /// </summary>
    private void FieldMusic(int startVolume)
    {
        if (!Host.FieldRunning) { Yielded = true; return; }
        var sound = Host.Sound;
        sound.MusicStartVolume = startVolume;
        int music = ImmediateOrVariable(1);
        if (!Started)
        {
            sound.CloseHeldMusic();
            if (music != sound.RequestedMusic) { sound.ReleaseMusic(); sound.PendingMusic = -1; }
            sound.RequestedMusic = music;
            Advance(3);
            return;
        }
        if (Host.DiscBusy || !Host.FieldRunning || sound.MusicBankLoading || sound.PendingMusic == -1) { Yielded = true; return; }
        if (music != sound.RequestedMusic)
        {
            sound.ReleaseMusic(); sound.RequestedMusic = music; sound.PendingMusic = -1; sound.RequestMusic(music);
        }
        Advance(3);
    }

    /// <summary>
    /// fe 0e / fe 0f (8008c84c / 8008c938): with the field's music started (8004f36c) the ramp is applied; without it the
    /// instruction is skipped when no music is requested (8004f324 == 0xff) or no field change is pending (800adb1c),
    /// and waits otherwise. The script yields in every case.
    /// </summary>
    private void MusicRamp(System.Action<IFieldSound, int, int> ramp, int a, int b, int length)
    {
        var sound = Host.Sound;
        if (sound.MusicActive) { ramp(sound, a, b); Advance(length); }
        else if (sound.RequestedMusic == 0xff || !Started) Advance(length);
        Yielded = true;
    }
}
