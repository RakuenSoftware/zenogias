// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

public readonly record struct BattleMenuRoute(int Destination,int Disabled,int Alternate=-1,int AlternateDisabled=0);

/// <summary>Original command-ring and target-selection state; character resources stay on the active roster.</summary>
public sealed class BattleControls
{
    public int Menu=5,NavigationArmed,Buttons,TargetMask;
    public long TurnSeen,PreviewReset;
    public bool Ready=true,ItemsEnabled;
    /// <summary>[800c3eac]+2eah: the party member's command phase counts as a turn. 80080160 / 80080c94 set it on entry
    /// (80080184, 80080ce8); the guard 8009aa44 clears it (Defend 80081538 -> 8008154c, Charge 80082d84 -> 80082e20, the
    /// controlled turn's fallback 800810bc -> 800810d0). When the command phase returns with it set, 800720b4..800720d8 add
    /// one to 8005941c (<see cref="XenoWorld.BattleCounter"/>).</summary>
    public bool CommandCounts;
    public int CameraActor=-1,CameraTarget=-1;
    /// <summary>The command the game chose for an automatic turn (80080c94).</summary>
    public readonly AutomaticCommand Automatic=new();
    // Retail menu byte (state +2ddh): pages 1..10 are the on-foot ring, 10h..18h the Gear ring (80080508..800805f8),
    // 5 the on-foot attack page and 19h the Gear attack page (80083948).
    public bool AttackPage => Menu is 5 or 0x19;
    public bool AttackCommand => Menu is 1 or 0x10;
    public bool ItemCommand => Menu is 2 or 8 or 0x11 or 0x16;
    public bool GuardCommand => Menu is 3 or 0x12;
    public bool TechniqueCommand => Menu is 4 or 0x13;
    public bool ComboCommand => Menu==7;
    public bool EscapeCommand => Menu is 9 or 0x17;
    /// <summary>Page 0ah, the Gear (80080888 -> 80082820).</summary>
    public bool GearCommand => Menu==0xa;
    public bool BoosterCommand => Menu==0x15;
    public bool SpecialCommand => Menu==0x18;
    public ushort CameraMask => (ushort)(CameraActor<0?TargetMask:(1<<CameraActor)|((uint)CameraTarget<11?1<<CameraTarget:0));
    public readonly BattleTargetMarker[] Markers=new BattleTargetMarker[BattleState.SlotCount];
    public byte[] MarkerColors=[];
    /// <summary>Original source-clocked target cursor, including the first visible tick and captured drawing height.</summary>
    public bool AdvanceMarker(int slot,bool selected,int sourceHeight,long tick)
    {
        if ((uint)slot>=BattleState.SlotCount || MarkerColors.Length!=64 || (uint)sourceHeight>65535) throw new ArgumentException("Invalid original target cursor operands.");
        ref var marker=ref Markers[slot];
        if (!selected)
        {
            if (!marker.Visible) return false;
            marker.Visible=false;marker.Brightness=1;return true;
        }
        if (!marker.Visible) { marker.Visible=true;marker.Age=0;marker.Tick=tick-1;marker.Height=(sourceHeight+32)/64d; }
        if (tick<=marker.Tick) return false;
        marker.Age=unchecked(marker.Age+(uint)(tick-marker.Tick));marker.Tick=tick;
        marker.Brightness=MarkerColors[marker.Age&63]/128d;marker.Angle=(marker.Age&255)*Math.Tau/256;
        return true;
    }
}

/// <summary>
/// The automatic turn's choice (80080c94): <see cref="Kind"/> is the byte 8009bac4 leaves at sp+10h (0 guard, 1 attack,
/// 2 Ether, 4 the Gear, anything else guard), <see cref="Ability"/> the byte after it (the attack's strength 0..2, the
/// Ether's ability bit) and <see cref="Target"/> the target 800c3e2ch the pick loop chose.
/// </summary>
public sealed class AutomaticCommand
{
    public int Kind,Ability,Target=-1;
    /// <summary>The command phase was closed by the guard (800810bc..800810e4).</summary>
    public bool Guarded;
}

public struct BattleTargetMarker
{
    public bool Visible;
    public uint Age;
    public long Tick;
    public double Height,Angle,Brightness;
}
