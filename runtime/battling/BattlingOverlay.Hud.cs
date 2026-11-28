// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Buffers.Binary;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Battling;

/// <summary>
/// The fight frame's own packets in 80092938 (one order-table entry; the GPU draws the last linked first): the fight draw
/// 800840cc links the HUD (80087068), the printer's glyphs (80080d20), splices the scene's table in (8008ae1c), then the
/// draw mode e1000020 (80086e24) and the sky (80031678, 80081ecc's POLY_G4); the main loop links the clear TILE last
/// (80089058). The HUD's packets are rebuilt from the fighters every frame, so no state is kept between frames.
/// </summary>
public sealed partial class BattlingOverlay
{
    /// <summary>The link index at which 8008ae1c spliced the scene's table into 80092938 (none yet: the end).</summary>
    int _splice=-1;

    /// <summary>8008ae1c: the scene's table is spliced into 80092938 here; links made after it draw before the scene.</summary>
    public void Splice() => _splice=Links.Count;

    /// <summary>The own links made before the splice (drawn after the scene) and after it (drawn before).</summary>
    public int SpliceIndex => _splice<0?Links.Count:_splice;

    /// <summary>The scene's table was spliced into 80092938 this frame (the frames of 80084ae0 draw without it).</summary>
    public bool Spliced => _splice>=0;

    static uint Xy(int x, int y) => (uint)(x&0xffff)|(uint)(y&0xffff)<<16;

    // ---- the frame start: TILE (block +0xe8), sky (80081ecc), draw mode (80086e24) ---------------------------------

    /// <summary>80086e24, 80031678 and 80089058 after the splice: the draw mode e1000020 (0x8009a300 + 0x310 * buffer), the
    /// sky POLY_G4 (0, 0)..(320, horizon) with the record's top colour above and its horizon colour below (80082a70), and
    /// the clear TILE (0, horizon) 320 x (0xda - horizon) in the horizon colour (800894a8, 80081e00).</summary>
    public void FrameStart(in BattlingArenaColours colours, int horizon)
    {
        uint top=(uint)(colours.TopRed|colours.TopGreen<<8|colours.TopBlue<<16), bottom=(uint)(colours.BottomRed|colours.BottomGreen<<8|colours.BottomBlue<<16);
        Link(new([0xe1000020u]));
        Link(new([0x38000000u|top,Xy(0,0),top,Xy(0x140,0),bottom,Xy(0,horizon),bottom,Xy(0x140,horizon)]));
        Link(new([0x60000000u|bottom,Xy(0,horizon),Xy(0x140,0xda-horizon)]));
    }

    /// <summary>The pause menu's frame start: the draw mode e1000020 (80086e24) and the clear TILE (80089058).</summary>
    public void PauseStart(in BattlingArenaColours colours, int horizon)
    {
        uint bottom=(uint)(colours.BottomRed|colours.BottomGreen<<8|colours.BottomBlue<<16);
        Link(new([0xe1000020u]));
        Link(new([0x60000000u|bottom,Xy(0,horizon),Xy(0x140,0xda-horizon)]));
    }

    /// <summary>8007e3cc(scene table): each line the effects step handed over, its ends less the render origin projected
    /// (RTPT) with the fight view, a LINE_F2 in its colour linked into the scene's table at the second end's depth / 16.</summary>
    public void Lines(System.Collections.Generic.IReadOnlyList<BattlingLine> lines, in BattlingListener view)
    {
        int entry=Entry;
        foreach (var line in lines)
        {
            var a=view.Project(line.From); var b=view.Project(line.To);
            Entry=Math.Max(1,b.Z>>4);
            Link(new([0x40000000u|line.Red|(uint)line.Green<<8|(uint)line.Blue<<16,Xy(a.X,a.Y),Xy(b.X,b.Y)]));
        }
        Entry=entry;
    }

    // ---- the HUD 800868e0 / 80085ec8 / 80087068 -------------------------------------------------------------------

    /// <summary>800917f4: the HP bar's eight template points (s16 pairs).</summary>
    (int A, int B)[]? _bar;
    static readonly int[][] Pieces=[[0,7,5,4],[7,6,4,3],[6,1,3,2]];
    uint _frameTexel, _framePage, _gaugeClutTexel;
    int _frameU, _frameV, _frameWidth, _frameHeight, _gaugeU, _gaugeV, _gaugePage;

    /// <summary>800868e0's sources: TIM 21 (the gauge frame, 800864b4) and TIM 22 (the ETHER fill) of the common textures.</summary>
    void HudStart()
    {
        if (_bar!=null) return;
        var bytes=Program.Bytes(0x800917f4,32); _bar=new (int,int)[8];
        for (int i=0;i<8;i++) _bar[i]=(BinaryPrimitives.ReadInt16LittleEndian(bytes[(i*4)..]),BinaryPrimitives.ReadInt16LittleEndian(bytes[(i*4+2)..]));
        var tims=Program.CommonTextures();
        var frame=tims[BattlingPictures.GaugeFrameTim]; var clut=frame.Clut??throw new System.IO.InvalidDataException("The Battling gauge frame has no CLUT.");
        int depth=frame.PixelMode&3; int perWord=4>>depth;
        _frameU=(frame.Pixels.X&0x3f)*perWord; _frameV=frame.Pixels.Y&0xff; _frameWidth=frame.Pixels.Width*perWord; _frameHeight=frame.Pixels.Height;
        _frameTexel=(uint)MenuPacket.Clut(clut.X,clut.Y)<<16; _framePage=(uint)MenuPacket.Page(depth,0,frame.Pixels.X,frame.Pixels.Y)<<16;
        // 80086a3c..: the ETHER fill reads TIM 22's pixels through the frame's CLUT.
        var gauge=tims[BattlingPictures.EtherGaugeTim]; int gaugeDepth=gauge.PixelMode&3;
        _gaugeU=(gauge.Pixels.X&0x3f)*(4>>gaugeDepth); _gaugeV=gauge.Pixels.Y&0xff; _gaugePage=MenuPacket.Page(gaugeDepth,0,gauge.Pixels.X,gauge.Pixels.Y);
        _gaugeClutTexel=_frameTexel;
    }

    /// <summary>The Gears' HUD images as their files load them: icons (8-bit, 22 x 22) at (0x380, 0x100) and (0x390, 0x100)
    /// with their 256 CLUT words at rows 0x1f6 and 0x1f7, name plates (4-bit, 64 x 8) at (0x3a0, 0x100) and (0x3a0, 0x108),
    /// the plate CLUT 80091814 at (0x3a0, 0x110).</summary>
    public void GearHud(BattlingGearFile first, BattlingGearFile second)
    {
        Span<ushort> row=stackalloc ushort[256];
        int player=0;
        foreach (var gear in (ReadOnlySpan<BattlingGearFile>)[first,second])
        {
            var (clut,icon,plate)=gear.HudImages();
            Vram.Write(0,0x1f6+player,256,1,clut);
            var words=new ushort[11*22];
            for (int i=0;i<words.Length;i++) words[i]=(ushort)(icon[i*2]|icon[i*2+1]<<8);
            Vram.Write(0x380+0x10*player,0x100,11,22,words);
            var packed=new ushort[16*8];
            for (int i=0;i<packed.Length;i++) packed[i]=(ushort)(plate[i*4]|plate[i*4+1]<<4|plate[i*4+2]<<8|plate[i*4+3]<<12);
            Vram.Write(0x3a0,0x100+8*player,16,8,packed);
            player++;
        }
        var plateClut=Program.NameplateClut();
        Vram.Write(0x3a0,0x110,plateClut.Length,1,plateClut);
    }

    uint BarPoint(int side, int a, int b) => side==0?Xy(a+0x67,b+6):Xy(0xda-a,0x20-b);

    /// <summary>80086e70(prims, value, side): piece 0 always; value &lt; 0x38 moves its right corners to (v, v - 4); else piece 1
    /// as well, whose right corners move to v and (v - 4 - (v - 0x38) / 4, 8 + (v - 0x38) / 2) below 0x48; else piece 2 too,
    /// its right corners at v and v - 8. POLY_F4 in the colour; linked piece 0 first.</summary>
    void Bar(int side, int value, uint colour)
    {
        var bar=_bar!;
        var points=new (int A, int B)[3][];
        for (int piece=0;piece<3;piece++) { points[piece]=new (int,int)[4]; for (int c=0;c<4;c++) points[piece][c]=bar[Pieces[piece][c]]; }
        int count=1;
        if (value<0x38) { points[0][1].A=value; points[0][3].A=value-4; }
        else
        {
            count=2;
            if (value<0x48) { int s=value-0x38; points[1][1].A=value; points[1][3].A=value-4-(s>>2); points[1][3].B=8+(s>>1); }
            else { count=3; points[2][1].A=value; points[2][3].A=value-8; }
        }
        for (int piece=0;piece<count;piece++)
        {
            var p=points[piece];
            Link(new([0x28000000u|colour,BarPoint(side,p[0].A,p[0].B),BarPoint(side,p[1].A,p[1].B),BarPoint(side,p[2].A,p[2].B),BarPoint(side,p[3].A,p[3].B)]));
        }
    }

    /// <summary>80073de4(fighter, cost): heat plus the cost within 0x1000, or the overheat damage it would cost below the HP.</summary>
    static bool CanPay(BattlingFighter fighter)
    {
        int sum=fighter.Heat+fighter.ShotHeat;
        return sum<=0x1000 || (sum-0xff1)/20<fighter.Hp;
    }

    /// <summary>
    /// 80087068(P1, P2): win markers (green POLY_F3, one per round won), the shot warnings (80086ff8: once heat is within a
    /// shot of 0x1000, yellow when 80073de4 lets the shot be paid, red otherwise), the gauge frames, icons and plates with
    /// their draw modes, the ETHER fills (top at 0x60 - heat / 64, red 0xff or flashing with the vertical blanks above
    /// 0x38), the plates' black backgrounds, the outlines, the HP bars (+0xc0) and their fading trails (+0xc1 while +0xc2 is
    /// set), the bars' backgrounds and the draw mode e1000240.
    /// </summary>
    public void Hud(BattlingFighter first, BattlingFighter second, int firstWins, int secondWins, int verticalBlanks)
    {
        HudStart();
        int[,] marker={{20,32,28,32,28,40},{19,32,19,41,27,41},{19,50,19,42,27,42}};
        int[] wins=[firstWins,secondWins];
        for (int side=0;side<2;side++)
            for (int k=0;k<3;k++)
            {
                if (wins[side]<=k) continue;
                int x0=marker[k,0], y0=marker[k,1], x1=marker[k,2], y1=marker[k,3], x2=marker[k,4], y2=marker[k,5];
                if (side==1)
                {
                    x0=0x140-x0; x1=0x140-x1; x2=0x140-x2;
                    // 80086464: the second player's middle marker moves its first point up and its last left by one.
                    if (k==1) { y0--; x2--; }
                }
                Link(new([0x2000ff00u,Xy(x0,y0),Xy(x1,y1),Xy(x2,y2)]));
            }
        foreach (var (fighter,side) in (ReadOnlySpan<(BattlingFighter,int)>)[(first,0),(second,1)])
        {
            if (fighter.Heat<0x1000-fighter.ShotHeat) continue;
            uint colour=CanPay(fighter)?0x2800ffffu:0x280000ffu;
            Link(side==0?new([colour,Xy(6,50),Xy(10,54),Xy(6,76),Xy(10,72)]):new([colour,Xy(0x13a,50),Xy(0x136,54),Xy(0x13a,76),Xy(0x136,72)]));
        }
        // 800864b4 / 800866d4: the frames (raw POLY_FT4), the mirrored one a texel left.
        int fx=6, fy=7, fw=_frameWidth, fh=_frameHeight, u=_frameU, v=_frameV;
        uint Texel(int tu, int tv) => (uint)(tu&0xff|(tv&0xff)<<8);
        Link(new([0x2d000000u,Xy(fx,fy),_frameTexel|Texel(u,v),Xy(fx+fw,fy),_framePage|Texel(u+fw,v),Xy(fx,fy+fh),Texel(u,v+fh),Xy(fx+fw,fy+fh),Texel(u+fw,v+fh)]));
        int rx=0x13a;
        Link(new([0x2d000000u,Xy(rx,fy),_frameTexel|Texel(u-1,v),Xy(rx-fw,fy),_framePage|Texel(u+fw-1,v),Xy(rx,fy+fh),Texel(u-1,v+fh),Xy(rx-fw,fy+fh),Texel(u+fw-1,v+fh)]));
        // 80086b08: the icons (raw SPRT 22 x 22, 8-bit page (0x380, 0x100), CLUT rows 0x1f6 / 0x1f7), then their draw mode.
        Link(new([0x65000000u,Xy(7,9),(uint)MenuPacket.Clut(0,0x1f6)<<16,Xy(22,22)]));
        Link(new([0x65000000u,Xy(0x123,9),(uint)MenuPacket.Clut(0,0x1f7)<<16|0x20,Xy(22,22)]));
        Link(new([0xe1000200u|(uint)MenuPacket.Page(1,0,0x380,0x100)]));
        // 80086cb8 / 80086d20: the plates (raw SPRT 64 x 8, 4-bit, CLUT (0x3a0, 0x110)), then their draw mode.
        uint plateClut=(uint)MenuPacket.Clut(0x3a0,0x110)<<16;
        Link(new([0x65000000u,Xy(0x1e,0xb),plateClut|0x80,Xy(64,8)]));
        Link(new([0x65000000u,Xy(0xe3,0x15),plateClut|0x880,Xy(64,8)]));
        Link(new([0xe1000200u|(uint)MenuPacket.Page(0,0,0x380,0x100)]));
        // 800873b0..80087494: the ETHER fills, player 2's first.
        foreach (var (fighter,side) in (ReadOnlySpan<(BattlingFighter,int)>)[(second,1),(first,0)])
        {
            int e=fighter.Heat>>6;
            uint red=e<0x39?0xffu:(uint)(verticalBlanks*8&0xff);
            int top=0x60-e, tv=(_gaugeV-(e-0x40))&0xff, bottom=_gaugeV+0x40;
            int x0=side==0?6:0x13a, x1=side==0?18:0x13a-12, u0=side==0?_gaugeU:_gaugeU-1, u1=u0+12;
            Link(new([0x2c000000u|red,Xy(x0,top),_gaugeClutTexel|Texel(u0,tv),Xy(x1,top),(uint)_gaugePage<<16|Texel(u1,tv),Xy(x0,0x60),Texel(u0,bottom),Xy(x1,0x60),Texel(u1,bottom)]));
        }
        // +0x2b0 / +0x2c8: the plates' backgrounds.
        Link(new([0x28000000u,Xy(30,9),Xy(99,9),Xy(30,20),Xy(94,20)]));
        Link(new([0x28000000u,Xy(290,19),Xy(227,19),Xy(290,30),Xy(222,30)]));
        // +0x10 / +0x48: the outlines, two LINE_F4 merged (MargePrim), the first point's x forced (80086090 / 80086098).
        Link(new([0x4c000000u,Xy(29,7),Xy(230,7),Xy(222,22),Xy(167,22),0x55555555u,0,0x4c000000u,Xy(167,22),Xy(155,14),Xy(99,14),Xy(103,7),0x55555555u]));
        Link(new([0x4c000000u,Xy(289,31),Xy(91,31),Xy(99,16),Xy(154,16),0x55555555u,0,0x4c000000u,Xy(154,16),Xy(166,24),Xy(222,24),Xy(218,31),0x55555555u]));
        Bar(0,first.HpBar,0xff); Bar(1,second.HpBar,0xff);
        // 80087498..80087584: the trail in (3k/8 + 255c/256, 3k/8, k/2), k = 256 - c, c = +0xc2.
        foreach (var (fighter,side) in (ReadOnlySpan<(BattlingFighter,int)>)[(first,0),(second,1)])
        {
            int c=fighter.HpBarFlash; if (c==0) continue;
            int k=256-c, g=3*k>>3, b=k>>1, r=(g+(c*255>>8))&0xff;
            Bar(side,fighter.PreviousHpBar,(uint)(r|g<<8|b<<16));
        }
        // +0x118: the six background pieces (0x800732ac's copy of the bars' templates) in (0x60, 0x60, 0x80).
        var bar=_bar!;
        for (int i=0;i<6;i++)
        {
            int side=i/3; var piece=Pieces[i%3];
            Link(new([0x28806060u,BarPoint(side,bar[piece[0]].A,bar[piece[0]].B),BarPoint(side,bar[piece[1]].A,bar[piece[1]].B),BarPoint(side,bar[piece[2]].A,bar[piece[2]].B),BarPoint(side,bar[piece[3]].A,bar[piece[3]].B)]));
        }
        Link(new([0xe1000240u]));
    }
}
