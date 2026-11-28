// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Xeno.Disc;
using Xeno.Sound;

namespace Xeno.Tests;

/// <summary>
/// Live streaming check: music plays through <see cref="XenoSoundPlayer"/> (driver stepped each frame into an
/// AudioStreamGenerator) for --seconds of wall time; reports audio produced versus time and the driver's CPU share.
///   --disc=&lt;image or installed folder&gt; --music=N --seconds=S [--sound=ID:CHANNEL --at=T]
/// </summary>
public partial class SoundLiveCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            string disc = "", sound = ""; int music = 0; double seconds = 5, at = 1;
            foreach (string a in OS.GetCmdlineUserArgs())
            {
                if (a.StartsWith("--disc=")) disc = a[7..]; else if (a.StartsWith("--music=")) music = int.Parse(a[8..]);
                else if (a.StartsWith("--seconds=")) seconds = double.Parse(a[10..], System.Globalization.CultureInfo.InvariantCulture);
                else if (a.StartsWith("--sound=")) sound = a[8..]; else if (a.StartsWith("--at=")) at = double.Parse(a[5..], System.Globalization.CultureInfo.InvariantCulture);
            }
            using var image = System.IO.File.Exists(disc) ? XenoDisc.OpenImage(disc) : XenoDisc.OpenInstalled(disc);
            var service = XenoSound.Open(image); service.EnterField(); service.PlayMusic(music);
            var player = new XenoSoundPlayer { Sound = service }; AddChild(player);
            ulong start = Time.GetTicksUsec(); bool played = false;
            while ((Time.GetTicksUsec() - start) / 1e6 < seconds)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!played && sound.Length != 0 && (Time.GetTicksUsec() - start) / 1e6 >= at) { var p = sound.Split(':'); service.PlaySound(int.Parse(p[0]), int.Parse(p[1])); played = true; }
            }
            double wall = (Time.GetTicksUsec() - start) / 1e6;
            GD.Print($"XENO_SOUND_LIVE music={music} wall_seconds={wall:F2} audio_seconds={player.AudioSeconds:F2} driver_seconds={player.DriverSeconds:F3} driver_cpu_percent={player.DriverSeconds / wall * 100:F2} ticks={service.Driver.Ticks} sound_played={(played ? 1 : 0)}");
            if (player.AudioSeconds < wall - 0.5) throw new InvalidOperationException("The live stream fell behind real time.");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
