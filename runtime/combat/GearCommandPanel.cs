// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>
/// One primitive of the original Gear cockpit: glyph id, screen position (the draw call's x, y; the font's own part
/// offsets apply on top) and blend. Blend 0: opaque raw texture (8002675c builds every part with semi-transparency
/// off and texture shading off); 1: additive (80076b68: semi-transparent, colour 80h, texture page ABR bit 20h);
/// 2: subtractive (80076bf0: semi-transparent, colour 80h, texture page ABR bit 40h).
/// </summary>
public readonly record struct CockpitGlyph(int Glyph,int X,int Y,int Blend);

/// <summary>
/// The Gear turn values the command panel draws, latched by 8009a2d4 into 800d2c0c at the Gear turn setup (8007ff14).
/// StatusIcons 800d2c30, Offence 800d2c2a, Level 800d2c34, Agility 800d2c35, DefenceLoss 800d2c36, Booster 800d2c38,
/// InfinityChance 800d2c3a.
/// </summary>
public readonly record struct GearPanelValues(int StatusIcons,bool Booster,int Level,int Offence,int InfinityChance,int DefenceLoss,int Agility);

/// <summary>
/// The original Gear command panel, built once per mounted player turn by 80089af8 (8007ff14 -> 80080090, skipped for
/// character 7) from the values 8009a2d4 latched, and drawn every frame by 80074ab8 (from the per-frame HUD 80076418 /
/// 800764ec). The level glyphs are drawn while work2 (800d2d28) +c7h is set; everything else while +adh is set. 8007ff14
/// sets both after building; 80085c88 (the commit after an action's evaluation) clears +adh; 800800e8 (command phase
/// close, from 80080a78 / 80080c3c) clears both. Builders, in call order (all at x 160, y 100 unless stated):
/// <list type="bullet">
/// <item>8008860c: glyphs 800c33b0[0..1] (9eh, 9fh) into +1720h and a8h into +0, additive; 800c33b0[2..3] (dah, d9h)
/// into +2530h, subtractive.</item>
/// <item>80089038: status icon c4h+i for each i in 0..4 whose bit 8000h&gt;&gt;i (800c3468) is set in 800d2c30 (80089c6c), opaque,
/// at x 224, y 110+10*n (n = icons drawn so far), into +4ce0h. 80074ab8 blinks them with the counter +5da2h (reset
/// here): counter+1, drawn while below 15, reset to 0 once it reaches 21.</item>
/// <item>80089110: a1h when the Booster byte is set, else a0h, additive, into +3ac0h.</item>
/// <item>800891e4: level+a3h (byte) additive into +3e80h and level+dbh (byte) subtractive into +43d0h.</item>
/// <item>80089348: offence through 8008aaa0, its last five digits, leading zeros blank: 92h+digit at x 282+6*n (packed),
/// y 70, additive, into +4e70h. That array holds four glyphs: an offence of 10000 or more loses its ones digit to the next
/// array, and the slot draws the Infinity readout's first glyph instead (at that glyph's own position).</item>
/// <item>8008946c: level below 4: the Infinity chance's last two digits (as above) at y 78 then '%' (9dh) at
/// x 282+6*n; level 4 and above: a2h at (282,78). Additive, into +4fb0h.</item>
/// <item>8008963c: defence loss, last three digits at y 86, then '%'. Additive, +50a0h.</item>
/// <item>800897cc: agility, last two digits at y 94 (an agility of 100 or more shows its last two digits). Additive, +51e0h.</item>
/// </list>
/// </summary>
public sealed class GearCommandPanel
{
    public const int Capacity=30;
    private readonly CockpitGlyph[] _glyphs=new CockpitGlyph[Capacity];
    private int _glow,_frame,_shadow,_icons,_booster,_levelAdd,_levelSub,_offence,_chance,_loss,_agility;
    public GearPanelValues Values { get; }
    /// <summary>Retail work +5da2h: the status icon blink counter, reset by 80089038 and advanced by each drawn frame.</summary>
    public int Blink;

    private GearCommandPanel(GearPanelValues values)=>Values=values;

    /// <summary>
    /// 8009a2d4's latch of the panel values from the slot's entity (800ccce8 + slot*170h; Gear record at +a4h).
    /// <list type="bullet">
    /// <item>Status icons: Gear +7ch bits 100h/200h/80h/10h give 8000h/4000h/2000h/1000h; fuel below maximum&gt;&gt;3 gives 800h.</item>
    /// <item>Booster: Gear +80h bit 8000h; a Gear with no fuel loses it first (8009a5ec clears it).</item>
    /// <item>Offence: Gear +3ch * +3fh + +12h, plus +22h when entity +56h is 4, as a halfword.</item>
    /// <item>Infinity chance: q = (max HP - HP) / (max HP / 10), raised to 1 when its low byte is 0; at full HP retail uses
    /// its uninitialised $s1 + 1, which the turn setup leaves at the slot (8007ff14 passes it). Then (q &amp; ffh) * (entity
    /// +54h + 5) as a byte; zero without 8006f8ea bit 4000h, below pilot level 50 or for Gear 3; 99 for Gear 15; at most 99.</item>
    /// <item>Level, agility, defence loss: entity +148h, Gear +98h, Gear +99h.</item>
    /// </list>
    /// Returns false for values retail would divide by zero on (max HP below 10 while not at full HP).
    /// </summary>
    public static bool Latch(out GearPanelValues values,int slot,int status7c,int status80,int fuel,int maxFuel,int engineOutput,int powerScale,int powerTrait0,int powerTrait2,int commandLoadout,int agility,int defenceLoss,uint hp,uint maxHp,int hyperGauge,bool advancedDeathblows,int pilotLevel,int gearId,int attackLevel)
    {
        values=default;
        if((uint)slot>2)return false;
        fuel&=0xffff;maxFuel&=0xffff;
        int icons=((status7c&0x100)!=0?0x8000:0)|((status7c&0x200)!=0?0x4000:0)|((status7c&0x80)!=0?0x2000:0)|((status7c&0x10)!=0?0x1000:0)|(fuel<maxFuel>>3?0x800:0);
        int offence=((engineOutput&0xff)*(powerScale&0xff)+(powerTrait0&0xff)+((commandLoadout&0xff)==4?powerTrait2&0xff:0))&0xffff;
        uint chance;
        if(hp==maxHp)chance=(uint)slot+1;
        else
        {
            uint tenth=maxHp/10;if(tenth==0)return false;
            chance=unchecked(maxHp-hp)/tenth;if((chance&0xff)==0)chance++;
        }
        chance=(chance&0xff)*(uint)((hyperGauge&0xff)+5);
        if(!advancedDeathblows || (pilotLevel&0xff)<50 || (gearId&0xff)==3)chance=0;
        if((gearId&0xff)==15)chance=99;
        if((chance&0xff)>=100)chance=99;
        bool booster=fuel!=0 && (status80&0x8000)!=0;
        values=new(icons,booster,attackLevel&0xff,offence,(int)(chance&0xff),defenceLoss&0xff,agility&0xff);
        return true;
    }

    /// <summary>80089af8: build the panel; false for a value outside the latched block's sizes.</summary>
    public static bool TryBuild(GearPanelValues values,out GearCommandPanel panel)
    {
        panel=new(values);
        if((uint)values.StatusIcons>0xffff || (uint)values.Level>0xff || (uint)values.Offence>0xffff || (uint)values.InfinityChance>0xffff || (uint)values.DefenceLoss>0xff || (uint)values.Agility>0xff)return false;
        var g=panel._glyphs;int n=0;
        // 8008860c
        g[n++]=new(0x9e,160,100,1);g[n++]=new(0x9f,160,100,1);panel._frame=n;
        g[n++]=new(0xa8,160,100,1);panel._glow=n;
        g[n++]=new(0xda,160,100,2);g[n++]=new(0xd9,160,100,2);panel._shadow=n;
        // 80089038
        for(int index=0,drawn=0;index<5;index++)if((values.StatusIcons&(0x8000>>index))!=0)g[n++]=new(0xc4+index,224,110+10*drawn++,0);
        panel._icons=n;
        // 80089110
        g[n++]=new(values.Booster?0xa1:0xa0,160,100,1);panel._booster=n;
        // 800891e4
        g[n++]=new((values.Level+0xa3)&0xff,160,100,1);panel._levelAdd=n;
        g[n++]=new((values.Level+0xdb)&0xff,160,100,2);panel._levelSub=n;
        // 80089348
        Digits(g,ref n,values.Offence,5,70);panel._offence=n;
        // 8008946c
        if(values.Level<4){int drawn=Digits(g,ref n,values.InfinityChance,2,78);g[n++]=new(0x9d,282+6*drawn,78,1);}
        else g[n++]=new(0xa2,282,78,1);
        panel._chance=n;
        // +4e70h holds four glyph pairs (140h bytes): a fifth offence digit is written over the first slot of +4fb0h,
        // which 8008946c then rebuilds, so 80074ab8 draws the Infinity readout's first glyph in its place.
        if(panel._offence-panel._levelSub==5)g[panel._offence-1]=g[panel._offence];
        // 8008963c
        {int drawn=Digits(g,ref n,values.DefenceLoss,3,86);g[n++]=new(0x9d,282+6*drawn,86,1);}
        panel._loss=n;
        // 800897cc
        Digits(g,ref n,values.Agility,2,94);panel._agility=n;
        return true;
    }

    /// <summary>The last <paramref name="digits"/> of 8008aaa0's nine (leading zeros blank, the ones digit always drawn),
    /// packed from x 282 in 6-pixel steps.</summary>
    private static int Digits(CockpitGlyph[] output,ref int count,int value,int digits,int y)
    {
        int drawn=0;
        for(int index=digits-1;index>=0;index--)
        {
            int power=index switch{0=>1,1=>10,2=>100,3=>1000,_=>10000};
            if(index>0 && value<power)continue;
            output[count++]=new(0x92+value/power%10,282+6*drawn++,y,1);
        }
        return drawn;
    }

    internal ReadOnlySpan<CockpitGlyph> Glow=>_glyphs.AsSpan(_frame,_glow-_frame);
    internal ReadOnlySpan<CockpitGlyph> Frame=>_glyphs.AsSpan(0,_frame);
    internal ReadOnlySpan<CockpitGlyph> Shadow=>_glyphs.AsSpan(_glow,_shadow-_glow);
    internal ReadOnlySpan<CockpitGlyph> Icons=>_glyphs.AsSpan(_shadow,_icons-_shadow);
    internal ReadOnlySpan<CockpitGlyph> Booster=>_glyphs.AsSpan(_icons,_booster-_icons);
    internal ReadOnlySpan<CockpitGlyph> LevelAdd=>_glyphs.AsSpan(_booster,_levelAdd-_booster);
    internal ReadOnlySpan<CockpitGlyph> LevelSub=>_glyphs.AsSpan(_levelAdd,_levelSub-_levelAdd);
    internal ReadOnlySpan<CockpitGlyph> Offence=>_glyphs.AsSpan(_levelSub,_offence-_levelSub);
    internal ReadOnlySpan<CockpitGlyph> Chance=>_glyphs.AsSpan(_offence,_chance-_offence);
    internal ReadOnlySpan<CockpitGlyph> Loss=>_glyphs.AsSpan(_chance,_loss-_chance);
    internal ReadOnlySpan<CockpitGlyph> Agility=>_glyphs.AsSpan(_loss,_agility-_loss);
}

/// <summary>
/// One frame of 80074ab8's cockpit drawing: the panel (<see cref="GearCommandPanel"/>), the fuel line
/// (<see cref="GearFuelLine"/>) and the decoration (<see cref="GearCockpitDecoration"/>). Retail adds every primitive to
/// the same ordering-table entry (800728b8 -> AddPrim 80043b48 on [800cb304]+4), so the last added is painted first;
/// <see cref="Append"/> writes the glyphs in paint order (bottom first), i.e. the reverse of retail's add order:
/// <list type="bullet">
/// <item>work2 +c7h: level additive (+3e80h), fuel digits (+5280h), maximum and '/' (+53c0h), level subtractive (+43d0h).</item>
/// <item>work2 +adh: decoration rows (+46a0h), a8h (+0), 9eh/9fh (+1720h), status icons (+4ce0h, blinking), Booster
/// (+3ac0h), +3e30h (nothing builds it), offence (+4e70h), Infinity chance (+4fb0h), defence loss (+50a0h), agility
/// (+51e0h), dah/d9h (+2530h), decoration y readout (+32a0h), x readout (+3c0h), b9h (+d20h), 82h (+fa0h).</item>
/// </list>
/// </summary>
public static class GearCockpit
{
    public const int Capacity=GearCommandPanel.Capacity+GearFuelLine.Capacity+GearCockpitDecoration.Capacity;

    /// <summary>
    /// work2 +c7h (<paramref name="shown"/>: a player's turn is open, until the command phase closes, 800800e8) and +adh
    /// (<paramref name="decorated"/>: until the first action commit, 80085c88) for the encounter's current frame.
    /// </summary>
    public static void Flags(BattleEncounter encounter,out bool shown,out bool decorated)=>Flags(encounter,out shown,out decorated,out _);

    /// <summary>The same, with the slot whose cockpit is up: the turn's slot, or the slot a battle event opened it for
    /// (<see cref="BattleState.EventCockpit"/>, 8007ff14 sets both flags).</summary>
    public static void Flags(BattleEncounter encounter,out bool shown,out bool decorated,out int slot)
    {
        var state=encounter.State;
        if(state.EventCockpit is >=0 and <3){shown=decorated=true;slot=state.EventCockpit;return;}
        slot=state.Cycle.Slot;
        shown=state.Phase==BattlePhase.Player && state.Cycle.Stage==TurnStage.Active && state.Cycle.Slot is >=0 and <3 && state.Cycle.Requested!=state.Cycle.Completed;
        decorated=shown && encounter.PlayerCanAct && state.GearStep==0 && state.PlayerPlan.Count==0 && state.Selection.Stage!=BattleSelectionStage.Committed;
    }

    /// <summary>Append one frame; it advances the panel's blink counter when <paramref name="decorated"/> (work2 +adh) is set,
    /// as 80074ab8 does. Run <see cref="GearCockpitDecoration.Update"/> first, as 80076418 calls 80088b80 before 80074ab8.</summary>
    public static bool Append(Span<CockpitGlyph> output,ref int count,bool panelShown,bool decorated,GearCommandPanel? panel,ReadOnlySpan<PartyWindowGlyph> fuelLine,GearCockpitDecoration? decoration)
    {
        if(output.Length-count<Capacity || fuelLine.Length>GearFuelLine.Capacity)return false;
        int start=count;
        if(panelShown)
        {
            if(panel!=null)Copy(output,ref count,panel.LevelAdd);
            foreach(var glyph in fuelLine)output[count++]=new(glyph.Glyph,glyph.X,glyph.Y,0);
            if(panel!=null)Copy(output,ref count,panel.LevelSub);
        }
        if(decorated)
        {
            decoration?.AppendRows(output,ref count);
            if(panel!=null)
            {
                Copy(output,ref count,panel.Glow);Copy(output,ref count,panel.Frame);
                panel.Blink=unchecked((short)(panel.Blink+1));
                if(panel.Blink<15)Copy(output,ref count,panel.Icons);
                else if(panel.Blink>=21)panel.Blink=0;
                Copy(output,ref count,panel.Booster);Copy(output,ref count,panel.Offence);Copy(output,ref count,panel.Chance);
                Copy(output,ref count,panel.Loss);Copy(output,ref count,panel.Agility);Copy(output,ref count,panel.Shadow);
            }
            decoration?.AppendPoint(output,ref count);
        }
        output[start..count].Reverse();
        return true;
    }

    private static void Copy(Span<CockpitGlyph> output,ref int count,ReadOnlySpan<CockpitGlyph> glyphs)
    {
        glyphs.CopyTo(output[count..]);count+=glyphs.Length;
    }
}
