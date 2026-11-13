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
    /// <summary>The one battle camera of this battle (held by the action playback, whose effect controllers drive it).</summary>
    public BattleCamera Camera => Playback.Camera;
    private readonly BattleCameraSubject[] _cameraSubjects = new BattleCameraSubject[BattleState.SlotCount];
    private int _framedMask = int.MinValue;
    private bool _endFramed;

    /// <summary>The battle start's
    /// framing 80071230: 800bc404(800d39dc), the combatants 80072538 counts in (filled, not dead (status 7c &amp; c000),
    /// not hidden).</summary>
    private void StartCamera(BattleArenaData arena)
    {
        // The playback started the camera from the arena configuration (800b81fc..800b8260, 800bb7f8).
        // The engine camera follows the battle camera alone, with the battle's projection: H 0x200 and the draw context's GTE
        // origin (0xa0, 0xa4), 0xa4 - 112 = 52 lines below the 224-line centre.
        Field.SetCameraScriptMode(true);
        ShowGeomOffset();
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
    /// and an escape none (800b8588 / 800b85f4, before the party's end poses). 800bbab8 runs once per vertical blank: here
    /// for the frame's last blank (the catch-up passes before it in <see cref="CatchUpCamera"/>), and the drawn eye and
    /// target become the engine camera.</summary>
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
        ReadCameraSubjects(); Playback.UpdateCamera();
        ShowCamera();
    }

    private (int X, int Y) _shownOffset = (-1, -1);
    /// <summary>The engine camera's projection: H 0x200 and the GTE geometry offset (the draw context's (0xa0, 0xa4), or
    /// what an effect's SetGeomOffset set); y - 112 lines below the 224-line centre (x stays at the 320-pixel centre).</summary>
    private void ShowGeomOffset()
    {
        var offset = (Camera.GeomOffsetX, Camera.GeomOffsetY);
        if (offset == _shownOffset) return;
        if (offset.Item1 != 160) throw new InvalidOperationException($"The battle view draws the GTE offset x {offset.Item1} only at the screen centre (160).");
        _shownOffset = offset;
        Field.Camera.SetFrustum(224f * .05f / BattleCamera.ScreenDistance, new Vector2(0, (offset.Item2 - 112) * .05f / BattleCamera.ScreenDistance), .05f, 2000);
    }

    private void ShowCamera()
    {
        ShowGeomOffset();
        static Vector3 World(BattlePoint point) => new(point.X / 64f, -point.Y / 64f, point.Z / 64f);
        // 800bba18..800bba5c: the scene shake's offset (800c354c) joins the view translation, i.e. eye and target move by -Rᵀ·s.
        var (sx, sy, sz) = Camera.ShakeWorldOffset();
        var shake = new Vector3(sx / 64f, -sy / 64f, sz / 64f);
        Field.SnapCamera(CameraPart.Target, World(Camera.Target) + shake); Field.SnapCamera(CameraPart.Eye, World(Camera.Eye) + shake);
    }

    /// <summary>The sprite table 800ccb3c and battle records as the camera reads them (the playback holds the table; a
    /// Gear's drawing height +36 comes from its rig).</summary>
    private void ReadCameraSubjects()
    {
        Playback.GearHeight ??= slot => (short)Math.Round(Field.GetRigDrawingHeight(Encounter.State[slot].ActorId) * 64);
        Playback.CameraSubjects(_cameraSubjects);
    }
}
