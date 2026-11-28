// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Xeno.Disc;
using Xeno.Media;

namespace Xeno.Tests;

/// <summary>
/// Plays an original STR movie at runtime through <see cref="XenoMoviePlayer"/> for --seconds of wall time and checks
/// that frames advance on the 150 sectors/s clock and that the texture carries the decoded picture.
///   --disc=&lt;image or installed folder&gt; --movie=N --seconds=S
/// </summary>
public partial class MovieLiveCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            string disc = ""; int movie = 3; double seconds = 4;
            foreach (string a in OS.GetCmdlineUserArgs())
            {
                if (a.StartsWith("--disc=")) disc = a[7..]; else if (a.StartsWith("--movie=")) movie = int.Parse(a[8..]);
                else if (a.StartsWith("--seconds=")) seconds = double.Parse(a[10..], System.Globalization.CultureInfo.InvariantCulture);
            }
            using var image = System.IO.File.Exists(disc) ? XenoDisc.OpenImage(disc) : XenoDisc.OpenInstalled(disc);
            var player = new XenoMoviePlayer(); AddChild(player);
            ulong start = Time.GetTicksUsec(); player.Play(image.Movie(movie)); int first = player.CurrentFrame;
            while ((Time.GetTicksUsec() - start) / 1e6 < seconds && player.Playing) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            double wall = (Time.GetTicksUsec() - start) / 1e6; var picture = player.Texture.GetImage();
            long sum = 0; byte[] data = picture.GetData(); foreach (byte b in data) sum += b;
            GD.Print($"XENO_MOVIE_LIVE movie={movie} wall_seconds={wall:F2} first_frame={first} frame={player.CurrentFrame} expected_frame~{first + wall * 15:F0} size={picture.GetWidth()}x{picture.GetHeight()} mean_rgb={(double)sum / data.Length:F1}");
            if (player.CurrentFrame - first < wall * 15 - 3 || picture.GetWidth() != 320) throw new InvalidOperationException("Movie frames did not advance with the stream clock.");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
