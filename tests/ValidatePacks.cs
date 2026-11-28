// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.Install;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Xeno.Media;
using Xeno.Sound;

namespace Xeno.Tests;

/// <summary>
/// Community audiovisual packs on the disc path, as the game binds them. Two fixture packs are built as ZIPs and installed
/// through <see cref="Wol.Engine.Install.ContentPackInstaller"/> into a scratch pack root (never the player's): each replaces the title's opening
/// movie (opening_movie), a field movie (fmv/1.20) and music piece 14 (music/14). Checks: the later enabled pack wins and
/// moving it changes the winner; a pack naming a non-audiovisual key is refused at install and at scan; the movie view
/// shows the replacement over the disc stream's own timeline (the STR still runs, silent); the sound service opens piece 14
/// through the driver silent and plays the replacement, whose volume follows the piece's fades; disabling packs restores
/// the disc's own. Args: --media=DIR (movie.ogv, music.ogg) --root=DIR (scratch) [--disc-root=PATH].
/// </summary>
public partial class ValidatePacks : Node
{
    public override async void _Ready()
    {
        var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); string packRoot = assets.PackRoot; var enabled = assets.EnabledPacks.ToArray();
        try
        {
            string media = "", root = "";
            foreach (string argument in OS.GetCmdlineUserArgs())
            {
                if (argument.StartsWith("--media=", StringComparison.Ordinal)) media = argument[8..].TrimEnd('/') + "/";
                if (argument.StartsWith("--root=", StringComparison.Ordinal)) root = argument[7..].TrimEnd('/') + "/";
            }
            if (media == "" || root == "") throw new ArgumentException("--media=DIR and --root=DIR are required.");
            if (assets.Failure != "") throw new InvalidOperationException(assets.Failure);
            string packs = root + "packs/"; if (Directory.Exists(packs)) Directory.Delete(packs, true); Directory.CreateDirectory(packs);
            static bool Png(byte[] data) { using var image = new Image(); return image.LoadPngFromBuffer(data) == Error.Ok; }
            string Zip(string id, string? extraKey = null)
            {
                string path = root + id + ".zip"; if (File.Exists(path)) File.Delete(path);
                using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
                archive.CreateEntryFromFile(media + "movie.ogv", "movies/opening.ogv"); archive.CreateEntryFromFile(media + "music.ogg", "music/14.ogg");
                var assetsNode = new JsonObject { ["opening_movie"] = new JsonObject { ["file"] = "movies/opening.ogv" }, ["fmv/1.20"] = new JsonObject { ["file"] = "movies/opening.ogv" }, ["music/14"] = new JsonObject { ["file"] = "music/14.ogg" } };
                if (extraKey != null) assetsNode[extraKey] = new JsonObject { ["file"] = "music/14.ogg" };
                using (var writer = new StreamWriter(archive.CreateEntry("pack.json").Open())) writer.Write(new JsonObject { ["schema"] = 1, ["id"] = id, ["name"] = id, ["assets"] = assetsNode }.ToJsonString());
                return path;
            }
            ContentPackInstaller.Install(Zip("fixture-a"), packs, XenogearsAssets.PackFormat, Png); ContentPackInstaller.Install(Zip("fixture-b"), packs, XenogearsAssets.PackFormat, Png);
            bool refused = false; try { ContentPackInstaller.Install(Zip("fixture-c", "title_events"), packs, XenogearsAssets.PackFormat, Png); } catch (InvalidDataException) { refused = true; }
            if (!refused || Directory.Exists(packs + "fixture-c")) throw new InvalidOperationException("A pack replacing event data was installed.");
            bool duplicate = false; try { ContentPackInstaller.Install(Zip("fixture-a"), packs, XenogearsAssets.PackFormat, Png); } catch (InvalidDataException) { duplicate = true; }
            if (!duplicate) throw new InvalidOperationException("An installed pack ID was overwritten.");

            assets.PackRoot = packs; assets.SetEnabledPacks(new[] { "fixture-a", "fixture-b" });
            if (assets.Packs.Count != 2 || assets.PackErrors.Count != 0) throw new InvalidOperationException("The installed packs did not scan: " + string.Join("; ", assets.PackErrors));
            if (XenogearsAssets.MovieKey(1, 15) != "opening_movie" || XenogearsAssets.MovieKey(2, 8) != "stars_movie" || XenogearsAssets.MovieKey(1, 18) != "boot_movie" || XenogearsAssets.MovieKey(1, 20) != "fmv/1.20") throw new InvalidOperationException("The disc movies' logical names changed.");
            if (assets.Replacement("opening_movie")?.Path.Contains("fixture-b") != true) throw new InvalidOperationException("The later enabled pack did not win.");
            assets.SetEnabledPacks(new[] { "fixture-b", "fixture-a" });
            if (assets.Replacement("opening_movie")?.Path.Contains("fixture-a") != true) throw new InvalidOperationException("Reordering the packs did not change the winner.");
            // A pack edited after install to name event data is refused as a whole at scan.
            string manifest = packs + "fixture-a/pack.json"; var edited = JsonNode.Parse(File.ReadAllText(manifest))!; edited["assets"]!["title_events"] = edited["assets"]!["music/14"]!.DeepClone(); File.WriteAllText(manifest, edited.ToJsonString());
            assets.ScanPacks(); if (assets.Packs.Count != 1 || assets.PackErrors.Count != 1 || assets.Replacement("opening_movie")?.Path.Contains("fixture-b") != true) throw new InvalidOperationException("A pack naming event data was accepted at scan.");

            // The movie view: the replacement shows over the disc stream's timeline.
            var discs = DiscFieldView.Discs(TitleLoop.DiscRoot); var disc = discs.Disc(1);
            var view = GD.Load<PackedScene>("res://scenes/movie/boot.tscn").Instantiate<MovieView>(); AddChild(view);
            view.PlayDisc(new StrStream(disc.Movie(15)), XenogearsAssets.MovieKey(1, 15));
            for (int frame = 0; frame < 30; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (view.Replaced != "opening_movie" || !view.Player.IsPlaying() || view.Disc is not { Playing: true } || view.Disc.VolumeLinear != 0) throw new InvalidOperationException($"The opening movie's replacement did not play over the disc stream (replaced={view.Replaced} playing={view.Player.IsPlaying()} disc={view.Disc?.Playing}).");
            int shown = view.ShownFrame;
            view.PlayDisc(new StrStream(disc.Movie(18)), XenogearsAssets.MovieKey(1, 18));
            if (view.Replaced != null || view.Player.IsPlaying() || view.Disc.VolumeLinear != 1) throw new InvalidOperationException("A movie without a replacement did not show the disc's own.");
            view.Disc.Stop(); view.QueueFree();

            // Music: piece 14 opens through the driver, silent, and the replacement plays and follows the piece's fades.
            var sound = assets.Sound(disc); var replacement = assets.GetNode<XenoMusicReplacement>("MusicReplacement");
            sound.PlayMusic(14);
            var playing = FindPlayer(replacement);
            if (sound.CurrentMusic != 14 || sound.MusicHandle == 0 || playing == null || !playing.Playing || Math.Abs(playing.VolumeLinear - 1) > 1e-3) throw new InvalidOperationException("Music 14's replacement did not start with the driver's piece.");
            sound.FadeMusic(0x40, 0);
            if (Math.Abs(playing.VolumeLinear - 0x40 / 127f) > 1e-3) throw new InvalidOperationException("The piece's fade did not move its replacement.");
            sound.ReleaseMusic(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (FindPlayer(replacement) != null) throw new InvalidOperationException("Releasing the piece left its replacement playing.");
            assets.SetEnabledPacks(Array.Empty<string>());
            if (assets.Replacement("opening_movie") != null || assets.MusicReplacement(14) != null) throw new InvalidOperationException("Disabling the packs kept a replacement.");
            GD.Print($"XENO_PACKS_PASS installed=2 event_key_refused=install,scan duplicate_refused=1 order=2 movie_replaced=opening_movie disc_timeline_frame={shown} music_replaced=14 fade=1 release=1 disabled_restores=1");
            GetTree().Quit(0);
        }
        catch (Exception error) { GD.PushError(error.ToString()); GD.Print("XENO_PACKS_FAIL " + error.Message); GetTree().Quit(1); }
        finally { assets.PackRoot = packRoot; assets.SetEnabledPacks(enabled); }
    }

    private static AudioStreamPlayer? FindPlayer(Node replacement)
    {
        foreach (var child in replacement.GetChildren()) if (child is AudioStreamPlayer { } player && !player.IsQueuedForDeletion()) return player;
        return null;
    }
}
