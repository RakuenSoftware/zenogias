using Godot;
using System;
using Wol.Engine;

namespace Xeno.Tests;

/// <summary>Each complete source clip must produce the same pose after an attack as on a fresh rig.</summary>
public partial class ValidateRigTransitions : Node
{
    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); GetTree().CurrentScene = null;
        try
        {
            GetNode<TitleLoop>("/root/TitleLoop").Paused = true; var assets = GetNode<XenogearsAssets>("/root/XenogearsAssets"); int compared = 0, failed = 0;
            foreach (var test in new[] { ("battle-2-1-weltall", "bank2_pose65", "pose_2_loop"), ("battle-2-1-weltall", "bank2_pose67", "pose_1_loop"), ("battle-2-1-enemy0", "pose_19", "pose_1_loop"), ("battle-2-1-enemy2", "pose_19", "pose_1_loop") })
            {
                var actual = (assets.RigContent(test.Item1) ?? throw new InvalidOperationException("Missing installed rig: " + test.Item1)).Scene; var reference = (assets.RigContent(test.Item1) ?? throw new InvalidOperationException("Missing installed rig: " + test.Item1)).Scene; AddChild(actual); AddChild(reference); actual.Visible = false; reference.Visible = false;
                var a = (AnimationPlayer)actual.FindChildren("*", "AnimationPlayer", true, false)[0]; var r = (AnimationPlayer)reference.FindChildren("*", "AnimationPlayer", true, false)[0]; a.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual; r.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
                a.Play(test.Item2); a.Advance(0); a.Seek(a.GetAnimation(test.Item2).Length, true); a.Play(test.Item3); a.Advance(0); r.Play(test.Item3); r.Advance(0);
                foreach (var value in reference.FindChildren("Bone*", "Node3D", true, false))
                {
                    var bone = (Node3D)value; var moved = actual.GetNode<Node3D>(reference.GetPathTo(bone)); compared++;
                    if (Math.Abs(bone.Quaternion.Dot(moved.Quaternion)) < .999999f || !bone.Position.IsEqualApprox(moved.Position))
                    { if (failed++ < 12) GD.Print($"RIG_TRANSITION_STALE rig={test.Item1} from={test.Item2} to={test.Item3} bone={bone.Name} dot={Math.Abs(bone.Quaternion.Dot(moved.Quaternion))}"); }
                }
                await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(actual); await GetNode<SceneManager>("/root/SceneManager").RetireRenderedNode(reference);
            }
            if (failed > 0) throw new InvalidOperationException($"Clip transitions retained {failed} stale source poses out of {compared} bones.");
            GD.Print($"XENO_RIG_TRANSITIONS_PASS rigs=3 transitions=4 bones={compared}"); GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
