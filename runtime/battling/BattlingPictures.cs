// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using Xeno.Disc;

namespace Xeno.Battling;

/// <summary>
/// What the fight scene draws, decoded from the Battling program and its data files on the disc copy: the common
/// textures uploaded to a VRAM at their own rectangles with the CLUT words the program changes after the upload, the
/// arena terrain as the renderer 80072d18 draws it, the arena colour records and each Gear's HUD images. Godot-free;
/// BattlingInstallation turns it into engine resources.
/// </summary>
public sealed class BattlingPictures
{
    /// <summary>Common TIM roles: the HUD font (8007e634), the gauge frame (800868e0 passes it to 800864b4), the ETHER
    /// gauge (80087068) and the four terrain tile pages (800878dc uploads 17..20 and keeps page and CLUT in 80091954,
    /// which the renderer indexes with the cell's page bits, 80072e78).</summary>
    public const int FontTim=14, GaugeFrameTim=21, EtherGaugeTim=22, PointerTim=23;
    public static readonly int[] TilePageTims=[17,18,19,20];
    public const int TileSize=16, TileGutter=8;

    public readonly BattlingProgram Program;
    public readonly PsxVram Vram=new();
    readonly PsxTim[] _tims;

    public BattlingPictures(BattlingProgram program)
    {
        Program=program;
        _tims=program.CommonTextures();
        foreach (var tim in _tims) Vram.Upload(tim);
        // 8007e6bc..8007e6d0: the text init uploads the font CLUT with word 0 = 0 (transparent), 2 = the immediate of
        // 8007e6c0 and 3 = that of 8007e6c8.
        if (program.Word(0x8007e6c4)!=0xa4620004 || program.Word(0x8007e6cc)!=0xa4600000 || program.Word(0x8007e6d0)!=0xa4620006 || program.Word(0x8007e6c0)>>16!=0x2402 || program.Word(0x8007e6c8)>>16!=0x2402) throw new InvalidDataException("Unexpected Battling font CLUT setup.");
        SetClut(FontTim,0,0); SetClut(FontTim,2,(ushort)program.Word(0x8007e6c0)); SetClut(FontTim,3,(ushort)program.Word(0x8007e6c8));
        // 80086914..8008691c: the gauge frame's CLUT word 0 becomes transparent and word 1 opaque black.
        SetClut(GaugeFrameTim,0,0); SetClut(GaugeFrameTim,1,0x8000);
        // 800717b4..800717d4: the tutorial pointer's CLUT word 0 becomes transparent, 2 opaque black and 3 opaque white.
        SetClut(PointerTim,0,0); SetClut(PointerTim,2,0x8000); SetClut(PointerTim,3,0xffff);
    }

    public PsxTim CommonTim(int index)=>_tims[index];

    void SetClut(int tim, int index, ushort word)
    {
        var clut=_tims[tim].Clut??throw new InvalidDataException($"Battling TIM {tim} has no CLUT.");
        Vram.Write(clut.X+index,clut.Y,1,1,[word]);
    }

    /// <summary>A common TIM as the GPU reads it from the VRAM: its pixel rectangle through its CLUT.</summary>
    public RgbaImage Tim(int index)
    {
        var tim=_tims[index]; int depth=tim.PixelMode&3;
        if (depth>2) throw new InvalidDataException($"Battling TIM {index} has pixel mode {tim.PixelMode}.");
        int texels=tim.Pixels.Width*(4>>depth), clut=tim.Clut is { } c?c.X/16|c.Y<<6:0;
        return depth==2?Vram.DecodeDirect(tim.Pixels.X,tim.Pixels.Y,tim.Pixels.Width,tim.Pixels.Height):Vram.DecodeSpan(tim.Pixels.X,tim.Pixels.Y,texels,tim.Pixels.Height,depth,clut);
    }

    /// <summary>A Gear's icon (8-bit, through its 256 CLUT words) and name plate (4-bit, through the program's
    /// name-plate CLUT 80091814).</summary>
    public (RgbaImage Icon, RgbaImage Plate) Hud(BattlingGearFile gear)
    {
        var (clut,icon,plate)=gear.HudImages(); var plateClut=Program.NameplateClut();
        var iconImage=new RgbaImage(22,22); var plateImage=new RgbaImage(64,8);
        for (int index=0;index<icon.Length;index++) PsxVram.Color(clut[icon[index]],iconImage.Pixels.AsSpan(index*4,4));
        for (int index=0;index<plate.Length;index++) PsxVram.Color(plateClut[plate[index]],plateImage.Pixels.AsSpan(index*4,4));
        return (iconImage,plateImage);
    }

    /// <summary>80072e60..80072e74, 80072ea8..: the page texel (u, v) of a cell corner: the tile ((word >> 16) &amp; 0xf0f0, u in
    /// bits 20..23, v in 28..31, times 16) ORed with the corner's entry of the orientation row ((word >> 16) &amp; 3) of the
    /// corner table, which 8008779c copies to the scratchpad (1f800120).</summary>
    public static (int U, int V) CornerTexel(uint word, int corner, ReadOnlySpan<byte> corners)
    {
        int tile=(int)(word>>16&0xf0f0), row=(int)(word>>16&3)*8+corner*2;
        return ((tile&0xff)|corners[row],(tile>>8)|corners[row+1]);
    }

    /// <summary>
    /// The terrain as the renderer 80072d18 draws it: every cell (x, z) with x, z in 0..126 owns four vertices, its
    /// corners 0 (x, z), 1 (x+1, z), 2 (x, z+1), 3 (x+1, z+1), each at the loaded height of its own cell, and two
    /// triangles (0, 3, 1) and (0, 2, 3) (80072ea8..80072f84). A corner's texel is the cell's tile (bits 20..23 and
    /// 28..31, page 18..19) ORed with the orientation row (bits 16..17) of the corner table 80091934 (80072e64). The
    /// tiles used are packed into one atlas with edge gutters so filtering never reaches a neighbour. Positions are
    /// engine units (1/64, Y negated); UVs address texel centres of the atlas.
    /// </summary>
    public (float[] Positions, float[] Uv, int[] Indices, RgbaImage Atlas) Terrain(BattlingTerrain terrain)
    {
        const int side=BattlingTerrain.Side;
        var corners=Program.CornerTable();
        static (int Page, int U, int V) Tile(uint word)=>((int)(word>>18&3),(int)(word>>20&15),(int)(word>>28&15));
        var used=new SortedSet<(int Page, int U, int V)>();
        for (int z=0;z<side-1;z++) for (int x=0;x<side-1;x++) used.Add(Tile(terrain.Cell(z*side+x)));
        int step=TileSize+2*TileGutter, count=used.Count;
        static int Pow2(int value)=>value<=0?1:1<<(32-System.Numerics.BitOperations.LeadingZeroCount((uint)value));
        int columns=Pow2((int)Math.Ceiling(Math.Sqrt(count))-1), rows=Pow2((count+columns-1)/columns-1);
        var atlas=new RgbaImage(columns*step,rows*step); var positions=new Dictionary<(int,int,int),(int X,int Y)>();
        var pages=new RgbaImage[TilePageTims.Length];
        for (int page=0;page<pages.Length;page++)
        {
            pages[page]=Tim(TilePageTims[page]);
            if (pages[page].Width!=256 || pages[page].Height!=256) throw new InvalidDataException("Unexpected Battling tile page.");
        }
        int slot=0;
        foreach (var tile in used)
        {
            int x=slot%columns*step, y=slot/columns*step; slot++;
            atlas.Paste(pages[tile.Page].Crop(tile.U*TileSize,tile.V*TileSize,TileSize,TileSize).EdgePadded(TileGutter),x,y);
            positions[tile]=(x+TileGutter,y+TileGutter);
        }
        int cells=(side-1)*(side-1);
        var points=new float[cells*4*3]; var uv=new float[cells*4*2]; var indices=new int[cells*6];
        int vertex=0, index=0;
        for (int z=0;z<side-1;z++)
            for (int x=0;x<side-1;x++)
            {
                uint word=terrain.Cell(z*side+x); var tile=Tile(word); int orientation=(int)(word>>16&3);
                var (left,top)=positions[tile]; int first=vertex;
                for (int corner=0;corner<4;corner++)
                {
                    int dx=corner&1, dz=corner>>1;
                    short height=(short)terrain.Cell((z+dz)*side+x+dx);
                    points[vertex*3]=(x+dx)*256/64f; points[vertex*3+1]=-height/64f; points[vertex*3+2]=(z+dz)*256/64f;
                    var (u,v)=CornerTexel(word,corner,corners);
                    uv[vertex*2]=(left+(u&15)+.5f)/atlas.Width; uv[vertex*2+1]=(top+(v&15)+.5f)/atlas.Height;
                    vertex++;
                }
                foreach (int corner in (ReadOnlySpan<int>)[0,3,1,0,2,3]) indices[index++]=first+corner;
            }
        return (points,uv,indices,atlas);
    }
}
