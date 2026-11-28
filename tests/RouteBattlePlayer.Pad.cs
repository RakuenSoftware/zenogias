// SPDX-License-Identifier: AGPL-3.0-only
using Godot;

namespace Xeno.Tests;

public sealed partial class RouteBattlePlayer
{
    /// <summary>Deliver a simulated pad batch before a manually driven title-loop tick. Godot 4.7.2 input.cpp
    /// parse_input_event (1519) normally queues it; flush_buffered_events (1568) updates held state and dispatches
    /// the original GUI events now, so polling the pad cannot consume the preceding frame's button.</summary>
    public static void PressInput(string actions,bool pressed)
    {
        foreach(string action in actions.Split('+'))Input.ParseInputEvent(new InputEventAction{Action=action,Pressed=pressed});
        Input.FlushBufferedEvents();
    }
}
