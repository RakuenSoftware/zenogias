// SPDX-License-Identifier: AGPL-3.0-only
using Wol.Engine.Flow;

namespace Xeno;

public enum FieldTransitionPhase : byte { Idle, Approaching, Ready }
public readonly record struct WorldMapArrival(int CameraYaw, int Mode);
public readonly record struct FieldDestination(int Field, int Entry, int Mode = 0, int FadeTicks = 0, WorldMapArrival? WorldMap = null);

/// <summary>The departing field owns one terminal handoff and its presentation receipt.</summary>
public sealed class FieldTransitionState
{
    public FieldTransitionPhase Phase { get; private set; }
    public FieldDestination Destination { get; private set; }
    public PresentationReceipt Receipt { get; private set; }
    private ScriptEntityState? _approachBody;
    private uint _collisionMask, _controlMask;

    public bool Request(in FieldDestination destination, in PresentationReceipt receipt, bool approach, ScriptEntityState? body = null)
    {
        if (Phase != FieldTransitionPhase.Idle || !receipt.Awaited || approach && body == null) return false;
        Destination = destination; Receipt = receipt;
        _approachBody = body;
        if (body != null)
        {
            _collisionMask = body.Flags0 & 0x80; _controlMask = body.Flags4 & 0x38;
            body.Flags0 |= 0x80; body.Flags4 |= 0x38;
        }
        Phase = approach ? FieldTransitionPhase.Approaching : FieldTransitionPhase.Ready;
        return true;
    }
    public bool Arrive(in PresentationReceipt receipt)
    {
        if (Phase != FieldTransitionPhase.Approaching || Receipt != receipt) return false;
        Phase = FieldTransitionPhase.Ready; return true;
    }
    public bool Cancel(in PresentationReceipt receipt)
    {
        if (Phase == FieldTransitionPhase.Idle || Receipt != receipt) return false;
        if (_approachBody is { } body)
        {
            body.Flags0 = (body.Flags0 & ~0x80u) | _collisionMask;
            body.Flags4 = (body.Flags4 & ~0x38u) | _controlMask;
            _approachBody = null;
        }
        Phase = FieldTransitionPhase.Idle; Receipt = default; Destination = default; return true;
    }
}
