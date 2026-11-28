// SPDX-License-Identifier: AGPL-3.0-only
using Xeno.Battling;

namespace Xeno.Field;

/// <summary>
/// Positional actor sounds (field overlay 800859xx..800869a0): the field's three voices (800afe88, 6 bytes each:
/// u16 actor, u16 sound; 0xffff free) on driver channels 0, 2 and 4, the listener mode 800b22e0 and the range 800b21ac.
/// Each frame (80086908 -> 80086590) the three actors nearest the listener among those with a sound keep or take a voice;
/// voices whose actor fell out stop. Volume falls with distance over the range (80086078), pan follows the actor's
/// screen x (80086200). One owner per field (both words are set at field init, 80070838 / 80070880).
/// </summary>
public sealed class FieldSoundSources
{
    public const int Voices = 3;
    public readonly ushort[] Actor = [0xffff, 0xffff, 0xffff], Sound = [0xffff, 0xffff, 0xffff];
    /// <summary>800b21ac: distance at which a source is silent (fe 98; 0x3ff at field init).</summary>
    public int Range = 0x3ff;
    /// <summary>800b22e0: 0 = the controlled actor, 1 = the drawn camera eye 800af880, 2 = the drawn target 800af890 (fe 8a).</summary>
    public int ListenerMode;

    /// <summary>800863e8: the actor's voice stops and is freed (first match).</summary>
    public void Release(IFieldSound sound, int actor)
    {
        for (int voice = 0; voice < Voices; voice++)
        {
            if (Actor[voice] != (ushort)actor) continue;
            sound.StopChannel(voice * 2);
            Sound[voice] = 0xffff; Actor[voice] = 0xffff;
            return;
        }
    }

    /// <summary>80086078: (0x80 - distance * (0x7f0000 / range) >> 16) / 127 in 16.16, times the volume byte, >> 16.</summary>
    public int Volume(int distance, int volume)
    {
        int range = (short)Range;
        if (range < distance) distance = range;
        int scaled = (0x7f0000 / range) * distance;
        uint level = (uint)(0x80 - (scaled >> 16)) << 16;
        uint high = (uint)(((ulong)level * 0x2040811) >> 32);
        uint quotient = (high + ((level - high) >> 1)) >> 6;
        return (int)((uint)((int)quotient * volume) >> 16);
    }

    /// <summary>800862cc..800863a4: screen x clamped to 0..0x13f, times 26214 >> 16 (0..127).</summary>
    public static int Pan(int x)
    {
        if (x > 0x140) x = 0x13f;
        if (x < 0) x = 0;
        return (x * 26214) >> 16;
    }

    /// <summary>80086908 -> 80086590: one frame of the positional sounds.</summary>
    public void Frame(FieldInterpreter vm)
    {
        var host = vm.Host; var sound = host.Sound;
        if (ListenerMode is < 0 or > 2) return;
        // The listener is only read against a source: a field with none (and possibly no controlled actor, a movie
        // field) has nothing that depends on it.
        Fixed3 listener = default; bool located = false;
        Fixed3 Listener() => (ListenerMode switch { 0 => host.ActorPosition(host.ControlledActor), 1 => host.Camera.EyeDrawn, _ => host.Camera.TargetDrawn }).Integer;
        // Bins: distance (0xffff), sound (-1), volume byte, actor, the listener-to-actor offset, matched.
        int[] distance = [0xffff, 0xffff, 0xffff], source = [-1, -1, -1], volume = new int[3], actor = new int[3], dx = new int[3];
        bool[] matched = new bool[3], used = new bool[3];
        for (int index = 0; index < vm.Entities.Length; index++)
        {
            var entity = vm.Entities[index];
            if (entity.SoundMode == 0xff) continue;
            if (!located) { listener = Listener(); located = true; }
            var at = host.ActorPosition(index).Integer;
            int x = (short)listener.X - (short)at.X, y = (short)listener.Y - (short)at.Y, z = (short)listener.Z - (short)at.Z;
            int d = BattlingMath.Length(new BattlingVector(x, y, z));                       // 80099a04
            int bin = distance[0] < distance[1] ? (distance[1] < distance[2] ? 2 : 1) : (distance[0] < distance[2] ? 2 : 0);
            if (d >= distance[bin]) continue;
            distance[bin] = d; actor[bin] = index; source[bin] = entity.SoundId; volume[bin] = entity.SoundVolume; dx[bin] = (short)x;
        }
        for (int bin = 0; bin < 3; bin++)                                                     // 80086470
        {
            if (source[bin] == -1) continue;
            for (int voice = 0; voice < Voices; voice++)
                if (Actor[voice] == (ushort)actor[bin]) { used[voice] = true; matched[bin] = true; break; }
        }
        for (int voice = 0; voice < Voices; voice++)
        {
            if (used[voice] || Sound[voice] == 0xffff) continue;
            sound.StopChannel(voice * 2); Sound[voice] = 0xffff; Actor[voice] = 0xffff;
        }
        for (int bin = 0; bin < 3; bin++)
        {
            if (source[bin] == -1) continue;
            if (matched[bin])                                                                // 800860f0
            {
                for (int voice = 0; voice < Voices; voice++)
                {
                    if (Actor[voice] != (ushort)actor[bin]) continue;
                    int level = Volume(distance[bin], volume[bin]), pan = Pan(host.ActorScreenPoint(actor[bin], 0).X);
                    sound.SetChannelVolume(voice * 2, level); sound.PanChannel(voice * 2, pan);
                }
            }
            else                                                                              // 800862cc
            {
                for (int voice = 0; voice < Voices; voice++)
                {
                    if (Sound[voice] != 0xffff) continue;
                    Sound[voice] = (ushort)source[bin]; Actor[voice] = (ushort)actor[bin];
                    int level = Volume(distance[bin], volume[bin]), pan = Pan(host.ActorScreenPoint(actor[bin], 0).X);
                    sound.StopChannel(voice * 2); sound.PlayOnChannel(source[bin], voice * 2, (short)level, pan);
                    break;
                }
            }
        }
    }
}
