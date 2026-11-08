using System;
using System.Numerics;

namespace Xeno.Combat;

public struct BattleDamagePopup
{
    public int Kind,Amount,Age;
    public long Serial;
    public Vector3 Position;
    public byte Red,Green,Blue;
    public float Opacity,StepX;
    public bool Active;
}

/// <summary>Original hit-number lifetimes. Each active popup owns one small record on the game thread.</summary>
public sealed class BattleDamageDisplays
{
    public long Requested,Completed;
    private readonly BattleDamagePopup[] _popups=new BattleDamagePopup[BattleState.SlotCount];
    public ushort ActiveMask { get; private set; }
    public ref readonly BattleDamagePopup this[int slot]=>ref _popups[slot];

    public bool Begin(int slot,int kind,int amount,Vector3 position,bool mirrored)
    {
        if ((uint)slot>=BattleState.SlotCount || (uint)kind>11 || (uint)amount>=65535 || !float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z)) return false;
        ref var popup=ref _popups[slot];long serial=checked(popup.Serial+1);
        popup=new() { Kind=kind,Amount=amount,Serial=serial,Position=position,StepX=mirrored ? .1875f : -.1875f,Opacity=kind==4 ? .5f : 1,Active=true };
        switch (kind)
        {
            case 2:popup.Green=128;break;
            case 3:popup.Red=popup.Blue=128;break;
            case 5:popup.Red=128;break;
            case 11:popup.Blue=128;break;
            default:popup.Red=popup.Green=popup.Blue=128;break;
        }
        ActiveMask|=(ushort)(1<<slot);return true;
    }
    public bool Cancel(int slot,long serial)
    {
        if ((uint)slot>=BattleState.SlotCount || !_popups[slot].Active || _popups[slot].Serial!=serial) return false;
        _popups[slot].Active=false;ActiveMask&=(ushort)~(1<<slot);return true;
    }
    /// <summary>Original dispatch order and type-7 self-suppression. Only actual result packets are inspected.</summary>
    public ushort Dispatch(BattleState battle,int attacker,ReadOnlySpan<DamagePacket> packets)
    {
        if ((uint)attacker>=BattleState.SlotCount || packets.Length!=BattleState.SlotCount) throw new ArgumentException("Invalid hit-display batch.");
        ushort emitted=0;bool special=false;
        for (int slot=0;slot<BattleState.SlotCount;slot++)
        {
            ref readonly var packet=ref packets[slot];if (packet.Type==7) special=true;
            var actor=battle[slot];if (!actor.Filled || packet.Type==-1 || packet.Amount==65535 || attacker==slot && special) continue;
            if (!Begin(slot,packet.Type,checked((int)packet.Amount),actor.Position,actor.SourceMirror)) throw new ArgumentException("An unconverted damage packet reached its presenter.");
            emitted|=(ushort)(1<<slot);
        }
        return emitted;
    }
    public void AdvanceTick()
    {
        uint active=ActiveMask;
        while (active!=0)
        {
            int slot=BitOperations.TrailingZeroCount(active);active&=active-1;ref var popup=ref _popups[slot];popup.Age++;
            if (popup.Kind==4)
            {
                popup.Red=unchecked((byte)(popup.Red-2));popup.Green=unchecked((byte)(popup.Green-2));popup.Blue=unchecked((byte)(popup.Blue-2));
                if (popup.Age==65) popup.Active=false;
            }
            else
            {
                if (popup.Age<=9) popup.Position.X+=popup.StepX;
                if (popup.Age==26) popup.Opacity=.5f;
                if (popup.Age>=27)
                {
                    popup.Red=(byte)Math.Max(0,popup.Red-8);
                    popup.Green=popup.Blue=popup.Red<8?(byte)0:(byte)(popup.Red-8);
                    if ((popup.Red|popup.Green|popup.Blue)==0) popup.Active=false;
                }
            }
            if (!popup.Active) ActiveMask&=(ushort)~(1<<slot);
        }
    }
}
