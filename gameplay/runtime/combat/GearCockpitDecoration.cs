// SPDX-License-Identifier: AGPL-3.0-only
using System;

namespace Xeno.Combat;

/// <summary>
/// The Gear cockpit decoration 80088b80, run every frame by the per-frame HUD (80076418 / 800764ec) before 80074ab8
/// draws it, while work2 (800d2d28) +adh is set (see <see cref="GearCommandPanel"/> for the flag's lifetime). Its rolls
/// are 8001bd40(lo, hi) = lo + (8003fa38() &amp; ffh) % (hi - lo + 1), and 8003fa38 is the kernel generator on seed 8005a1fc
/// (seed*41c64e6dh+3039h, bits 16..30). Retail shares that seed with the battle rules (<c>XenoWorld.RandomSeed</c>), so
/// the time a player spends in the command menu changes later battle rolls. Deliberate deviation (decided by the project
/// owner on 2026-11-11, docs/BOOT_RUNTIME.md "Documented assumptions"): the decoration runs the same generator on its own
/// <see cref="Seed"/>, which starts at <see cref="InitialSeed"/> for each battle and never reads or advances the battle
/// seed. Per frame:
/// <list type="bullet">
/// <item>While idle (800c207c != 0; the overlay image starts it at 1): one roll 0..99; 96 or more rolls a target
/// x = 800c2054[0..4] (160, 190, 130, 100, 220) and y = 800c2068[0..4] (100, 110, 90, 80, 120) and 8008887c starts a
/// glide from the point (work +5d9ch/+5d9eh) unless either coordinate already matches: steps of 100h on the longer axis
/// and shorter*100h/longer on the other (8.8 fixed point, 800c3a8c/3a90), speed 1..8 steps per frame (a third roll), idle
/// cleared.</item>
/// <item>While gliding: 80088990 adds the steps speed times to 800c2080/2084, ends the glide (idle set) once the longer
/// axis has passed the target, and the point becomes start + accumulator/256 (rounded toward zero).</item>
/// <item>Then (every frame): b9h at the point (+d20h), a9h + (x &amp; 15) at (160,100) (+3c0h) and 82h at the point (+fa0h),
/// additive; c9h + (y &amp; 15) at the point (+32a0h), subtractive.</item>
/// <item>Still gliding: two rows of ten glyphs bah + roll 0..9 at x 130+6i, y 10 and 199, additive (+46a0h). 80074ab8
/// draws the last rows built: they hold while idle and are empty after a turn's reset until the next glide.</item>
/// </list>
/// The glide (800c207c..800c3a9c) persists across turns; the point and the rows live in the per-turn work area that
/// 8007fec4 clears at each Gear turn setup (point 160,100): <see cref="BeginTurn"/>.
/// </summary>
public sealed class GearCockpitDecoration
{
    public const int Capacity=24,RowLength=10;
    /// <summary>The decoration generator's seed at battle start: 0, the value the kernel seed 8005a1fc (in the boot
    /// executable's bss) holds at power-on. Fixed, so it never depends on the battle generator.</summary>
    public const uint InitialSeed=0;
    private static readonly int[] TargetX=[160,190,130,100,220],TargetY=[100,110,90,80,120];
    /// <summary>The decoration's own 8005a1fc: advanced only by <see cref="Update"/>, never the battle seed.</summary>
    public uint Seed { get; private set; }
    /// <summary>800c207c: no glide in progress.</summary>
    public bool Idle=true;
    /// <summary>800c3a7c/3a80 start, 3a84/3a88 target, 3a8c/3a90 steps, 3a94/3a98 negative directions, 2080/2084 accumulators, 3a9c speed.</summary>
    public int StartX,StartY,EndX,EndY,StepX,StepY,AccumulatorX,AccumulatorY,Speed;
    public bool NegativeX,NegativeY;
    /// <summary>Work +5d9ch/+5d9eh (halfwords).</summary>
    public int X=160,Y=100;
    /// <summary>Work +46a0h: the twenty row glyphs, valid when <see cref="RowsBuilt"/>.</summary>
    public readonly int[] Rows=new int[2*RowLength];
    public bool RowsBuilt;
    /// <summary>The point glyphs were built since the last turn reset.</summary>
    public bool PointBuilt;

    /// <summary>A battle's decoration: the overlay image's glide statics (idle) and its own generator at <paramref name="seed"/>.</summary>
    public GearCockpitDecoration(uint seed=InitialSeed)=>Seed=seed;

    /// <summary>8007fec4 at the Gear turn setup: the work area is cleared and the point recentred.</summary>
    public void BeginTurn() { X=160;Y=100;RowsBuilt=PointBuilt=false;Array.Clear(Rows); }

    private static int Roll(ref uint seed,int low,int high)
    {
        seed=unchecked(seed*1103515245u+12345u);int value=(int)((seed>>16)&32767);
        return high-low<255?(low+(value&0xff)%(high-low+1))&0xff:value&0xff;
    }

    /// <summary>80088b80 for one frame while work2 +adh is set, rolling on <see cref="Seed"/>.</summary>
    public void Update()
    {
        uint seed=Seed;Run(ref seed);Seed=seed;
    }

    private void Run(ref uint seed)
    {
        if(Idle && Roll(ref seed,0,0x63)>=0x60)
        {
            int x=TargetX[Roll(ref seed,0,4)],y=TargetY[Roll(ref seed,0,4)];
            Start(X&0xffff,Y&0xffff,x,y,ref seed);
        }
        if(!Idle)
        {
            Step();
            X=(StartX+AccumulatorX/256)&0xffff;Y=(StartY+AccumulatorY/256)&0xffff;
        }
        PointBuilt=true;
        if(!Idle)
        {
            for(int index=0;index<Rows.Length;index++)Rows[index]=0xba+Roll(ref seed,0,9);
            RowsBuilt=true;
        }
    }

    /// <summary>8008887c.</summary>
    private void Start(int x,int y,int targetX,int targetY,ref uint seed)
    {
        StartX=x;StartY=y;EndX=targetX;EndY=targetY;
        if(targetX==x || targetY==y)return;
        NegativeX=targetX<x;int dx=Math.Abs(targetX-x);NegativeY=targetY<y;int dy=Math.Abs(targetY-y);
        if(dx>=dy){StepX=0x100;StepY=(dy<<8)/dx;}
        else{StepY=0x100;StepX=(dx<<8)/dy;}
        AccumulatorX=AccumulatorY=0;Speed=Roll(ref seed,1,8);Idle=false;
    }

    /// <summary>80088990.</summary>
    private void Step()
    {
        for(int index=0;index<Speed;index++)
        {
            AccumulatorX=unchecked(NegativeX?AccumulatorX-StepX:AccumulatorX+StepX);
            AccumulatorY=unchecked(NegativeY?AccumulatorY-StepY:AccumulatorY+StepY);
        }
        if(StepX==0x100)
        {
            int position=AccumulatorX/256+StartX;
            if(NegativeX?position<EndX:EndX<position)Idle=true;
        }
        else
        {
            int position=AccumulatorY/256+StartY;
            if(NegativeY?position<EndY:EndY<position)Idle=true;
        }
    }

    internal void AppendRows(Span<CockpitGlyph> output,ref int count)
    {
        if(!RowsBuilt)return;
        for(int index=0;index<Rows.Length;index++)output[count++]=new(Rows[index],130+6*(index%RowLength),index<RowLength?10:199,1);
    }

    internal void AppendPoint(Span<CockpitGlyph> output,ref int count)
    {
        if(!PointBuilt)return;
        int x=(short)X,y=(short)Y;
        output[count++]=new(0xc9+(Y&15),x,y,2);
        output[count++]=new(0xa9+(X&15),160,100,1);
        output[count++]=new(0xb9,x,y,1);
        output[count++]=new(0x82,x,y,1);
    }
}
