// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using System;
using Wol.Engine.World;
using Xeno.Combat;

namespace Xeno;

/// <summary>
/// The battle's on-screen interface over one <see cref="BattleInterface"/>, shared by every battle scene: the command ring and
/// the item / technique / Special Option lists, the party window and the Gear cockpit, and the target cursors (the spinning marker over each selected combatant). The scene keeps the camera and playback.
/// </summary>
public sealed class BattleHud
{
    public BattleInterface Interface { get; }
    private readonly FieldScene _field;
    private readonly string?[] _markers;
    private readonly SpriteStyle _highlight = new();

    /// <param name="markers">Per combatant slot, the actor that draws its target cursor (null: none).</param>
    public BattleHud(FieldScene field, BattleInterface face, string?[] markers)
    {
        _field = field; Interface = face; _markers = markers;
        foreach (var marker in markers) if (marker != null) field.Actors[marker].Visible = false;
    }

    /// <summary>Everything of the battle frame's HUD (80076418): once the battle loop has ended, the result program draws alone.</summary>
    public void Hide(BattleState state)
    {
        for (int slot = 0; slot < _markers.Length; slot++) if (_markers[slot] is { } marker) _field.Actors[marker].Visible = false;
    }

    /// <summary>Every frame (the party window is drawn as retail packets by <see cref="BattleHudFrame"/>, the hit numbers by
    /// <see cref="BattleHitDrawing"/> in the world): the target cursors over the selected targets
    /// (<see cref="BattleControls.AdvanceMarker"/>). <paramref name="spriteHeight"/>: a sprite combatant's height when its
    /// drawing has no frame yet.</summary>
    public void PresentStatus(BattleEncounter encounter, Func<int, int> spriteHeight)
    {
        var state = encounter.State;
        var controls = state.Controls; int selected = encounter.PlayerCanAct ? controls.TargetMask : 0;
        for (int slot = 0; slot < 11; slot++)
        {
            if (_markers[slot] is not { } identity) continue;
            var actor = state[slot]; var drawing = _field.GetPresentedActorDrawing(actor.ActorId);
            int height = actor.Mounted ? (int)(_field.GetRigDrawingHeight(actor.ActorId) * 64) : drawing is { } frame ? unchecked((ushort)(unchecked(((frame.SourceHeight ?? 0) & 255) * actor.SourceScale) / 4096)) : spriteHeight(slot);
            if (!controls.AdvanceMarker(slot, actor.Filled && _field.Actors[actor.ActorId].Visible && (drawing != null || _field.Rigs.ContainsKey(actor.ActorId)) && (selected & (1 << slot)) != 0, height, _field.ActorPresentationTick)) continue;
            ref readonly var marker = ref controls.Markers[slot]; _field.Actors[identity].Visible = marker.Visible;
            _highlight.Red = _highlight.Green = _highlight.Blue = marker.Brightness;
            if (_field.CharacterDefinitions.ContainsKey(actor.ActorId) && _field.ApplySpriteStyle(actor.ActorId, _highlight) != Error.Ok) throw new InvalidOperationException("Cannot highlight the original target.");
            if (!marker.Visible) continue;
            var point = _field.Actors[actor.ActorId].Position;
            _field.SetActorPosition(identity, new((float)(Math.Floor(point.X * 64) / 64), (float)(Math.Ceiling(point.Y * 64) / 64 + marker.Height), (float)(Math.Floor(point.Z * 64) / 64)));
            _field.SetActorModelRotation(identity, Vector3.Axis.Y, (float)marker.Angle);
        }
    }

    private readonly (float Tint, Vector3? Back)[] _rigLights = new (float, Vector3?)[11];

    /// <summary>The target pulse on combatants drawn as 3D models (rigs), each frame: retail's cursor task (800bcfac) writes the
    /// pulse (800bcafc) into the target object's colour (+28h..+2ah) and 8001f6b0 copies it into the model's primitive
    /// colours, so a model target's texels are multiplied by it (the marker's brightness); a Gear (drawn by 800a9e70, not
    /// by its object's primitives) takes instead, while its bit of 800c3d14 is set, the pulsing back colour of 800a9a50 in
    /// its light (800a9e84..800a9ec8): <paramref name="gearBack"/> (null: the arena's). Through the engine's per-rig light
    /// (FieldScene.SetRigLight).</summary>
    /// <param name="gear">Whether the slot's body is a Gear.</param>
    public void PresentRigPulse(BattleEncounter encounter, Func<int, bool> gear, Func<int, Vector3?> gearBack)
    {
        var controls = encounter.State.Controls;
        for (int slot = 0; slot < 11; slot++)
        {
            var actor = encounter.State[slot];
            if (!actor.Filled || !_field.Rigs.ContainsKey(actor.ActorId)) continue;
            ref readonly var marker = ref controls.Markers[slot];
            (float Tint, Vector3? Back) light = gear(slot) ? (1f, gearBack(slot)) : (marker.Visible ? (float)marker.Brightness : 1f, null);
            if (light == _rigLights[slot]) continue;
            if (_field.SetRigLight(actor.ActorId, new Color(light.Tint, light.Tint, light.Tint), light.Back) != Error.Ok) throw new InvalidOperationException($"Slot {slot}'s model cannot take the target pulse.");
            _rigLights[slot] = light;
        }
    }
}
