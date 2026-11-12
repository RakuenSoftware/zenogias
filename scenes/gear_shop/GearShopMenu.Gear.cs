using System;
using Godot;
using Wol.Engine.World;
using Xeno.Battle;
using Xeno.Disc;
using Xeno.Field;
using Xeno.Menu;
using GArray = Godot.Collections.Array;
using GDictionary = Godot.Collections.Dictionary;

namespace Xeno;

/// <summary>
/// The pilot's Gear the Gear merchant draws behind its menu (801ce7e0 -> the mecha module's 801e7d14 each frame, into the
/// large order table under the menu's): the rig the program loads for the Gear (<see cref="GearShopGear"/>) built by the one
/// rig builder (<see cref="GearRigScene"/>) in a 3D view of its own, the one mecha slot owner (<see cref="FieldGearRigs"/>,
/// a fresh one: 801e738c clears the module's slots) running the Gear's controller, and the program's camera
/// (<see cref="GearShopCamera"/>). The view is composed between the program's black clear and the menu's polygon canvas,
/// as the order table draws the Gear before the menu.
/// <para>Not matched yet: the Gear's lighting (one light from above, colour matrix 1.5, back colour 3ch) and its shadow quad
/// (801dcf5c) are not drawn (the textures show unshaded); beside the oracle's Gear packets the drawn Gear shows its back and
/// about 4/3 the size (as if a quarter nearer); without the mirrored view it still shows its back, so the root's facing and
/// the view's depth still differ from retail (the rig builder's model conversion against this camera is to be traced).</para>
/// </summary>
public partial class GearShopMenu
{
    private const string GearActor = "0";
    private SubViewport? _gearViewport;
    private TextureRect? _gearView;
    private FieldScene? _gearScene;
    private Node3D? _gearBody;
    private FieldGearRigs? _gearRigs;
    private GearController? _gearController;
    private GearShopGear? _gear;
    private GearShopCamera _camera = new();
    private double _bodyScale;
    private bool _sub;
    /// <summary>801e7d14's tick count in the merchant: its fifth argument is a stale stack word (801ce7e0 leaves it), and the
    /// oracle measured 0 and 3 by turns.</summary>
    private int _mechaFrames;

    /// <summary>The Gear id on show (-1 none) and the camera, for validators.</summary>
    public int GearShown => _gear?.Gear ?? -1;
    public GearShopCamera GearCamera => _camera;

    /// <summary>801d5d38 / 801cdd74 on opening: the 3D view under the menu's canvas and the first pilot's Gear.</summary>
    private void PrepareGear(GearShopState state)
    {
        if (_gearViewport == null || !IsInstanceValid(_gearViewport))
        {
            _gearViewport = new SubViewport { OwnWorld3D = true, TransparentBg = true, Size = new Vector2I(960, 672), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            AddChild(_gearViewport);
            _gearView = new TextureRect { Texture = _gearViewport.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore };
            _gearView.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            _retailLayer!.AddChild(_gearView);
            _retailLayer.MoveChild(_gearView, _retailCanvas!.GetIndex());
        }
        _camera = new GearShopCamera(); _sub = false; _mechaFrames = 0;
        ShowGear(state);
    }

    /// <summary>801cf9bc / 801cfab8 for the pilot's Gear (on opening and on R1 / L1): the slot rebuilt.</summary>
    private void ShowGear(GearShopState state)
    {
        var gear = GearShopGear.For(_program!, state.Pilot!.Gear.Id);
        if (gear == _gear && _gearBody != null) return;
        _gear = gear;
        if (_gearScene != null && IsInstanceValid(_gearScene)) { _gearScene.QueueFree(); _gearScene = null; _gearBody = null; }
        if (gear == null) { _gearController = null; return; }
        var objects = new GArray { new GDictionary { ["id"] = 0, ["position"] = new GArray { 0, 0, 0 }, ["model"] = -1, ["sprite"] = false } };
        using var document = new GDictionary { ["schema"] = 1, ["presentation_hz"] = 30, ["models"] = new GArray(), ["objects"] = objects, ["walkmeshes"] = new GArray() };
        using var textures = new GDictionary();
        _gearScene = new FieldScene { Name = "GearShopGear", MirrorView = XenoHandedness.MirrorView };
        _gearViewport!.AddChild(_gearScene);
        if (_gearScene.LoadField(document, textures) != Error.Ok) throw new InvalidOperationException("The Gear merchant's Gear view was refused.");
        _gearScene.PrepareEnvironment();
        if (_gearScene.SetAmbientLight(Colors.White) != Error.Ok) throw new InvalidOperationException("Cannot light the Gear merchant's Gear.");
        _gearScene.SetCameraScriptMode(true);
        var rig = GearRigSource.Load(_disc!, gear.Rig);
        // The body is placed by its own root each frame (no actor: the scene's presentation poses would hold it).
        _gearBody = GearRigScene.Build(rig, _gearScene);
        _gearScene.Geometry.AddChild(_gearBody);
        // 801e738c clears the module's slots; 801e742c binds slot 1; 801cfab8 sets the ground, the drawing scale, the root's
        // heading and tilt, then starts the Gear's animation.
        _gearRigs = new FieldGearRigs(Xeno.Battling.BattlingArctangent.FromExecutable(_disc!.Executable()), (_, _, _, _, _, _) => { });
        var controller = _gearController = _gearRigs.Bind(-1, 1, gear.Rig, rig);
        // The configuration's scale is the rig builder's root scale; the merchant's +1c replaces it.
        _bodyScale = rig.Scale * gear.Scale / controller.MotionScale;
        controller.Set16(0x60, gear.Ground); controller.MotionScale = gear.Scale;
        const int r = GearSkeleton.Rotation;
        controller.Skeleton.Set16(0, r + 2, controller.Skeleton.S16(0, r + 2) + GearShopGear.HeadingTurn);
        controller.Skeleton.Set16(0, r, controller.Skeleton.S16(0, r) + GearShopGear.Tilt);
        _gearRigs.Start(1, gear.Animation);
        PoseGear();
    }

    /// <summary>The merchant closes: its Gear goes (the field's module is set up again by the field).</summary>
    private void ReleaseGear()
    {
        if (_gearScene != null && IsInstanceValid(_gearScene)) _gearScene.QueueFree();
        _gearScene = null; _gearBody = null; _gearController = null; _gearRigs = null; _gear = null;
    }

    /// <summary>One merchant frame of the Gear: the camera's step (801cba2c from 801cbda0), the module's update (801e7d14),
    /// the pose and the view.</summary>
    private void StepGear(GearShopState state)
    {
        if (_gearController == null || _gearRigs == null) return;
        bool sub = state.List != null || state.Sale != null;
        if (sub != _sub) { if (sub) _camera.Turn(_program!, _gear!.Gear, state.Selection, state.Option); else _camera.Back(); _sub = sub; }
        // 801cba2c writes the root's heading while it moves (its bit 4), the target on the last step.
        bool turning = (_camera.Moving & 4) != 0;
        _camera.Step();
        if (turning) _gearController.Skeleton.Set16(0, GearSkeleton.Rotation + 2, _camera.Heading);
        _gearRigs.Frame(_mechaFrames++ % 2 == 0 ? 0 : 3);
        PoseGear();
    }

    /// <summary>The skeleton as drawn and the camera of 801cbda0: RotMatrix(0, 400h, 0) with translation (0, height,
    /// distance) (retail units; /64 with y flipped here), with SetGeomScreen(512) over the 224 lines.</summary>
    private void PoseGear()
    {
        if (_gearScene == null || _gearBody == null || _gearController == null) return;
        var s = _gearController.Skeleton; const int r = GearSkeleton.Rotation, t = GearSkeleton.Translation;
        GearRigScene.Pose(_gearBody, s);
        // The root: record 0's place and rotation under the model's yaw, scaled by +1c * record 0's +4c (801dc5c0), the
        // merchant's +1c in place of the configuration's.
        const int k = GearSkeleton.Scale;
        var rootScale = new Vector3(s.S16(0, k), s.S16(0, k + 2), s.S16(0, k + 4)) / 4096f;
        _gearBody.Transform = new Transform3D(new Basis(new Quaternion(Vector3.Up, (float)GearRigScene.ModelYaw) * GearRigScene.Rotation(s.S16(0, r), s.S16(0, r + 2), s.S16(0, r + 4))).Scaled(rootScale * (float)_bodyScale),
            new Vector3(s.S32(0, t) / 64f, -s.S32(0, t + 4) / 64f, s.S32(0, t + 8) / 64f));
        // The eye -R^T.T and the view's z row, from the one RotMatrix (8003f738) of work+218h; retail y is down.
        var m = PsxGte.RotMatrix(0, 0x400, 0); int tx = 0, ty = _camera.Height, tz = _camera.Distance;
        var eyeRetail = new Vector3(-(m.M11 * tx + m.M21 * ty + m.M31 * tz) / 4096f, -(m.M12 * tx + m.M22 * ty + m.M32 * tz) / 4096f, -(m.M13 * tx + m.M23 * ty + m.M33 * tz) / 4096f);
        var eye = new Vector3(eyeRetail.X / 64, -eyeRetail.Y / 64, eyeRetail.Z / 64);
        var target = eye + new Vector3(m.M31, -m.M32, m.M33) / 4096f;
        if (_gearScene.SnapCamera(CameraPart.Eye, eye) != Error.Ok || _gearScene.SnapCamera(CameraPart.Target, target) != Error.Ok) throw new InvalidOperationException("Cannot place the merchant's Gear camera.");
        const float Near = .05f;
        _gearScene.Camera.SetFrustum(224 * Near / 512, Vector2.Zero, Near, 4000);
        _gearScene.CommitPresentationFrame();
    }
}
