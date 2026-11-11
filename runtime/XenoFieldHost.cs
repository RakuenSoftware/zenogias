using System;
using System.Collections.Generic;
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
    /// <summary>The game's one sound service (<see cref="XenogearsAssets.Sound"/>).</summary>
    public required IFieldSound Sound { get; init; }
    /// <summary>80086200: the actor's drawn position projected by the scene camera, in the 320-pixel retail screen.</summary>
    public int ActorScreenX(int actor)
    {
        if (!Scene.Actors.TryGetValue(actor.ToString(System.Globalization.CultureInfo.InvariantCulture), out var node) || Scene.Camera == null) return 160;
        float x = Scene.Camera.UnprojectPosition(node.GlobalPosition).X, width = Scene.GetViewport().GetVisibleRect().Size.X;
        return (int)(x * 320 / width);
    }
    /// <summary>8008a558: disc reads complete synchronously at runtime, so the reader is never busy.</summary>
    public bool DiscBusy => false;
    /// <summary>800adbdc: set at field start (80077fe4), cleared when the field is left (80079514): the transition owner's
    /// committed handoff (phase Ready) is that exit.</summary>
    /// <summary>800adbdc: the field control word (set at field start, cleared when the field leaves).</summary>
    public bool FieldRunning => Control.Running != 0;

    // ---- actor family -------------------------------------------------------------------------------------------

    /// <summary>The field overlay (directory 0 file 14, loaded at 8006faf0) for its constant tables.</summary>
    public byte[] Overlay { get; init; } = [];
    /// <summary>The field's entrance table (FieldSceneSource.Entrances, the rows 8009fa54 reads).</summary>
    public IReadOnlyList<Xeno.Disc.FieldEntrance> Entrances { get; init; } = [];
    private readonly Dictionary<int, FieldActor> _actors = new();
    public FieldActor Actor(int actor) => _actors.TryGetValue(actor, out var found) ? found : _actors[actor] = new FieldActor();
    private static string Id(int actor) => actor.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Hands an actor change to the scene: the rotation turns the actor's model (4096 per turn; the scene's x and z
    /// turn the other way, as the converted landmarks do). The walk direction, forward vector and animation speed are read
    /// by the actor motion owner (not yet on the disc path).</summary>
    public void ActorChanged(int actor, ActorChange change)
    {
        if (change != ActorChange.Rotation || !Scene.Actors.TryGetValue(Id(actor), out var node)) return;
        var words = Actor(actor);
        node.Rotation = new(-(short)words.RotationX * Mathf.Tau / 4096, (short)words.RotationY * Mathf.Tau / 4096, -(short)words.RotationZ * Mathf.Tau / 4096);
    }

    /// <summary>8009e574: the actor stands at (x, z) on the walk surface (height from the surface under it, 0 off it).</summary>
    public void PlaceActor(int actor, int x, int z)
    {
        var at = new Vector3(x / 64f, 0, z / 64f); var ground = Scene.SurfacePosition(at);
        if (ground.Ok) at.Y = ground.Position.Y;
        var placed = Scene.SetActorPosition(Id(actor), at);
        if (placed != Error.Ok) throw new InvalidOperationException($"Field actor {actor} cannot stand at ({x}, {z}): {placed}.");
    }

    /// <summary>8009e810: the actor's height (y grows downward in field units).</summary>
    public void SetActorHeight(int actor, int y)
    {
        if (!Scene.Actors.TryGetValue(Id(actor), out var node)) throw new InvalidOperationException($"Field actor {actor} has no scene node.");
        var at = node.Position; at.Y = -y / 64f; Scene.SetActorPosition(Id(actor), at);
    }

    public int OverlayHalf(int address)
    {
        long offset = (uint)address - Xeno.Disc.FieldVram.OverlayBase;
        if (offset < 0 || offset + 2 > Overlay.Length) throw new InvalidOperationException($"Overlay address {address:x8} lies outside the loaded field overlay.");
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(Overlay.AsSpan((int)offset));
    }

    /// <summary>800adb1c: the transition owner has a request.</summary>
    public bool FieldChangePending => ScriptsSuspended;
    public int PartyCharacter(int slot) => World.PartyIdentity(slot);
    public void SetPartyActor(int slot, int actor) => Field.PartyActors[slot] = actor;

    /// <summary>800b226c: the controlled actor; the scene's player is attached to it on its walk layer.</summary>
    public int ControlledActor
    {
        get => Field.ControlledEntity;
        set
        {
            Field.ControlledEntity = value;
            string id = Id(value);
            if (Scene.Actors.ContainsKey(id) && Scene.PlayerId != id && Scene.WalkmeshLayers.Length > 0)
            {
                int layer = Scene.ActorWalkmeshes.GetValueOrDefault(id);
                var attached = Scene.AttachPlayer(id, Scene.WalkmeshLayers[layer], layer, requireSurface: false);
                if (attached != Error.Ok) throw new InvalidOperationException($"The controlled field actor {value} cannot take the player: {attached}.");
            }
        }
    }
    public bool PartyGearGraphics => Field.GearGraphics;
    public bool PartySlotInGear(int slot) => World.PartyRecord(slot) is { Mounted: true };
    /// <summary>Party drawings requested by 16, kept for the sprite lane's bank decoder (as <see cref="Sprites"/>).</summary>
    public readonly List<(int Actor, int Character, int Slot)> PartySprites = new();
    public void PartyMemberSprite(int actor, int character, int slot) => PartySprites.Add((actor, character, slot));
    public void AbsentPartyMember(int actor) { if (Scene.Actors.TryGetValue(Id(actor), out var node)) node.Visible = false; }

    /// <summary>8009fa54: the entrance row <paramref name="entry"/> (x, z, walk layer) places the actor.</summary>
    public void PlaceAtEntry(int actor, int entry)
    {
        if (Entrances.Count == 0) return; // 8009fa54: a script without the 0xff entrance table places nothing
        if ((uint)entry >= (uint)Entrances.Count) throw new InvalidOperationException($"Field entry {entry} is past the {Entrances.Count} entrances of the field.");
        var row = Entrances[entry];
        Scene.ActorWalkmeshes[Id(actor)] = row.Layer;
        PlaceActor(actor, row.X, row.Z);
    }

    /// <summary>800b21ce / 800b2176: set by opcodes not yet on the disc path; clear.</summary>
    public bool IdleMarksSuppressed => false;
    /// <summary>800b2176: fe 54 / 98 hold the player, fe 53 releases.</summary>
    public bool PlayerControlHeld => Control.PlayerHold != 0;
    public bool DialogueOpen => Scene.Dialogues.Count != 0;
    /// <summary>a7's free path: the scene's player control runs from the pad this frame (800adb68 = 1).</summary>
    public void ControlPlayer(int actor)
    {
        Field.PlayerControlTick = true;
        if (!Scene.ControlEnabled) Scene.ControlEnabled = true;
    }
    /// <summary>fe 41: the slot's in-Gear byte (campaign +0x22b1 + slot) is set. The campaign keeps that byte on the slot's
    /// roster record; an empty slot or the guest's slot has none, and a member who joins later starts on foot
    /// (XenoWorld.JoinParty clears it), so retail's write to an empty slot leaves nothing to observe.</summary>
    public void BoardGear(int slot)
    {
        if (World.PartyRecord(slot) is { } member) member.Mounted = true;
    }
    /// <summary>8004f34c: the field control word (the disc field view starts it at the loaded field).</summary>
    public int CurrentField => Control.Field;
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
