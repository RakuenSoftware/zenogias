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
/// message block, sprite animations through the scene's character drawings, the scene shake on the engine camera, music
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
    private readonly Vector3 _cameraTarget, _cameraEye;
    private readonly Action<int, int> _ensureAnimation;
    /// <summary>Participant -> the animation its sprite plays (+0xaf), and the participants whose end-of-animation callback
    /// 801e93e8 is armed (801e9430 installs it through 80021bf8).</summary>
    private readonly Dictionary<int, string> _animation = new();
    private readonly HashSet<int> _callbacks = new();
    private bool _dialogueOpen;
    public BattleEventInterpreter Interpreter = null!;
    /// <summary>Every routine call in order (routine name and arguments), for validators.</summary>
    public readonly List<string> Calls = new();

    public DiscBattleEventHost(FieldScene scene, BattleEncounter encounter, Sound.XenoSound sound, string[] kernelNames, Vector3 cameraTarget, Vector3 cameraEye, Action<int, int> ensureAnimation)
    {
        _scene = scene; _encounter = encounter; _sound = sound; _kernelNames = kernelNames; _cameraTarget = cameraTarget; _cameraEye = cameraEye; _ensureAnimation = ensureAnimation;
    }

    /// <summary>The stance each participant's drawing starts in (the animation +0xaf the restart routines replay).</summary>
    public void SetStance(int participant, string animation) => _animation[participant] = animation;

    /// <summary>Once per battle frame, before the event slice: a confirm press drives the open window (the window system
    /// reads the pad), and an armed sprite whose animation ended runs its callback 801e93e8 (clears the busy byte).</summary>
    public void Frame(int pressed)
    {
        if ((pressed & 0x20) != 0 && _scene.Dialogues.ContainsKey(DialogueChannel)) _scene.AdvanceDialogue();
        if (_callbacks.Count == 0) return;
        foreach (int participant in new List<int>(_callbacks))
            if (_scene.AnimationStates.TryGetValue(Actor(participant), out var state) && state.Done) { _callbacks.Remove(participant); Interpreter.SpriteFinished(participant); }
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
        var (blend, gain, alpha) = XenoFieldHost.SemiTransparency(mode, "800b39c0");
        var error = _scene.SetScreenColorEffect(new Color(red / 255f, green / 255f, blue / 255f, alpha), Math.Max(1, frames * 2), blend, false, gain, releaseWhenZero: true);
        if (error != Error.Ok) throw new InvalidOperationException($"Battle fader (800b39c0): the engine refused the screen effect ({error}).");
        Calls.Add($"Fader frames={frames} mode={mode} colour={red:x2}{green:x2}{blue:x2}");
    }

    public void GearAction(int gear, int targetMask, int action) => throw Missing($"800aa384 (Gear action {action} of actor state {gear}: the Gear action interpreter and Gear bodies)");
    public void GearActionRetire() => throw Missing("800b8d04/800bfba0 (Gear action retire)");
    public void GearAnimation(int gear, int targetMask, int animation) => throw Missing($"800aa320 (Gear animation {animation} of actor state {gear})");
    /// <summary>OP26 stored the destination on <see cref="BattleCinematicState.ReturnDestination"/>, which the battle's return reads.</summary>
    public void ReturnDestination(int field, int yaw, int entry, int mode) => Calls.Add($"ReturnDestination field={field} entry={entry}");
    public void Movie(int mode, int file, int fade, int frames) => throw Missing($"8004fe44/80062514 (movie {file} from a battle)");

    /// <summary>800b3658: the scene shake task moves its amplitude to (x, y, z) over ticks * 2 steps; as the converted
    /// presentation drew it, an alternating view-space shake of that amplitude (retail units / 64).</summary>
    public void SceneShake(int x, int y, int z, int ticks)
    {
        var error = _scene.ShakeCamera(new Vector3(-x / 64f, y / 64f, z / 64f), Math.Max(1, ticks * 2), CameraShakePattern.Alternate, 2, CameraShakeSpace.View);
        if (error != Error.Ok) throw new InvalidOperationException($"Battle scene shake (800b3658): the engine refused it ({error}).");
        Calls.Add($"SceneShake {x},{y},{z} ticks={ticks}");
    }

    public void Choreography(int handle, int clip) => throw Missing($"801e9958 (choreography clip {clip})");
    public (int Resource, int Handle) BindChoreography(int participant, int asset) => throw Missing($"80032e88/801e9978 (choreography asset {asset} for participant state {participant})");
    public void RemoveChoreography(int handle, int resource) => throw Missing("801e9ad4/800320e8 (choreography removal)");

    /// <summary>801e9b2c: the camera returns to the arena's combat setup (the disc path's battle camera is that setup).</summary>
    public void ResetCamera()
    {
        _scene.SnapCamera(CameraPart.Target, _cameraTarget); _scene.SnapCamera(CameraPart.Eye, _cameraEye);
        Calls.Add("ResetCamera");
    }

    /// <summary>801e7de4: the music's volume moves to <paramref name="volume"/> over <paramref name="ticks"/> (the one sound service).</summary>
    public void MusicFade(int volume, int ticks) { _sound.FadeMusic(volume, ticks); Calls.Add($"MusicFade volume={volume} ticks={ticks}"); }
    public void Sound(bool resident, int sound, int volume, int pan) => throw Missing($"80039f18 (sound {sound} of the {(resident ? "resident battle bank 8006919c" : "event's own bank [800d3278]+0x818")}: battle sound banks are not loaded by the sound service)");
    public void SoundVolume(bool resident, int sound, int volume) => throw Missing($"8003a2e4 (volume of battle sound {sound})");
    public void Mount() => throw Missing("801e80f0 (party slot 0 boards its Gear)");

    /// <summary>801e9430: the sprite plays <paramref name="animation"/> (800245d8) and arms the end-of-animation callback
    /// 801e93e8 (80021bf8); a negative animation is ~index in the attack bank 800c3618.</summary>
    public void SpriteAnimation(int participant, int animation)
    {
        if (animation < 0) throw Missing($"801e9430 with attack-bank animation ~{~animation} (attack drawings 800c3618: the battle effect interpreter)");
        string id = Actor(participant), name = animation switch { 0 => "idle", 1 => "walk", _ => "animation." + animation };
        _ensureAnimation(participant, animation);
        var error = _scene.SetActorAnimation(id, name);
        if (error != Error.Ok) throw new InvalidOperationException($"Battle event sprite animation {animation} of participant {participant} (801e9430): {error}.");
        _animation[participant] = name; _callbacks.Add(participant);
        Calls.Add($"SpriteAnimation participant={participant} animation={animation}");
    }

    /// <summary>801e950c: 800245d8 with the sprite's current animation (+0xaf) again.</summary>
    public void SpriteAnimationRestart(int participant) => Replay(participant, "SpriteAnimationRestart");
    /// <summary>801e9550: the sprite's tick (+0x9e) and frame base (+0x34) return to 0: its animation plays from its start.</summary>
    public void SpritePlaybackReset(int participant) => Replay(participant, "SpritePlaybackReset");

    private void Replay(int participant, string routine)
    {
        string id = Actor(participant);
        if (!_animation.TryGetValue(participant, out var name)) throw new InvalidOperationException($"Battle event {routine}: participant {participant} has no animation to replay.");
        var error = _scene.SetActorAnimation(id, name);
        if (error != Error.Ok) throw new InvalidOperationException($"Battle event {routine} of participant {participant}: {error}.");
        Calls.Add($"{routine} participant={participant}");
    }

    public void SpriteTravel(int participant, int x, int y, int z, bool turn) => throw Missing($"{(turn ? "801e95e4" : "801e9694")} (participant {participant} {(turn ? "walks" : "jumps")} to ({x},{y},{z}): the movement drawing and arrival task 800bf73c of the battle effect interpreter)");
    public void PrepareScriptedDamage(int target, int damageType) => throw Missing($"80085388 + 800c4000 (a scripted attack's damage records for target {target}, type {damageType}: OP45's attack drawing 801e9894 belongs to the battle effect interpreter)");
    public void SpriteAttack(int attacker, int target, int animation) => throw Missing($"801e9894 (scripted attack of participant {attacker} on {target})");
    public void AbilityCast(int caster, int target, int ability) => throw Missing($"801e9700/801e9760 (ability {ability} cast by participant {caster})");
    public void PartyStatus(bool open) => throw Missing($"{(open ? "8007ff14" : "800800e8")} (the party status window)");
    /// <summary>800d3368[slot]+0x35 = 0: the disc path draws no sprite highlight, so every one is already clear.</summary>
    public void ClearSpriteHighlights() => Calls.Add("ClearSpriteHighlights");
    public void Voice(int set, int clip) => throw Missing($"800b838c (voice set {set} clip {clip}, directory 0x2d)");
    public void BattleRoutine9c0e0() => throw Missing("8009c0e0(0)");
}
