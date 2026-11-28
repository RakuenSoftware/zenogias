// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.IO;
using Xeno.Disc;
using Xeno.Menu;

namespace Xeno.Combat;

public sealed partial class BattleHudLists
{
    /// <summary>80092784/8009209c: compact learned names, native byte costs and the always-defined End text.
    /// Original92298 also tests uninitialized stack byte SP27 for an optional End icon: omit only that undefined icon.</summary>
    public void Combo(int character,BattleComboSelection selection)
    {
        var blank=new ushort[0x3c*Rows];var strip=new ushort[0x1e*Rows];
        _source.Vram.Write(DigitStripX,0,0x3c,Rows,blank);
        for(int cell=0;cell<8;cell++)
        {
            int column=cell&1,row=StripY+0x10*(cell>>1),nativeRow=selection.Row(cell);
            _source.Vram.Write(NameStripX+0x1e*column,row,0x1b,0x10,blank.AsSpan(0,0x1b*0x10));
            Array.Clear(strip);
            if(cell==7)Render(System(LabelsBank,0xa),strip,0x1b,0);
            else if(nativeRow>=0)Render(System(character,nativeRow),strip,0x1b,0);
            _source.Vram.Write(NameStripX+0x1e*column,row+2,0x1e,Rows,strip);
            if(column==0)_source.Vram.Write(DigitStripX,row,0x1b,0x10,blank.AsSpan(0,0x1b*0x10));
            bool hasCost=nativeRow>=0 && selection.Cost(cell)>=0;int cost=hasCost?selection.Cost(cell):0;
            if(cost>99)throw new InvalidDataException("The native Combo cost indexes beyond the ten defined digit images.");
            _source.Vram.Write(DigitStripX+0x10*column,row+2,6,Rows,cost/10!=0?_digits[cost/10].AsSpan(0,6*Rows):blank.AsSpan(0,6*Rows));
            _source.Vram.Write(DigitStripX+0x10*column+2,row+2,6,Rows,hasCost?_digits[cost%10].AsSpan(0,6*Rows):blank.AsSpan(0,6*Rows));
        }
        int b=_buffer();
        Half(Slot(0,b)+0xe,BattleHudLabels.EvenClut);Half(Slot(0x50,b)+0xe,BattleHudLabels.EvenClut);
        Quad(Slot(0,b),0x36,0x62,0,0,0x60,0x40);Quad(Slot(0x50,b),0xc2,0x62,0x78,0,0x60,0x40);
        Quad(Slot(0xa0,b),0x96,0x62,0,0,0x10,0x40);Quad(Slot(0xf0,b),0x122,0x62,0x40,0,0x10,0x40);
        Block[0x668]=(byte)b;Block[0x669]=1;Kind=3;
        // Native labels: cells0..6 exist only for a learned row; cells8..15 have explicitly zeroed input bytes.
        var overlay=new BattleOverlayTables(_source.Disc);_bar.Clear();
        for(uint cell=0;cell<16;cell++)
        {
            if(cell==7 || cell<7 && selection.Row((int)cell)<0)continue;
            int glyph=overlay.Bytes(0x800c33b4+cell,1)[0],x=overlay.Half(0x800c33c4+4*cell),y=overlay.Half(0x800c3404+4*cell);
            _source.Glyphs.Emit(_bar.Add,glyph,x,y);
        }
        _barShown=true;ComboBudget(selection);
    }

    /// <summary>80092b74: budget digits, queued compact-cell glyphs and the red-to-black AP gauge.</summary>
    public void ComboBudget(BattleComboSelection selection)
    {
        _dots.Clear();int budget=selection.Budget&255;
        if(budget/10!=0)_source.Glyphs.Emit(_dots.Add,0x67+budget/10,0x56,0x38);
        _source.Glyphs.Emit(_dots.Add,0x67+budget%10,0x5e,0x38);
        for(int i=0;i<selection.QueuedCells.Length;i++)
        {
            _source.Glyphs.Emit(_dots.Add,0x39+selection.QueuedCells[i],0x2a+0x20*i,0x4a);
            if(i>0)_source.Glyphs.Emit(_dots.Add,0xa,0x1a+0x20*i,0x4a);
        }
        int right=0x80+4*budget;
        _dots.Add(MenuPacket.ShadedQuad([(0x80,0x34),(right,0x34),(0x80,0x3c),(right,0x3c)],[0xff,0xff,0,0],false));
        _dots.Add(MenuPacket.FlatQuad([(right,0x34),(0xf0,0x34),(right,0x3c),(0xf0,0x3c)],0,false));
        _dotsShown=true;
    }
}
