using Godot;
using Xeno.Combat;

namespace Xeno;

/// <summary>The mounted combatants' bodies show their Gear controllers' skeletons each battle frame: the bones the
/// interpreter posed (records n+1 = Bone n) and the root's rotation (record 0 +54..+58) under the model's yaw; the root's
/// place is the combatant's position (BattleGears.Publish).</summary>
public partial class DiscBattleView
{
    private readonly Node3D?[] _gearBodies = new Node3D?[BattleState.SlotCount];

    private void PoseGears()
    {
        var gears = Playback.Gears; if (gears == null) return;
        for (int slot = 0; slot < _gearBodies.Length; slot++)
        {
            if (_gearBodies[slot] is not { } body || gears.Controllers[slot] is not { } controller) continue;
            var s = controller.Skeleton;
            GearRigScene.Pose(body, s);
            const int r = Xeno.Battle.GearSkeleton.Rotation;
            body.Quaternion = new Quaternion(Vector3.Up, (float)GearRigScene.ModelYaw) * GearRigScene.Rotation(s.S16(0, r), s.S16(0, r + 2), s.S16(0, r + 4));
        }
    }
}
