// SPDX-License-Identifier: AGPL-3.0-only
using System;
using Xeno.Field;

namespace Xeno;

/// <summary>The campaign records, world-map words, game clock, Battling hand-off and draw clip the field interpreter's record
/// and value opcodes reach (FieldInterpreter.Records.cs / .Values.cs), on the one campaign state.</summary>
public sealed partial class XenoFieldHost
{
    /// <summary>Character record +0x50 / +0x52: CharacterState.Ep / MaxEp.</summary>
    public int CharacterEp(int character) => checked((int)Member(character).Ep);
    public int CharacterMaxEp(int character) => checked((int)Member(character).MaxEp);
    public void SetCharacterEp(int character, int ep) => Member(character).Ep = ep & 0xffff;
    /// <summary>fe db: HP and EP back to their maxima (80097238..80097244).</summary>
    public void RestoreCharacter(int character) { var member = Member(character); member.Hp = member.MaxHp; member.Ep = member.MaxEp; }
    /// <summary>fe d0: XenoWorld.OverwriteCharacter (with the +0x22b6 record bits).</summary>
    public void OverwriteCharacter(int source, int destination) => World.OverwriteCharacter(source, destination);
    /// <summary>fe e1: XenoWorld.OverwriteGear.</summary>
    public void OverwriteGear(int source, int destination) => World.OverwriteGear(source, destination);
    /// <summary>+0x22b6 bit 0x4000: XenoWorld.AdvancedDeathblows.</summary>
    public bool AdvancedDeathblows { get => World.AdvancedDeathblows; set => World.AdvancedDeathblows = value; }
    /// <summary>8004f328 / 8004f318: XenoWorld.ClockMode / ClockTicks.</summary>
    public int ClockMode { get => World.ClockMode; set => World.ClockMode = value; }
    public int ClockTicks { get => World.ClockTicks; set => World.ClockTicks = value; }
    /// <summary>800594d0 / 8005941c / the play-time bytes: XenoWorld.ResultByte / BattleCounter / PlayClock.</summary>
    public int ResultByte { get => World.ResultByte; set => World.ResultByte = value & 0xff; }
    public int BattleCounter => World.BattleCounter;
    /// <summary>[8005a39c]+0x1930: the save record's campaign words, XenoWorld.Variables.</summary>
    public ScriptVariables RecordVariables => World.Variables;
    public (int Hours, int Minutes, int Seconds) PlayClock => World.PlayClock();
    /// <summary>800b2354: XenoFieldState.ControlsReversed (one byte).</summary>
    public int ControlsReversed { get => Field.ControlsReversed; set => Field.ControlsReversed = value & 0xff; }
    /// <summary>Campaign +0x1844 / +0x1846 / +0x184e / +0x1852: XenoWorld.WorldMap.</summary>
    public int ThamesX => World.WorldMap.ThamesX;
    public int ThamesZ => World.WorldMap.ThamesZ;
    public int DriftX => World.WorldMap.DriftX;
    public int DriftZ => World.WorldMap.DriftZ;
    /// <summary>fe bf: the Battling program's request (XenoFieldState.Battling). Launches and rules outside the
    /// <see cref="BattlingLaunch"/> / <see cref="BattlingRule"/> values the program serves are refused.</summary>
    public void RequestBattling(int launch, int rule, int playerGear, int opponentGear, int rounds, int level)
    {
        launch &= 0xff; rule &= 0xff;
        if (launch > 2 || rule > 2) throw new InvalidOperationException($"fe bf: Battling launch {launch} / rule {rule} is not one the program serves (80085654, 800856f8).");
        var request = new BattlingRequest((BattlingLaunch)launch, (BattlingRule)rule, (byte)playerGear, (byte)opponentGear, (byte)rounds, (byte)level);
        if (!Field.Battling.Request(request)) throw new InvalidOperationException($"Field {CurrentField} requested a Battling bout while another is active.");
    }
    /// <summary>80050622: the Battling program's last result (XenoFieldState.Battling.Result).</summary>
    public int BattlingResult => Field.Battling.Result;
    /// <summary>fe 9e: the draw clip (XenoFieldState.ClipX.. and the scene's clip mask).</summary>
    public void ScreenClipChanged()
    {
        var screen = Screen;
        Field.ClipX = screen.ClipX; Field.ClipY = screen.ClipY; Field.ClipWidth = screen.ClipWidth; Field.ClipHeight = screen.ClipHeight;
        _clip ??= new ScreenClipMask(Scene);
        _clip.Show(screen.ClipX, screen.ClipY, screen.ClipWidth, screen.ClipHeight);
    }
    private ScreenClipMask? _clip;
    /// <summary>800a0524: the actor's scene node takes the other's orientation and scale (the drawing matrix).</summary>
    public void CopyActorMatrix(int actor, int from)
    {
        if (!Scene.Actors.TryGetValue(actor.ToString(System.Globalization.CultureInfo.InvariantCulture), out var node) || !Scene.Actors.TryGetValue(from.ToString(System.Globalization.CultureInfo.InvariantCulture), out var source)) return;
        node.Basis = source.Basis;
    }
}
