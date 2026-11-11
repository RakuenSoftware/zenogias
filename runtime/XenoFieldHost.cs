using System;
using Godot;
using Wol.Engine.Flow;
using Wol.Engine.World;
using Xeno.Field;

namespace Xeno;

/// <summary>
/// The field interpreter's host in the game: every member routes to an existing owner. Script variables are the
/// banks of <see cref="XenoWorld"/> and <see cref="XenoFieldState"/> (through <see cref="FieldVariableBank"/>);
/// field-local words (party actors, transitions) are <see cref="XenoFieldState"/>'s; presentation is the engine's
/// <see cref="FieldScene"/>. Family lanes add members to <see cref="IFieldHost"/> and implement them here.
/// </summary>
public sealed class XenoFieldHost : IFieldHost
{
    public XenoFieldHost(FieldScene scene, XenoWorld world, XenoFieldState field)
    {
        Scene = scene; World = world; Field = field;
    }

    public FieldScene Scene { get; }
    public XenoWorld World { get; }
    public XenoFieldState Field { get; }

    /// <summary>800adb1c: a field change is in progress (the transition owner has a request).</summary>
    public bool ScriptsSuspended => Field.Transition.Phase != FieldTransitionPhase.Idle;
    /// <summary>800adb74 == 1: a field movie plays (the movie owner is active).</summary>
    public bool FirstActorOnly => Field.Movie.Active != null;
    /// <summary>800b21cc; no script sets it yet on the disc path.</summary>
    public bool PartyActorsSuspended => false;
    public int PartyActor(int slot) => Field.PartyActors[slot];
    /// <summary>The field's input owner: held (masked by d5's enable mask) and accumulated words.</summary>
    public int Buttons => Field.Input.Buttons;
    public int AccumulatedButtons { get => Field.Input.Accumulated; set => Field.Input.Accumulated = value; }
    /// <summary>Sprite setups requested by scripts (80076ac0), in order.</summary>
    public readonly System.Collections.Generic.List<(int Actor, FieldSpriteSetup Setup)> Sprites = new();
    /// <summary>The field's sprite drawings (the one sprite-bank decoder over the archive's banks and the field VRAM).</summary>
    public FieldSpriteDrawings? Drawings { get; set; }
    public void ActorSprite(int actor, in FieldSpriteSetup setup) { Sprites.Add((actor, setup)); Drawings?.Bind(Scene, actor, setup); }

    // ---- field camera (FieldCamera registers -> the engine's field camera) ----------------------------------------
    // Retail field units are 16.16 words with y down; the scene keeps (x, -y, z) / 64 and draws it through the mirrored
    // view (XenoHandedness, retail look-at 80073750), so retail headings and points map without a turn.
    private const double FieldUnit = 64.0 * 65536.0;
    public static Vector3 ToScene(Fixed3 point) => new((float)(point.X / FieldUnit), (float)(-point.Y / FieldUnit), (float)(point.Z / FieldUnit));
    public static Fixed3 FromScene(Vector3 point) => new(checked((int)Math.Round(point.X * FieldUnit)), checked((int)Math.Round(-point.Y * FieldUnit)), checked((int)Math.Round(point.Z * FieldUnit)));

    public FieldCamera Camera => Field.Camera;
    public Fixed3 CameraGoal(CameraFocus focus) => FromScene(focus == CameraFocus.Target ? Scene.CameraTargetGoal : Scene.CameraEyeGoal);
    public Fixed3 CameraDrawn(CameraFocus focus) => FromScene(focus == CameraFocus.Target ? Scene.CameraTarget : Scene.CameraEye);
    public bool CameraMoving(CameraFocus focus) => Scene.CameraTracks[(int)Part(focus)].Active;
    /// <summary>The engine's follow camera in retail units: heading 4096 per turn (unwrapped, as 800af9e6 accumulates),
    /// pitch in degrees, distance (scene distance * 32, see a0) and the 4096-based zoom.</summary>
    public CameraFollow CameraFollow => new((short)Math.Round(Scene.OrbitHeading * 4096 / Math.Tau), (short)Math.Round(Mathf.RadToDeg(Scene.OrbitPitch)),
        (int)Math.Round(Scene.CameraDistance * 32), (short)Math.Round(Scene.CameraScale * 4096));
    public Fixed3 ActorPosition(int actor) => Scene.Actors.TryGetValue(actor.ToString(), out var node) ? FromScene(node.Position)
        : throw new InvalidOperationException($"Field camera: actor {actor} has no scene actor (8009cd7c operand).");

    private static CameraPart Part(CameraFocus focus) => focus == CameraFocus.Target ? CameraPart.Target : CameraPart.Eye;

    /// <summary>The frame update's mode bookkeeping (80073230) before the scripts run; rate changes reach the engine.</summary>
    public void CameraFrame()
    {
        if (Camera.Frame(this)) CameraChanged(CameraChange.Response);
        // 800adc08 (the hold that keeps a finished black layer active) has no established writer yet: clear.
        for (int layer = 0; layer < FieldScreen.Layers; layer++) Screen.Frame(layer, hold: false);
        Scene.SetCameraScriptMode(Camera.Mode == 1);
    }

    public FieldScreen Screen => Field.Screen;
    public FieldControl Control => Field.Control;
    /// <summary>800adb2c / 8004f308 / 800adb90 have no owner on the disc path yet (sound load, CD and the fe 4a family
    /// set them in retail); none of them is raised, so the field is never busy.</summary>
    public bool FieldBusy => false;
    /// <summary>800adb70: the movie owner has a movie starting or running.</summary>
    public bool MovieRequested => Field.Movie.Active != null;
    /// <summary>800af98c as the frame update forms it from the goals (80073a64): ratan2(target - eye) - 0x400.</summary>
    public int CameraViewHeading
    {
        get
        {
            var target = CameraGoal(CameraFocus.Target); var eye = CameraGoal(CameraFocus.Eye);
            return (short)(Arctangent.Atan2(unchecked(target.Z - eye.Z), unchecked(target.X - eye.X)) - 0x400);
        }
    }
    /// <summary>The controlled actor's +0x106 direction. The actor words are the actor lane's (FieldActor); until
    /// that lands on this branch the disc path has no controlled actor and reads 0.</summary>
    public int ControlledDirection => 0;
    /// <summary>98 / 12: the one transition owner takes the change (scripts stop while it is pending, 800adb1c) and
    /// the disc field view hands it to the title loop.</summary>
    public void FieldChangeRequested()
    {
        var control = Control;
        if (!Field.Transition.Request(new FieldDestination(control.Field, World.Variables.Read(2, false), control.TransitionMode, control.TransitionTicks), new PresentationReceipt(0, 0, 0), approach: false))
            throw new InvalidOperationException($"Field change to {control.Field}: the transition owner already has one ({Field.Transition.Phase}).");
    }
    /// <summary>ratan2 over the installed boot executable's table (set by the disc field view).</summary>
    public Xeno.Battling.BattlingArctangent Arctangent { get; set; } = null!;
    public FieldLighting Lighting => Field.Lighting;
    /// <summary>fe 3f: the back colour lights every model (the scene's ambient light, in the document's linear space);
    /// e5: the depth cue colour as ambient and the fog colour between near and far (field units / 64), as the
    /// converter's environment.fog lowering did (minimum span 100 units).</summary>
    public void LightingChanged(bool fog)
    {
        var lighting = Lighting; var error = Error.Ok;
        if (!fog) error = Scene.SetAmbientLight(Color.Color8(lighting.AmbientRed, lighting.AmbientGreen, lighting.AmbientBlue), true);
        else
        {
            error = Scene.SetAmbientLight(Color.Color8(lighting.CueRed, lighting.CueGreen, lighting.CueBlue), true);
            if (error == Error.Ok) error = Scene.SetDepthFog(Color.Color8(lighting.FogRed, lighting.FogGreen, lighting.FogBlue), lighting.FogNear / 64f, lighting.FogFar / 64f, 100 / 64f);
        }
        if (error != Error.Ok) throw new InvalidOperationException($"Field lighting: the engine refused {(fog ? "e5" : "fe 3f")} ({error}).");
    }
    public bool MenuDisabled { get => Field.MenuDisabled; set => Field.MenuDisabled = value; }
    public bool CompassHidden { get => Field.CompassHidden; set => Field.CompassHidden = value; }
    /// <summary>f1 started a screen colour layer: the engine's screen effect moves to the colour the layer reaches
    /// (current + step * frames) over the same frames. Modes 0 mix at half opacity, 1 add, 2 subtract, 3 add at a
    /// quarter: the PSX semi-transparency rates, as the converter's screen.color_effect lowering mapped them.</summary>
    public void ScreenChanged(int layer)
    {
        var effect = Screen.Effects[layer];
        float Channel(int value, int step) => Math.Clamp((value + (long)step * effect.Ticks) / 65280f, 0, 1);
        var (blend, gain, alpha) = effect.Mode switch
        {
            0 => (CanvasItemMaterial.BlendModeEnum.Mix, 1f, .5f), 1 => (CanvasItemMaterial.BlendModeEnum.Add, 1f, 1f),
            2 => (CanvasItemMaterial.BlendModeEnum.Sub, 1f, 1f), 3 => (CanvasItemMaterial.BlendModeEnum.Add, .25f, 1f),
            _ => throw new InvalidOperationException($"Screen effect mode {effect.Mode} (f1 8008b248) is not a semi-transparency rate."),
        };
        var error = Scene.SetScreenColorEffect(new Color(Channel(effect.Red, effect.RedStep), Channel(effect.Green, effect.GreenStep), Channel(effect.Blue, effect.BlueStep), alpha), Math.Max(1, effect.Ticks), blend, false, gain, releaseWhenZero: true);
        if (error != Error.Ok) throw new InvalidOperationException($"Screen effect: the engine refused layer {layer} ({error}).");
    }

    public void BackgroundChanged()
    {
        if (Scene.SetScreenBackground(Color.Color8(Screen.BackgroundRed, Screen.BackgroundGreen, Screen.BackgroundBlue)) != Error.Ok) throw new InvalidOperationException("Screen background: the engine refused the e7 colour.");
    }

    public void CameraChanged(CameraChange change)
    {
        var camera = Camera; Error error = Error.Ok;
        switch (change)
        {
            case CameraChange.Geometry:
                // a0: H = distance (8004a14c); the scene camera's vertical field of view spans the 224-line screen at
                // that plane, its distance is retail distance / 32 (the follow update 80072b70 places the eye at
                // 2 * distance field units), the heading is 4096 per turn.
                if (camera.Projection <= 0) throw new InvalidOperationException($"Field camera: projection distance {camera.Projection} (a0 8009ba7c) must be positive.");
                error = Scene.SetCameraGeometry(camera.Distance / 32f, Mathf.RadToDeg(2 * MathF.Atan(112f / camera.Projection)), (float)(camera.Heading * Math.Tau / 4096), camera.Pitch, camera.Projection / 128f);
                break;
            case CameraChange.Heading:
                error = Scene.SetCameraGeometry(Scene.CameraDistance, Scene.Camera.Fov, (float)(camera.Heading * Math.Tau / 4096), Mathf.RadToDeg(Scene.OrbitPitch), Scene.SpriteNearClip);
                break;
            case CameraChange.Points:
                foreach (var focus in new[] { CameraFocus.Target, CameraFocus.Eye })
                {
                    if (error == Error.Ok) error = Scene.SetCameraPoint(Part(focus), false, ToScene(camera.Start(focus)));
                    if (error == Error.Ok) error = Scene.SetCameraPoint(Part(focus), true, ToScene(camera.End(focus)));
                }
                break;
            case CameraChange.TargetMove: case CameraChange.EyeMove: case CameraChange.TargetSnap: case CameraChange.EyeSnap:
            {
                var focus = change is CameraChange.TargetMove or CameraChange.TargetSnap ? CameraFocus.Target : CameraFocus.Eye;
                error = Scene.SetCameraPoint(Part(focus), false, ToScene(camera.Start(focus)));
                if (error == Error.Ok) error = Scene.SetCameraPoint(Part(focus), true, ToScene(camera.End(focus)));
                if (error == Error.Ok) error = Scene.InterpolateCamera(Part(focus), Math.Max(1, camera.Ticks(focus)), snapStart: change is CameraChange.TargetSnap or CameraChange.EyeSnap);
                break;
            }
            case CameraChange.Response:
                error = Scene.SetCameraResponse(camera.EyeRate, camera.TargetRate, 1 / 64.0, 16, invertY: true);
                break;
            case CameraChange.Mode:
            {
                Scene.SetCameraScriptMode(camera.Mode == 1);
                // 800af9d8 0x8000 locks manual rotation (80072854 / 800728f8 read the masked pad: L1 0x4, R1 0x8).
                var request = Field.CameraOrbitControl; request.Enabled = (camera.FollowFlags & 0x8000) == 0;
                error = Scene.SetCameraOrbitControl(request.Enabled && (Field.Input.EnabledMask & 0xc) != 0, request.Step, request.Ticks);
                break;
            }
            case CameraChange.Zoom:
                // The scene's camera scale is the 4096-based zoom; the frame update reaches the goal after ZoomTicks frames.
                error = Scene.SetCameraScalar(CameraPart.Scale, (camera.ZoomFixed + camera.ZoomStep * camera.ZoomTicks) / 65536f / 4096f, camera.ZoomTicks);
                break;
            case CameraChange.Shake:
            {
                var goal = new Fixed3(camera.Shake.X + camera.ShakeStep.X * camera.ShakeTicks, camera.Shake.Y + camera.ShakeStep.Y * camera.ShakeTicks, camera.Shake.Z + camera.ShakeStep.Z * camera.ShakeTicks);
                var amplitude = ToScene(goal);
                error = Scene.ShakeCamera(new Vector3(amplitude.X, -amplitude.Y, amplitude.Z), Math.Max(1, camera.ShakeTicks));
                break;
            }
            case CameraChange.TrackHeight:
                Scene.CameraFollowHeightHold = camera.TrackHeight == 0;
                break;
            case CameraChange.RotationStops:
                Scene.SetCameraOrbitStops((byte)camera.RotationStops);
                break;
        }
        if (error != Error.Ok) throw new InvalidOperationException($"Field camera: the engine refused {change} ({error}).");
    }
    /// <summary>8009cd18 over the engine's dialogue owner: the actor's window is open while the scene shows it.</summary>
    public bool DialogueWindowOpen(int actor) => Scene.Dialogues.ContainsKey(actor.ToString());
    /// <summary>f4 0 (8009bf14): the window closes (the scene's close records the answer and releases waits).</summary>
    public void CloseDialogueWindow(int actor) => Scene.CloseDialogue(actor.ToString());
}
