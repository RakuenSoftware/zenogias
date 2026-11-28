// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Linq;
using Xeno.Disc;
using Xeno.Sound;
using Xeno.Media;

namespace Xeno.Tests;

/// <summary>Repeated live audio-node retirement and re-entry; no campaign or card state.</summary>
public partial class SoundPlayerLifetimeContracts : Node
{
    public override async void _Ready()
    {
        try
        {
            string path = OS.GetCmdlineUserArgs().First(a => a.StartsWith("--disc="))[7..];
            using var disc = System.IO.File.Exists(path) ? XenoDisc.OpenImage(path) : XenoDisc.OpenInstalled(path);
            var sound = XenoSound.Open(disc);
            sound.EnterField();
            for (int cycle = 0; cycle < 4; cycle++)
            {
                var player = new XenoSoundPlayer { Sound = sound };
                AddChild(player);
                await Frames();
                if (player.AudioSeconds <= 0) throw new Exception("Audio did not stream.");
                for (int reentry = 0; reentry < 2; reentry++)
                {
                    RemoveChild(player);
                    double before = player.AudioSeconds;
                    player.Fill();
                    if (player.AudioSeconds != before) throw new Exception("Detached playback still streams.");
                    AddChild(player);
                    await Frames();
                    if (player.GetChildCount() != 1 || player.AudioSeconds <= before)
                        throw new Exception("Re-entry duplicated the child or failed to resume audio.");
                    if (!ReferenceEquals(player.Sound, sound)) throw new Exception("Shared sound owner changed.");
                }
                RemoveChild(player);
                player.Free();
                await Frames();
                GD.Print($"SOUND_PLAYER_LIFETIME cycle={cycle} reentries=2 shared_driver_ticks={sound.Driver.Ticks}");
            }
            // Two original XA sectors isolate the movie playback wrapper from unrelated video/image ownership.
            byte[] raw = disc.Movie(3);
            byte[] audio = Enumerable.Range(0, raw.Length / 2352)
                .Where(i => (raw[i * 2352 + 18] & 0x0e) == 4).Take(2)
                .SelectMany(i => raw.AsSpan(i * 2352, 2352).ToArray()).ToArray();
            if (audio.Length != 4704) throw new Exception("Original movie XA sample missing.");
            var movie = new XenoMoviePlayer();
            AddChild(movie);
            for (int cycle = 0; cycle < 3; cycle++)
            {
                movie.Play(audio);
                if (movie.AudioFramesPushed == 0) throw new Exception("Movie audio playback did not start.");
                movie.Stop(); movie.Stop();
                await Frames();
            }
            movie.Play(audio);
            await Frames();
            if (movie.Playing) throw new Exception("Movie audio EOF did not stop playback.");
            RemoveChild(movie); movie.Free(); movie.Texture.Dispose();
            await Frames();
            GD.Print("MOVIE_AUDIO_LIFETIME_PASS explicit_stops=3 eof=1 original_xa_sectors=2");
            GD.Print("SOUND_PLAYER_LIFETIME_PASS cycles=4 reentries=8");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    private async System.Threading.Tasks.Task Frames()
    {
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(GetTree().CreateTimer(0.025), SceneTreeTimer.SignalName.Timeout);
    }
}
