using Godot;
using System;
using System.Buffers.Binary;
using Xeno.Battle;
using Xeno.Combat;
using Xeno.Disc;
using Wol.Engine.World;

namespace Xeno;

/// <summary>
/// The disc battle's camera: <see cref="BattleCamera"/> (battle overlay 800bb7f8..800bcaf8) owns the view; this part feeds it
/// the combatants as the sprite table and battle records hold them, calls its framing where retail calls 800bc404, runs its
/// frame update (800bbab8) once per battle frame and hands the drawn eye and target to the engine camera.
/// </summary>
public partial class DiscBattleView
{
    /// <summary>The one battle camera of this battle.</summary>
    public BattleCamera Camera { get; } = new();
    private readonly BattleCameraSubject[] _cameraSubjects = new BattleCameraSubject[BattleState.SlotCount];
    private int _cameraTicks, _framedMask = int.MinValue;
    private bool _endFramed;

    /// <summary>800b81fc..800b8260 (eye = arena configuration +0x482, target +0x47c) and 800bb7f8; then the battle start's
    /// framing 80071230: 800bc404(800d39dc), the combatants 80072538 counts in (filled, not dead (status 7c &amp; c000),
    /// not hidden).</summary>
    private void StartCamera(BattleArenaData arena)
    {
        BattlePoint Point(int at) => new(BinaryPrimitives.ReadInt16LittleEndian(arena.Configuration.AsSpan(at)), BinaryPrimitives.ReadInt16LittleEndian(arena.Configuration.AsSpan(at + 2)), BinaryPrimitives.ReadInt16LittleEndian(arena.Configuration.AsSpan(at + 4)));
        Camera.Start(Point(0x482), Point(0x47c));
        // The engine camera follows the battle camera alone, with the battle's projection: H 0x200 and the draw context's GTE
        // origin (0xa0, 0xa4), 0xa4 - 112 = 52 lines below the 224-line centre.
        Field.SetCameraScriptMode(true);
        Field.Camera.SetFrustum(224f * .05f / BattleCamera.ScreenDistance, new Vector2(0, (BattleCamera.OffsetY - 112) * .05f / BattleCamera.ScreenDistance), .05f, 2000);
        var state = Encounter.State; int mask = 0;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            var actor = state[slot];
            if (actor.Filled && (actor.Status7c & 0xc000) == 0 && !actor.Hidden) mask |= 1 << slot;
        }
        FrameCamera(mask);
        ShowCamera();
    }

    /// <summary>800bc404(mask) over the combatants as drawn now.</summary>
    public void FrameCamera(int mask)
    {
        ReadCameraSubjects(); Camera.Frame(mask, _cameraSubjects); _framedMask = mask;
    }

    /// <summary>One battle tick of the camera. The player's command phase frames the acting member and the selected targets
    /// (800bc404 from the command routines, <see cref="BattleControls.CameraMask"/>); a won battle frames every combatant
    /// and an escape none (800b8588 / 800b85f4, before the party's end poses). 800bbab8 runs once per battle frame
    /// (two ticks) and the drawn eye and target become the engine camera.</summary>
    private void AdvanceCamera()
    {
        var state = Encounter.State;
        if (state.Cycle.Stage == TurnStage.Finished)
        {
            if (!_endFramed && state.Phase is BattlePhase.Victory or BattlePhase.Escaped)
            {
                _endFramed = true; int mask = 0;
                if (state.Phase == BattlePhase.Victory && !state.Rewards.SilentResult)
                    for (int slot = 0; slot < BattleState.SlotCount; slot++) if (state[slot].Filled && !state[slot].Hidden && Field.Actors.ContainsKey(state[slot].ActorId)) mask |= 1 << slot;
                FrameCamera(mask);
            }
        }
        else if (Encounter.PlayerCanAct && state.Controls.CameraMask != _framedMask) FrameCamera(state.Controls.CameraMask);
        if ((_cameraTicks++ & 1) != 0) return;
        ReadCameraSubjects(); Camera.Update(_cameraSubjects);
        ShowCamera();
    }

    private void ShowCamera()
    {
        static Vector3 World(BattlePoint point) => new(point.X / 64f, -point.Y / 64f, point.Z / 64f);
        // 800bba18..800bba5c: the scene shake's offset (800c354c) joins the view translation, i.e. eye and target move by -Rᵀ·s.
        var (sx, sy, sz) = Camera.ShakeWorldOffset();
        var shake = new Vector3(sx / 64f, -sy / 64f, sz / 64f);
        Field.SnapCamera(CameraPart.Target, World(Camera.Target) + shake); Field.SnapCamera(CameraPart.Eye, World(Camera.Eye) + shake);
    }

    /// <summary>The sprite table 800ccb3c and battle records as the camera reads them: a drawn slot's position in 16.16 world
    /// units (y down) and, for a Gear, its drawing height (+0x36).</summary>
    private void ReadCameraSubjects()
    {
        var state = Encounter.State;
        for (int slot = 0; slot < BattleState.SlotCount; slot++)
        {
            var actor = state[slot];
            if (!actor.Filled || !Field.Actors.TryGetValue(actor.ActorId, out var body)) { _cameraSubjects[slot] = default; continue; }
            var p = body.Position;
            static int Fixed(float value) => (int)Math.Round(value * 64 * 65536);
            short height = actor.Mounted ? (short)Math.Round(Field.GetRigDrawingHeight(actor.ActorId) * 64) : (short)0;
            _cameraSubjects[slot] = new(true, actor.Hidden, actor.Mounted, Fixed(p.X), Fixed(-p.Y), Fixed(p.Z), height);
        }
    }
}
