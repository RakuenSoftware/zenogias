// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Xeno.Sound;

namespace Xeno.Tests;

/// <summary>
/// A battle's sound requests through the one sound service, live (XenoSoundPlayer), from the copied disc: a field piece
/// plays; the battle starts (800783a0: the piece is held and battle piece 0x1d requested; 8001bbac: entry mode 0's
/// sounds), its event set is registered and event sounds play (8008aa40 -> 80039db8); the battle ends and the field
/// piece resumes (80039b68). Prints the loudness of each phase. Args: --disc-root=PATH [--field-music=N] [--sounds=a,b,..].
/// </summary>
public partial class ValidateBattleSound : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().CurrentScene = null;
        int code = 1;
        try
        {
            int fieldMusic = 20; int[] sounds = [1, 2, 3, 4, 5, 6];
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--field-music=", StringComparison.Ordinal)) fieldMusic = int.Parse(arg[14..]);
                if (arg.StartsWith("--sounds=", StringComparison.Ordinal)) sounds = Array.ConvertAll(arg[9..].Split(','), int.Parse);
            }
            var disc = DiscFieldView.Discs(TitleLoop.DiscRoot).Disc(1);
            var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets");
            var sound = assets.Sound(disc); var player = assets.GetNode<XenoSoundPlayer>("XenoSound");
            async System.Threading.Tasks.Task Phase(string name, double seconds)
            {
                player.ResetLevel(); ulong start = Time.GetTicksMsec();
                while ((Time.GetTicksMsec() - start) / 1000.0 < seconds) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                GD.Print($"BATTLE_SOUND phase={name} rms={player.Rms:0.0000} audio_s={player.AudioSeconds:0.0} driver_s={player.DriverSeconds:0.00} music={sound.CurrentMusic} held={(sound.HasHeldMusic ? 1 : 0)} playing_tracks={sound.PlayingTracks():x}");
            }
            sound.EnterField();
            sound.PlayMusic(fieldMusic);
            await Phase("field", 3);
            sound.BattleEntry(0);
            await Phase("entry", 1);
            sound.StartBattleMusic(XenoSound.DefaultBattleMusic);
            sound.EnterBattle();
            await Phase("battle_music", 3);
            foreach (int number in sounds) { sound.PlayBattleSound(number); await Phase($"battle_sound_{number}", 0.6); }
            bool battleOk = sound.CurrentMusic == XenoSound.DefaultBattleMusic && sound.HasHeldMusic;
            sound.LeaveBattle(); sound.EndBattleMusic(fieldMusic);
            await Phase("field_resumed", 3);
            bool resumed = sound.MusicActive && !sound.HasHeldMusic && sound.CurrentMusic == fieldMusic;
            GD.Print($"BATTLE_SOUND result battle_piece={(battleOk ? 1 : 0)} resumed={(resumed ? 1 : 0)}");
            code = battleOk && resumed ? 0 : 1;
        }
        catch (Exception error) { GD.PrintErr("BATTLE_SOUND error " + error); }
        GetTree().Quit(code);
    }
}
