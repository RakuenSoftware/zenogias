using Godot;
using Xeno.Combat;

namespace Xeno;

/// <summary>The mounted combatants' bodies show their Gear controllers' skeletons each battle frame: the bones the
/// interpreter posed (records n+1 = Bone n) and the root's rotation (record 0 +54..+58) under the model's yaw; the root's
/// place is the combatant's position (BattleGears.Publish).</summary>
public partial class DiscBattleView
{
    private readonly Node3D?[] _gearBodies = new Node3D?[0x20];
    /// <summary>The controllers the clone bodies (slots 13h..1eh) were built for.</summary>
    private readonly Xeno.Battle.GearController?[] _cloneOf = new Xeno.Battle.GearController?[0x20];

    private void PoseGears()
    {
        var gears = Playback.Gears; if (gears == null) return;
        // 800ab898 / 800a9ff0: a clone (slots 13h..1eh) gets a body of its source's rig while its controller lives (an actor
        // declared with the arena, CloneActorBase + slot - 13h); the body is placed by its own root (+5c..+64), as the
        // drawing 800a44c0 draws every controller of 800d3368.
        for (int slot = 0x13; slot < 0x1f; slot++)
        {
            var controller = gears.Controllers[slot];
            if (ReferenceEquals(controller, _cloneOf[slot])) continue;
            string id = CloneId(slot);
            if (_gearBodies[slot] != null) { Field.Rigs[id].Visible = false; _gearBodies[slot] = null; }
            _cloneOf[slot] = controller;
            if (controller == null || gears.Rigs[slot] is not { } rig) continue;
            var root = GearRigScene.Build(rig, Field); _gearBodies[slot] = root;
            string bank = $"gear{++_cloneBodies}";
            if (Field.PrepareRigBank(id, bank, root) != Error.Ok || Field.ActivateRig(Field.RigBanks[(id, bank)]) != Error.Ok) throw new System.InvalidOperationException($"Gear clone slot {slot:x} cannot take its rig.");
            Field.Rigs[id].Visible = true;
        }
        for (int slot = 0x13; slot < 0x1f; slot++)
            if (_gearBodies[slot] != null && gears.Controllers[slot] is { } clone)
            {
                var s = clone.Skeleton; const int t = Xeno.Battle.GearSkeleton.Translation;
                Field.SetActorPosition(CloneId(slot), new(s.S32(0, t) / 64f, -s.S32(0, t + 4) / 64f, s.S32(0, t + 8) / 64f));
            }
        for (int slot = 0; slot < _gearBodies.Length; slot++)
        {
            if (_gearBodies[slot] is not { } body || gears.Controllers[slot] is not { } controller) continue;
            var s = controller.Skeleton;
            GearRigScene.Pose(body, s);
            const int r = Xeno.Battle.GearSkeleton.Rotation;
            body.Quaternion = new Quaternion(Vector3.Up, (float)GearRigScene.ModelYaw) * GearRigScene.Rotation(s.S16(0, r), s.S16(0, r + 2), s.S16(0, r + 4));
        }
    }

    public const int CloneActorBase = 9300;
    private int _cloneBodies;
    private static string CloneId(int slot) => (CloneActorBase + slot - 0x13).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The clone actors (slots 13h..1eh) the arena declares.</summary>
    private static void AddCloneActors(Godot.Collections.Dictionary document)
    {
        var objects = document["objects"].AsGodotArray();
        for (int slot = 0x13; slot < 0x1f; slot++) objects.Add(new Godot.Collections.Dictionary { ["id"] = CloneActorBase + slot - 0x13, ["model"] = -1, ["position"] = new Godot.Collections.Array { 0, 0, 0 }, ["sprite"] = false });
    }
}
