// SPDX-License-Identifier: AGPL-3.0-only
using Godot;
using Xeno.Combat;

namespace Xeno;

/// <summary>The mounted combatants' bodies show their Gear controllers' skeletons each battle frame: the bones the
/// interpreter posed (records n+1 = Bone n) under the root's drawing matrix (record 0 +0c, <see cref="GearRigScene.Frame"/>);
/// the root's place is the combatant's position (BattleGears.Publish).</summary>
public partial class DiscBattleView
{
    private readonly Node3D?[] _gearBodies = new Node3D?[0x20];
    /// <summary>The controllers the clone bodies (slots 13h..1eh) were built for.</summary>
    private readonly Xeno.Battle.GearController?[] _cloneOf = new Xeno.Battle.GearController?[0x20];

    /// <summary>The controller each combatant slot's body was built for (a boarding makes one, CopyEnemy trades them).</summary>
    private readonly Xeno.Battle.GearController?[] _bodyOf = new Xeno.Battle.GearController?[Xeno.Combat.BattleState.SlotCount];
    private readonly bool[] _spriteFreed = new bool[Xeno.Combat.BattleState.SlotCount];
    private int _slotBodies;

    /// <summary>A combatant slot's actor takes a Gear body built from <paramref name="rig"/> by the one rig builder (a new rig bank,
    /// activated and shown).</summary>
    private void ShowGear(int slot, Xeno.Disc.GearRigData rig)
    {
        string id = Encounter.State[slot].ActorId, bank = _slotBodies++ == 0 ? "gear" : $"gear.{_slotBodies}";
        if (_gearBodies[slot] != null) Field.Rigs[id].Visible = false;
        var root = GearRigScene.Build(rig, Field); _gearBodies[slot] = root;
        var timing = LoadTimings.Measure("rig_bank");
        if (Field.PrepareRigBank(id, bank, root) != Error.Ok || Field.ActivateRig(Field.RigBanks[(id, bank)]) != Error.Ok) throw new System.InvalidOperationException($"Slot {slot} cannot take its Gear rig.");
        timing.Dispose();
        Field.Rigs[id].Visible = true;
        // The body faces by its root drawing matrix alone (8009fb70), not by the actor's heading (a sprite's facing before
        // a boarding): the rig node keeps heading 0.
        Field.UpdateCharacterDirection(id, false, 0f);
    }

    private void PoseGears()
    {
        // A boarding (800baf48) frees the slot's sprite task (800badd4): its drawing is hidden.
        for (int slot = 0; slot < 3; slot++)
            if (!_spriteFreed[slot] && _drawings.ContainsKey(slot) && Playback.Sprites[slot] == null)
            { _spriteFreed[slot] = true; Field.SetCharacterVisibility(Encounter.State[slot].ActorId, false); }
        var gears = Playback.Gears; if (gears == null) return;
        // The drawing loop 800a9e70 draws every controller of 800d3368 (8009f844): a combatant slot shows the rig of the
        // controller it now holds (set up at the start or by a boarding, 800bb540; traded by CopyEnemy, 800aa79c).
        for (int slot = 0; slot < _bodyOf.Length; slot++)
        {
            var controller = gears.Controllers[slot];
            if (controller == null)
            {
                if (_gearBodies[slot] != null) { Field.Rigs[Encounter.State[slot].ActorId].Visible = false; _gearBodies[slot] = null; }
                _bodyOf[slot] = null;
                continue;
            }
            if (_bodyOf[slot] == null && _gearBodies[slot] != null) _bodyOf[slot] = controller;   // built at the battle's start
            if (!ReferenceEquals(controller, _bodyOf[slot]))
            {
                _bodyOf[slot] = controller;
                if (controller != null && gears.Rigs[slot] is { } rig) ShowGear(slot, rig);
            }
        }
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
            // 8009fb70..8009fb84: the Gear is drawn with CompMatrix(view, record 0's +0c), the root's drawing matrix 8009ef3c /
            // 8009f1c4 build (RotMatrix of +54..+58 times the motion scale x root scale, translation +5c..+64): the body takes
            // that matrix as it is (no model yaw), its translation being the actor's place (the combatant's / clone's root).
            var m = s.Matrix(0, 0x0c);
            var frame = GearRigScene.Frame(new Xeno.Field.GteMatrix(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22, 0, 0, 0));
            if (!_gearFrameReported.Contains(slot))
            {
                _gearFrameReported.Add(slot);
                var before = new Basis(new Quaternion(Vector3.Up, (float)GearRigScene.ModelYaw) * GearRigScene.Rotation(s.S16(0, Xeno.Battle.GearSkeleton.Rotation), s.S16(0, Xeno.Battle.GearSkeleton.Rotation + 2), s.S16(0, Xeno.Battle.GearSkeleton.Rotation + 4))).Scaled(body.Scale);
                GD.Print($"XENO_BATTLE_GEAR_FRAME slot={slot:x} root_matrix=[{m.M00},{m.M01},{m.M02};{m.M10},{m.M11},{m.M12};{m.M20},{m.M21},{m.M22}] forward_drawn={frame.Basis.Z} forward_model_yaw={before.Z} scale_drawn={frame.Basis.Scale} scale_model_yaw={before.Scale}");
            }
            body.Transform = frame;
        }
        DumpGears();
    }
    private readonly System.Collections.Generic.HashSet<int> _gearFrameReported = new();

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
