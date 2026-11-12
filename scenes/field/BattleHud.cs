using Godot;
using System;
using Wol.Engine.World;
using Xeno.Combat;

namespace Xeno;

/// <summary>
/// The battle's on-screen interface over one <see cref="BattleInterface"/>, shared by every battle scene: the command ring and
/// the item / technique / Special Option lists, the party window and the Gear cockpit, the hit numbers (BattleDamageDisplays)
/// and the target cursors (the spinning marker over each selected combatant). The scene keeps the camera and playback.
/// </summary>
public sealed class BattleHud
{
    public BattleInterface Interface { get; }
    private readonly FieldScene _field;
    private readonly string?[] _markers;
    private readonly SpriteStyle _highlight = new();
    private ushort _popupMask;
    private static readonly string[] DamageKeys = ["battle.damage.0", "battle.damage.1", "battle.damage.2", "battle.damage.3", "battle.damage.4", "battle.damage.5", "battle.damage.6", "battle.damage.7", "battle.damage.8", "battle.damage.9", "battle.damage.10"];

    /// <param name="markers">Per combatant slot, the actor that draws its target cursor (null: none).</param>
    public BattleHud(FieldScene field, BattleInterface face, string?[] markers)
    {
        _field = field; Interface = face; _markers = markers;
        if (field.PrepareScreenQuads("battle.menu", face.MenuQuadCapacity) != Error.Ok) throw new InvalidOperationException("Cannot prepare the command ring.");
        if (field.PrepareScreenQuads("battle.items", face.ItemQuadCapacity) != Error.Ok) throw new InvalidOperationException("Cannot prepare the item selector.");
        if (field.PrepareScreenQuads("battle.party", face.PartyQuadCapacity) != Error.Ok) throw new InvalidOperationException("Cannot prepare the party window.");
        if (field.PrepareScreenQuads("battle.fuel", face.FuelQuadCapacity) != Error.Ok) throw new InvalidOperationException("Cannot prepare the Gear fuel line.");
        foreach (string key in DamageKeys) if (field.PrepareScreenQuads(key, face.DamageQuadCapacity) != Error.Ok) throw new InvalidOperationException("Cannot prepare native hit-number drawings.");
        for (int slot = 1; slot <= 8; slot++) if (field.PrepareScreenQuads("battle.attack_name." + slot, 1) != Error.Ok) throw new InvalidOperationException("Cannot prepare the original attack label.");
        foreach (var marker in markers) if (marker != null) field.Actors[marker].Visible = false;
    }

    public void HideCommands() { _field.HideScreenQuads("battle.menu"); _field.HideScreenQuads("battle.items"); }

    /// <summary>Everything of the battle frame's HUD (80076418): once the battle loop has ended, the result program draws alone.</summary>
    public void Hide(BattleState state)
    {
        HideCommands(); _field.HideScreenQuads("battle.party"); _field.HideScreenQuads("battle.fuel");
        foreach (string key in DamageKeys) _field.HideScreenQuads(key);
        for (int slot = 1; slot <= 8; slot++) _field.HideScreenQuads("battle.attack_name." + slot);
        for (int slot = 0; slot < _markers.Length; slot++) if (_markers[slot] is { } marker) _field.Actors[marker].Visible = false;
        _popupMask = 0;
    }

    /// <summary>The command phase: the open list (items 80090a18, techniques, Special Options 8008cfb8) or, while the member may
    /// act and nothing is selected, the command ring of its menu page.</summary>
    public void PresentCommands(BattleEncounter encounter)
    {
        var state = encounter.State;
        if (state.Selection.Stage == BattleSelectionStage.List)
        {
            var items = state.Items; var selection = state.Selection;
            _field.HideScreenQuads("battle.menu");
            if ((selection.Kind switch { BattleSelectionKind.Techniques => Interface.DrawTechniques("battle.items", encounter), BattleSelectionKind.SpecialOptions => Interface.DrawSpecialOptions("battle.items", encounter), _ => Interface.DrawItems("battle.items", items.Order, encounter.World.Inventory, selection.Cursor, selection.Scroll, selection.Pointer, items.Presentable) }) != Error.Ok) throw new InvalidOperationException("Cannot draw the original item selector.");
            return;
        }
        _field.HideScreenQuads("battle.items");
        if (encounter.PlayerCanAct && state.Selection.Stage == BattleSelectionStage.Idle)
        {
            if (Interface.DrawMenu("battle.menu", state.Controls.Menu, encounter.CommandMapping, state[state.Cycle.Slot].Character.CommandsEnabled) != Error.Ok) throw new InvalidOperationException("Cannot draw the original command ring.");
        }
        else _field.HideScreenQuads("battle.menu");
    }

    /// <summary>Every frame: the party window (80076418 → 800742a0), the Gear cockpit (80074ab8), the hit numbers the queued
    /// action's impact published (dispatched once per action through <paramref name="impactShown"/>) and the target cursors
    /// over the selected targets (<see cref="BattleControls.AdvanceMarker"/>). <paramref name="spriteHeight"/>: a sprite
    /// combatant's height when its drawing has no frame yet.</summary>
    public void PresentStatus(BattleEncounter encounter, ref bool impactShown, Func<int, int> spriteHeight)
    {
        var state = encounter.State; var displays = state.Displays; var playback = state.Queue.Playback;
        if (Interface.DrawPartyWindow("battle.party", state) != Error.Ok) throw new InvalidOperationException("Cannot draw the original party window.");
        GearCockpit.Flags(encounter, out bool cockpit, out bool decorated, out int cockpitSlot);
        if (Interface.DrawFuelLine("battle.fuel", state, cockpitSlot, cockpit, decorated, encounter.World.AdvancedDeathblows) != Error.Ok) throw new InvalidOperationException("Cannot draw the original Gear cockpit panel.");
        if (displays.Requested != displays.Completed)
        {
            if (!playback.AwaitingPlayback) throw new InvalidOperationException("A hit cue has no playing native action.");
            ref readonly var action = ref playback.Current;
            if (!impactShown) { displays.Dispatch(state, state.Queue.Actor!.Slot, action.Impact); impactShown = true; }
            displays.Completed = displays.Requested;
        }
        ushort active = displays.ActiveMask;
        for (int slot = 0; slot < 11; slot++)
        {
            if ((active & (1 << slot)) == 0) { if ((_popupMask & (1 << slot)) != 0) _field.HideScreenQuads(DamageKeys[slot]); continue; }
            ref readonly var popup = ref displays[slot]; var owner = state[slot];
            var origin = _field.Camera.UnprojectPosition(new(popup.Position.X, popup.Position.Y, popup.Position.Z));
            var current = _field.Camera.UnprojectPosition(_field.Actors[owner.ActorId].GlobalPosition); var size = _field.GetViewport().GetVisibleRect().Size;
            var offset = (origin - current) * new Vector2(320 / size.X, 224 / size.Y);
            if (Interface.DrawDamage(DamageKeys[slot], owner.ActorId, popup.Kind, checked((uint)popup.Amount), offset, new Color(popup.Red / 128f, popup.Green / 128f, popup.Blue / 128f, popup.Opacity)) != Error.Ok) throw new InvalidOperationException("Cannot draw the original hit result.");
        }
        _popupMask = active;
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
}
