// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Battle;
using Xeno.Combat;
using Xeno.Field;

namespace Xeno;

/// <summary>The target cursors' per-frame scale, as the cursor object's draw routine 800bceac sets it.</summary>
public partial class DiscBattleView
{
    /// <summary>
    /// 800bceac (the draw routine of the cursor object 800bd098 spawns, after its update 800bcfac placed it over the target and
    /// turned it 10h about y): the object's matrix is TransMatrix(position) . RotMatrix(angles) composed with the frame view
    /// 8004fbb8 (8004931c), then scaled (80021b14, 8004974c) by s = (1000000h / ((H &lt;&lt; 12) / tz)) / 2 on every axis, tz the
    /// composed translation's z and H the projection distance (ReadGeomScreen 8004a0dc; (H &lt;&lt; 12) itself when tz is 0), so
    /// the cursor keeps one size on screen (its model units / 2 in pixels) at any distance.
    /// </summary>
    private void ScaleTargetMarkers()
    {
        var view = FrameView(); var markers = Encounter.State.Controls.Markers;
        for (int slot = 0; slot < markers.Length; slot++)
        {
            if (!markers[slot].Visible) continue;
            string identity = (MarkerActorBase + slot).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!Field.Actors.TryGetValue(identity, out var actor)) continue;
            var p = actor.Position;
            int z = PsxGte.RotTrans(view, (int)Math.Round(p.X * 64), (int)Math.Round(-p.Y * 64), (int)Math.Round(p.Z * 64)).Z;
            int a1 = z != 0 ? (BattleCamera.ScreenDistance << 12) / z : BattleCamera.ScreenDistance << 12;
            if (a1 == 0) throw new InvalidOperationException($"The target cursor of slot {slot} is too far for 800bceac's scale (tz {z}).");
            int scale = 0x1000000 / a1 / 2;
            if (Field.SetActorScale(identity, scale / 4096f) != Godot.Error.Ok) throw new InvalidOperationException("Cannot scale the target cursor.");
        }
    }
}
