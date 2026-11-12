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
        if (field.PrepareScreenQuads("battle.items", face.ItemQuadCapacity) != Error.Ok) throw new InvalidOperationException("Cannot prepare the item selector.");
        if (field.PrepareScreenQuads("battle.fuel", face.FuelQuadCapacity) != Error.Ok) throw new InvalidOperationException("Cannot prepare the Gear fuel line.");
        foreach (var marker in markers) if (marker != null) field.Actors[marker].Visible = false;
    }

    public void HideCommands() => _field.HideScreenQuads("battle.items");

    /// <summary>Everything of the battle frame's HUD (80076418): once the battle loop has ended, the result program draws alone.</summary>
    public void Hide(BattleState state)
    {
        HideCommands(); _field.HideScreenQuads("battle.fuel");
        for (int slot = 0; slot < _markers.Length; slot++) if (_markers[slot] is { } marker) _field.Actors[marker].Visible = false;
    }

    /// <summary>The command phase: the open list (items 80090a18, techniques, Special Options 8008cfb8) or, while the member may
    /// act and nothing is selected, the command ring of its menu page.</summary>
    public void PresentCommands(BattleEncounter encounter)
    {
        var state = encounter.State;
        if (state.Selection.Stage == BattleSelectionStage.List)
        {
            var items = state.Items; var selection = state.Selection;
            if ((selection.Kind switch { BattleSelectionKind.Techniques => Interface.DrawTechniques("battle.items", encounter), BattleSelectionKind.SpecialOptions => Interface.DrawSpecialOptions("battle.items", encounter), _ => Interface.DrawItems("battle.items", items.Order, encounter.World.Inventory, selection.Cursor, selection.Scroll, selection.Pointer, items.Presentable) }) != Error.Ok) throw new InvalidOperationException("Cannot draw the original item selector.");
            return;
        }
        // The command ring and the AP dividers are the HUD frame's (BattleHudFrame / BattleCommandRing).
        _field.HideScreenQuads("battle.items");
    }

    /// <summary>Every frame (the party window is drawn as retail packets by <see cref="BattleHudFrame"/>, the hit numbers by
    /// <see cref="BattleHitDrawing"/> in the world): the Gear cockpit (80074ab8) and the target cursors over the selected
    /// targets (<see cref="BattleControls.AdvanceMarker"/>). <paramref name="spriteHeight"/>: a sprite combatant's height when
    /// its drawing has no frame yet.</summary>
    public void PresentStatus(BattleEncounter encounter, Func<int, int> spriteHeight)
    {
        var state = encounter.State;
        GearCockpit.Flags(encounter, out bool cockpit, out bool decorated);
        if (Interface.DrawFuelLine("battle.fuel", state, cockpit, decorated, encounter.World.AdvancedDeathblows) != Error.Ok) throw new InvalidOperationException("Cannot draw the original Gear cockpit panel.");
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
