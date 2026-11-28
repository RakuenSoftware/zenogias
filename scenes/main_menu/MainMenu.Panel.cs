// SPDX-License-Identifier: AGPL-3.0-only
using Godot;

namespace Xeno;

/// <summary>The top level's play-time window: 801d2968 redraws it every frame while the main panel is up.</summary>
public partial class MainMenu
{
    private Label? _time;
    public string PartyText(int slot) => _party[slot]!=null && IsInstanceValid(_party[slot])?_party[slot].Text:"";
    public string TimeText => _time!=null && IsInstanceValid(_time)?_time.Text:"";
    private void RefreshTime()
    {
        if(_time!=null && IsInstanceValid(_time) && State.Campaign is { } world)_time.Text="Time "+MainMenuPanel.TimeOfPlay(world.PlayTime);
    }
    public override void _Process(double delta)
    {
        if(IsOpen){RefreshTime();RedrawTime();}
    }
}
