// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Numerics;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Combat;
using Xeno.Disc;
using Xeno.Field;

namespace Xeno.Stages;

public sealed partial class PortableBattleStage
{
    public (int Field, int Entry)? ReturnField { get; private set; }
    public int? ReturnMovie { get; private set; }

    private int _heldPad;
    private int _pressedPad;
    private bool _confirmLatched;
    private bool _eventDialogueOpen;
    private int _eventDialogueWait;

    private sealed class BattleEventHost(PortableBattleStage stage) : IBattleEventHost
    {
        private const string DialogueChannel = "battle_event";

        public bool Dialogue(int actor, int message, int portrait, int flags)
        {
            if (!stage._eventDialogueOpen)
            {
                string text = XenoText.Message(stage.Encounter.EventMessages, message).Text;
                var box = new PortableDialogueBox(
                    Text: text,
                    Position: new Vector2(24f, 148f),
                    Size: new Vector2(272f, 56f));
                stage._mount.Field.SetDialogueBox(DialogueChannel, box);
                stage._eventDialogueOpen = true;
                stage._eventDialogueWait = 12;
                stage._confirmLatched = false;
                return false;
            }
            if (stage._eventDialogueWait > 0)
            {
                stage._eventDialogueWait--;
                return false;
            }
            if (!stage._confirmLatched)
                return false;
            stage._confirmLatched = false;
            stage._mount.Field.CloseDialogue(DialogueChannel);
            stage._eventDialogueOpen = false;
            stage.Encounter.State.Script!.Dialogue = BattleEventInterpreter.DialogueDefaults;
            return true;
        }

        public void Fader(int frames, int mode, int red, int green, int blue)
        {
            if (stage.Playback.Vm.FaderHeld) return;
            stage.OnBattleFade(mode, red, green, blue, Math.Max(1, frames * 2));
        }

        public void GearAction(int gear, int targetMask, int action)
        {
            if (stage.Playback.Gears is { } gears && (uint)gear < (uint)gears.Controllers.Length && gears.Controllers[gear] != null)
                stage.Playback.StartEventGearAction(gear, targetMask, action, () => stage.Encounter.Event?.GearActionFinished(gear));
            else
                stage.Encounter.Event?.GearActionFinished(gear);
        }

        public void GearActionRetire() { }
        public void GearAnimation(int gear, int targetMask, int animation) { }

        public void ReturnDestination(int field, int yaw, int entry, int mode) =>
            stage.ReturnField = (field, entry);

        public void Movie(int mode, int file, int fade, int frames) =>
            stage.ReturnMovie = file;

        public void SceneShake(int x, int y, int z, int ticks) { }
        public void Choreography(int handle, int clip) { }
        public (int Resource, int Handle) BindChoreography(int participant, int asset) => (0, 0);
        public void RemoveChoreography(int handle, int resource) { }
        public void ResetCamera() { }
        public void MusicFade(int volume, int ticks) => stage._sound?.FadeMusic(volume, ticks);
        public void Sound(bool resident, int sound, int volume, int pan) { }
        public void SoundVolume(bool resident, int sound, int volume) { }

        public bool Mount()
        {
            stage.Encounter.Mount(stage.Playback);
            return true;
        }

        public void SpriteAnimation(int participant, int animation) { }
        public void SpriteAnimationRestart(int participant) { }
        public void SpritePlaybackReset(int participant) { }

        public void SpriteTravel(int participant, int x, int y, int z, bool turn) =>
            stage.Encounter.Event?.SpriteFinished(participant);

        public void PrepareScriptedDamage(int target, int damageType) { }

        public void SpriteAttack(int attacker, int target, int animation) =>
            stage.Encounter.Event?.SpriteFinished(attacker);

        public void AbilityCast(int caster, int target, int ability) =>
            stage.Encounter.Event?.SpriteFinished(caster);

        public void PartyStatus(bool open) { }
        public void ClearSpriteHighlights() { }
        public void Voice(int set, int clip) { }
        public void BattleRoutine9c0e0() { }
    }
}
