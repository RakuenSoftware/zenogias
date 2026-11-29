// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using System.Collections.Generic;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Combat;
using Xeno.Disc;

namespace Xeno;

/// <summary>
/// The engine routines of the battle event interpreter (<see cref="IBattleEventHost"/>, one method per retail routine) on
/// the disc battle's owners: the battle fader 800b39c0 as the engine's subtractive screen colour effect, the dialogue
/// routine 801e6ce8 on the engine's dialogue presenter with the one text decoder (<see cref="XenoText"/>) over the event's
/// message block, sprite animations through the scene's character drawings, the scene shake and camera on the battle camera (<see cref="BattleCamera"/>), music
/// through the one sound service. Routines whose owner the disc path does not have yet stop the battle with their name
/// and retail address (Gear actions and bodies, choreography, scripted attacks and travel drawings, battle sound banks).
/// </summary>
public sealed class DiscBattleEventHost : IBattleEventHost
{
    /// <summary>The battle's one event dialogue window (801e6ce8 keeps one: event state +0x802).</summary>
    public const string DialogueChannel = "battle.event";
    private readonly FieldScene _scene;
    private readonly BattleEncounter _encounter;
    private readonly Sound.XenoSound _sound;
    private readonly string[] _kernelNames;
    private readonly BattleCamera _camera;
    private readonly Xeno.Battle.BattlePlayback _playback;
    /// <summary>The event's own sound set ([800d3278]+0x818: directory 0x20 file 4, loaded and registered by the event
    /// start 801e5588..801e55dc), registered while the battle runs.</summary>
    private (uint Handle, int Identifier) _eventSet;
    private bool _dialogueOpen;
    private readonly XenoDisc _disc;
    private byte[]? _faces;
    /// <summary>The event overlay's face table 801e9b5c (two portrait files per portrait: side 0, side 1), read from the overlay
    /// (directory 0x20 file 1 in the engine's numbering, loaded at 801e5000 by 80070e70).</summary>
    private const uint FaceTable = 0x801e9b5c, EventOverlayBase = 0x801e5000;
    private readonly Dictionary<int, Texture2D> _faceTextures = new();

    /// <summary>
    /// 801e6750(portrait, side = flags &amp; 1, x, y, width): file 801e9b5c[portrait * 2 + side] + 0x46 of directory 4 (the one
    /// portrait decoder, <see cref="DialoguePortraitPictures"/>) is uploaded (8-bit picture at (0, 0x1d0), CLUT (0x3c0, 0x100))
    /// and drawn in the window's 0x40 reserve: side 0 at the left edge (x + 4 .. x + 0x44), side 1 at the right edge drawn
    /// mirrored (x + width - 4 .. x + width - 0x44).
    /// </summary>
    private DialoguePortrait Face(int portrait, uint flags)
    {
        _faces ??= _disc.DirectoryFile(BattleEncounter.EventDirectory, -1);
        int side = (int)(flags & 1), at = (int)(FaceTable - EventOverlayBase) + portrait * 2 + side;
        if ((uint)at >= _faces.Length) throw new InvalidOperationException($"Battle dialogue portrait {portrait} lies outside the face table 801e9b5c.");
        int file = _faces[at];
        if (!_faceTextures.TryGetValue(file, out var texture))
        {
            var picture = DialoguePortraitPictures.Picture(DialoguePortraitPictures.File(_disc, file));
            using var image = Image.CreateFromData(picture.Width, picture.Height, false, Image.Format.Rgba8, picture.Pixels);
            _faceTextures[file] = texture = ImageTexture.CreateFromImage(image);
        }
        return side == 0 ? new DialoguePortrait(null, texture, null, false, false) : new DialoguePortrait(null, null, texture, false, true);
    }
    public BattleEventInterpreter Interpreter = null!;
    /// <summary>Every routine call in order (routine name and arguments), for validators.</summary>
    public readonly List<string> Calls = new();

    public DiscBattleEventHost(FieldScene scene, BattleEncounter encounter, Sound.XenoSound sound, string[] kernelNames, BattleCamera camera, Xeno.Battle.BattlePlayback playback, XenoDisc disc)
    {
        _disc = disc;
        _scene = scene; _encounter = encounter; _sound = sound; _kernelNames = kernelNames; _camera = camera; _playback = playback;
    }

    /// <summary>801e5588..801e55dc: the event start loads directory 0x20 file 4 ([800d3278]+0x818, also 800c4924) and
    /// registers it (80038428); +0x820 = 1 marks it registered. It is not the resident battle set (8005919c, directory 0x2c
    /// file 3, <see cref="Sound.XenoSound.EnterBattle"/>): the two carry different identifiers.</summary>
    public void RegisterEventSet(byte[] seds)
    {
        if (seds.Length < 4 || !seds.AsSpan(0, 4).SequenceEqual("seds"u8)) throw new InvalidOperationException("The battle event's sound set (directory 0x20 file 4) is not a seds set.");
        if (_eventSet.Handle != 0) throw new InvalidOperationException("The battle event's sound set is already registered (801e55dc runs once per event start).");
        _eventSet = _sound.RegisterSet(seds);
    }
    /// <summary>801e56e0..801e574c, the event's end with +0x820 set: the set's sounds stop (8003a094), the set is unregistered
    /// (8003852c) and freed, +0x820 = 0.</summary>
    public void ReleaseEventSet()
    {
        if (_eventSet.Handle == 0) return;
        _sound.StopSetSounds(_eventSet.Handle); _sound.UnregisterSet(_eventSet.Handle); _eventSet = default;
    }
    private int SetIdentifier(bool resident) => resident ? _sound.BattleSetIdentifier
        : _eventSet.Handle != 0 ? _eventSet.Identifier : throw new InvalidOperationException("Battle event sound with bank 0 before the event's set was registered (801e55dc).");


    /// <summary>Once per battle frame, before the event slice: a confirm press drives the open window (the window system
    /// reads the pad). Sprite callbacks (801e93e8) come from the sprite tasks of the battle effect interpreter.</summary>
    public void Frame(int pressed)
    {
        if ((pressed & 0x20) != 0 && _scene.Dialogues.ContainsKey(DialogueChannel)) _scene.AdvanceDialogue();
    }

    private string Actor(int participant)
    {
        if ((uint)participant >= BattleState.SlotCount || !_encounter.State[participant].Filled) throw new InvalidOperationException($"Battle event: participant {participant} holds no combatant (801e5a98).");
        return _encounter.State[participant].ActorId;
    }

    private static NotSupportedException Missing(string routine) => new($"Battle event routine {routine} has no owner on the disc path yet.");

    public bool Dialogue(int actor, int message, int portrait, int flags)
    {
        if (!_dialogueOpen)
        {
            var style = _encounter.State.Script!.Dialogue;
            uint shown = flags == 0 ? style.Flags : (uint)flags;
            var text = XenoText.Message(_encounter.EventMessages, message, XenogearsAssets.NameResolver(_encounter.World, _kernelNames));
            var decoded = XenogearsAssets.Dialogue(text);
            // 801e6dfc..801e6e14: a portrait (not ff, flag 2 clear) widens the window by 0x40 for 801e6750's face.
            bool face = portrait != 0xff && (shown & 2) == 0;
            _scene.SetDialoguePortrait(DialogueChannel, face ? Face(portrait, shown) : default);
            var opened = _scene.OpenDialogue(DialogueChannel, decoded, style.BattleLayout(decoded.Columns, decoded.Lines, shown, face));
            if (opened != Error.Ok) throw new InvalidOperationException($"Battle event dialogue {message} (801e6ce8) did not open: {opened}");
            _dialogueOpen = true; Calls.Add($"Dialogue actor={actor} message={message} portrait={portrait:x2} flags={shown:x}");
            return false;
        }
        if (_scene.Dialogues.ContainsKey(DialogueChannel)) return false;
        // 801e7114..801e719c: the window closed; +0x802 = 0 and the style takes the defaults 801e9c10 again.
        _dialogueOpen = false; _encounter.State.Script!.Dialogue = BattleEventInterpreter.DialogueDefaults;
        return true;
    }

    /// <summary>800b39c0 -> 800b36bc: one full-screen tile of the given semi-transparency mode whose colour moves
    /// linearly from the current one to (red, green, blue) over frames * 2 task steps; a tile that reaches black is
    /// removed. Mode 2 (subtract) with white is black, the battle's fade.</summary>
    public void Fader(int frames, int mode, int red, int green, int blue)
    {
        if (_playback.Vm.FaderHeld) { Calls.Add("Fader held (800d3638)"); return; }   // 800b39c4: 800d3638 set, the request is ignored
        var (blend, gain, alpha) = XenoFieldHost.SemiTransparency(mode, "800b39c0");
        var error = _scene.SetScreenColorEffect(new Color(red / 255f, green / 255f, blue / 255f, alpha), Math.Max(1, frames * 2), blend, false, gain, releaseWhenZero: true);
        if (error != Error.Ok) throw new InvalidOperationException($"Battle fader (800b39c0): the engine refused the screen effect ({error}).");
        Calls.Add($"Fader frames={frames} mode={mode} colour={red:x2}{green:x2}{blue:x2}");
    }

    /// <summary>OP23 -> 800aa384 on the battle's Gear controllers; the action's 02/03 end reports back (Gear phase 1).</summary>
    public void GearAction(int gear, int targetMask, int action) => _playback.StartEventGearAction(gear, targetMask, action, () => Interpreter.GearActionFinished(gear));
    /// <summary>800b8d04 + 800bfba0.</summary>
    public void GearActionRetire() => _playback.RetireEventGearAction();
    /// <summary>OP38 -> 800aa320 on the battle's Gear controllers.</summary>
    public void GearAnimation(int gear, int targetMask, int animation) =>
        (_playback.Gears ?? throw Missing($"800aa320 (Gear animation {animation} of actor state {gear}) in a battle without Gears"))!.Animate(gear, targetMask, animation);
    /// <summary>OP26 stored the destination on <see cref="BattleCinematicState.ReturnDestination"/>, which the battle's return reads.</summary>
    /// <summary>801e7770 also writes 8006f94e..8006f954, the save record's resume words +0x231a (field), +0x231c (camera),
    /// +0x231e and +0x2320 (variable 2 of the field mode's start), which game mode 1 after a battle movie enters from.</summary>
    public void ReturnDestination(int field, int yaw, int entry, int mode)
    {
        Calls.Add($"ReturnDestination field={field} entry={entry}");
        var resume = _encounter.World.Resume;
        resume.Field = field & 0xffff; resume.Camera = yaw & 0xffff; resume.Position = entry & 0xffff; resume.Entry = mode & 0xffff;
    }
    /// <summary>801e77e4: the movie request game mode 6 plays when the battle ends (<see cref="TitleLoop.DiscBattleMovie"/>);
    /// <paramref name="fade"/> is 8004fe47, the pad lock.</summary>
    public void Movie(int mode, int file, int fade, int frames) => ((SceneTree)Engine.GetMainLoop()).Root.GetNode<TitleLoop>("/root/TitleLoop").DiscBattleMovie = (mode, file, fade, frames);

    /// <summary>800b3658 (from 801e78f8): the battle's one scene shake task moves its amplitude to (x, y, z) over ticks * 2
    /// steps; the camera adds its alternating offset (800c354c) to the view (<see cref="BattleCamera.Shake"/>).</summary>
    public void SceneShake(int x, int y, int z, int ticks)
    {
        _camera.Shake(x, y, z, ticks);
        Calls.Add($"SceneShake {x},{y},{z} ticks={ticks}");
    }

    /// <summary>801e9958 / 801e7914 (80032e88 + 801e9978) / 801e9ad4: the event's choreography task on the battle effect
    /// interpreter (<see cref="Xeno.Battle.BattlePlayback.BindChoreography"/>).</summary>
    public void Choreography(int handle, int clip) { _playback.PlayChoreography(handle, clip); Calls.Add($"Choreography handle={handle} clip={clip}"); }
    public (int Resource, int Handle) BindChoreography(int participant, int asset) { Calls.Add($"BindChoreography participant={participant} asset={asset}"); return _playback.BindChoreography(participant, asset); }
    public void RemoveChoreography(int handle, int resource) { _playback.RemoveChoreography(handle); Calls.Add($"RemoveChoreography handle={handle}"); }

    /// <summary>801e9b2c: 800bc3f8(0) (restore mode 800c367c = 0), 800bc2f0(0) (camera mode 0) and the camera lock 800c37c8 = 1:
    /// the battle camera holds its goals, and framing requests (800bc404) leave it alone.</summary>
    public void ResetCamera()
    {
        _camera.RestoreMode = 0; _camera.SetMode(0); _camera.Locked = true;
        Calls.Add("ResetCamera");
    }

    /// <summary>801e7de4: the music's volume moves to <paramref name="volume"/> over <paramref name="ticks"/> (the one sound service).</summary>
    public void MusicFade(int volume, int ticks) { _sound.FadeMusic(volume, ticks); Calls.Add($"MusicFade volume={volume} ticks={ticks}"); }
    /// <summary>801e7f70 -> 80039f18: a set sound on a free channel; bank 0 is the event's own set ([800d3278]+0x818),
    /// otherwise the resident battle set (8005919c).</summary>
    public void Sound(bool resident, int sound, int volume, int pan)
    {
        _sound.PlaySetSound(SetIdentifier(resident), sound, volume, pan);
        Calls.Add($"Sound {(resident ? "resident" : "event")} sound={sound} volume={volume} pan={pan}");
    }
    /// <summary>801e7ff4 -> 8003a2e4: the level of the channels playing the sound.</summary>
    public void SoundVolume(bool resident, int sound, int volume)
    {
        _sound.SetSetSoundLevel(SetIdentifier(resident), sound, volume);
        Calls.Add($"SoundVolume {(resident ? "resident" : "event")} sound={sound} volume={volume}");
    }
    /// <summary>801e80f0 on the battle's one combat state and drawing (<see cref="BattleEncounter.Mount"/>).</summary>
    public bool Mount()
    {
        if (!_encounter.Mount(_playback)) return false;
        Calls.Add("Mount slot=0");
        return true;
    }

    /// <summary>801e9430: the sprite task plays <paramref name="animation"/> on the battle effect interpreter (800245d8;
    /// negative = ~n from the alternate set, the party's attack bundle) with the end callback 801e93e8 (80021bf8), which
    /// clears the participant's busy byte. The scene's drawing shows a bank animation by its engine clip.</summary>
    public void SpriteAnimation(int participant, int animation) => Play(participant, animation, -1, "SpriteAnimation");

    private void Play(int participant, int animation, int target, string routine)
    {
        Actor(participant);
        // The drawing shows the frames the sprite task draws (DiscBattleView.Present): one presentation path.
        _playback.StartEventAnimation(participant, animation, target, () => Interpreter.SpriteFinished(participant));
        Calls.Add($"{routine} participant={participant} animation={animation}{(target >= 0 ? $" target={target}" : "")}");
    }

    /// <summary>801e950c: 800245d8 with the sprite task's current animation (+af) again.</summary>
    public void SpriteAnimationRestart(int participant)
    {
        _playback.RestartEventAnimation(participant);
        Calls.Add($"SpriteAnimationRestart participant={participant}");
    }
    /// <summary>801e9550: the sprite task's wait (+9e) and frame base (+34) return to 0, +40 bits 2..7 clear.</summary>
    public void SpritePlaybackReset(int participant)
    {
        _playback.ResetEventPlayback(participant);
        Calls.Add($"SpritePlaybackReset participant={participant}");
    }

    /// <summary>801e95e4 (walk: face, animation 2, distance task 800bf7c8 with the arrival 801e95b0) / 801e9694 (jump: animation
    /// 3) on the participant's sprite task; the cycle callback 801e93e8 reports through SpriteFinished.</summary>
    public void SpriteTravel(int participant, int x, int y, int z, bool turn)
    {
        Actor(participant);
        _playback.StartEventTravel(participant, x, y, z, turn, () => Interpreter.SpriteFinished(participant));
        Calls.Add($"SpriteTravel participant={participant} to=({x},{y},{z}) {(turn ? "walk" : "jump")}");
    }
    /// <summary>OP45 each execution: 80085388 and 800c4000[target] = the damage type the attack drawing's f8 reads.</summary>
    public void PrepareScriptedDamage(int target, int damageType) => _playback.PrepareEventDamage(target, damageType);
    /// <summary>801e9894(attacker, target): the attacker faces its target and acts on it (+74); then 801e9430 plays the
    /// attack animation, whose end reports through SpriteFinished. A combatant with a Gear body is not aimed through the
    /// engine: its Gear's root drawing matrix (record 0 +0c, 8009fb70) already places and heads the body, so an actor turn
    /// would turn it twice (as DiscBattleView's start aim, facing1).</summary>
    public void SpriteAttack(int attacker, int target, int animation)
    {
        bool gearBody = _playback.Gears?.Controllers[attacker] != null;
        if (!gearBody && _scene.AimActor(Actor(attacker), new(ActorAimKind.Actor, Target: Actor(target))) != Error.Ok) throw new InvalidOperationException($"Battle event attacker {attacker} cannot face {target} (801e9894).");
        Play(attacker, animation, target, "SpriteAttack");
    }
    /// <summary>801e9700(caster, ability) + 801e9760(caster, target): the scripted cast on the battle playback; both routines
    /// draw frames inside themselves, so the event holds (<see cref="Holding"/>) until the cast's counted tasks ended.</summary>
    public void AbilityCast(int caster, int target, int ability)
    {
        Actor(caster);
        _playback.StartEventCast(caster, ability);
        Calls.Add($"AbilityCast caster={caster} target={target} ability={ability}");
    }
    /// <summary>Event ops 42 / 43: 8007ff14(0), the Gear turn setup of slot 0 (its latch, command panel and fuel line,
    /// work2 +adh / +c7h set), and 800800e8(0), which clears the flags again; the cockpit is the battle HUD's
    /// (<see cref="BattleState.EventCockpit"/>).</summary>
    public void PartyStatus(bool open) => _encounter.State.EventCockpit = open ? 0 : -1;
    /// <summary>800d3368[slot]+0x35 = 0: the disc path draws no sprite highlight, so every one is already clear.</summary>
    public void ClearSpriteHighlights() => Calls.Add("ClearSpriteHighlights");
    /// <summary>800b838c(set, clip): the voice plays through the one sound service (<see cref="Sound.XenoSound.StartVoice"/>); the
    /// routine does not return until the voice ends, drawing whole battle frames meanwhile (800be790: tasks, camera, view),
    /// which the battle view runs while <see cref="Holding"/>.</summary>
    public void Voice(int set, int clip)
    {
        _sound.StartVoice(set, clip); _voice = true;
        Calls.Add($"Voice set={set} clip={clip}");
    }
    private bool _voice;
    /// <summary>A routine that draws frames inside itself (the voice wait 800b84d4) holds the battle loop: true while it
    /// runs; when the voice ended, its set and bank are released (800b84f4..800b8510) and the loop goes on.</summary>
    public bool Holding
    {
        get
        {
            if (_playback.EventCastRunning) return true;
            if (!_voice) return false;
            if (_sound.VoicePlaying) return true;
            _sound.EndVoice(); _voice = false; return false;
        }
    }
    /// <summary>OP4A -> 8009c0e0(0): party slot 0 enters attack level 4 for 3 command turns (entity +148h = 4, +162h = 3)
    /// and character 0's Gear special-option word (8006ed0e, <see cref="CharacterState.GearCommandFlags"/>) gains bit 4000h (System Id).</summary>
    public void BattleRoutine9c0e0()
    {
        var slot0 = _encounter.State[0];
        slot0.AttackLevel = 4;
        slot0.Mode4Turns = 3;
        _encounter.World.Roster.Get(0).GearCommandFlags |= 0x4000;
        Calls.Add("BattleRoutine9c0e0 slot=0");
    }
}
